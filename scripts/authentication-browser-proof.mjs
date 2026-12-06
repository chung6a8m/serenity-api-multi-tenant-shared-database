import { spawn, spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { createRequire } from 'node:module';
import { resolve } from 'node:path';

const playwrightPath = process.argv[2];
if (!playwrightPath) {
  console.error('Pass the directory of a playwright-core 1.57.0 installation.');
  process.exit(2);
}

const require = createRequire(import.meta.url);
const { chromium } = require(resolve(playwrightPath));
const sqlServer = 'tcp:localhost,1433';
const database = 'SapiManual_' + randomBytes(16).toString('hex');
const hostDll = resolve('src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll');
const hostEnvironment = {
  ...process.env,
  ASPNETCORE_ENVIRONMENT: 'Development',
  Authentication__EnableProofClient: 'true',
  ConnectionStrings__Default__ProviderName: 'Microsoft.Data.SqlClient',
  ConnectionStrings__Default__ConnectionString:
    'Server=' + sqlServer + ';Database=' + database + ';Integrated Security=True;Encrypt=True;TrustServerCertificate=True',
};
const redirectUri = 'https://client.example.test/callback';
const clientId = 'sapi-proof';
const username = 'sapi-browser-reader';
const password = randomBytes(32).toString('base64url');
const salt = randomBytes(5).toString('hex');
const hash = createHash('sha512').update(password + salt).digest('base64').replace(/=+$/, '');
const warehouseId = 'ED5D791B-CC61-4BEF-A3C0-7E53E6846C4F';

let stage = 'create synthetic database';
let databaseCreated = false;
let host;
let browser;
const navigations = [];

function sql(databaseName, query) {
  return spawnSync('sqlcmd.exe', ['-S', sqlServer, '-d', databaseName, '-E', '-C', '-b', '-l', '5', '-X1'], {
    input: query + '\nGO\n',
    encoding: 'utf8',
    windowsHide: true,
  });
}

function check(condition) {
  if (!condition) throw new Error(stage);
}

function waitForHost(process) {
  return new Promise((resolveAuthority, reject) => {
    const timeout = setTimeout(() => reject(new Error(stage)), 15000);
    process.on('error', reject);
    process.on('exit', () => reject(new Error(stage)));
    process.stdout.setEncoding('utf8');
    let output = '';
    process.stdout.on('data', chunk => {
      output = (output + chunk).slice(-4096);
      const match = /Now listening on: (https:\/\/127\.0\.0\.1:\d+)/.exec(output);
      if (match) {
        clearTimeout(timeout);
        resolveAuthority(match[1]);
      }
    });
  });
}

try {
  check(sql('master', 'CREATE DATABASE [' + database + '];').status === 0);
  databaseCreated = true;

  stage = 'migrate SQL Server';
  check(spawnSync('dotnet', [hostDll, '--migrate'], {
    env: hostEnvironment,
    stdio: 'ignore',
    windowsHide: true,
  }).status === 0);

  stage = 'seed synthetic membership and warehouse';
  check(sql(database, `
    INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash, PasswordSalt,
      InsertDate, InsertUserId, IsActive)
      VALUES ('${username}', '${username.toUpperCase()}', 'Browser proof reader', 'site', '${hash}', '${salt}', SYSUTCDATETIME(), 1, 1);
    INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (SCOPE_IDENTITY(), 'Warehouse:Read', 1);
    INSERT dbo.Warehouses (WarehouseId, Code, Name) VALUES ('${warehouseId}', 'BROWSER-1', 'Browser proof warehouse');
  `).status === 0);

  stage = 'start Kestrel HTTPS';
  host = spawn('dotnet', [hostDll, '--urls', 'https://127.0.0.1:0'], {
    env: hostEnvironment,
    stdio: ['ignore', 'pipe', 'ignore'],
    windowsHide: true,
  });
  const authority = await waitForHost(host);

  stage = 'start headed Chrome';
  browser = await chromium.launch({ channel: 'chrome', headless: false });
  const context = await browser.newContext({ ignoreHTTPSErrors: true });
  const page = await context.newPage();
  page.on('response', response => {
    if (!response.request().isNavigationRequest()) return;
    const path = new URL(response.url()).pathname;
    if (['/connect/authorize', '/Account/Login', '/callback'].includes(path)) {
      const location = response.headers().location;
      const destination = location ? new URL(location, response.url()) : null;
      const redirect = destination?.origin + destination?.pathname === redirectUri ? ' to registered callback' : '';
      navigations.push(response.request().method() + ' ' + path + ' ' + response.status() + redirect);
    }
  });
  let callback;
  let blockedFormRedirect = false;
  page.on('requestfailed', request => {
    if (!request.isNavigationRequest()) return;
    const error = request.failure()?.errorText;
    if (/^net::ERR_[A-Z_]+$/.test(error ?? '')) navigations.push(error);
  });
  page.on('console', message => {
    if (message.text().includes('form-action')) blockedFormRedirect = true;
  });
  const devTools = await context.newCDPSession(page);
  await devTools.send('Fetch.enable', { patterns: [{ urlPattern: redirectUri + '?*' }] });
  devTools.on('Fetch.requestPaused', async event => {
    callback = new URL(event.request.url);
    await devTools.send('Fetch.fulfillRequest', {
      requestId: event.requestId,
      responseCode: 200,
      responseHeaders: [{ name: 'content-type', value: 'text/plain' }],
      body: Buffer.from('Browser proof callback received.').toString('base64'),
    });
  });

  const verifier = randomBytes(32).toString('base64url');
  const state = randomBytes(24).toString('base64url');
  const authorize = new URL('/connect/authorize', authority);
  authorize.search = new URLSearchParams({
    client_id: clientId,
    redirect_uri: redirectUri,
    response_type: 'code',
    scope: 'warehouse.read',
    code_challenge: createHash('sha256').update(verifier).digest('base64url'),
    code_challenge_method: 'S256',
    state,
  });

  stage = 'open sign-in form';
  const first = await page.goto(authorize.toString(), { timeout: 10000 });
  if (new URL(page.url()).pathname !== '/Account/Login') {
    const protocolError = /^(?:invalid_request|invalid_client|invalid_scope|invalid_grant|unauthorized_client|access_denied|unsupported_response_type|login_required|consent_required)$/
      .test(callback?.searchParams.get('error') ?? '') ? callback.searchParams.get('error') : null;
    const errorId = (await page.locator('body').innerText()).match(/\bID\d{4}\b/)?.[0];
    const type = (await page.locator('body').innerText()).match(/\b([A-Za-z]+Exception):/)?.[1];
    console.error('Authorization did not redirect to login. HTTP ' + first?.status() +
      (protocolError ? ', protocol error ' + protocolError : '') + (errorId ? ', ' + errorId : '') +
      (type ? ', ' + type : ''));
    check(false);
  }
  await page.getByLabel('Username').fill(username);
  await page.getByLabel('Password').fill(password);
  stage = 'submit login form and open consent';
  await page.getByRole('button', { name: 'Sign in' }).click({ timeout: 10000 });
  await page.getByRole('heading', { name: 'Authorize access' }).waitFor({ timeout: 10000 });

  stage = 'submit consent and receive callback';
  await page.getByRole('button', { name: 'Allow' }).click({ timeout: 10000 });
  await page.getByText('Browser proof callback received.').waitFor({ timeout: 10000 }).catch(error => {
    if (blockedFormRedirect) stage = 'consent redirect blocked by form-action CSP';
    throw error;
  });
  check(callback?.searchParams.get('state') === state);
  const code = callback.searchParams.get('code');
  check(Boolean(code));
  console.log('Chromium ' + browser.version() + ' headed login + consent + callback state: PASS');

  stage = 'exchange code with PKCE';
  const exchange = await context.request.post(authority + '/connect/token', { form: {
    grant_type: 'authorization_code',
    client_id: clientId,
    redirect_uri: redirectUri,
    code,
    code_verifier: verifier,
  } });
  check(exchange.status() === 200);
  const tokens = await exchange.json();
  check(tokens.token_type?.toLowerCase() === 'bearer' && typeof tokens.access_token === 'string');
  console.log('POST /connect/token: 200');

  const listUrl = authority + '/api/v1/Warehouse/List';
  stage = 'reject cookie-only Warehouse List';
  const cookieOnly = await context.request.post(listUrl, { data: {}, maxRedirects: 0 });
  check(cookieOnly.status() === 401);
  console.log('POST /api/v1/Warehouse/List with cookie only: 401');

  stage = 'list warehouse via bearer';
  const list = await context.request.post(listUrl, {
    data: {},
    headers: { Authorization: 'Bearer ' + tokens.access_token },
    maxRedirects: 0,
  });
  check(list.status() === 200);
  const payload = await list.json();
  check(payload.Entities.length === 1 && payload.Entities[0].WarehouseId?.toUpperCase() === warehouseId);
  console.log('POST /api/v1/Warehouse/List with bearer and browser cookie: 200, exact synthetic fixture row');

  stage = 'verify the SQL store links the valid access token to the client grant';
  const store = sql(database, `
    SET NOCOUNT ON;
    SELECT CASE WHEN EXISTS (
      SELECT 1
      FROM auth.OpenIddictTokens AS t
      INNER JOIN auth.OpenIddictAuthorizations AS a ON a.Id = t.AuthorizationId AND a.ApplicationId = t.ApplicationId
      INNER JOIN auth.OpenIddictApplications AS c ON c.Id = a.ApplicationId
      INNER JOIN dbo.Users AS u ON CONVERT(nvarchar(20), u.UserId) = t.Subject AND t.Subject = a.Subject
      WHERE c.ClientId = '${clientId}' AND u.Username = '${username}'
        AND t.Type = 'urn:ietf:params:oauth:token-type:access_token' AND t.Status = 'valid'
    ) THEN 1 ELSE 0 END AS linked;
  `);
  check(store.status === 0 && /(?:^|\n)\s*1\s*$/.test(store.stdout));
  console.log('SQL auth store: valid access token linked to the synthetic client, grant and user');
} catch {
  console.error('Browser proof failed at: ' + stage);
  if (navigations.length) console.error(navigations.join(' → '));
  process.exitCode = 1;
} finally {
  await browser?.close();
  if (host?.pid && host.exitCode === null && host.signalCode === null) {
    const exited = once(host, 'exit');
    host.kill();
    await exited;
  }
  if (databaseCreated && sql('master',
    'ALTER DATABASE [' + database + '] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [' + database + '];').status !== 0) {
    console.error('Cleanup failed for generated synthetic database ' + database);
    process.exitCode = 1;
  }
}
