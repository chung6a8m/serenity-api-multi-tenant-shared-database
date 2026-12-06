import { spawn, spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { mkdir, mkdtemp, readFile, rename, rm, writeFile } from 'node:fs/promises';
import { request } from 'node:https';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

// Windows loopback proof. All credentials, HTTP payloads and raw host output are ephemeral.
const dll = resolve(process.argv[2] ?? 'artifacts/sapi-04a/publish/SerenityApi.Web.dll');
const candidateDll = process.argv[3] ? resolve(process.argv[3]) : undefined;
const rollbackFile = process.argv[4] ? resolve(process.argv[4]) : undefined;
const evidenceFile = process.argv[5] ? resolve(process.argv[5]) : undefined;
const scratch = await mkdtemp(join(tmpdir(), 'sapi-04a-'));
const database = 'SapiOperations_' + randomBytes(16).toString('hex');
const cookieRing = join(scratch, 'cookie-ring');
const sqlServer = 'tcp:localhost,1433';
const clientId = 'sapi-operations-proof';
const callback = 'https://client.example.test/callback';
const browserOrigin = new URL(callback).origin;
const username = 'operations-reader';
const password = proofValue();
const pfxPassword = proofValue();
const salt = randomBytes(5).toString('hex');
const hash = createHash('sha512').update(password + salt).digest('base64').replace(/=+$/, '');
const markers = [password, pfxPassword, hash, salt];
const logs = [];
const processIds = new Set();
const evidence = { formatVersion: 1, startedAt: new Date().toISOString(), inputs: {}, phases: {}, observations: [] };
let stage = 'prepare synthetic certificates';
let host;
let authority;
let rootCertificate;
let databaseCreated = false;

function proofValue() {
  return randomBytes(32).toString('base64url');
}

function requireThat(condition, diagnostic = '') {
  if (!condition) throw new Error(diagnostic);
}

function sql(db, query, outputOptions = ['-h', '-1', '-W']) {
  const result = spawnSync('sqlcmd.exe', ['-S', sqlServer, '-d', db, '-E', '-C', '-I', '-b', '-l', '5', '-X1', ...outputOptions], {
    input: 'SET NOCOUNT ON;\n' + query + '\nGO\n', encoding: 'utf8', windowsHide: true,
  });
  const errorNumber = /\bMsg (\d+)\b/.exec((result.stderr ?? '') + (result.stdout ?? ''))?.[1];
  requireThat(result.status === 0, 'sqlcmd exit ' + result.status + (errorNumber ? ', SQL error ' + errorNumber : ''));
  return result.stdout.trim();
}

function certificate(name, days, usage, extraExtensions = []) {
  const pem = join(scratch, name + '.pem');
  const key = join(scratch, name + '.key');
  const pfx = join(scratch, name + '.pfx');
  const options = { env: { ...process.env, SAPI_PROOF_PFX: pfxPassword }, stdio: 'ignore', windowsHide: true };
  requireThat(spawnSync('openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-noenc', '-keyout', key, '-out', pem,
    '-days', String(days), '-subj', '/CN=' + name, '-addext', 'keyUsage=critical,' + usage,
    ...extraExtensions.flatMap(extension => ['-addext', extension])], options).status === 0, 'certificate creation failed');
  requireThat(spawnSync('openssl', ['pkcs12', '-export', '-inkey', key, '-in', pem, '-out', pfx, '-passout',
    'env:SAPI_PROOF_PFX'], options).status === 0, 'certificate packaging failed');
  return { pem, pfx };
}

function environment(signing, encryption, wrap, initialize = false) {
  const env = {
    ...process.env,
    DOTNET_ENVIRONMENT: 'Production',
    ASPNETCORE_ENVIRONMENT: 'Production',
    Authentication__EnableManagedHost: 'true',
    Authentication__EnableProofClient: 'false',
    Authentication__Client__Id: clientId,
    Authentication__Client__RedirectUri: callback,
    Authentication__Client__EnableBrowserCors: 'true',
    Authentication__Keys__DataProtection__Directory: cookieRing,
    Authentication__Keys__DataProtection__ApplicationName: 'SapiOperationsProof',
    Authentication__Keys__DataProtection__AllowCreateKeyRing: String(initialize),
    Operations__CleanupWarningAgeSeconds: '1',
    ConnectionStrings__Default__ProviderName: 'Microsoft.Data.SqlClient',
    ConnectionStrings__Default__ConnectionString:
      'Server=' + sqlServer + ';Database=' + database + ';Integrated Security=True;Encrypt=True;TrustServerCertificate=True',
  };
  for (const key of Object.keys(env)) {
    if (/^authentication__keys__(signing|encryption|dataprotection__certificates)__/i.test(key)) delete env[key];
  }
  for (const [kind, certificates] of [['Signing', signing], ['Encryption', encryption],
    ['DataProtection__Certificates', wrap]]) {
    certificates.forEach((certificate, index) => {
      const prefix = 'Authentication__Keys__' + kind + '__' + index + '__';
      env[prefix + 'Path'] = certificate.pfx;
      env[prefix + 'Password'] = pfxPassword;
    });
  }
  return env;
}

async function start(env, tls, executable = dll) {
  const child = spawn('dotnet', [executable, '--urls', authority ?? 'https://127.0.0.1:0'], {
    cwd: scratch,
    env: { ...env, Kestrel__Certificates__Default__Path: tls.pfx,
      Kestrel__Certificates__Default__Password: pfxPassword },
    stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true,
  });
  host = child;
  const listening = await new Promise((ready, error) => {
    const timeout = setTimeout(() => error(new Error('Kestrel did not listen')), 15000);
    const fail = () => { clearTimeout(timeout); error(new Error('host exited before listening')); };
    child.once('error', fail);
    child.once('exit', fail);
    let output = '';
    child.stdout.setEncoding('utf8').on('data', chunk => {
      logs.push(chunk);
      output = (output + chunk).slice(-4096);
      const match = /Now listening on: (https:\/\/127\.0\.0\.1:\d+)/.exec(output);
      if (match) {
        clearTimeout(timeout);
        ready(match[1]);
      }
    });
    child.stderr.setEncoding('utf8').on('data', chunk => logs.push(chunk));
  });
  requireThat(!authority || authority === listening, 'issuer changed');
  authority = listening;
  requireThat(!processIds.has(child.pid), 'expected a new Kestrel process');
  processIds.add(child.pid);
}

function migrate(executable, env) {
  const result = spawnSync('dotnet', [executable, '--migrate'], {
    cwd: scratch, env, encoding: 'utf8', windowsHide: true,
  });
  logs.push(result.stdout ?? '', result.stderr ?? '');
  const sqlError = /Error Number:\s*(\d+)/.exec(result.stderr ?? '')?.[1];
  requireThat(result.status === 0, 'migration exit ' + result.status + (sqlError ? ', SQL error ' + sqlError : ''));
}

function sqlSnapshot(query) {
  // FOR JSON may span multiple sqlcmd rows. Restore those fragments before parsing.
  const output = sql(database, query, ['-y', '0', '-w', '65535', '-f', '65001']);
  return JSON.parse(output.replace(/\r?\n/g, ''));
}

function storeSnapshot(query) {
  const rows = sqlSnapshot(query);
  return {
    counts: Object.fromEntries(Object.entries(rows).map(([table, items]) => [table, items.length])),
    ...rows,
  };
}

function requireSnapshot(actual, expected, description) {
  const changed = Object.keys(expected).filter(key => JSON.stringify(actual[key]) !== JSON.stringify(expected[key]));
  requireThat(changed.length === 0, description + ' (' + changed.join(', ') + ')');
}

async function digestFile(file) {
  return createHash('sha256').update(await readFile(file)).digest('hex');
}

async function openIddictVersion(executable) {
  const deps = JSON.parse(await readFile(executable.replace(/\.dll$/i, '.deps.json'), 'utf8'));
  return Object.keys(deps.libraries).find(name => name.startsWith('OpenIddict.Server/'))?.split('/')[1];
}

async function stop() {
  if (host?.pid && host.exitCode === null && host.signalCode === null) {
    const exited = once(host, 'close');
    host.kill('SIGKILL');
    await exited;
  }
  host = undefined;
}

function http(path, { cookies, method = 'GET', form, json, token, requestHeaders = {} } = {}) {
  const url = new URL(path, authority);
  requireThat(url.origin === authority, 'unexpected HTTP origin');
  const body = form ? new URLSearchParams(form).toString() : json ? JSON.stringify(json) : undefined;
  const headers = { ...requestHeaders };
  if (form || json) {
    headers['Content-Type'] = form ? 'application/x-www-form-urlencoded' : 'application/json';
    headers['Content-Length'] = Buffer.byteLength(body);
  }
  if (cookies?.size) headers.Cookie = [...cookies.values()].join('; ');
  if (token) headers.Authorization = 'Bearer ' + token;
  return new Promise((done, fail) => {
    const outgoing = request(url, { method, headers, ca: rootCertificate, timeout: 7000 }, response => {
      for (const value of response.headers['set-cookie'] ?? []) {
        const pair = value.split(';', 1)[0];
        const name = pair.split('=', 1)[0];
        if (pair.length === name.length + 1) cookies?.delete(name);
        else if (cookies) {
          cookies.set(name, pair);
          markers.push(pair.slice(name.length + 1));
        }
      }
      let data = '';
      response.setEncoding('utf8').on('data', chunk => { data += chunk; });
      response.on('error', () => fail(new Error('HTTP response failed')));
      response.on('end', () => done({ status: response.statusCode, headers: response.headers, data }));
    });
    outgoing.on('timeout', () => outgoing.destroy());
    outgoing.on('error', error => fail(new Error('loopback HTTPS: ' + error.code)));
    outgoing.end(body);
  });
}

function expected(response, status) {
  requireThat(response.status === status, 'expected HTTP ' + status + ', received ' + response.status);
  return response;
}

function hiddenFields(response) {
  expected(response, 200);
  const entities = { amp: '&', quot: '"', apos: "'", lt: '<', gt: '>' };
  const decode = value => value.replace(/&(#x[\da-f]+|#\d+|\w+);/gi, (_, entity) =>
    entity.startsWith('#x') ? String.fromCodePoint(parseInt(entity.slice(2), 16)) :
      entity.startsWith('#') ? String.fromCodePoint(Number(entity.slice(1))) : entities[entity]);
  const fields = Object.fromEntries([...response.data.matchAll(/<input type="hidden" name="([^"]+)" value="([^"]*)">/g)]
    .map(([, name, value]) => [decode(name), decode(value)]));
  requireThat(fields.__RequestVerificationToken, 'missing antiforgery input');
  markers.push(fields.__RequestVerificationToken);
  return fields;
}

function authorization(redirect = callback) {
  const verifier = proofValue();
  const state = proofValue();
  markers.push(verifier, state);
  const parameters = new URLSearchParams({
    client_id: clientId, redirect_uri: redirect, response_type: 'code', scope: 'warehouse.read offline_access',
    code_challenge: createHash('sha256').update(verifier).digest('base64url'), code_challenge_method: 'S256', state,
  });
  return { path: '/connect/authorize?' + parameters, verifier, state };
}

async function issue(cookies, signIn, origin) {
  const auth = authorization();
  let page = await http(auth.path, { cookies });
  if (signIn) {
    expected(page, 302);
    requireThat(new URL(page.headers.location, authority).pathname === '/Account/Login', 'expected login');
    const fields = hiddenFields(await http(page.headers.location, { cookies }));
    expected(await http('/Account/Login', { cookies, method: 'POST',
      form: { ...fields, Username: username, Password: password } }), 302);
    page = await http(auth.path, { cookies });
  }
  const fields = hiddenFields(page);
  const consent = expected(await http('/connect/authorize', { cookies, method: 'POST',
    form: { ...fields, Decision: 'Allow' } }), 302);
  const redirect = new URL(consent.headers.location);
  const code = redirect.searchParams.get('code');
  requireThat(redirect.origin + redirect.pathname === callback && redirect.searchParams.get('state') === auth.state && code,
    'callback or authorization code missing');
  markers.push(code);
  const exchanged = expected(await http('/connect/token', { method: 'POST', requestHeaders: origin ? { Origin: origin } : {}, form: {
    client_id: clientId, grant_type: 'authorization_code', redirect_uri: callback, code, code_verifier: auth.verifier,
  } }), 200);
  if (origin) {
    requireThat(exchanged.headers['access-control-allow-origin'] === origin &&
      !exchanged.headers['access-control-allow-credentials'], 'token response did not use the expected browser CORS policy');
  }
  return readTokens(exchanged);
}

function readTokens(response) {
  const data = JSON.parse(response.data);
  requireThat(data.access_token && data.refresh_token, 'missing token pair');
  markers.push(data.access_token, data.refresh_token);
  return data;
}

function refresh(token) {
  return http('/connect/token', { method: 'POST', form: {
    client_id: clientId, grant_type: 'refresh_token', refresh_token: token.refresh_token,
  } });
}

function rejectedRefresh(response) {
  expected(response, 400);
  const data = JSON.parse(response.data);
  requireThat(data.error === 'invalid_grant' && !data.access_token && !data.refresh_token, 'expected invalid_grant');
}

function warehouse(token) {
  return http('/api/v1/Warehouse/List', { token: token.access_token, method: 'POST', json: {} });
}

function encryptionId(token) {
  const parts = token.access_token.split('.');
  requireThat(parts.length === 5, 'access token is not encrypted');
  const id = JSON.parse(Buffer.from(parts[0], 'base64url')).kid;
  requireThat(id, 'missing encryption key ID');
  return id;
}

async function currentFamily(token) {
  const response = expected(await http('/api/v1/sessions', { token: token.access_token }), 200);
  const current = JSON.parse(response.data).Entities.find(session => session.IsCurrent);
  requireThat(/^[\da-f-]{36}$/i.test(current?.SessionId ?? ''), 'missing current family');
  return current;
}

function cleanupState(id) {
  return sql(database, `
    SELECT CONCAT(CASE WHEN f.RevokedAt IS NULL THEN 0 ELSE 1 END, '|',
      f.CleanupAttempts, '|', CASE WHEN f.CleanupCompletedAt IS NULL THEN 0 ELSE 1 END, '|',
      (SELECT COUNT(*) FROM auth.OpenIddictAuthorizations WHERE Id = f.AuthorizationId AND [Status] = 'valid'), '|',
      (SELECT COUNT(*) FROM auth.OpenIddictTokens WHERE AuthorizationId = f.AuthorizationId AND [Status] = 'valid'))
    FROM auth.TokenFamilies AS f WHERE f.Id = '${id}';
  `).split('|').map(Number);
}

try {
  requireThat(!evidenceFile || candidateDll, 'SQL snapshots require two different host packages');
  let schemaQuery;
  let stateQuery;
  if (candidateDll) {
    requireThat(rollbackFile, 'upgrade proof requires an EF downgrade SQL script');
    const baselineVersion = await openIddictVersion(dll);
    const candidateVersion = await openIddictVersion(candidateDll);
    requireThat(baselineVersion && candidateVersion && baselineVersion !== candidateVersion,
      'upgrade proof requires two different OpenIddict package versions');
    [schemaQuery, stateQuery] = await Promise.all([
      readFile(new URL('./operations-auth-schema.sql', import.meta.url), 'utf8'),
      readFile(new URL('./operations-auth-state.sql', import.meta.url), 'utf8'),
    ]);
    evidence.inputs = {
      baseline: { version: baselineVersion, entrypointSha256: await digestFile(dll) },
      candidate: { version: candidateVersion, entrypointSha256: await digestFile(candidateDll) },
      rollbackSha256: await digestFile(rollbackFile),
      runnerSha256: await digestFile(new URL(import.meta.url)),
      schemaQuerySha256: createHash('sha256').update(schemaQuery).digest('hex'),
      stateQuerySha256: createHash('sha256').update(stateQuery).digest('hex'),
    };
    console.log('OpenIddict rehearsal: ' + baselineVersion + ' -> ' + candidateVersion + ' -> ' + baselineVersion + '.');
  }
  const tls = certificate('sapi-kestrel', 7, 'digitalSignature,keyEncipherment',
    ['subjectAltName=IP:127.0.0.1', 'extendedKeyUsage=serverAuth']);
  rootCertificate = await readFile(tls.pem);
  const oldSigning = certificate('old-signing', 60, 'digitalSignature');
  const oldEncryption = certificate('old-encryption', 60, 'keyEncipherment');
  const oldWrap = certificate('old-cookie-wrap', 60, 'keyEncipherment');
  const newSigning = certificate('new-signing', 120, 'digitalSignature');
  const newEncryption = certificate('new-encryption', 120, 'keyEncipherment');
  const newWrap = certificate('new-cookie-wrap', 120, 'keyEncipherment');
  await mkdir(cookieRing);
  const initial = environment([oldSigning], [oldEncryption], [oldWrap], true);
  const persistent = environment([oldSigning], [oldEncryption], [oldWrap]);
  delete persistent.Authentication__Client__EnableBrowserCors;
  const overlap = environment([newSigning, oldSigning], [newEncryption, oldEncryption], [newWrap, oldWrap]);

  stage = 'migrate a fresh synthetic SQL database';
  sql('master', 'CREATE DATABASE [' + database + '];');
  databaseCreated = true;
  migrate(dll, initial);
  if (candidateDll) {
    evidence.phases.baseline = { schema: sqlSnapshot(schemaQuery) };
  }
  sql(database, `
    INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash, PasswordSalt,
      InsertDate, InsertUserId, IsActive)
      VALUES ('${username}', '${username.toUpperCase()}', 'Operations reader', 'site', '${hash}', '${salt}', SYSUTCDATETIME(), 1, 1);
    INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (SCOPE_IDENTITY(), 'Warehouse:Read', 1);
    INSERT dbo.Warehouses (WarehouseId, Code, Name) VALUES (NEWID(), 'RESTART-1', 'Operations Warehouse');
  `);

  stage = 'start managed host and establish two sessions';
  await start(initial, tls);
  const healthTimes = [];
  for (let sample = 0; sample < 10; sample++) {
    const before = performance.now();
    expected(await http('/health/ready'), 200);
    healthTimes.push(performance.now() - before);
  }
  healthTimes.sort((a, b) => a - b);
  console.log('Loopback HTTPS readiness with local SQL: 10/10 successful, ' +
    'median ' + ((healthTimes[4] + healthTimes[5]) / 2).toFixed(1) + ' ms, max ' +
    healthTimes.at(-1).toFixed(1) + ' ms.');
  expected(await http('/openapi/warehouse-proof.json'), 404);
  stage = 'check managed browser preflight at the real HTTPS token endpoint';
  for (const origin of [browserOrigin, 'https://other.example.test', 'null']) {
    const preflight = expected(await http('/connect/token', { method: 'OPTIONS', requestHeaders: {
      Origin: origin, 'Access-Control-Request-Method': 'POST', 'Access-Control-Request-Headers': 'content-type',
    } }), 204);
    requireThat(preflight.headers['access-control-allow-origin'] === (origin === browserOrigin ? browserOrigin : undefined) &&
      !preflight.headers['access-control-allow-credentials'], 'unexpected token preflight origin or credential policy');
    if (origin === browserOrigin) {
      requireThat(preflight.headers['access-control-allow-methods'] === 'POST' &&
        preflight.headers['access-control-allow-headers']?.toLowerCase().split(/,\s*/).includes('content-type'),
        'configured browser preflight did not allow the token request');
    }
  }
  console.log('Managed browser CORS: token preflight permits only the configured HTTPS callback origin, without credentials.');
  stage = 'establish a managed session from the configured browser origin';
  const wrongPassword = proofValue();
  markers.push(wrongPassword);
  const rejectedCookies = new Map();
  const challenge = expected(await http(authorization().path, { cookies: rejectedCookies }), 302);
  const login = hiddenFields(await http(challenge.headers.location, { cookies: rejectedCookies }));
  expected(await http('/Account/Login', { cookies: rejectedCookies, method: 'POST',
    form: { ...login, Username: username, Password: wrongPassword } }), 401);
  const cookies = new Map();
  const active = await issue(cookies, true, browserOrigin);
  const originalFamily = await currentFamily(active);

  stage = 'reject a managed client with drifted registration in SQL';
  const driftedRedirect = 'https://other.example.test/callback';
  sql(database, `UPDATE auth.OpenIddictApplications SET RedirectUris = '["${driftedRedirect}"]'
    WHERE ClientId = '${clientId}';`);
  try {
    expected(await http('/health/ready'), 503);
    const rejected = expected(await http(authorization(driftedRedirect).path, { cookies }), 400);
    requireThat(!rejected.headers.location, 'managed client drift caused a redirect');
  } finally {
    sql(database, `UPDATE auth.OpenIddictApplications SET RedirectUris = '["${callback}"]'
      WHERE ClientId = '${clientId}';`);
  }
  expected(await http('/health/ready'), 200);

  stage = 'establish a second managed session';
  const replayed = await issue(new Map(), true);
  const descendant = readTokens(expected(await refresh(replayed), 200));
  const revokedFamily = await currentFamily(descendant);
  expected(await warehouse(descendant), 200);

  stage = 'force SQL cleanup failure after the durable refresh-reuse revocation';
  sql(database, `
    ALTER TABLE auth.OpenIddictAuthorizations WITH NOCHECK ADD CONSTRAINT CK_ProcessProof_Grant
      CHECK ([Status] <> 'revoked');
    ALTER TABLE auth.OpenIddictTokens WITH NOCHECK ADD CONSTRAINT CK_ProcessProof_Token
      CHECK ([Status] <> 'revoked');
  `);
  rejectedRefresh(await refresh(replayed));
  const [revoked, attempts, completed, validGrants, validTokens] = cleanupState(revokedFamily.SessionId);
  requireThat(revoked === 1 && attempts >= 1 && completed === 0 && validGrants === 1 && validTokens >= 1,
    'expected a committed guard and outstanding protocol cleanup');
  expected(await warehouse(descendant), 401);

  stage = 'kill and replace Kestrel with the same SQL and keys';
  await stop();
  if (candidateDll) {
    stage = 'migrate the baseline SQL database offline with the candidate';
    const before = { schema: sqlSnapshot(schemaQuery), state: storeSnapshot(stateQuery) };
    evidence.phases.beforeUpgrade = before;
    migrate(candidateDll, persistent);
    const after = { schema: sqlSnapshot(schemaQuery), state: storeSnapshot(stateQuery) };
    evidence.phases.afterUpgrade = after;
    requireThat(after.schema.migrations.length > before.schema.migrations.length, 'upgrade did not add a migration');
    requireSnapshot(after.state, before.state, 'upgrade changed the shared auth store state');
    stage = 'start the candidate with the persisted database, issuer and keys';
  }
  await start(persistent, tls, candidateDll);
  const defaultCors = expected(await http('/connect/token', { method: 'OPTIONS', requestHeaders: {
    Origin: browserOrigin, 'Access-Control-Request-Method': 'POST', 'Access-Control-Request-Headers': 'content-type',
  } }), 204);
  requireThat(!defaultCors.headers['access-control-allow-origin'], 'managed browser CORS should be disabled by default');
  const activeAccess = expected(await warehouse(active), 200);
  const revokedAccess = expected(await warehouse(descendant), 401);
  const revokedRefresh = await refresh(descendant);
  rejectedRefresh(revokedRefresh);
  const pending = cleanupState(revokedFamily.SessionId);
  requireThat(pending[0] === 1 && pending[1] >= attempts && pending[2] === 0 && pending[3] === 1,
    'pending cleanup was lost across restart');
  const activeRefresh = expected(await refresh(active), 200);
  const rotated = readTokens(activeRefresh);
  const afterRestart = await currentFamily(rotated);
  requireThat(afterRestart.SessionId === originalFamily.SessionId &&
    afterRestart.CreatedAt === originalFamily.CreatedAt && afterRestart.AbsoluteExpiresAt === originalFamily.AbsoluteExpiresAt,
    'refresh moved the original absolute expiry');
  const oldPair = await issue(cookies, false);
  const oldForRefresh = await issue(cookies, false);
  evidence.observations.push({
    phase: 'startup after cutover', processOrdinal: processIds.size,
    activeAccessStatus: activeAccess.status, activeRefreshStatus: activeRefresh.status,
    revokedAccessStatus: revokedAccess.status, revokedRefreshStatus: revokedRefresh.status,
    originalCookieAccepted: true, absoluteDeadlinePreserved: true, pendingCleanup: pending,
  });
  console.log('Restart: original browser cookie, bearer and refresh survived; absolute deadline unchanged; revoked family stayed blocked.');

  stage = 'recover and confirm worker completion in SQL';
  sql(database, `
    ALTER TABLE auth.OpenIddictAuthorizations DROP CONSTRAINT CK_ProcessProof_Grant;
    ALTER TABLE auth.OpenIddictTokens DROP CONSTRAINT CK_ProcessProof_Token;
  `);
  const deadline = Date.now() + 45000;
  let recovered;
  do {
    recovered = cleanupState(revokedFamily.SessionId);
    if (recovered[2] === 1) break;
    await delay(250);
  } while (Date.now() < deadline);
  requireThat(recovered[0] === 1 && recovered[1] > attempts && recovered[2] === 1 &&
    recovered[3] === 0 && recovered[4] === 0, 'protocol cleanup did not complete');
  requireThat(logs.join('').includes('Revocation cleanup backlog is stale for TokenFamily'),
    'aged cleanup backlog did not produce a warning');
  evidence.observations.push({ phase: 'cleanup', beforeCutover: [revoked, attempts, completed, validGrants, validTokens], recovered });
  console.log('Cleanup: SQL rejected protocol revocation after guard commit; replacement worker drained persisted work after recovery.');

  if (candidateDll) {
    stage = 'roll back the auth schema and host package on the candidate-used SQL database';
    await stop();
    const before = { schema: sqlSnapshot(schemaQuery), state: storeSnapshot(stateQuery) };
    evidence.phases.beforeRollback = before;
    requireThat(Object.values(before.state.counts).every(count => count > 0), 'missing shared auth store records before rollback');
    // The EF CLI writes a UTF-8 BOM, but sqlcmd receives this script on stdin.
    sql(database, (await readFile(rollbackFile, 'utf8')).replace(/^\uFEFF/, ''));
    const after = { schema: sqlSnapshot(schemaQuery), state: storeSnapshot(stateQuery) };
    evidence.phases.afterRollback = after;
    requireSnapshot(after.schema, evidence.phases.baseline.schema, 'downgrade did not restore auth schema metadata');
    requireSnapshot(after.state, before.state, 'downgrade changed the shared auth store state');
    await start(persistent, tls);
    const ready = expected(await http('/health/ready'), 200);
    const warehouseResponse = expected(await warehouse(rotated), 200);
    const list = JSON.parse(warehouseResponse.data);
    requireThat(list.Entities.some(row => row.Code === 'RESTART-1'), 'baseline Warehouse row missing after rollback');
    const refreshResponse = expected(await refresh(rotated), 200);
    const continued = await currentFamily(readTokens(refreshResponse));
    requireThat(continued.SessionId === originalFamily.SessionId &&
      continued.AbsoluteExpiresAt === originalFamily.AbsoluteExpiresAt, 'rollback changed the original session');
    const deniedAccess = expected(await warehouse(descendant), 401);
    const deniedRefresh = await refresh(descendant);
    rejectedRefresh(deniedRefresh);
    await issue(cookies, false);
    evidence.observations.push({
      phase: 'startup after rollback', processOrdinal: processIds.size, readyStatus: ready.status,
      warehouseStatus: warehouseResponse.status, activeRefreshStatus: refreshResponse.status,
      revokedAccessStatus: deniedAccess.status, revokedRefreshStatus: deniedRefresh.status,
      originalCookieAccepted: true, baselineWarehousePresent: true, absoluteDeadlinePreserved: true,
    });
    console.log('Schema and package rollback: catalog definitions and shared store state matched; Warehouse, candidate-issued tokens, cookie and revocation checked.');
  }

  stage = 'activate new keys with old keys retained for overlap';
  await stop();
  await start(overlap, tls);
  expected(await warehouse(oldPair), 200);
  const moved = readTokens(expected(await refresh(oldForRefresh), 200));
  requireThat(encryptionId(moved) !== encryptionId(oldPair), 'new issuance did not select the new encryption key');
  const newPair = await issue(cookies, false);
  requireThat(encryptionId(newPair) === encryptionId(moved), 'overlap minted an old-key token');

  stage = 'retire only the old signing key and verify old and new tokens';
  await stop();
  await start(environment([newSigning], [newEncryption, oldEncryption], [newWrap, oldWrap]), tls);
  expected(await warehouse(oldPair), 401);
  rejectedRefresh(await refresh(oldPair));
  expected(await warehouse(newPair), 200);

  stage = 'retire only the old encryption key and verify old and new tokens';
  await stop();
  await start(environment([newSigning, oldSigning], [newEncryption], [newWrap, oldWrap]), tls);
  expected(await warehouse(oldPair), 401);
  rejectedRefresh(await refresh(oldPair));
  expected(await warehouse(newPair), 200);

  stage = 'remove both old OpenIddict keys';
  await stop();
  await start(environment([newSigning], [newEncryption], [newWrap, oldWrap]), tls);
  expected(await warehouse(oldPair), 401);
  expected(await warehouse(newPair), 200);
  readTokens(expected(await refresh(newPair), 200));
  await issue(cookies, false);
  console.log('Rollover: old credentials accepted during overlap; independent signing and encryption retirement rejected old access tokens.');

  stage = 'lose and recover the persisted cookie ring while the host is running';
  const unavailableRing = join(scratch, 'unavailable-cookie-ring');
  await rename(cookieRing, unavailableRing);
  try {
    expected(await http('/health/live'), 200);
    expected(await http('/health/ready'), 503);
    expected(await http(authorization().path, { cookies }), 503);
  } finally {
    await rename(unavailableRing, cookieRing);
  }
  expected(await http('/health/ready'), 200);
  await issue(cookies, false);
  console.log('Managed dependencies: client-registration drift and cookie-ring loss were rejected; restoration recovered readiness.');

  stage = 'fail startup with damaged key configuration';
  await stop();
  const emptyRing = join(scratch, 'empty-ring');
  await mkdir(emptyRing);
  const missingRing = environment([newSigning], [newEncryption], [newWrap, oldWrap]);
  missingRing.Authentication__Keys__DataProtection__Directory = emptyRing;
  for (const [env, diagnostic] of [
    [environment([], [newEncryption], [newWrap, oldWrap]), /signing/i],
    [missingRing, /persistent Data Protection key ring/i],
  ]) {
    const failed = spawnSync('dotnet', [dll, '--urls', authority], {
      cwd: scratch, env, encoding: 'utf8', windowsHide: true, timeout: 15000,
    });
    const failureOutput = (failed.stdout ?? '') + (failed.stderr ?? '');
    logs.push(failureOutput);
    requireThat(Number.isInteger(failed.status) && failed.status !== 0 &&
      diagnostic.test(failureOutput) && !failureOutput.includes('Now listening on:'), 'invalid keys did not prevent startup');
  }

  stage = 'scan captured host output for synthetic secret markers';
  const captured = logs.join('');
  requireThat(!markers.some(marker => marker && captured.includes(marker)),
    'credential marker appeared in captured output');
  console.log('Managed package: no Development proof route; missing signing or cookie keys prevented startup; credential scan passed.');
  console.log('Process proof: ' + processIds.size + ' distinct real Kestrel processes on one HTTPS issuer.');
  if (evidenceFile) {
    stage = 'write allowlisted SQL and process snapshots';
    const receipt = JSON.stringify({
      ...evidence, finishedAt: new Date().toISOString(), processCount: processIds.size,
    }, null, 2) + '\n';
    requireThat(!markers.some(marker => marker && receipt.includes(marker)), 'credential marker appeared in evidence');
    await writeFile(evidenceFile, receipt, { flag: 'wx' });
  }
} catch (failure) {
  // Only diagnostics assembled above are safe to print. Native errors can echo credentials.
  console.error('Operations process proof failed at: ' + stage +
    (failure.constructor === Error && failure.message ? ' (' + failure.message + ')' : ''));
  process.exitCode = 1;
} finally {
  await stop();
  if (databaseCreated) {
    try {
      sql('master', 'ALTER DATABASE [' + database + '] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [' + database + '];');
    } catch {
      console.error('Cleanup failed for generated synthetic database ' + database);
      process.exitCode = 1;
    }
  }
  await rm(scratch, { recursive: true, force: true });
}
