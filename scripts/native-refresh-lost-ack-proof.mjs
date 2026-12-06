import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { readdirSync } from 'node:fs';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { probe, signIn } from '../clients/web-probe/prove-managed.mjs';
import { createNativeRefreshFaultProxy } from './native-refresh-fault-proxy.mjs';

const clientId = 'native-client';
const cli = fileURLToPath(new URL('../clients/dotnet-probe/bin/Debug/net10.0/SerenityApi.DotnetProbe.dll', import.meta.url));

async function loadTrustedTls(scratch) {
  const cert = join(scratch, 'native-proxy.pem');
  const key = join(scratch, 'native-proxy.key');
  const exportResult = spawnSync('dotnet', ['dev-certs', 'https', '--export-path', cert,
    '--format', 'Pem', '--no-password'], { stdio: 'ignore', windowsHide: true });
  try {
    if (exportResult.status !== 0) throw new Error('Could not export the trusted development HTTPS certificate.');
    return { cert: await readFile(cert), key: await readFile(key) };
  } finally {
    await rm(key, { force: true });
    await rm(cert, { force: true });
  }
}

function vaultFiles(directory) {
  const files = readdirSync(directory);
  return {
    subject: files.filter(name => name.endsWith('.subject')).length,
    dpapi: files.filter(name => name.endsWith('.dpapi')).length,
    replacement: files.filter(name => name.endsWith('.replacement')).length,
  };
}

const populated = { subject: 1, dpapi: 1, replacement: 0 };
const empty = { subject: 0, dpapi: 0, replacement: 0 };

function assertRotatedOnce(before, after) {
  assert.equal(before.valid, 1);
  assert.equal(before.revoked, false);
  assert.deepEqual(after, { ...before, generation: before.generation + 1,
    entries: before.entries + 1, redeemed: before.redeemed + 1 });
}

function assertCommittedDrop(receipts, before, after) {
  assert.deepEqual(receipts, [{ clientId, forwarded: true, upstreamStatus: 200, downstreamStarted: false,
    downstreamBytes: 0, drop: 'drop-after-200', vaultEmptyAtReceipt: true }]);
  assertRotatedOnce(before, after);
}

function report(caseName, attempts, before, after, result = {}) {
  console.log(JSON.stringify({
    Case: caseName, Result: 'PASS', Family: createHash('sha256').update(before.id).digest('hex'),
    RefreshRequests: attempts.length, SentUpstream: attempts.filter(item => item.forwarded).length,
    UpstreamStatus: attempts[0].upstreamStatus, DownstreamBytes: attempts[0].downstreamBytes,
    VaultEmptyAtReceipt: attempts[0].vaultEmptyAtReceipt,
    Before: { Generation: before.generation, Entries: before.entries, Redeemed: before.redeemed, Valid: before.valid },
    After: { Generation: after.generation, Entries: after.entries, Redeemed: after.redeemed, Valid: after.valid },
    ...result,
  }));
}

export async function verifyNativeRefreshLostAck({ upstream, scratch, browser, username, password, subject, readFamilies }) {
  assert.equal(process.platform, 'win32', 'The Native refresh proof requires Windows DPAPI.');
  const proxy = await createNativeRefreshFaultProxy({ upstream, tls: await loadTrustedTls(scratch) });
  const { authority } = proxy;
  let vault;
  const children = new Set();
  let stage = 'trusted proxy readiness';
  try {
    const preflight = await browser.newContext();
    try {
      const page = await preflight.newPage();
      assert.equal((await page.goto(authority + '/health/ready', { timeout: 10_000 })).status(), 200);
    } finally {
      await preflight.close();
    }

    function startNative() {
      const child = probe('dotnet', [cli, 'warehouse'], {
        SAPI_PROBE_AUTHORITY: authority,
        SAPI_PROBE_CLIENT_ID: clientId,
        SAPI_PROBE_SCOPES: 'warehouse.read offline_access',
        SAPI_PROBE_REDIRECT_URI: 'http://127.0.0.1/callback',
        SAPI_PROBE_BROWSER_STDIO: '1',
        SAPI_PROBE_MEMORY_ONLY: '',
        SAPI_PROBE_TOKEN_DIRECTORY: vault,
      });
      children.add(child);
      return child;
    }

    async function ready(child) {
      const lines = [];
      await child.readUntil(line => {
        if (line === 'Ready.') return true;
        lines.push(line);
        return false;
      });
      return lines;
    }

    async function authorize(child) {
      const first = await child.readUntil(line => line.startsWith('AUTHORIZE ') ||
        line === 'Stored session resumed.' || line === 'Ready.');
      assert.equal(first.startsWith('AUTHORIZE '), true, 'Expected fresh browser authorization.');
      const url = new URL(first.slice('AUTHORIZE '.length));
      const callback = new URL(url.searchParams.get('redirect_uri'));
      assert.equal(url.origin === authority && url.pathname === '/connect/authorize' &&
        url.searchParams.get('client_id') === clientId && url.searchParams.get('code_challenge_method') === 'S256', true);
      assert.equal(callback.protocol === 'http:' && callback.hostname === '127.0.0.1' &&
        Number(callback.port) > 0 && callback.pathname === '/callback', true);
      return url;
    }

    async function finishSignIn(child, authorization) {
      const context = await browser.newContext();
      try {
        const page = await context.newPage();
        await page.goto(authorization.href, { timeout: 10_000 });
        await signIn(page, username, password);
        const lines = await ready(child);
        assert.equal(lines.some(line => line.startsWith('Signed in ' + subject + ' ')), true);
        assert.equal(lines.includes('Stored session resumed.'), false);
        assert.deepEqual(vaultFiles(vault), populated);
      } finally {
        await context.close();
      }
    }

    async function finish(child) {
      await child.exit();
      children.delete(child);
    }

    function stateOf(family) {
      const current = readFamilies().find(item => item.id === family.id);
      assert.ok(current, 'The expected family is missing from SQL.');
      return current;
    }

    function newFamily(known) {
      const added = readFamilies().filter(family => !known.some(item => item.id === family.id));
      assert.equal(added.length, 1);
      assert.equal(added[0].generation, 0);
      assert.equal(added[0].valid, 1);
      return added[0];
    }

    async function freshFixture() {
      vault = await mkdtemp(join(scratch, 'native-vault-'));
      const known = readFamilies();
      const child = startNative();
      await finishSignIn(child, await authorize(child));
      return { child, family: newFamily(known) };
    }

    function arm(mode, target = clientId) {
      const mark = proxy.mark();
      proxy.arm(target, mode, () => Object.values(vaultFiles(vault)).every(count => count === 0));
      return mark;
    }

    async function recover(child, authorization, mark, attempts, before, after) {
      // Chrome has not followed the authorization URL yet. A vault resume would precede this checkpoint.
      assert.deepEqual(proxy.since(mark), attempts);
      assert.deepEqual(vaultFiles(vault), empty);
      assert.deepEqual(stateOf(before), after);
      const known = readFamilies();
      await finishSignIn(child, authorization);
      newFamily(known);
      assert.deepEqual(proxy.since(mark), attempts);
      assert.deepEqual(stateOf(before), after);
      await finish(child);
    }

    stage = 'pass-through fresh PKCE and persistent vault';
    const initial = await freshFixture();
    await finish(initial.child);

    stage = 'pass-through cross-process resume and committed rotation';
    const controlMark = proxy.mark();
    const resumed = startNative();
    const lines = await ready(resumed);
    assert.equal(lines.includes('Stored session resumed.'), true);
    assert.equal(lines.some(line => line.startsWith('Signed in ' + subject + ' ')), true);
    assert.deepEqual(vaultFiles(vault), populated);
    const controlAttempts = proxy.since(controlMark);
    assert.equal(controlAttempts.length, 1);
    assert.equal(controlAttempts[0].upstreamStatus, 200);
    assert.equal(controlAttempts[0].downstreamStarted, true);
    const controlAfter = stateOf(initial.family);
    assertRotatedOnce(initial.family, controlAfter);
    report('pass-through-dpapi-resume', controlAttempts, initial.family, controlAfter);

    stage = 'wrong-client arm passes the response and is rejected by the lost ACK oracle';
    const wrongMark = arm('drop-after-200', 'other-client');
    resumed.send('refresh');
    assert.equal((await ready(resumed)).includes('Refresh succeeded.'), true);
    const wrongAttempts = proxy.since(wrongMark);
    assert.equal(wrongAttempts.length, 1);
    assert.equal(wrongAttempts[0].downstreamStarted, true);
    assert.equal(wrongAttempts[0].drop, null);
    const wrongAfter = stateOf(initial.family);
    assertRotatedOnce(controlAfter, wrongAfter);
    assert.throws(() => assertCommittedDrop(wrongAttempts, controlAfter, wrongAfter), { code: 'ERR_ASSERTION' });
    proxy.disarm();
    report('wrong-client-arm-is-not-a-lost-ack', wrongAttempts, controlAfter, wrongAfter, { LostAckOracleRejected: true });
    await finish(resumed);

    stage = 'explicit refresh loses Kestrel HTTP 200 after commit';
    const explicit = await freshFixture();
    const explicitMark = arm('drop-after-200');
    explicit.child.send('refresh');
    assert.equal((await ready(explicit.child)).includes('Sign in again.'), true);
    const explicitAttempts = proxy.since(explicitMark);
    const explicitAfter = stateOf(explicit.family);
    assertCommittedDrop(explicitAttempts, explicit.family, explicitAfter);
    assert.deepEqual(vaultFiles(vault), empty);
    // The interactive CLI has no me command. List uses the signed-in guard, and sign-in checks /me.
    for (const command of ['refresh', 'list']) {
      explicit.child.send(command);
      assert.equal((await ready(explicit.child)).includes('Sign in again.'), true);
    }
    assert.deepEqual(proxy.since(explicitMark), explicitAttempts);
    await finish(explicit.child);
    assert.deepEqual(vaultFiles(vault), empty);

    stage = 'restart after explicit lost ACK requires PKCE and creates a new family';
    const restarted = startNative();
    await recover(restarted, await authorize(restarted), explicitMark, explicitAttempts, explicit.family, explicitAfter);
    report('explicit-refresh-lost-ack', explicitAttempts, explicit.family, explicitAfter,
      { ReauthenticationRequired: true, EmptyVaultAfterExit: true, RestartRefreshRequests: 0, NewFamilyAfterPkce: true });

    stage = 'startup resume loses Kestrel HTTP 200 and falls back to PKCE';
    const startup = await freshFixture();
    await finish(startup.child);
    const startupMark = arm('drop-after-200');
    const startupClient = startNative();
    const authorization = await authorize(startupClient);
    const startupAttempts = proxy.since(startupMark);
    const startupAfter = stateOf(startup.family);
    assertCommittedDrop(startupAttempts, startup.family, startupAfter);
    await recover(startupClient, authorization, startupMark, startupAttempts, startup.family, startupAfter);
    report('startup-resume-lost-ack', startupAttempts, startup.family, startupAfter,
      { ReauthenticationRequired: true, AdditionalRefreshRequests: 0, NewFamilyAfterPkce: true });

    stage = 'drop before forward keeps the SQL generation and token rows';
    const beforeForward = await freshFixture();
    const beforeMark = arm('drop-before-forward');
    beforeForward.child.send('refresh');
    assert.equal((await ready(beforeForward.child)).includes('Sign in again.'), true);
    const beforeAttempts = proxy.since(beforeMark);
    assert.deepEqual(beforeAttempts, [{ clientId, forwarded: false, upstreamStatus: null, downstreamStarted: false,
      downstreamBytes: 0, drop: 'drop-before-forward', vaultEmptyAtReceipt: true }]);
    const beforeAfter = stateOf(beforeForward.family);
    assert.deepEqual(beforeAfter, beforeForward.family);
    assert.throws(() => assertCommittedDrop(beforeAttempts, beforeForward.family, beforeAfter), { code: 'ERR_ASSERTION' });
    assert.deepEqual(vaultFiles(vault), empty);
    await finish(beforeForward.child);
    assert.deepEqual(vaultFiles(vault), empty);

    stage = 'restart after drop before forward requires PKCE and creates a new family';
    const beforeRestart = startNative();
    await recover(beforeRestart, await authorize(beforeRestart), beforeMark, beforeAttempts, beforeForward.family, beforeAfter);
    report('drop-before-forward', beforeAttempts, beforeForward.family, beforeAfter,
      { LostAckOracleRejected: true, ReauthenticationRequired: true, RestartRefreshRequests: 0, NewFamilyAfterPkce: true });
  } catch (error) {
    const detail = /\b(?:ERR_CERT_[A-Z_]+|ERR_CONNECTION_[A-Z_]+|ECONNREFUSED|SELF_SIGNED_CERT_IN_CHAIN)\b/.exec(error.message)?.[0];
    const status = Number.isInteger(error.actual) ? ', actual ' + error.actual : '';
    console.error('Native refresh proof failed at ' + stage + ' (' + error.name + status +
      (detail ? ', ' + detail : '') + ').');
    throw new Error('Native refresh verification failed.');
  } finally {
    await Promise.allSettled([...children].map(child => child.close()));
    await proxy.close();
  }
}
