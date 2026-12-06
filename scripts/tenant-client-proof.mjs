import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { createHash, randomBytes, randomUUID } from 'node:crypto';
import { once } from 'node:events';
import { createRequire } from 'node:module';
import { resolve } from 'node:path';
import { createInterface } from 'node:readline';

const { chromium } = createRequire(new URL('../clients/web-probe/package.json', import.meta.url))('playwright-core');
const hostDll = resolve(process.env.MTSD_HOST_DLL ?? 'src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll');
const nativeDll = resolve(process.env.MTSD_NATIVE_DLL ?? 'clients/dotnet-probe/bin/Debug/net10.0/SerenityApi.DotnetProbe.dll');
const cutover = process.argv.includes('--cutover');
const database = 'MtsdSdk_' + randomBytes(16).toString('hex');
const tenantA = randomUUID();
const tenantB = randomUUID();
const username = 'mtsd-sdk-proof';
const password = randomBytes(32).toString('base64url');
const salt = randomBytes(5).toString('hex');
const hash = createHash('sha512').update(password + salt).digest('base64').replace(/=+$/, '');
const clientEnvironment = Object.fromEntries(Object.entries(process.env).filter(([key]) =>
  !/^(SAPI_PROBE_|SAPI_SQL_TEST_CONNECTION|ConnectionStrings__)/i.test(key)));
const hostEnvironment = { ...clientEnvironment, ASPNETCORE_ENVIRONMENT: 'Development',
  Authentication__EnableProofClient: 'true', Authentication__EnableTenantProof: 'true',
  Warehouse__EnableTenantCutover: cutover ? 'true' : 'false',
  ConnectionStrings__Default__ProviderName: 'Microsoft.Data.SqlClient',
  ConnectionStrings__Default__ConnectionString: `Server=localhost;Database=${database};Integrated Security=true;TrustServerCertificate=true` };

function sql(target, query) {
  const result = spawnSync('sqlcmd', ['-S', 'localhost', '-d', target, '-E', '-C', '-b', '-l', '5', '-X1'],
    { input: query + '\nGO\n', stdio: ['pipe', 'ignore', 'ignore'], windowsHide: true });
  assert.equal(result.status, 0);
}

function child(command, args, env) {
  return spawn(command, args, { env, stdio: ['ignore', 'pipe', 'ignore'], windowsHide: true });
}

function lines(process) {
  return createInterface({ input: process.stdout })[Symbol.asyncIterator]();
}

async function readLine(output, predicate) {
  let timer;
  try {
    const timeout = new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Missing process output')), 15_000); });
    for (;;) {
      const line = await Promise.race([output.next(), timeout]);
      if (line.done) throw new Error('Process exited before expected output');
      if (predicate(line.value)) return line.value;
    }
  } finally {
    clearTimeout(timer);
  }
}

async function stop(process) {
  if (!process?.pid || process.exitCode !== null || process.signalCode !== null) return;
  const complete = once(process, 'exit');
  process.kill();
  await complete;
}

async function consent(page) {
  const login = page.getByRole('heading', { name: 'Sign in', exact: true });
  const authorize = page.getByRole('heading', { name: 'Authorize access', exact: true });
  await login.or(authorize).waitFor({ timeout: 10_000 });
  if (await login.isVisible()) {
    await page.getByLabel('Username').fill(username);
    await page.getByLabel('Password').fill(password);
    await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  }
  await authorize.waitFor({ timeout: 10_000 });
  await page.getByRole('button', { name: 'Allow', exact: true }).click();
}

let stage = 'create database';
let created = false;
let host;
let web;
let native;
let browser;
try {
  sql('master', `CREATE DATABASE [${database}];`);
  created = true;
  stage = 'migrate database';
  assert.equal(spawnSync('dotnet', [hostDll, '--migrate'], { env: hostEnvironment, stdio: 'ignore', windowsHide: true }).status, 0);
  stage = 'seed accounts and warehouses';
  sql(database, `
    DECLARE @org uniqueidentifier = NEWID(), @a uniqueidentifier = '${tenantA}', @b uniqueidentifier = '${tenantB}';
    INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash, PasswordSalt, InsertDate, InsertUserId, IsActive)
    VALUES ('${username}', UPPER('${username}'), N'Tenant proof user', 'site', '${hash}', '${salt}', SYSUTCDATETIME(), 1, 1);
    DECLARE @user int = CONVERT(int, SCOPE_IDENTITY());
    INSERT dbo.Organizations (OrganizationId, Code, Name, IsActive) VALUES (@org, 'SDK', 'Synthetic SDK', 1);
    INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name, IsActive) VALUES (@a, @org, 'A', 'Tenant A', 1), (@b, @org, 'B', 'Tenant B', 1);
    INSERT dbo.TenantMemberships (TenantId, UserId, IsActive) VALUES (@a, @user, 1), (@b, @user, 1);
    INSERT dbo.TenantUserPermissions (TenantId, UserId, PermissionKey, Granted)
    VALUES (@a, @user, 'Warehouse:Read', 1), (@b, @user, 'Warehouse:Read', 1);
    INSERT dbo.Warehouses (WarehouseId, TenantId, Code, Name)
    VALUES (NEWID(), @a, 'SDK-A', 'A Warehouse'), (NEWID(), @b, 'SDK-B1', 'B Warehouse One'), (NEWID(), @b, 'SDK-B2', 'B Warehouse Two');
  `);
  if (cutover) {
    stage = 'apply cutover migrations';
    sql('master', `ALTER DATABASE [${database}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;`);
    try {
      assert.equal(spawnSync('dotnet', [hostDll, '--migrate-tenant-warehouse'],
        { env: hostEnvironment, stdio: 'ignore', windowsHide: true }).status, 0);
      sql(database, `
        IF (SELECT COUNT(*) FROM dbo.VersionInfo WHERE Version IN (20261206150000, 20261206170000)) <> 2
            OR COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull') <> 0
            THROW 51134, 'Cutover proof expected both migrations and non-null Warehouse tenant.', 1;
      `);
    } finally {
      sql('master', `ALTER DATABASE [${database}] SET MULTI_USER;`);
    }
  }
  stage = 'start Kestrel and web probe';
  host = child('dotnet', [hostDll, '--urls', 'https://127.0.0.1:0'], hostEnvironment);
  const listening = await readLine(lines(host), line => line.includes('Now listening on: https://127.0.0.1:'));
  const authority = 'https://localhost:' + listening.split(':').at(-1);
  const origin = 'http://127.0.0.1:4173';
  web = child(process.execPath, ['clients/web-probe/server.mjs'], { ...clientEnvironment,
    SAPI_PROBE_AUTHORITY: authority, SAPI_PROBE_TENANT_MODE: '1' });
  await readLine(lines(web), line => line === `Web probe ready at ${origin}`);

  stage = 'published host readiness in Chrome';
  browser = await chromium.launch({ channel: 'chrome' });
  const context = await browser.newContext();
  const healthPage = await context.newPage();
  const readiness = await healthPage.goto(authority + '/health/ready');
  assert.equal(readiness?.status(), 200);
  await healthPage.close();
  stage = 'browser tenant A';
  const page = await context.newPage();
  const wire = [];
  const pageErrors = [];
  page.on('pageerror', error => pageErrors.push(error.name));
  page.on('response', response => {
    const path = new URL(response.url()).pathname;
    const method = response.request().method();
    if (method === 'GET' && path === '/api/v2/me' || method === 'POST' && path === '/api/v2/Warehouse/Lookup')
      wire.push([path, response.status()]);
  });
  await page.goto(origin);
  assert.equal(await page.title(), 'Warehouse API probe');
  await page.getByLabel('Tenant ID').fill(tenantA);
  await page.getByRole('button', { name: 'Sign in to tenant' }).click();
  await consent(page);
  await page.getByText(`Active tenant ${tenantA}. Warehouse lookup loaded.`, { exact: true }).waitFor();
  assert.deepEqual(await page.getByRole('list', { name: 'Warehouses' }).getByRole('listitem').allTextContents(), ['A Warehouse']);
  await page.getByLabel('Draft note').fill('Only tenant A');

  stage = 'choose tenant B';
  await page.locator('#tenant-options').selectOption(tenantB, { timeout: 10_000 });
  stage = 'start authorization for tenant B';
  await page.locator('#tenant-switch').click({ timeout: 10_000 });
  stage = 'browser consent for tenant B';
  await consent(page);
  stage = 'browser profile for tenant B';
  await page.getByText(`Active tenant ${tenantB}. Warehouse lookup loaded.`, { exact: true }).waitFor();
  stage = 'browser draft and results after switch';
  assert.equal(await page.getByLabel('Draft note').inputValue(), '');
  assert.deepEqual(await page.getByRole('list', { name: 'Warehouses' }).getByRole('listitem').allTextContents(), ['B Warehouse One', 'B Warehouse Two']);
  stage = 'browser HTTP receipts';
  assert.deepEqual(wire, [['/api/v2/me', 200], ['/api/v2/Warehouse/Lookup', 200], ['/api/v2/me', 200], ['/api/v2/Warehouse/Lookup', 200]]);
  assert.deepEqual(pageErrors, []);
  if (process.env.MTSD_PROOF_SCREENSHOT)
    await page.screenshot({ path: process.env.MTSD_PROOF_SCREENSHOT });
  console.log(JSON.stringify({ proof: 'web', browser: browser.version(), tenantA, tenantB, cutover, warehouseCounts: [1, 2], draftCleared: true, wire }));
  await context.close();

  stage = 'native tenant authorization';
  native = child('dotnet', [nativeDll, 'tenant', tenantA, tenantB], { ...clientEnvironment,
    SAPI_PROBE_AUTHORITY: authority, SAPI_PROBE_BROWSER_STDIO: '1' });
  const nativeExit = once(native, 'exit');
  const output = lines(native);
  for (const [tenant, count] of [[tenantA, 1], [tenantB, 2]]) {
    const launch = await readLine(output, line => line.startsWith('AUTHORIZE '));
    const url = new URL(launch.slice('AUTHORIZE '.length));
    assert.equal(url.origin, authority);
    assert.equal(url.pathname, '/connect/authorize');
    assert.equal(url.searchParams.get('tenant_id'), tenant);
    assert.equal(url.searchParams.get('code_challenge_method'), 'S256');
    const nativeContext = await browser.newContext();
    const nativePage = await nativeContext.newPage();
    await nativePage.goto(url.href);
    await consent(nativePage);
    await readLine(output, line => line === `TENANT ${tenant} LOOKUP ${count}`);
    await nativeContext.close();
  }
  assert.equal((await nativeExit)[0], 0);
  console.log(JSON.stringify({ proof: 'native', tenantA, tenantB, cutover, warehouseCounts: [1, 2], pkce: 'S256' }));
} catch {
  console.error(`Tenant client proof failed at ${stage}.`);
  process.exitCode = 1;
} finally {
  try {
    await browser?.close();
    await Promise.all([stop(native), stop(web), stop(host)]);
  } finally {
    if (created) sql('master', `ALTER DATABASE [${database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${database}];`);
  }
}
