import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { fileURLToPath } from 'node:url';

export function probe(command, args, settings) {
  const environment = Object.fromEntries(Object.entries(process.env)
    .filter(([name]) => !/^(?:Authentication__|ConnectionStrings__|SAPI_SQL_TEST_CONNECTION$|SAPI_PROBE_)/i.test(name)));
  const child = spawn(command, args, {
    env: { ...environment, ...settings }, stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true,
  });
  const lines = [];
  let pending = '';
  child.stdout.setEncoding('utf8').on('data', data => {
    const split = (pending + data).split(/\r?\n/);
    pending = split.pop();
    lines.push(...split);
  });
  const ended = once(child, 'exit');
  async function readUntil(predicate) {
    const signal = AbortSignal.timeout(15_000);
    while (!signal.aborted) {
      while (lines.length) {
        const line = lines.shift();
        if (predicate(line)) return line;
      }
      if (child.exitCode !== null) break;
      await once(child.stdout, 'data', { signal });
    }
    throw new Error('The probe did not reach the expected stage.');
  }
  return {
    readUntil,
    send: line => child.stdin.write(line + '\n'),
    async exit() {
      child.stdin.end('exit\n');
      const [code] = await ended;
      assert.equal(code, 0);
    },
    async close() {
      if (child.exitCode === null && child.signalCode === null) child.kill();
      await ended;
    },
  };
}

export async function signIn(page, username, password) {
  await page.getByLabel('Username').fill(username, { timeout: 10_000 });
  await page.getByLabel('Password').fill(password);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByRole('heading', { name: 'Authorize access' }).waitFor();
  await page.getByRole('button', { name: 'Allow' }).click();
}

export async function verifyManagedProbes({
  browser, authority, web, tls, username, password, readRefreshGeneration, setAuthorityUnavailable,
}) {
  const scopes = 'warehouse.read offline_access';
  const webProbe = probe(process.execPath, [fileURLToPath(new URL('./server.mjs', import.meta.url))], {
    SAPI_PROBE_AUTHORITY: authority,
    SAPI_PROBE_CLIENT_ID: 'web-client',
    SAPI_PROBE_SCOPES: scopes,
    SAPI_PROBE_REDIRECT_URI: web + '/callback',
    SAPI_PROBE_TLS_CERT: tls.certPath,
    SAPI_PROBE_TLS_KEY: tls.keyPath,
  });
  const context = await browser.newContext({ ignoreHTTPSErrors: true });
  let native;
  let stage = 'start the web probe';
  try {
    await webProbe.readUntil(line => line === 'Web probe ready at ' + web);
    stage = 'web SDK sign-in, profile, refresh and logout';
    const page = await context.newPage();
    await page.goto(web, { timeout: 10_000 });
    await page.getByRole('button', { name: 'Sign in to Warehouse' }).click();
    await signIn(page, username, password);
    await page.getByText('Signed in as Managed proof reader', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Refresh access' }).click();
    await page.getByText('Access refreshed.', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Log out this session' }).click();
    await page.getByRole('button', { name: 'Sign in to Warehouse' }).waitFor();
    assert.equal(await page.locator('#session-status').getAttribute('data-code'), 'CurrentSessionRevoked');

    stage = 'web SDK lost refresh acknowledgement';
    await page.getByRole('button', { name: 'Sign in as another user' }).click();
    await signIn(page, username, password);
    await page.getByText('Signed in as Managed proof reader', { exact: true }).waitFor();
    const before = readRefreshGeneration();
    let refreshSends = 0;
    let committedStatus;
    const shedAcknowledgement = async route => {
      if (route.request().method() !== 'POST') return route.continue();
      refreshSends++;
      const upstream = await route.fetch({ timeout: 10_000, maxRetries: 0 });
      committedStatus = upstream.status();
      await upstream.dispose();
      await route.abort('failed');
    };
    const tokenEndpoint = authority + '/connect/token';
    await context.route(tokenEndpoint, shedAcknowledgement);
    try {
      await page.getByRole('button', { name: 'Refresh access' }).click();
      await page.getByText('Sign in again to continue.', { exact: true }).waitFor();
      assert.equal(committedStatus, 200);
      assert.equal(refreshSends, 1);
      assert.equal(readRefreshGeneration(), before + 1);
    } finally {
      await context.unroute(tokenEndpoint, shedAcknowledgement);
    }

    const startNative = () => probe('dotnet', [fileURLToPath(new URL(
      '../dotnet-probe/bin/Debug/net10.0/SerenityApi.DotnetProbe.dll', import.meta.url)), 'warehouse'], {
      SAPI_PROBE_AUTHORITY: authority,
      SAPI_PROBE_CLIENT_ID: 'native-client',
      SAPI_PROBE_SCOPES: scopes,
      SAPI_PROBE_REDIRECT_URI: 'http://127.0.0.1/callback',
      SAPI_PROBE_BROWSER_STDIO: '1',
      SAPI_PROBE_MEMORY_ONLY: '1',
    });
    async function signInNative(process) {
      const launch = await process.readUntil(line => line.startsWith('AUTHORIZE '));
      const authorize = new URL(launch.slice('AUTHORIZE '.length));
      assert.equal(authorize.searchParams.get('client_id'), 'native-client');
      const callback = new URL(authorize.searchParams.get('redirect_uri'));
      assert.equal(callback.hostname, '127.0.0.1');
      assert.equal(callback.pathname, '/callback');
      assert.equal(Number(callback.port) > 0, true);
      assert.equal((await context.request.get(callback.href + '?state=mismatch&code=synthetic')).status(), 400);
      const nativePage = await context.newPage();
      await nativePage.goto(authorize.href, { timeout: 10_000 });
      await signIn(nativePage, username, password);
      await process.readUntil(line => line.startsWith('Signed in '));
      await process.readUntil(line => line === 'Ready.');
    }
    stage = '.NET SDK sign-in with configured client and ephemeral callback';
    native = startNative();
    await signInNative(native);
    stage = '.NET SDK refresh and logout';
    native.send('refresh');
    await native.readUntil(line => line === 'Refresh succeeded.');
    native.send('logout');
    await native.readUntil(line => line === 'Signed out. Server revocation confirmed.');
    await native.close();
    stage = '.NET SDK signs in before the outage';
    native = startNative();
    await signInNative(native);
    stage = '.NET SDK receives HTTP 503 during real SQL outage';
    setAuthorityUnavailable(true);
    try {
      const boundary = await context.request.post(authority + '/connect/token', { form: {
        client_id: 'native-client', grant_type: 'refresh_token', refresh_token: 'synthetic',
      } });
      if (boundary.status() !== 503) throw new Error('Managed authorization returned HTTP ' + boundary.status());
      native.send('refresh');
      const result = await native.readUntil(line => line === 'Ready.' || line.includes('temporarily unavailable'));
      assert.equal(result.includes('temporarily unavailable'), true);
      await native.readUntil(line => line === 'Ready.');
    } finally {
      setAuthorityUnavailable(false);
    }
    console.log('Managed SDKs completed profile, refresh, logout, lost acknowledgement and SQL outage checks.');
  } catch (error) {
    const boundary = /^Managed authorization returned HTTP \d{3}$/.test(error.message) ? ', ' + error.message : '';
    console.error('Managed SDK proof failed at ' + stage + ' (' + error.name + boundary + ').');
    throw new Error('Managed SDK proof did not complete.');
  } finally {
    await Promise.allSettled([context.close(), webProbe.close(), native?.close()]);
  }
}
