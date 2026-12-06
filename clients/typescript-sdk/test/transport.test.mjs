import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { test } from 'node:test';
import { ApiError, ApiProtocolError, ApiTransport, DecimalNumber, readWireJson, writeWireJson } from '../dist/transport.js';
import { ApiClient } from '../dist/generated.js';
import { ReauthenticationRequired, RefreshSession } from '../dist/refresh-session.js';
import { ApiClient as FixtureApiClient } from './dist/test/support/generated.js';

const authority = 'https://example.test';
const getAccessToken = () => 'fixture-access';

function json(body, status = 200, headers = {}) {
  return Response.json(body, { status, headers });
}

test('sends bearer without cookies or redirects, retains null and default values, and decodes the response', async () => {
  const transport = new ApiTransport(authority, getAccessToken, async (url, options) => {
    assert.equal(url.href, authority + '/api/v1/fixture');
    assert.equal(options.method, 'POST');
    assert.equal(options.credentials, 'omit');
    assert.equal(options.redirect, 'error');
    assert.equal(new Headers(options.headers).get('authorization'), 'Bearer fixture-access');
    assert.equal(new Headers(options.headers).get('accept'), 'application/json');
    assert.equal(new Headers(options.headers).get('content-type'), 'application/json');
    assert.equal(options.body, '{"Entity":{"Null":null,"Enabled":false,"Count":0,"Text":""}}');
    return json({ Entities: [{ Code: 'ONE' }] });
  });
  assert.deepEqual(await transport.send('POST', '/api/v1/fixture', {
    Entity: { Unset: undefined, Null: null, Enabled: false, Count: 0, Text: '' },
  }), { Entities: [{ Code: 'ONE' }] });
});

test('decodes service errors and challenge/rate-limit headers without replaying the command', async () => {
  let calls = 0;
  const transport = new ApiTransport(authority, getAccessToken, async () => {
    calls++;
    return json({ Error: { Code: 'NotLoggedIn', Message: 'Unavailable', ErrorId: 'abc',
      Arguments: 'WarehouseId' } }, 401,
    { 'WWW-Authenticate': 'Bearer error="invalid_token"', 'Retry-After': '13' });
  });
  await assert.rejects(transport.send('POST', '/api/v1/sessions/revoke-all', {}), error => {
    assert.ok(error instanceof ApiError);
    assert.equal(error.status, 401);
    assert.deepEqual(error.serviceError,
      { Code: 'NotLoggedIn', Message: 'Unavailable', ErrorId: 'abc', Arguments: 'WarehouseId' });
    assert.equal(error.wwwAuthenticate, 'Bearer error="invalid_token"');
    assert.equal(error.retryAfter, '13');
    return true;
  });
  assert.equal(calls, 1);
});

test('distinguishes proxy HTTP errors, non-JSON successes and a lost response', async () => {
  let calls = 0;
  const lostResponse = new TypeError('connection closed');
  const replies = [
    new Response('<html>proxy</html>', { status: 503 }),
    new Response('<html>login</html>'),
    lostResponse,
  ];
  const transport = new ApiTransport(authority, getAccessToken, async () => {
    const reply = replies[calls++];
    if (reply instanceof Error) throw reply;
    return reply;
  });
  await assert.rejects(transport.send('GET', '/api/v1/me'),
    error => error instanceof ApiError && error.status === 503 && error.serviceError === undefined);
  await assert.rejects(transport.send('GET', '/api/v1/me'), ApiProtocolError);
  await assert.rejects(transport.send('POST', '/api/v1/sessions/revoke-all', {}), lostResponse);
  assert.equal(calls, 3);
});

test('Warehouse Update preserves null and false without replaying a lost response', async () => {
  const id = '00000000-0000-4000-8000-000000000001';
  const version = '00000000-0000-4000-8000-000000000002';
  const lostResponse = new TypeError('response lost after sending the update');
  let calls = 0;
  const transport = new ApiTransport(authority, getAccessToken, async (url, options) => {
    calls++;
    assert.equal(url.href, authority + '/api/v1/Warehouse/Update');
    assert.equal(options.method, 'POST');
    assert.deepEqual(JSON.parse(options.body), {
      EntityId: id, Version: version, Entity: { Note: null, IsActive: false },
    });
    throw lostResponse;
  });

  await assert.rejects(new ApiClient(transport).warehouseUpdate({
    EntityId: id, Version: version, Entity: { Code: undefined, Note: null, IsActive: false },
  }), lostResponse);
  assert.equal(calls, 1);
});

test('Role lookup uses the shared refresh provider and no-store transport', async () => {
  let calls = 0;
  const session = new RefreshSession(fixtureTokens(1), async previous => {
    calls++;
    assert.equal(previous, 'fixture-refresh');
    return { accessToken: 'replacement', refreshToken: 'rotated', expiresInSeconds: 300 };
  });
  const request = { Search: ' Điều ', Skip: 1, Take: 0 };
  const page = { Entities: [{ RoleId: 27, RoleName: 'Điều phối' }], Skip: 1, Take: 50, More: true };
  const api = new ApiClient(new ApiTransport(authority, session.getAccessToken, async (url, options) => {
    assert.equal(url.pathname, '/api/v1/Administration/Role/Lookup');
    assert.equal(options.method, 'POST');
    assert.equal(options.cache, 'no-store');
    assert.equal(new Headers(options.headers).get('authorization'), 'Bearer replacement');
    assert.deepEqual(JSON.parse(options.body), request);
    return json(page, 200, { 'Cache-Control': 'no-store' });
  }));

  assert.deepEqual(await api.adminRoleLookup(request), page);
  assert.equal(calls, 1);
});

test('does not forward a bearer to another origin or send an already-cancelled request', async () => {
  let asks = 0;
  const transport = new ApiTransport(authority, () => { asks++; return getAccessToken(); }, async () => {
    assert.fail('Unexpected HTTP request');
  });
  await assert.rejects(transport.send('GET', '//elsewhere.test/api/v1/me'), TypeError);
  await assert.rejects(transport.send('GET', '/\\elsewhere.test/api/v1/me'), TypeError);
  await assert.rejects(transport.send('GET', '/api/v1/me', undefined, AbortSignal.abort()), { name: 'AbortError' });
  assert.equal(asks, 0);
});

for (const origin of ['http://example.test', 'http://127.0.0.1:5050']) {
  test(`rejects ${origin} before obtaining a bearer or sending a request`, async () => {
    let tokenRequests = 0;
    let sends = 0;
    await assert.rejects(async () => {
      const transport = new ApiTransport(origin, () => {
        tokenRequests++;
        return getAccessToken();
      }, async () => {
        sends++;
        return json({});
      });
      await transport.send('GET', '/api/v1/me');
    }, TypeError);
    assert.equal(tokenRequests, 0);
    assert.equal(sends, 0);
  });
}

test('keeps the exact spelling of precision numbers and the string arm of an Int64 union', async () => {
  const raw = '{"Entity":{"Sequence":9007199254740992,"Amount":12345678901234567890.123456780,'
    + '"EarlierSequence":"-9223372036854775808","Ordinary":4}}';
  const encodings = { Sequence: 'int64', EarlierSequence: 'int64', Amount: 'decimal' };
  const transport = new ApiTransport(authority, getAccessToken, async (_, options) => {
    if (options.method === 'POST') assert.equal(options.body, raw);
    return new Response(raw, { headers: { 'Content-Type': 'application/json; charset=utf-8' } });
  });
  const value = await transport.send('GET', '/api/v1/fixture', undefined, undefined, encodings);
  assert.equal(value.Entity.Sequence, 9007199254740992n);
  assert.equal(value.Entity.EarlierSequence, '-9223372036854775808');
  assert.ok(value.Entity.Amount instanceof DecimalNumber);
  assert.equal(value.Entity.Amount.text, '12345678901234567890.123456780');
  assert.equal(value.Entity.Ordinary, 4);
  await transport.send('POST', '/api/v1/fixture', value, undefined, encodings);
});

const fixture = await readFile(new URL('../../../docs/contracts/serialization-fixture.json', import.meta.url), 'utf8');
const cases = JSON.parse(fixture, (key, value, context) =>
  (key === 'Sequence' || key === 'Amount') && typeof value === 'number' ? JSON.rawJSON(context.source) : value);
for (const example of cases) {
  test(`matches the server's wire fixture: ${example.Name}`, async () => {
    const encodings = { Sequence: 'int64', Amount: 'decimal' };
    const request = JSON.stringify(example.Request);
    const response = JSON.stringify(example.Response);
    const transport = new ApiTransport(authority, getAccessToken, async (url, options) => {
      assert.equal(url.href, authority + '/api/v1/fixture');
      assert.equal(options.method, 'POST');
      assert.equal(options.body, request);
      return new Response(response, { headers: { 'Content-Type': 'application/json' } });
    });
    const decoded = await new FixtureApiClient(transport).roundTripFixture(readWireJson(request, encodings));
    if (JSON.isRawJSON(example.Response.Entity.Sequence)) {
      assert.equal(typeof decoded.Entity.Sequence, 'bigint');
    }
    if (JSON.isRawJSON(example.Response.Entity.Amount)) {
      assert.ok(decoded.Entity.Amount instanceof DecimalNumber);
    }
    assert.equal(writeWireJson(decoded), response);
  });
}

test('concurrent requests share one rotation even if a caller cancels its wait', async () => {
  const rotated = Promise.withResolvers();
  let calls = 0;
  const session = new RefreshSession(fixtureTokens(1), previous => {
    assert.equal(previous, 'fixture-refresh');
    calls++;
    return rotated.promise;
  });
  const abort = new AbortController();
  const cancelled = session.getAccessToken(abort.signal);
  const first = session.getAccessToken();
  const second = session.getAccessToken();
  abort.abort();
  await assert.rejects(cancelled, { name: 'AbortError' });
  rotated.resolve({ accessToken: 'replacement', refreshToken: 'rotated', expiresInSeconds: 300 });
  assert.deepEqual(await Promise.all([first, second]), ['replacement', 'replacement']);
  assert.equal(await session.getAccessToken(), 'replacement');
  assert.equal(calls, 1);
});

test('ambiguous refresh or logout blocks reuse of an old family', async () => {
  let calls = 0;
  const session = new RefreshSession(fixtureTokens(1), () => {
    calls++;
    throw new Error('response lost');
  });
  await assert.rejects(session.getAccessToken(), ReauthenticationRequired);
  await assert.rejects(session.getAccessToken(), ReauthenticationRequired);
  assert.equal(calls, 1);

  const rotated = Promise.withResolvers();
  const cleared = new RefreshSession(fixtureTokens(1), () => rotated.promise);
  const pending = cleared.getAccessToken();
  cleared.clear();
  rotated.resolve({ accessToken: 'replacement', refreshToken: 'rotated', expiresInSeconds: 300 });
  await assert.rejects(pending, ReauthenticationRequired);
  await assert.rejects(cleared.getAccessToken(), ReauthenticationRequired);
});

function fixtureTokens(expiresInSeconds) {
  return { accessToken: 'fixture-access', refreshToken: 'fixture-refresh', expiresInSeconds };
}
