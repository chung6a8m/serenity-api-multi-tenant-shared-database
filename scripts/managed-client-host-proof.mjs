import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { createServer as createHttpServer } from 'node:http';
import { createServer as createHttpsServer } from 'node:https';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';

if (!process.argv[2]) throw new Error('Pass the directory of playwright-core 1.57.0.');
const sdkProof = process.argv.includes('--sdk');
const ingressProof = process.argv.includes('--ingress-proof');
const nativeRefreshLostAck = process.argv.includes('--native-refresh-lost-ack');
const packedConsumers = process.argv.includes('--packed-consumers');
const adminPermissions = packedConsumers || process.argv.includes('--admin-permissions');
const adminRoles = adminPermissions || process.argv.includes('--admin-roles');
const adminRead = adminRoles || process.argv.includes('--admin-read');
const { chromium } = createRequire(import.meta.url)(resolve(process.argv[2]));
const scratch = await mkdtemp(join(tmpdir(), 'sapi-managed-'));
const hostDll = resolve('src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll');
const database = 'SapiManaged_' + randomBytes(16).toString('hex');
const pfxPassword = randomBytes(32).toString('hex');
const env = {
  ...process.env,
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
  Authentication__EnableManagedHost: 'true',
  Authentication__EnableProofClient: 'false',
  Authentication__Keys__DataProtection__Directory: scratch,
  Authentication__Keys__DataProtection__ApplicationName: database,
  Authentication__Keys__DataProtection__AllowCreateKeyRing: 'true',
  ConnectionStrings__Default__ProviderName: 'Microsoft.Data.SqlClient',
  ConnectionStrings__Default__ConnectionString:
    'Server=tcp:localhost,1433;Database=' + database + ';Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=3;ConnectRetryCount=0',
};
const servers = [];
let stage = 'initialization';
let browser;
let host;
let created = false;

function sql(db, statement) {
  const result = spawnSync('sqlcmd.exe', ['-S', 'tcp:localhost,1433', '-d', db, '-E', '-C', '-I', '-b', '-l', '5', '-X1', '-h', '-1', '-W'], {
    input: 'SET NOCOUNT ON;\n' + statement + '\nGO\n', encoding: 'utf8', windowsHide: true,
  });
  if (result.status !== 0) {
    const number = /\bMsg (\d+)\b/.exec((result.stderr ?? '') + (result.stdout ?? ''))?.[1];
    throw new Error('sqlcmd exit ' + result.status + (number ? ', SQL error ' + number : ''));
  }
  return result.stdout.trim();
}

function openssl(args) {
  const result = spawnSync('openssl', args, { env: { ...process.env, SAPI_PROOF_PFX: pfxPassword }, stdio: 'ignore', windowsHide: true });
  if (result.status !== 0) throw new Error('openssl ' + args[0] + ' exit ' + (result.status ?? result.error?.code));
}

async function certificate(name, usage, extensions = []) {
  const cert = join(scratch, name + '.pem');
  const key = join(scratch, name + '.key');
  const pfx = join(scratch, name + '.pfx');
  openssl(['req', '-x509', '-newkey', 'rsa:2048', '-noenc', '-keyout', key, '-out', cert,
    '-days', '7', '-subj', '/CN=localhost', '-addext', 'keyUsage=critical,' + usage,
    ...extensions.flatMap(extension => ['-addext', extension])]);
  openssl(['pkcs12', '-export', '-inkey', key, '-in', cert, '-out', pfx, '-passout', 'env:SAPI_PROOF_PFX']);
  return { cert: await readFile(cert), key: await readFile(key), pfx, certPath: cert, keyPath: key };
}

async function listen(server, scheme) {
  servers.push(server);
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  return scheme + '://127.0.0.1:' + server.address().port;
}

function callbackResponse(request, response) {
  response.writeHead(200, { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' });
  response.end('Synthetic callback');
}

function register(index, id, kind, redirect, origin) {
  const prefix = 'Authentication__Clients__' + index + '__';
  env[prefix + 'ClientId'] = id;
  env[prefix + 'Kind'] = kind;
  env[prefix + 'RedirectUris__0'] = redirect;
  env[prefix + 'AllowedScopes__0'] = 'warehouse.read';
  env[prefix + 'AllowRefresh'] = 'true';
  if (origin) env[prefix + 'BrowserOrigins__0'] = origin;
}

function command(args, override = {}, input, executable = hostDll) {
  const result = spawnSync('dotnet', [executable, ...args], { env: { ...env, ...override }, input, encoding: 'utf8', windowsHide: true });
  if (result.status !== 0) {
    const type = /\b([A-Za-z]+Exception):/.exec(result.stderr ?? '')?.[1];
    throw new Error('host command exit ' + result.status + (type ? ', ' + type : ''));
  }
  return result.stdout;
}

async function stopHost() {
  if (host && host.exitCode === null && host.signalCode === null) {
    const exited = once(host, 'exit');
    host.kill();
    await exited;
  }
}

async function startHost(scheme = 'https', override = {}) {
  host = spawn('dotnet', [hostDll, '--urls', scheme + '://127.0.0.1:0'], {
    env: { ...env, ...override }, windowsHide: true, stdio: ['ignore', 'pipe', 'ignore'],
  });
  return new Promise((resolveAuthority, reject) => {
    let output = '';
    const timeout = setTimeout(() => reject(new Error('host did not listen')), 15000);
    host.once('error', () => { clearTimeout(timeout); reject(new Error('host spawn failed')); });
    host.once('exit', () => { clearTimeout(timeout); reject(new Error('host exited before listening')); });
    host.stdout.setEncoding('utf8').on('data', chunk => {
      output = (output + chunk).slice(-4096);
      const match = /Now listening on: (https?:\/\/127\.0\.0\.1:\d+)/.exec(output);
      if (match) {
        clearTimeout(timeout);
        resolveAuthority(match[1]);
      }
    });
  });
}

function authorization(authority, clientId, redirect, challenge = 'S256', scope = 'warehouse.read offline_access') {
  const verifier = randomBytes(32).toString('base64url');
  const state = randomBytes(24).toString('base64url');
  const url = new URL('/connect/authorize', authority);
  url.search = new URLSearchParams({
    client_id: clientId, redirect_uri: redirect, response_type: 'code', scope,
    code_challenge: createHash('sha256').update(verifier).digest('base64url'),
    code_challenge_method: challenge, state,
  });
  return { url: url.href, clientId, redirect, verifier, state };
}

async function grant(context, request, username, password) {
  const page = await context.newPage();
  await page.goto(request.url, { timeout: 10000 });
  if (new URL(page.url()).pathname === '/Account/Login') {
    await page.getByLabel('Username').fill(username);
    await page.getByLabel('Password').fill(password);
    await page.getByRole('button', { name: 'Sign in' }).click();
  }
  await page.getByRole('heading', { name: 'Authorize access' }).waitFor({ timeout: 10000 });
  await page.getByRole('button', { name: 'Allow' }).click();
  await page.waitForURL(url => url.origin + url.pathname === request.redirect, { timeout: 10000 });
  const callback = new URL(page.url());
  assert.equal(callback.searchParams.get('state') === request.state, true);
  const code = callback.searchParams.get('code');
  assert.equal(typeof code, 'string');
  return { page, form: { client_id: request.clientId, redirect_uri: request.redirect,
    grant_type: 'authorization_code', code_verifier: request.verifier, code } };
}

async function fetchInBrowser(page, url, method, headers, body) {
  return page.evaluate(async ({ url, method, headers, body }) => {
    let response;
    try {
      response = await fetch(url, { method, headers, body, credentials: 'omit' });
    } catch {
      return { blocked: true };
    }
    return { status: response.status, json: await response.json() };
  }, { url, method, headers, body });
}

function checkTokens(result) {
  assert.equal(result.status, 200);
  assert.equal(typeof result.json.access_token, 'string');
  assert.equal(typeof result.json.refresh_token, 'string');
  return result.json;
}

async function runProof() {
  stage = 'certificates and managed manifest';
  const tls = await certificate('tls', 'digitalSignature,keyEncipherment', ['subjectAltName=IP:127.0.0.1']);
  if (!sdkProof && !packedConsumers && !nativeRefreshLostAck && !ingressProof) {
    env.Kestrel__Certificates__Default__Path = tls.pfx;
    env.Kestrel__Certificates__Default__Password = pfxPassword;
  }
  for (const [setting, usage] of [['Signing', 'digitalSignature'], ['Encryption', 'keyEncipherment'],
    ['DataProtection__Certificates', 'keyEncipherment']]) {
    const credential = await certificate(setting, usage);
    env['Authentication__Keys__' + setting + '__0__Path'] = credential.pfx;
    env['Authentication__Keys__' + setting + '__0__Password'] = pfxPassword;
  }
  const web = await listen(createHttpsServer({ cert: tls.cert, key: tls.key }, callbackResponse), 'https');
  const other = await listen(createHttpsServer({ cert: tls.cert, key: tls.key }, callbackResponse), 'https');
  const native = await listen(createHttpServer(callbackResponse), 'http');
  register(0, 'web-client', 'Web', web + '/callback', web);
  register(1, 'other-client', 'Web', other + '/callback', other);
  register(2, 'native-client', 'Native', 'http://127.0.0.1/callback');
  const rootPassword = adminRead ? randomBytes(32).toString('base64url') : undefined;
  if (adminRead) {
    register(3, 'admin-reader', 'Native', 'http://127.0.0.1/callback');
    env.Authentication__Clients__3__AllowedScopes__0 = 'administration.read';
    if (adminRoles) env.Authentication__Clients__3__AllowedScopes__1 = 'administration.write';
    env.PermissionService__SuperAdmins = 'admin';
  }

  stage = 'SQL migration, plan and explicit apply';
  sql('master', 'CREATE DATABASE [' + database + '];');
  created = true;
  let singular;
  let oldApplicationId;
  if (packedConsumers) {
    stage = 'exact baseline binary and legacy managed state';
    const baseHost = process.env.SAPI_PACKED_BASELINE_HOST;
    assert.equal(typeof baseHost, 'string');
    singular = Object.fromEntries(Object.keys(env).filter(key => key.startsWith('Authentication__Clients__'))
      .map(key => [key, undefined]));
    Object.assign(singular, {
      Authentication__Client__Id: 'legacy-web',
      Authentication__Client__RedirectUri: web + '/callback',
      Authentication__Client__EnableBrowserCors: 'true',
    });
    command(['--migrate'], singular, undefined, baseHost);
    stage = 'preserve baseline official application';
    oldApplicationId = sql(database, "SELECT Id FROM auth.OpenIddictApplications WHERE ClientId='legacy-web';");
    assert.equal(oldApplicationId.length > 0, true);
    stage = 'seed baseline membership, grants and unbound token family';
    sql(database, `
      INSERT dbo.Roles (RoleName) VALUES ('Upgrade retained role');
      DECLARE @roleId int = SCOPE_IDENTITY();
      DECLARE @existingUserId int = (SELECT UserId FROM dbo.Users WHERE Username = 'sapi-bootstrap');
      INSERT dbo.UserRoles (UserId, RoleId) VALUES (@existingUserId, @roleId);
      INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@roleId, 'Warehouse:Read');
      INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@existingUserId, 'Warehouse:Read', 0);
      INSERT auth.TokenFamilies (Id, Subject, ClientId, AuthorizationId, CreatedAt, AbsoluteExpiresAt,
        IdleExpiresAt, RefreshGeneration, CleanupAttempts)
      VALUES (NEWID(), @existingUserId, 'legacy-web', 'synthetic-baseline-family', SYSUTCDATETIME(),
        DATEADD(day, 1, SYSUTCDATETIME()), DATEADD(day, 1, SYSUTCDATETIME()), 0, 0);
    `);
  }

  stage = 'SQL migration, plan and explicit apply';
  command(['--migrate']);
  if (packedConsumers) {
    stage = 'upgrade retention and explicit singular adoption';
    assert.equal(sql(database, 'SELECT COUNT(*) FROM auth.ManagedClients;'), '0');
    assert.match(command(['--reconcile-clients', 'plan', '--adopt-legacy'], singular), /Adopt legacy-web generation 1/);
    assert.match(command(['--reconcile-clients', 'apply', '--adopt-legacy'], singular), /Adopt legacy-web generation 1/);
    assert.equal(sql(database, "SELECT ApplicationId FROM auth.ManagedClients WHERE ClientId='legacy-web';") ===
      oldApplicationId, true);
    assert.equal(sql(database, "SELECT COUNT(*) FROM auth.TokenFamilies WHERE ClientId='legacy-web' AND RevokedAt IS NOT NULL;"), '1');
    assert.equal(sql(database, `
      SELECT COUNT(*) FROM dbo.Users u INNER JOIN dbo.UserRoles ur ON u.UserId = ur.UserId
      INNER JOIN dbo.Roles r ON ur.RoleId = r.RoleId
      INNER JOIN dbo.RolePermissions rp ON rp.RoleId = r.RoleId
      INNER JOIN dbo.UserPermissions up ON up.UserId = u.UserId AND up.PermissionKey = rp.PermissionKey
      WHERE r.RoleName = 'Upgrade retained role' AND up.Granted = 0 AND u.Version IS NOT NULL AND r.Version IS NOT NULL;
    `), '1');
    register(4, 'legacy-web', 'Web', web + '/callback', web);
    env.Authentication__Clients__4__AllowedScopes__1 = 'warehouse.write';
    register(5, 'admin-web', 'Web', web + '/callback', web);
    env.Authentication__Clients__5__AllowedScopes__0 = 'administration.read';
    env.Authentication__Clients__5__AllowedScopes__1 = 'administration.write';
    assert.match(command(['--reconcile-clients', 'plan']), /Unchanged legacy-web generation 1/);
    console.log('Pinned baseline upgrade retained membership and grants, backfilled Versions and adopted the original application.');
  }
  assert.match(command(['--reconcile-clients', 'plan']), /Create web-client generation 1/);
  assert.equal(sql(database, 'SELECT COUNT(*) FROM auth.ManagedClients;'), packedConsumers ? '1' : '0');
  assert.match(command(['--reconcile-clients', 'apply']), /Create web-client generation 1/);
  assert.match(command(['--reconcile-clients', 'apply']), /Unchanged web-client generation 1/);

  const username = 'sapi-managed-reader';
  const password = randomBytes(32).toString('base64url');
  const salt = randomBytes(5).toString('hex');
  const hash = createHash('sha512').update(password + salt).digest('base64').replace(/=+$/, '');
  sql(database, `
    INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash, PasswordSalt,
      InsertDate, InsertUserId, IsActive)
    VALUES ('${username}', '${username.toUpperCase()}', 'Managed proof reader', 'site', '${hash}', '${salt}', SYSUTCDATETIME(), 1, 1);
    INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (SCOPE_IDENTITY(), 'Warehouse:Read', 1);
    INSERT dbo.Warehouses (WarehouseId, Code, Name, Note)
    VALUES ('00000000-0000-4000-8000-000000000001', 'SAPI-DEMO', 'Synthetic Warehouse', 'Synthetic note');
  `);

  stage = 'Kestrel and Chrome';
  if (ingressProof) {
    stage = 'one-hop ingress proof';
    browser = await chromium.launch({ channel: 'chrome', headless: true });
    const { verifyIngress } = await import('./ingress-login-quota-proof.mjs');
    const expectedSubject = Number(sql(database, "SELECT UserId FROM dbo.Users WHERE Username = 'sapi-managed-reader';"));
    assert.equal(Number.isSafeInteger(expectedSubject) && expectedSubject > 0, true);
    await verifyIngress({ scratch, browser, startHost, stopHost, username, password, expectedSubject,
      nativeCallback: native + '/callback',
      async authorise(context, origin, redirect, user, credential) {
        return (await grant(context, authorization(origin, 'native-client', redirect), user, credential)).form;
      },
      swap: process.argv.includes('--swap-sources'),
      browserLogins: () => Number(sql(database, 'SELECT COUNT(*) FROM auth.BrowserLoginSessions;')),
      validateInvalidSettings(configuration) {
        for (const [setting, value] of [['Ingress__TrustedProxy', ''], ['Ingress__PublicOrigin', 'http://localhost'],
          ['ASPNETCORE_FORWARDEDHEADERS_ENABLED', 'true']]) {
          const result = spawnSync('dotnet', [hostDll, '--urls', 'http://127.0.0.1:0'], {
            env: { ...env, ...configuration, [setting]: value }, timeout: 10_000, encoding: 'utf8', windowsHide: true,
          });
          assert.equal(Number.isInteger(result.status) && result.status !== 0 &&
            /InvalidOperationException: (?:Ingress requires|Explicit ingress requires)/.test(result.stderr ?? ''), true);
        }
      },
      seedUsers() {
        return ['source-a', 'source-b', 'shared-account'].map(role => {
          const user = 'sapi-ingress-' + role;
          const credential = randomBytes(32).toString('base64url');
          const salt = randomBytes(5).toString('hex');
          const hash = createHash('sha512').update(credential + salt).digest('base64').replace(/=+$/, '');
          sql(database, `
            INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash, PasswordSalt,
              InsertDate, InsertUserId, IsActive)
            VALUES ('${user}', '${user.toUpperCase()}', 'Ingress proof', 'site', '${hash}', '${salt}', SYSUTCDATETIME(), 1, 1);
          `);
          return { username: user, password: credential };
        });
      },
    });
    console.log(JSON.stringify({ Result: 'PASS', Browser: browser.version(),
      SqlVersion: sql(database, "SELECT CONVERT(nvarchar(30),SERVERPROPERTY('ProductVersion'));") }));
    return;
  }
  const authority = await startHost();
  browser = await chromium.launch({ channel: 'chrome', headless: true });
  if (nativeRefreshLostAck) {
    stage = 'Native refresh ACK proof';
    const { verifyNativeRefreshLostAck } = await import('./native-refresh-lost-ack-proof.mjs');
    const subject = Number(sql(database, "SELECT UserId FROM dbo.Users WHERE Username = 'sapi-managed-reader';"));
    assert.equal(Number.isSafeInteger(subject) && subject > 0, true);
    await verifyNativeRefreshLostAck({
      upstream: authority, scratch, browser, username, password, subject,
      readFamilies() {
        const rows = sql(database, `
          SELECT CONCAT(family.Id, '|', family.RefreshGeneration, '|', COUNT(token.Id), '|',
            SUM(CASE WHEN token.Status = 'redeemed' AND token.RedemptionDate IS NOT NULL THEN 1 ELSE 0 END), '|',
            SUM(CASE WHEN token.Status = 'valid' THEN 1 ELSE 0 END), '|',
            CASE WHEN family.RevokedAt IS NULL THEN '0' ELSE '1' END)
          FROM auth.TokenFamilies family
          LEFT JOIN auth.OpenIddictTokens token ON token.AuthorizationId = family.AuthorizationId
            AND token.Type = 'urn:ietf:params:oauth:token-type:refresh_token'
          WHERE family.ClientId = 'native-client' AND family.Subject = N'${subject}'
          GROUP BY family.Id, family.RefreshGeneration, family.RevokedAt, family.CreatedAt
          ORDER BY family.CreatedAt, family.Id;
        `);
        return rows ? rows.split(/\r?\n/).map(row => {
          const [id, generation, entries, redeemed, valid, revoked] = row.split('|');
          assert.match(id, /^[0-9a-f-]{36}$/i);
          return { id, generation: Number(generation), entries: Number(entries), redeemed: Number(redeemed),
            valid: Number(valid), revoked: revoked === '1' };
        }) : [];
      },
    });
    console.log(JSON.stringify({ Result: 'PASS', Browser: browser.version(),
      SqlVersion: sql(database, "SELECT CONVERT(nvarchar(30),SERVERPROPERTY('ProductVersion'));") }));
    return;
  }
  const context = await browser.newContext({ ignoreHTTPSErrors: true });
  const api = context.request;
  const tokenUrl = authority + '/connect/token';
  const meUrl = authority + '/api/v1/me';
  if (adminRead) {
    stage = 'offline bootstrap and managed administration readiness';
    assert.equal((await api.get(authority + '/health/ready')).status(), 503);
    assert.match(command(['--bootstrap-admin'], {}, rootPassword + '\n'), /Configured root credential initialized/);
    assert.match(command(['--bootstrap-admin']), /Configured root is already initialized/);
  }
  assert.equal((await api.get(authority + '/health/ready')).status(), 200);
  stage = 'exact native redirect and S256 enforcement';
  for (const [redirect, challenge] of [
    ['http://127.0.0.1/callback', 'S256'], [native + '/other', 'S256'],
    [native + '/a/../callback', 'S256'], ['https://127.0.0.1/callback', 'S256'],
    [native + '/callback', 'plain'],
  ]) {
    const response = await api.get(authorization(authority, 'native-client', redirect, challenge).url, { maxRedirects: 0 });
    assert.equal(response.status(), 400);
    assert.equal(!!response.headers().location, false);
  }

  stage = 'managed web token exchange in Chrome';
  const webGrant = await grant(context, authorization(authority, 'web-client', web + '/callback'), username, password);
  const otherPage = await context.newPage();
  await otherPage.goto(other);
  const tokenHeaders = { 'Content-Type': 'application/x-www-form-urlencoded' };
  const form = new URLSearchParams(webGrant.form).toString();
  const webTokens = checkTokens(await fetchInBrowser(webGrant.page, tokenUrl, 'POST', tokenHeaders, form));
  const otherGrant = await grant(context, authorization(authority, 'web-client', web + '/callback'), username, password);
  const wrongOrigin = await fetchInBrowser(otherPage, tokenUrl, 'POST', tokenHeaders,
    new URLSearchParams(otherGrant.form).toString());
  assert.equal(wrongOrigin.blocked, true);

  stage = 'Chrome preflight union and bearer origin isolation';
  const bearer = { Authorization: 'Bearer ' + webTokens.access_token };
  stage = 'unrestricted managed bearer response';
  const directMe = await api.get(meUrl, { headers: { ...bearer, Origin: web } });
  assert.equal(directMe.status(), 200);
  stage = 'actual managed bearer CORS header';
  assert.equal(directMe.headers()['access-control-allow-origin'] === web, true);
  stage = 'allowed Chrome bearer request';
  assert.equal((await fetchInBrowser(webGrant.page, meUrl, 'GET', bearer)).status, 200);
  stage = 'cross-origin Chrome bearer request';
  assert.equal((await fetchInBrowser(otherPage, meUrl, 'GET', bearer)).blocked, true);
  const preflight = await api.fetch(meUrl, { method: 'OPTIONS',
    headers: { Origin: other, 'Access-Control-Request-Method': 'GET', 'Access-Control-Request-Headers': 'authorization' } });
  assert.equal(preflight.status(), 204);
  assert.equal(preflight.headers()['access-control-allow-origin'], other);
  assert.equal(preflight.headers()['access-control-allow-credentials'], undefined);

  stage = 'native loopback and independent family';
  const nativeGrant = await grant(context, authorization(authority, 'native-client', native + '/callback'), username, password);
  const nativeExchange = await api.post(tokenUrl, { form: nativeGrant.form, headers: { Origin: web } });
  assert.equal(nativeExchange.headers()['access-control-allow-origin'], undefined);
  const nativeTokens = checkTokens({ status: nativeExchange.status(), json: await nativeExchange.json() });
  assert.equal((await api.get(meUrl, { headers: { Authorization: 'Bearer ' + nativeTokens.access_token } })).status(), 200);
  assert.equal((await fetchInBrowser(webGrant.page, meUrl, 'GET',
    { Authorization: 'Bearer ' + nativeTokens.access_token })).blocked, true);

  stage = 'rename retains the current family';
  assert.match(command(['--reconcile-clients', 'apply'], { Authentication__Clients__0__DisplayName: 'Renamed synthetic web' }),
    /DisplayName web-client generation 1/);
  assert.equal((await api.get(meUrl, { headers: bearer })).status(), 200);
  assert.match(command(['--reconcile-clients', 'apply']), /DisplayName web-client generation 1/);

  stage = 'revocation and stale code, access and refresh after re-enable';
  const waitingGrant = await grant(context, authorization(authority, 'web-client', web + '/callback'), username, password);
  assert.match(command(['--reconcile-clients', 'apply'], { Authentication__Clients__0__Enabled: 'false' }),
    /Disable web-client generation 2/);
  assert.equal((await api.get(authority + '/health/ready')).status(), 503);
  assert.equal((await api.get(meUrl, { headers: bearer })).status(), 401);
  assert.match(command(['--reconcile-clients', 'apply']), /Enable web-client generation 3/);
  assert.equal((await api.get(authority + '/health/ready')).status(), 200);
  assert.equal((await api.get(meUrl, { headers: bearer })).status(), 401);
  assert.equal((await api.post(tokenUrl, { form: waitingGrant.form })).status(), 400);
  assert.equal((await api.post(tokenUrl, { form: { client_id: 'web-client', grant_type: 'refresh_token',
    refresh_token: webTokens.refresh_token } })).status(), 400);
  assert.equal((await api.get(meUrl, { headers: { Authorization: 'Bearer ' + nativeTokens.access_token } })).status(), 200);

  stage = 'remove and recreate cannot revive the replaced registration';
  const fresh = await grant(context, authorization(authority, 'web-client', web + '/callback'), username, password);
  const freshTokens = checkTokens(await fetchInBrowser(fresh.page, tokenUrl, 'POST', tokenHeaders,
    new URLSearchParams(fresh.form).toString()));
  const rotated = checkTokens(await fetchInBrowser(fresh.page, tokenUrl, 'POST', tokenHeaders,
    new URLSearchParams({ client_id: 'web-client', grant_type: 'refresh_token', refresh_token: freshTokens.refresh_token }).toString()));
  const rotatedBearer = { Authorization: 'Bearer ' + rotated.access_token };
  assert.equal((await api.get(meUrl, { headers: rotatedBearer })).status(), 200);
  const withoutFirst = Object.fromEntries(Object.keys(env)
    .filter(key => key.startsWith('Authentication__Clients__0__')).map(key => [key, undefined]));
  assert.match(command(['--reconcile-clients', 'apply'], withoutFirst), /Remove web-client generation 4/);
  assert.match(command(['--reconcile-clients', 'apply']), /Recreate web-client generation 5/);
  assert.equal((await api.get(meUrl, { headers: rotatedBearer })).status(), 401);
  assert.equal((await api.post(tokenUrl, { form: { client_id: 'web-client', grant_type: 'refresh_token',
    refresh_token: rotated.refresh_token } })).status(), 400);
  assert.equal((await api.get(meUrl, { headers: { Authorization: 'Bearer ' + nativeTokens.access_token } })).status(), 200);

  if (adminRead) {
    stage = 'admin-only authorization, refresh and generated TypeScript reads';
    const adminContext = await browser.newContext({ ignoreHTTPSErrors: true });
    try {
      const scopes = adminRoles ? 'administration.read administration.write offline_access' : 'administration.read offline_access';
      const adminRequest = authorization(authority, 'admin-reader', native + '/callback', 'S256', scopes);
      const adminGrant = await grant(adminContext, adminRequest, 'admin', rootPassword);
      const exchanged = await adminContext.request.post(tokenUrl, { form: adminGrant.form });
      const credentials = checkTokens({ status: exchanged.status(), json: await exchanged.json() });
      const refresh = await adminContext.request.post(tokenUrl, { form: { client_id: 'admin-reader',
        grant_type: 'refresh_token', refresh_token: credentials.refresh_token } });
      const rotated = checkTokens({ status: refresh.status(), json: await refresh.json() });
      const { ApiClient } = await import('../clients/typescript-sdk/dist/generated.js');
      const { ApiError, ApiTransport } = await import('../clients/typescript-sdk/dist/transport.js');
      const caller = new ApiClient(new ApiTransport(authority, () => rotated.access_token,
        async (url, options) => {
          const headers = Object.fromEntries(options.headers.entries());
          const useEscapedKeys = adminPermissions && new URL(url).pathname.endsWith('Permission/Update');
          const data = useEscapedKeys ? options.body.replaceAll(String.fromCodePoint(30028), '\\u754c') : options.body;
          if (useEscapedKeys) assert.equal(Buffer.byteLength(data) > 65536 && Buffer.byteLength(data) <= 1048576, true);
          const response = await adminContext.request.fetch(url.toString(), {
            method: options.method, headers, data, maxRedirects: 0,
          });
          return new Response(await response.body(), { status: response.status(), headers: response.headers() });
        }));
      const profile = await caller.getMe();
      assert.equal(profile.Operations.includes('AdminUserList'), true);
      assert.equal(profile.Operations.includes('AdminRoleLookup'), true);
      assert.equal(profile.Operations.includes('WarehouseList'), false);
      const users = await caller.adminUserList({ Search: 'admin' });
      assert.equal(users.Entities.some(user => user.Username === 'admin' && user.IsActive), true);
      assert.equal(users.Entities.some(user => Object.hasOwn(user, 'PasswordHash')), false);
      await assert.rejects(caller.warehouseList({}), error => error instanceof ApiError && error.status === 403);
      if (adminRoles) {
        stage = 'TypeScript membership List to Update with one thousand roles';
        sql(database, `
          ;WITH rows AS (
            SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id) n
            FROM sys.all_objects a CROSS JOIN sys.all_objects b
          )
          INSERT dbo.Roles (RoleName) SELECT CONCAT('Typed membership fixture ', n) FROM rows;
          INSERT dbo.UserRoles (UserId, RoleId)
          SELECT owner.UserId, role.RoleId FROM dbo.Users owner CROSS JOIN dbo.Roles role
          WHERE owner.Username = 'admin' AND role.RoleName LIKE 'Typed membership fixture %';
        `);
        const lookup = await caller.adminRoleLookup({ Search: ' Typed membership fixture ', Take: 1 });
        assert.equal(lookup.More, true);
        assert.equal(lookup.Entities.length, 1);
        assert.equal(Number.isInteger(lookup.Entities[0].RoleId), true);
        assert.match(lookup.Entities[0].RoleName, /^Typed membership fixture /);
        console.log('Managed TypeScript SDK passed Role Lookup with a refreshed admin bearer.');
        const root = users.Entities.find(user => user.Username === 'admin');
        const source = await caller.adminUserRoleList({ UserId: root.UserId });
        assert.equal(source.RoleIds.length, 1000);
        const reader = (await caller.adminUserList({ Search: 'sapi-managed-reader' })).Entities[0];
        const initial = await caller.adminUserRoleList({ UserId: reader.UserId });
        const updated = await caller.adminUserRoleUpdate({ UserId: reader.UserId,
          Version: initial.Version, RoleIds: source.RoleIds });
        const after = await caller.adminUserRoleList({ UserId: reader.UserId });
        assert.equal(after.Version === updated.Version && after.Version !== initial.Version, true);
        assert.deepEqual(after.RoleIds, source.RoleIds);
        console.log('TypeScript SDK List to Update verified the complete 1000-role set.');
      }
      if (adminPermissions) {
        stage = 'TypeScript permission List to Update with one thousand escaped Unicode keys';
        sql(database, `
          INSERT dbo.Roles (RoleName) VALUES ('TypeScript permission fixture');
          DECLARE @roleId int = SCOPE_IDENTITY();
          CREATE TABLE #keys (PermissionKey nvarchar(100) NOT NULL);
          ;WITH numbers AS (
            SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id) n
            FROM sys.all_objects a CROSS JOIN sys.all_objects b
          )
          INSERT #keys SELECT CONCAT('Legacy:', n, REPLICATE(NCHAR(30028), 100 - LEN(CONCAT('Legacy:', n)))) FROM numbers;
          INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
            SELECT TOP (999) owner.UserId, PermissionKey, 1 FROM dbo.Users owner CROSS JOIN #keys
            WHERE owner.Username = 'sapi-managed-reader' ORDER BY PermissionKey;
          INSERT dbo.RolePermissions (RoleId, PermissionKey) SELECT @roleId, PermissionKey FROM #keys;
          DROP TABLE #keys;
        `);
        const subject = (await caller.adminUserList({ Search: 'sapi-managed-reader' })).Entities[0];
        stage = 'TypeScript reads complete user overrides';
        const overrides = await caller.adminUserPermissionList({ UserId: subject.UserId });
        assert.equal(overrides.Permissions.length, 1000);
        stage = 'TypeScript writes unchanged user overrides';
        const overrideResult = await caller.adminUserPermissionUpdate({ ...overrides });
        assert.equal(overrideResult.Version === overrides.Version, true);
        stage = 'TypeScript removes one legacy user override';
        const removed = await caller.adminUserPermissionUpdate({ ...overrides, Permissions: overrides.Permissions.slice(1) });
        assert.equal(removed.Version !== overrides.Version, true);
        const role = (await caller.adminRoleList({ Search: 'TypeScript permission fixture' })).Entities[0];
        stage = 'TypeScript reads complete role grants';
        const grants = await caller.adminRolePermissionList({ RoleId: role.RoleId });
        assert.equal(grants.PermissionKeys.length, 1000);
        stage = 'TypeScript writes unchanged role grants';
        const roleResult = await caller.adminRolePermissionUpdate({ ...grants });
        assert.equal(roleResult.Version === grants.Version, true);
        stage = 'TypeScript removes a legacy role permission';
        const trimmed = await caller.adminRolePermissionUpdate({ ...grants, PermissionKeys: grants.PermissionKeys.slice(1) });
        assert.equal(trimmed.Version !== grants.Version, true);
        console.log('TypeScript SDK round-tripped both complete 1000-key Unicode permission sets.');
      }
      if (packedConsumers) {
        stage = 'role reference overflow and paged fallback';
        await assert.rejects(caller.adminRoleReference({}), error =>
          error instanceof ApiError && error.status === 409 && error.serviceError?.Code === 'ReferenceCatalogTooLarge');
        const fallback = await caller.adminRoleLookup({ Search: 'Typed membership fixture', Take: 1 });
        assert.equal(fallback.Entities.length, 1);
        assert.equal(fallback.More, true);
        sql(database, `
          BEGIN TRANSACTION;
          DELETE m FROM dbo.UserRoles m JOIN dbo.Roles r ON m.RoleId = r.RoleId
            WHERE r.RoleName LIKE 'Typed membership fixture %';
          DELETE dbo.Roles WHERE RoleName LIKE 'Typed membership fixture %';
          COMMIT;
        `);
        console.log('Role Reference rejected overflow; paged Role Lookup returned the fallback page.');
        stage = 'independent packed consumers';
        const root = process.env.SAPI_PACKED_CONSUMER_ROOT;
        assert.equal(typeof root, 'string');
        const { verifyPackedConsumers } = await import('../clients/administration-examples/proof.mjs');
        async function authorizePacked(kind, username, password, admin = false) {
          const context = await browser.newContext({ ignoreHTTPSErrors: true });
          try {
            const browserClient = kind === 'typescript';
            const clientId = browserClient ? (admin ? 'admin-web' : 'web-client') : 'native-client';
            const request = authorization(authority, clientId, (browserClient ? web : native) + '/callback', 'S256',
              admin ? 'administration.read administration.write offline_access' : undefined);
            const code = await grant(context, request, username, password);
            const response = await context.request.post(tokenUrl, { form: code.form });
            return checkTokens({ status: response.status(), json: await response.json() }).access_token;
          } finally {
            await context.close();
          }
        }
        await verifyPackedConsumers({
          root, authority,
          adminTokens: {
            typescript: await authorizePacked('typescript', 'admin', rootPassword, true),
            dotnet: rotated.access_token,
          },
          authorizeSubject: authorizePacked,
          committedCounts(userId) {
            const counts = sql(database, `
              SELECT CONCAT(
                SUM(CASE WHEN Operation='UserUpdate' THEN 1 ELSE 0 END), '|',
                SUM(CASE WHEN Operation='UserRoleUpdate' THEN 1 ELSE 0 END), '|',
                SUM(CASE WHEN Operation='UserSetPassword' THEN 1 ELSE 0 END))
              FROM dbo.AdministrationAudit WHERE TargetId = ${userId};
            `).split('|').map(Number);
            return { UserUpdate: counts[0], UserRoleUpdate: counts[1], UserSetPassword: counts[2] };
          },
        });
      }
      console.log('Managed admin-only TypeScript SDK proved bootstrap, refresh, /me, user list and Warehouse denial.');
    } finally {
      await adminContext.close();
    }
  }
  if (sdkProof) {
    stage = 'cross-client refresh and managed SDK probes';
    const cross = await api.post(tokenUrl, { form: { client_id: 'other-client', grant_type: 'refresh_token',
      refresh_token: nativeTokens.refresh_token } });
    assert.equal(cross.status(), 400);
    const valid = await api.post(tokenUrl, { form: { client_id: 'native-client', grant_type: 'refresh_token',
      refresh_token: nativeTokens.refresh_token } });
    assert.equal(valid.status(), 200);
    await new Promise((done, reject) => servers[0].close(error => error ? reject(error) : done()));
    const { verifyManagedProbes } = await import('../clients/web-probe/prove-managed.mjs');
    await verifyManagedProbes({
      browser, authority, web, tls, username, password,
      readRefreshGeneration: () => Number(sql(database,
        "SELECT COALESCE(SUM(RefreshGeneration), 0) FROM auth.TokenFamilies WHERE ClientId = N'web-client';")),
      setAuthorityUnavailable: unavailable => sql('master', 'ALTER DATABASE [' + database + '] SET ' +
        (unavailable ? 'OFFLINE WITH ROLLBACK IMMEDIATE;' : 'ONLINE;')),
    });
  }

  console.log(JSON.stringify({ Result: 'PASS', Browser: browser.version(),
    SqlVersion: sql(database, "SELECT CONVERT(nvarchar(30),SERVERPROPERTY('ProductVersion'));"),
    Checks: ['plan/apply', 'exact callbacks and S256', 'Chrome token and bearer CORS',
      'native dynamic loopback', 'generation disable/enable and remove/recreate', 'independent client'] }));
}

try {
  await runProof();
} catch (error) {
  // Browser diagnostics and assertion values can include credential-bearing URLs.
  const detail = error.name === 'ApiError' && Number.isInteger(error.status) ?
    ', HTTP ' + error.status + (/^[A-Za-z][A-Za-z0-9]+$/.test(error.serviceError?.Code ?? '') ? ', ' + error.serviceError.Code : '') :
    stage === 'certificates and managed manifest' || /^(?:host command|sqlcmd) exit [0-9, A-Za-z]+$/.test(error.message) ?
      ', ' + error.message : error.code === 'ERR_ASSERTION' && typeof error.actual === 'number' &&
    typeof error.expected === 'number' ? ', expected ' + error.expected + ', actual ' + error.actual : '';
  console.error('Managed client host proof failed at ' + stage + ' (' + error.name + detail + ').');
  process.exitCode = 1;
} finally {
  await browser?.close();
  await stopHost();
  await Promise.all(servers.map(server => new Promise(done => server.close(done))));
  if (created) sql('master', 'ALTER DATABASE [' + database + '] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [' + database + '];');
  await rm(scratch, { recursive: true, force: true });
}
