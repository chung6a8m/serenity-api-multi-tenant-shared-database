import assert from 'node:assert/strict';
import test from 'node:test';
import { RoleReferenceCache } from '../dist/role-reference-cache.js';
import { ApiClient } from '../dist/generated.js';
import { ApiError, ApiProtocolError, ApiTransport } from '../dist/transport.js';

const full = name => ({ Revision: 'v1.' + name, Unchanged: false, Entities: [{ RoleId: 1, RoleName: name }] });
const unchanged = revision => ({ Revision: revision, Unchanged: true, Entities: [] });
const failure = status => new ApiError(status, undefined, null, null);
const nameOf = rows => rows[0].RoleName;

test('coalesces loads and revalidates at 30 seconds through the same client', async () => {
  let time = 0;
  const requests = [];
  const bearers = [];
  let token = 'first-token';
  const client = new ApiClient(new ApiTransport('https://localhost', () => token, async (_, options) => {
    const body = JSON.parse(options.body);
    requests.push(body);
    bearers.push(new Headers(options.headers).get('Authorization'));
    return Response.json(body.KnownRevision ? unchanged(body.KnownRevision) : full('A'));
  }));
  const cache = new RoleReferenceCache(client, () => time);
  const initial = cache.get();
  assert.strictEqual(cache.get(), initial);
  assert.equal(nameOf(await initial), 'A');
  token = 'rotated-token';
  time = 29_999;
  assert.equal(nameOf(await cache.get()), 'A');
  assert.deepEqual(requests, [{}]);
  time = 30_000;
  assert.equal(nameOf(await cache.get()), 'A');
  assert.deepEqual(requests, [{}, { KnownRevision: 'v1.A' }]);
  assert.deepEqual(bearers, ['Bearer first-token', 'Bearer rotated-token']);
});

test('discards late initial and revalidation results across A/B/A and logout', async () => {
  let time = 0;
  for (const revalidate of [false, true]) {
    let settle;
    let enter;
    const entered = new Promise(resolve => { enter = resolve; });
    let calls = 0;
    const a = {
      async adminRoleReference(body, signal) {
        calls++;
        if (calls === (revalidate ? 2 : 1)) {
          assert.equal(body.KnownRevision, revalidate ? 'v1.A' : undefined);
          return new Promise(resolve => {
            settle = () => {
              assert.equal(signal.aborted, true);
              resolve(full('late A'));
            };
            enter();
          });
        }
        return full('A');
      },
    };
    const b = { adminRoleReference: async () => full('B') };
    const cache = new RoleReferenceCache(a, () => time);
    if (revalidate) {
      await cache.get();
      time += 30_000;
    }
    const old = cache.get();
    await entered;
    cache.setClient(b);
    assert.equal(nameOf(await cache.get()), 'B');
    cache.setClient(a);
    settle();
    await assert.rejects(old, { name: 'AbortError' });
    assert.equal(nameOf(await cache.get()), 'A');
    cache.setClient(undefined);
    await assert.rejects(cache.get(), ApiProtocolError);
  }
});

test('discards an obsolete 403 after switching contexts and clears on explicit invalidation', async () => {
  let deny;
  let entered;
  const started = new Promise(resolve => { entered = resolve; });
  const cache = new RoleReferenceCache({
    async adminRoleReference() {
      return new Promise((_, reject) => {
        deny = () => reject(failure(403));
        entered();
      });
    },
  });
  const old = cache.get();
  await started;
  let calls = 0;
  cache.setClient({ adminRoleReference: async () => { calls++; return full('B'); } });
  await cache.get();
  deny();
  await assert.rejects(old, { name: 'AbortError' });
  assert.equal(nameOf(await cache.get()), 'B');
  assert.equal(calls, 1);
  cache.invalidate();
  assert.equal(nameOf(await cache.get()), 'B');
  assert.equal(calls, 2);
});

test('rejects malformed successful responses instead of caching a false empty catalog', async () => {
  const bad = { Revision: 'opaque', Entities: [] };
  let calls = 0;
  const cache = new RoleReferenceCache({ adminRoleReference: async () => ++calls === 1 ? bad : full('A') });
  await assert.rejects(cache.get(), ApiProtocolError);
  assert.equal(nameOf(await cache.get()), 'A');
});

test('propagates 409 and 503, clears on 401/403 and retries a missing dataset once', async () => {
  let time = 0;
  const requests = [];
  const replies = [unchanged('v1.A'), full('A'), failure(503), failure(409), failure(403),
    full('B'), failure(401), unchanged('v1.B'), unchanged('v1.B')];
  const cache = new RoleReferenceCache({
    async adminRoleReference(body) {
      requests.push(body);
      const reply = replies.shift();
      if (reply instanceof Error) throw reply;
      return reply;
    },
  }, () => time);
  assert.equal(nameOf(await cache.get()), 'A');
  time = 30_000;
  for (const status of [503, 409, 403]) await assert.rejects(cache.get(), { status });
  assert.equal(nameOf(await cache.get()), 'B');
  time = 60_000;
  await assert.rejects(cache.get(), { status: 401 });
  await assert.rejects(cache.get(), ApiProtocolError);
  assert.deepEqual(requests.map(x => x.KnownRevision),
    [undefined, null, 'v1.A', 'v1.A', 'v1.A', undefined, 'v1.B', undefined, null]);
});
