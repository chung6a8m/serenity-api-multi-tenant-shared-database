import assert from 'node:assert/strict';
import { fork, spawn, spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { readFile, rm } from 'node:fs/promises';
import { request as httpRequest } from 'node:http';
import { request as httpsRequest } from 'node:https';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const proxySource = '127.0.0.2';
const sources = ['127.0.0.3', '127.0.0.4'];
const cookieName = '.AspNetAuth';
const sourceLimit = 300;
const accountLimit = 50;
const quotaWindow = 30 * 60 * 1000;
const proxyFile = fileURLToPath(new URL('./ingress-reverse-proxy.mjs', import.meta.url));

async function developmentTls(scratch) {
  const cert = join(scratch, 'ingress-proxy.pem');
  const key = join(scratch, 'ingress-proxy.key');
  try {
    const exportResult = spawnSync('dotnet', ['dev-certs', 'https', '--export-path', cert,
      '--format', 'Pem', '--no-password'], { stdio: 'ignore', windowsHide: true });
    if (exportResult.status !== 0) throw new Error('Unable to export the trusted development TLS certificate.');
    return { cert: await readFile(cert, 'utf8'), key: await readFile(key, 'utf8') };
  } finally {
    await Promise.all([rm(cert, { force: true }), rm(key, { force: true })]);
  }
}

function startProxy() {
  const child = fork(proxyFile, [], { stdio: ['ignore', 'ignore', 'ignore', 'ipc'], windowsHide: true });
  const exited = once(child, 'exit');
  let sequence = 0;
  return {
    async call(action, value) {
      const requestId = ++sequence;
      const signal = AbortSignal.timeout(10_000);
      const response = once(child, 'message', { signal });
      child.send({ requestId, action, value });
      const [reply] = await response;
      if (reply.requestId !== requestId || reply.failed) throw new Error('The proxy fixture rejected an IPC request.');
      return reply.result;
    },
    async close() {
      if (child.exitCode === null && child.signalCode === null) child.kill();
      await exited;
    },
    exited,
  };
}

function send(origin, url, { ca, from, method = 'GET', headers = {}, form } = {}) {
  const target = new URL(url, origin);
  assert.equal(target.origin, origin);
  const tls = target.protocol === 'https:';
  const body = form ? new URLSearchParams(form).toString() : undefined;
  return new Promise((resolveResponse, reject) => {
    const req = (tls ? httpsRequest : httpRequest)({
      hostname: '127.0.0.1', port: target.port, localAddress: from, path: target.pathname + target.search,
      method, servername: tls ? 'localhost' : undefined, ca, agent: false,
      headers: { host: target.host, ...headers, ...(body ? {
        'content-type': 'application/x-www-form-urlencoded', 'content-length': Buffer.byteLength(body),
      } : {}) },
    }, async response => {
      try {
        const chunks = [];
        for await (const chunk of response) chunks.push(chunk);
        resolveResponse({ status: response.statusCode, headers: response.headers, text: Buffer.concat(chunks).toString('utf8') });
      } catch (error) { reject(error); }
    });
    req.setTimeout(10_000, () => req.destroy());
    req.once('error', reject);
    req.end(body);
  });
}

export async function verifyIngress({ scratch, browser, startHost, stopHost, authorise, username, password,
  nativeCallback, expectedSubject, seedUsers, browserLogins, validateInvalidSettings, swap }) {
  const proxy = startProxy();
  let stage = 'TLS and proxy';
  try {
    const tls = await developmentTls(scratch);
    const authority = await proxy.call('start', tls);
    const [a, b] = swap ? sources.toReversed() : sources;
    const request = (from, path, options) => send(authority, path, { ca: tls.cert, from, ...options });

    stage = 'direct HTTPS baseline';
    const direct = await startHost('https', { Ingress__Enabled: 'false' });
    assert.equal((await send(direct, '/Account/Login', { ca: tls.cert, from: a })).status, 200);
    await stopHost();

    const configuration = { Ingress__Enabled: 'true', Ingress__TrustedProxy: proxySource, Ingress__PublicOrigin: authority };
    stage = 'TLS termination over HTTP';
    let backend = await startHost('http', configuration);
    await proxy.call('connect', backend);
    const first = await request(a, '/Account/Login');
    console.log(JSON.stringify({ Case: 'https-through-proxy', Status: first.status }));
    assert.equal(first.status, 200);

    stage = 'invalid ingress settings';
    validateInvalidSettings(configuration);
    stage = 'proxy readiness';
    assert.equal((await request(a, '/health/ready')).status, 200);
    const discovery = await request(a, '/.well-known/openid-configuration');
    assert.equal(discovery.status, 200);
    const document = JSON.parse(discovery.text);
    assert.equal(document.issuer === authority + '/' &&
      document.authorization_endpoint === authority + '/connect/authorize' &&
      document.token_endpoint === authority + '/connect/token', true);

    stage = 'public PKCE and auth boundaries';
    const context = await browser.newContext();
    try {
      const form = await authorise(context, authority, nativeCallback, username, password);
      const loginCookie = (await context.cookies(authority)).find(cookie => cookie.name === cookieName);
      assert.equal(!!loginCookie && loginCookie.secure && loginCookie.httpOnly, true);
      const token = await request(a, '/connect/token', { method: 'POST', form });
      assert.equal(token.status, 200);
      const access = JSON.parse(token.text).access_token;
      assert.equal(typeof access === 'string', true);
      const me = await request(a, '/api/v1/me', { headers: { authorization: 'Bearer ' + access } });
      assert.equal(me.status, 200);
      assert.equal(JSON.parse(me.text).Subject === String(expectedSubject), true);
      assert.equal((await request(a, '/api/v1/me', { headers: { cookie: cookieName + '=' + loginCookie.value } })).status, 401);
    } finally {
      await context.close();
    }
    console.log(JSON.stringify({ Case: 'public-pkce', Result: 'PASS', Issuer: 'public-https', Cookies: 'secure-http-only' }));

    stage = 'forwarding trust, host allowlist and invalid hop metadata';
    const trustedSnapshot = await proxy.call('snapshot');
    assert.equal((await request(a, '/Account/Login', { headers: { host: 'invalid.test' } })).status, 400);
    assert.equal((await proxy.call('snapshot')).forwarded, trustedSnapshot.forwarded);
    const headersFromProxy = {
      'x-forwarded-for': b, 'x-forwarded-proto': 'https', 'x-forwarded-host': new URL(authority).host,
    };
    const beforeTrust = browserLogins();
    const directForm = await loginForm(a);
    const rejected = [
      await send(backend, '/Account/Login', {
        method: 'POST', from: a, headers: { ...headersFromProxy, cookie: directForm.cookie },
        form: { Username: username, Password: password, __RequestVerificationToken: directForm.htmlToken },
      }),
      await send(backend, '/Account/Login', { from: proxySource }),
      await send(backend, '/Account/Login', { from: proxySource,
        headers: { ...headersFromProxy, 'x-forwarded-for': 'synthetic-invalid-address' } }),
      await send(backend, '/Account/Login', { from: proxySource,
        headers: { ...headersFromProxy, 'x-forwarded-proto': 'http' } }),
      await send(backend, '/Account/Login', { from: proxySource,
        headers: { ...headersFromProxy, 'x-forwarded-host': 'invalid.test' } }),
      await send(backend, '/Account/Login', { from: proxySource,
        headers: { ...headersFromProxy, 'x-forwarded-for': a + ', ' + b } }),
    ];
    assert.deepEqual(rejected.map(result => result.status), [400, 400, 400, 400, 400, 400]);
    assert.equal(browserLogins(), beforeTrust);
    console.log(JSON.stringify({ Case: 'forwarding-trust', Result: 'PASS',
      UntrustedHostForwarded: 0, RejectedBackendCases: rejected.length, TrustScope: 'one-exact-peer-one-hop' }));

    async function restart() {
      await stopHost();
      backend = await startHost('http', configuration);
      await proxy.call('connect', backend);
      assert.equal((await request(a, '/health/ready')).status, 200);
    }

    async function loginForm(from) {
      const login = await request(from, '/Account/Login');
      assert.equal(login.status, 200);
      const htmlToken = /name="__RequestVerificationToken" value="([^"]+)"/.exec(login.text)?.[1];
      const cookie = login.headers['set-cookie']?.find(line => line.startsWith('.AspNetCore.Antiforgery.'));
      assert.equal(!!htmlToken && !!cookie && /; secure(?:;|$)/i.test(cookie), true);
      return { htmlToken, cookie: cookie.split(';', 1)[0] };
    }

    function login(from, form, account, extraHeaders, omitAntiforgery = false) {
      return request(from, '/Account/Login', {
        method: 'POST',
        headers: { cookie: form.cookie, ...extraHeaders },
        form: { Username: account.username, Password: account.password,
          ...(omitAntiforgery ? {} : { __RequestVerificationToken: form.htmlToken }) },
      });
    }

    function assertLogin(response, accepted) {
      assert.equal(response.status, accepted ? 200 : 401);
      const authCookie = response.headers['set-cookie']?.find(line => line.startsWith(cookieName + '='));
      assert.equal(!!authCookie, accepted);
      if (accepted) assert.equal(/; secure(?:;|$)/i.test(authCookie) && /; httponly(?:;|$)/i.test(authCookie), true);
      else assert.equal(response.text.includes('Sign-in failed.'), true);
    }

    const [accountA, accountB, sharedAccount] = seedUsers();
    const rejectedPassword = 'synthetic-control-password';
    const source = address => address === a ? 'A' : address === b ? 'B' : 'unexpected';
    function validateWindow(started) {
      assert.equal(performance.now() - started < quotaWindow, true);
    }

    stage = 'TCP sources have independent login allowances';
    await restart();
    const fromA = await loginForm(a);
    const fromB = await loginForm(b);
    const sourceStart = performance.now();
    const quotaMark = (await proxy.call('snapshot')).logins.length;
    const sourceBaseline = browserLogins();
    for (let i = 1; i < sourceLimit; i++)
      assertLogin(await login(a, fromA, { username: 'sapi-unregistered-fixture', password: rejectedPassword }), false);
    assert.equal(browserLogins(), sourceBaseline);
    assertLogin(await login(a, fromA, accountA), true);
    assert.equal(browserLogins(), sourceBaseline + 1);
    assertLogin(await login(a, fromA, accountA), false);
    assertLogin(await login(a, fromA, accountA, { 'x-forwarded-for': b }), false);
    assert.equal(browserLogins(), sourceBaseline + 1);
    // The same credential refused on A is still usable from the other TCP source.
    assertLogin(await login(b, fromB, accountA, { 'x-forwarded-for': a }), true);
    assert.equal(browserLogins(), sourceBaseline + 2);
    validateWindow(sourceStart);
    const quota = (await proxy.call('snapshot')).logins.slice(quotaMark);
    assert.deepEqual(quota.map(row => [source(row.address), row.status]), [
      ...Array.from({ length: sourceLimit - 1 }, () => ['A', 401]),
      ['A', 200], ['A', 401], ['A', 401], ['B', 200],
    ]);
    console.log(JSON.stringify({ Case: 'independent-source-quota', Result: 'PASS', Sources: swap ? 'swapped' : 'initial',
      A: { AllowedOrdinal: 300, DeniedOrdinal: 301, WithUntrustedMetadata: 401 }, B: { Status: 200 },
      UpstreamLoginPosts: quota.length, AddedBrowserSessions: 2 }));

    stage = 'shared account credential positive control';
    const controlBefore = browserLogins();
    assertLogin(await login(b, await loginForm(b), sharedAccount), true);
    assert.equal(browserLogins(), controlBefore + 1);

    stage = 'account quota remains shared across the two sources';
    await restart();
    const accountFromA = await loginForm(a);
    const accountFromB = await loginForm(b);
    const accountStart = performance.now();
    const accountMark = (await proxy.call('snapshot')).logins.length;
    const accountBaseline = browserLogins();
    for (let i = 0; i < accountLimit; i++)
      assertLogin(await login(a, accountFromA, { ...sharedAccount, password: rejectedPassword }), false);
    assertLogin(await login(b, accountFromB, sharedAccount), false);
    assert.equal(browserLogins(), accountBaseline);
    assertLogin(await login(b, accountFromB, accountB), true);
    assert.equal(browserLogins(), accountBaseline + 1);
    validateWindow(accountStart);
    const accounts = (await proxy.call('snapshot')).logins.slice(accountMark);
    assert.deepEqual(accounts.map(row => [source(row.address), row.status]), [
      ...Array.from({ length: accountLimit }, () => ['A', 401]), ['B', 401], ['B', 200],
    ]);
    console.log(JSON.stringify({ Case: 'shared-account-quota', Result: 'PASS',
      ControlSameAccountFromB: 200, FailedFromA: accountLimit, SameAccountFromB: 401, OtherAccountFromB: 200, AddedBrowserSessions: 1 }));

    stage = 'login antiforgery behind HTTPS proxy';
    const beforeCsrf = browserLogins();
    assert.equal((await login(a, await loginForm(a), accountA, {}, true)).status, 400);
    assert.equal(browserLogins(), beforeCsrf);
    console.log(JSON.stringify({ Case: 'login-antiforgery', Result: 'PASS', Status: 400, AddedBrowserSessions: 0 }));

    await proxy.call('close');
    await proxy.exited;
  } catch (error) {
    const actual = Number.isInteger(error.actual) ? ', observed ' + error.actual : '';
    console.error('Ingress proof failed at ' + stage + ' (' + error.name + actual + ').');
    throw new Error('Ingress verification did not complete.');
  } finally {
    await proxy.close();
  }
}

if (resolve(process.argv[1] ?? '') === fileURLToPath(import.meta.url)) {
  if (!process.argv[2]) throw new Error('Pass the directory of playwright-core 1.57.0.');
  const runner = fileURLToPath(new URL('./managed-client-host-proof.mjs', import.meta.url));
  const child = spawn(process.execPath, [runner, ...process.argv.slice(2), '--ingress-proof'],
    { stdio: 'inherit', windowsHide: true });
  const [code] = await once(child, 'exit');
  process.exitCode = code ?? 1;
}
