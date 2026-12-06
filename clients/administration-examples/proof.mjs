import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { randomBytes, X509Certificate } from 'node:crypto';
import { once } from 'node:events';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { getCACertificates } from 'node:tls';
import { writeFile } from 'node:fs/promises';

export async function verifyPackedConsumers({ root, authority, adminTokens, authorizeSubject, committedCounts }) {
  const trusted = spawnSync('dotnet', ['dev-certs', 'https', '--check', '--trust'], {
    encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], windowsHide: true,
  });
  const thumbprint = trusted.stdout?.match(/\b[0-9a-f]{40}\b/i)?.[0].toUpperCase();
  const certificate = getCACertificates('system').find(pem =>
    new X509Certificate(pem).fingerprint.replaceAll(':', '') === thumbprint);
  if (trusted.status !== 0 || !certificate) throw new Error('The trusted development certificate was not found.');
  const certificatePath = join(root, 'development-public.pem');
  await writeFile(certificatePath, certificate);
  const cases = [
    ['typescript', process.execPath, join(root, 'typescript', 'dist', 'consumer.mjs')],
    ['dotnet', 'dotnet', join(root, 'dotnet', 'dist', 'AdministrationConsumer.dll')],
  ];
  const cleanEnvironment = Object.fromEntries(Object.entries(process.env)
    .filter(([key]) => !/^(Authentication__|ConnectionStrings__|SAPI_SQL_TEST_CONNECTION$|SAPI_CONSUMER_)/i.test(key)));

  for (const [kind, executable, source] of cases) {
    const username = 'packed-' + kind + '-' + randomBytes(6).toString('hex');
    const password = randomBytes(32).toString('base64url');
    const child = spawn(executable, [source], {
      env: {
        ...cleanEnvironment,
        NODE_EXTRA_CA_CERTS: certificatePath,
        SAPI_CONSUMER_AUTHORITY: authority,
        SAPI_CONSUMER_ADMIN_BEARER: adminTokens[kind],
        SAPI_CONSUMER_USERNAME: username,
        SAPI_CONSUMER_PASSWORD: password,
      },
      windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'],
    });
    const exited = once(child, 'exit');
    const output = createInterface(child.stdout);
    let safeFailure = '';
    child.stderr.setEncoding('utf8').on('data', text => {
      // Consumer diagnostics contain only a named proof stage and typed status.
      const line = text.trim();
      if (/^(?:\.NET|TypeScript) consumer failed at [A-Za-z0-9. -]{1,120}$/.test(line))
        safeFailure = line;
    });
    const timer = setTimeout(() => child.kill(), 90_000);
    try {
      let userId;
      let pass = false;
      for await (const line of output) {
        const match = /^TARGET ([1-9][0-9]*)$/.exec(line);
        if (match && userId === undefined) {
          userId = Number(match[1]);
          assert.equal(Number.isSafeInteger(userId) && userId <= 2147483647, true);
          child.stdin.end((await authorizeSubject(kind, username, password)) + '\n');
        } else if (line === 'PASS') {
          pass = true;
        }
      }
      const [code] = await exited;
      if (code !== 0 || !pass || userId === undefined) {
        if (safeFailure) console.error(safeFailure);
        throw new Error(kind + ' packed SDK journey failed.');
      }
      const counts = committedCounts(userId);
      assert.deepEqual(counts, { UserUpdate: 1, UserRoleUpdate: 2, UserSetPassword: kind === 'typescript' ? 1 : 0 });
      console.log(kind === 'typescript'
        ? 'Packed TypeScript consumer passed both lookups, Permission Tree, role association and three SQL-committed lost acknowledgements.'
        : 'Packed .NET consumer passed both lookups, Permission Tree, role association, profile, CRUD, grants, deny, inherit and revoke.');
    } finally {
      clearTimeout(timer);
      output.close();
      if (child.exitCode === null && child.signalCode === null) child.kill();
      await exited.catch(() => {});
    }
  }
}
