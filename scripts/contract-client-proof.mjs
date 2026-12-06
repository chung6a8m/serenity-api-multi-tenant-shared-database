import { spawn, spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { once } from 'node:events';
import { resolve } from 'node:path';

const sqlServer = 'localhost';
const database = 'SapiClients_' + randomBytes(16).toString('hex');
const warehouseProof = process.argv.includes('--warehouse');
const hostDll = resolve('src/SerenityApi.Web/bin/Debug/net10.0/SerenityApi.Web.dll');
const hostEnvironment = {
  ...process.env,
  ASPNETCORE_ENVIRONMENT: 'Development',
  Authentication__EnableProofClient: 'true',
  ConnectionStrings__Default__ProviderName: 'Microsoft.Data.SqlClient',
  ConnectionStrings__Default__ConnectionString:
    'Server=' + sqlServer + ';Database=' + database + ';Integrated Security=True;Encrypt=True;TrustServerCertificate=True',
};

function account(role) {
  const username = 'sapi-client-' + role;
  const password = randomBytes(32).toString('base64url');
  const salt = randomBytes(5).toString('hex');
  const hash = createHash('sha512').update(password + salt).digest('base64').replace(/=+$/, '');
  return { username, password, salt, hash };
}

function sql(databaseName, query) {
  const result = spawnSync('sqlcmd', ['-S', sqlServer, '-d', databaseName, '-E', '-C', '-b', '-l', '5', '-X1'], {
    input: query + '\nGO\n',
    stdio: ['pipe', 'ignore', 'ignore'],
    windowsHide: true,
  });
  return result.status === 0;
}

async function authorityOf(host) {
  const listening = new Promise((resolveAuthority, reject) => {
    const timeout = setTimeout(() => reject(new Error('Kestrel startup timed out')), 15_000);
    host.once('error', reject);
    host.once('exit', () => reject(new Error('Kestrel exited before listening')));
    host.stdout.setEncoding('utf8');
    let output = '';
    host.stdout.on('data', chunk => {
      output = (output + chunk).slice(-4096);
      const match = /Now listening on: https:\/\/127\.0\.0\.1:(\d+)/.exec(output);
      if (match) {
        clearTimeout(timeout);
        resolveAuthority('https://localhost:' + match[1]);
      }
    });
  });
  return listening;
}

function startHost(port = 0) {
  return spawn('dotnet', [hostDll, '--urls', 'https://127.0.0.1:' + port], {
    env: hostEnvironment, stdio: ['ignore', 'pipe', 'ignore'], windowsHide: true,
  });
}

async function stopHost(host) {
  if (host?.pid && host.exitCode === null && host.signalCode === null) {
    const exited = once(host, 'exit');
    host.kill();
    await exited;
  }
}

let stage = 'create synthetic database';
let databaseCreated = false;
let host;
try {
  if (!sql('master', 'CREATE DATABASE [' + database + '];')) throw new Error();
  databaseCreated = true;

  stage = 'migrate SQL Server';
  if (spawnSync('dotnet', [hostDll, '--migrate'], {
    env: hostEnvironment, stdio: 'ignore', windowsHide: true,
  }).status !== 0) throw new Error();

  stage = 'seed synthetic warehouse and users';
  const reader = account('reader');
  const denied = account('denied');
  const writer = account('writer');
  const users = (warehouseProof ? [reader, denied, writer] : [reader, denied]).map(user =>
    "('" + user.username + "', '" + user.username.toUpperCase() + "', '" + user.username + "', 'site', '" +
    user.hash + "', '" + user.salt + "', SYSUTCDATETIME(), 1, 1)").join(',\n');
  if (!sql(database, [
    'INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash, PasswordSalt, InsertDate, InsertUserId, IsActive) VALUES ' + users + ';',
    "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) SELECT UserId, 'Warehouse:Read', 1 FROM dbo.Users WHERE Username = '" + reader.username + "';",
    ...(warehouseProof ? [
      "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) SELECT UserId, permission.Name, 1 FROM dbo.Users CROSS JOIN (VALUES ('Warehouse:Read'), ('Warehouse:Create'), ('Warehouse:Update'), ('Warehouse:Delete')) permission(Name) WHERE Username = '" + writer.username + "';"
    ] : []),
    "INSERT dbo.Warehouses (WarehouseId, Code, Name, Note) VALUES ('00000000-0000-4000-8000-000000000001', 'SAPI-DEMO', 'Synthetic Warehouse', 'Synthetic note');",
  ].join('\n'))) throw new Error();

  stage = 'start Kestrel HTTPS';
  host = startHost();
  const authority = await authorityOf(host);

  stage = 'run web and .NET probes';
  const driver = spawn(process.execPath, [resolve(warehouseProof ?
    'clients/web-probe/prove-warehouse.mjs' : 'clients/web-probe/prove.mjs')], {
    cwd: resolve('clients/web-probe'),
    windowsHide: true,
    stdio: ['inherit', 'inherit', 'inherit', 'ipc'],
    env: {
      ...process.env,
      SAPI_PROBE_AUTHORITY: authority,
      SAPI_PROBE_READER_USER: reader.username,
      SAPI_PROBE_READER_PASSWORD: reader.password,
      SAPI_PROBE_DENIED_USER: denied.username,
      SAPI_PROBE_DENIED_PASSWORD: denied.password,
      ...(warehouseProof ? {
        SAPI_PROBE_WRITER_USER: writer.username,
        SAPI_PROBE_WRITER_PASSWORD: writer.password,
      } : {}),
    },
  });
  let authorityChange;
  async function restartAuthority() {
    try {
      await stopHost(host);
      host = startHost(new URL(authority).port);
      if (await authorityOf(host) !== authority) throw new Error();
      if (driver.connected) driver.send('authority restarted');
    } catch {
      if (driver.connected) driver.send('authority restart failed');
    }
  }
  driver.once('message', message => {
    if (message === 'restart authority' && !warehouseProof) authorityChange = restartAuthority();
    if (message === 'stop authority' && warehouseProof) authorityChange = stopHost(host).then(() => {
      if (driver.connected) driver.send('authority stopped');
    });
  });
  const [exitCode] = await once(driver, 'exit');
  await authorityChange;
  if (exitCode !== 0) throw new Error();

  if (warehouseProof) {
    stage = 'verify committed Warehouse write with dropped response';
    if (!sql(database, `
      IF 1 <> (SELECT COUNT(*) FROM dbo.Warehouses
        JOIN dbo.Users ON dbo.Warehouses.ReadOwnerUserId = dbo.Users.UserId
        WHERE Code = 'SAPI-WEB-LOST' AND Username = 'sapi-client-writer')
        THROW 50003, 'Expected exactly one committed Warehouse write.', 1;
      IF 1 <> (SELECT COUNT(*) FROM dbo.Warehouses
        JOIN dbo.Users ON dbo.Warehouses.ReadOwnerUserId = dbo.Users.UserId
        WHERE Code = 'SAPI-WEB-408' AND Username = 'sapi-client-writer')
        THROW 50007, 'Expected exactly one committed Warehouse write before HTTP 408.', 1;
      IF EXISTS (SELECT 1 FROM dbo.Warehouses WHERE Code IN
        ('SAPI-WEB-CHECK', 'SAPI-NET-CHECK', 'SAPI-READER-DENIED', 'SAPI-WEB-LOST-EDIT', 'SAPI-WEB-408-EDIT'))
        THROW 50004, 'Expected the CRUD rows to be deleted and the denied and edited draft codes to be absent.', 1;
      IF 3 <> (SELECT COUNT(*) FROM auth.TokenFamilies AS family
        JOIN dbo.Users AS account ON family.Subject = CONVERT(nvarchar(16), account.UserId)
        WHERE account.Username = 'sapi-client-writer' AND family.ClientId = 'sapi-web-probe'
          AND family.RefreshGeneration = 1)
        THROW 50005, 'Expected exactly one committed rotation per exercised web family.', 1;
      IF NOT EXISTS (SELECT 1 FROM auth.TokenFamilies AS family
        JOIN dbo.Users AS account ON family.Subject = CONVERT(nvarchar(16), account.UserId)
        WHERE account.Username = 'sapi-client-writer' AND family.ClientId = 'sapi-dotnet-probe'
          AND family.RefreshGeneration = 2 AND family.RevokedAt IS NOT NULL)
        THROW 50006, 'Expected native explicit refresh and vault resume on the same family, then revocation.', 1;
    `)) throw new Error();
    console.log('SQL confirmed one commit for each ambiguous Create, both CRUD rows deleted, and no row for the denied or edited draft code');
    console.log('SQL confirmed one committed rotation in each of three web families, including the family with a dropped response');
    console.log('SQL confirmed the native family rotated once in each process and was revoked');
  } else {
    stage = 'verify committed refresh after lost response';
    if (!sql(database, `
      DECLARE @refreshType nvarchar(150) = 'urn:ietf:params:oauth:token-type:refresh_token';
      IF NOT EXISTS (
        SELECT 1 FROM auth.TokenFamilies AS family
        JOIN dbo.Users AS account ON family.Subject = CONVERT(nvarchar(16), account.UserId)
        WHERE account.Username = 'sapi-client-reader' AND family.ClientId = 'sapi-web-probe'
          AND family.RefreshGeneration = 2 AND family.RevokedAt IS NULL
          AND 2 = (SELECT COUNT(*) FROM auth.OpenIddictTokens AS token
            WHERE token.AuthorizationId = family.AuthorizationId AND token.Type = @refreshType
              AND token.Status = 'redeemed' AND token.RedemptionDate IS NOT NULL)
          AND 1 = (SELECT COUNT(*) FROM auth.OpenIddictTokens AS token
            WHERE token.AuthorizationId = family.AuthorizationId AND token.Type = @refreshType
              AND token.Status = 'valid')
      ) THROW 50001, 'Expected two redeemed refresh entries and a valid successor in the original family.', 1;
      IF NOT EXISTS (
        SELECT 1 FROM auth.TokenFamilies AS family
        JOIN dbo.Users AS account ON family.Subject = CONVERT(nvarchar(16), account.UserId)
        WHERE account.Username = 'sapi-client-reader' AND family.ClientId = 'sapi-dotnet-probe'
          AND family.RefreshGeneration = 1 AND family.RevokedAt IS NULL
          AND 1 = (SELECT COUNT(*) FROM auth.OpenIddictTokens AS token
            WHERE token.AuthorizationId = family.AuthorizationId AND token.Type = @refreshType
              AND token.Status = 'redeemed' AND token.RedemptionDate IS NOT NULL)
      ) THROW 50002, 'Expected one redeemed refresh entry for the .NET reader.', 1;
    `)) throw new Error();
    console.log('SQL confirmed the lost response followed a committed rotation and the original family stayed unrevoked');
    console.log('SQL confirmed the .NET reader committed exactly one refresh across its concurrent callers');
  }
} catch {
  console.error('Client proof failed at: ' + stage);
  process.exitCode = 1;
} finally {
  await stopHost(host);
  if (databaseCreated && !sql('master', 'ALTER DATABASE [' + database +
      '] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [' + database + '];')) {
    console.error('Could not drop the synthetic database ' + database);
    process.exitCode = 1;
  }
}
