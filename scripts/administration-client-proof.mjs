import { spawn, spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { once } from 'node:events';
import { cp, mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

if (!process.argv[2]) throw new Error('Pass the directory of playwright-core 1.57.0.');
const root = fileURLToPath(new URL('..', import.meta.url));
const scratch = await mkdtemp(join(tmpdir(), 'sapi-consumers-'));
const packages = join(scratch, 'packages');
const web = join(scratch, 'typescript');
const net = join(scratch, 'dotnet');
const npmCli = process.env.npm_execpath ?? join(dirname(process.execPath), 'node_modules/npm/bin/npm-cli.js');
const version = JSON.parse(await readFile(join(root, 'clients/typescript-sdk/package.json'), 'utf8')).version;
const baseline = 'd6777f65fff3ae0509e074bcf70928e5affda572';

function run(name, command, arguments_) {
  const outcome = spawnSync(command, arguments_, { cwd: root, stdio: 'inherit', windowsHide: true });
  if (outcome.status !== 0) throw new Error(name + ' failed with exit ' + (outcome.status ?? outcome.error?.code));
}

try {
  await mkdir(packages);
  await cp(join(root, 'clients/administration-examples/typescript'), web, { recursive: true });
  await cp(join(root, 'clients/administration-examples/dotnet'), net, { recursive: true });
  await writeFile(join(web, 'package.json'), '{"name":"sapi-typescript-consumer","private":true,"type":"module"}\n');
  run('TypeScript SDK build', process.execPath, [npmCli, '--prefix', 'clients/typescript-sdk', 'run', 'build']);
  run('npm pack', process.execPath, [npmCli, 'pack', './clients/typescript-sdk', '--pack-destination', packages]);
  run('dotnet pack', 'dotnet', ['pack', 'clients/dotnet-sdk/SerenityApi.Sdk.csproj', '--no-restore', '-o', packages]);
  for (const filename of ['serenity-api-sdk-' + version + '.tgz', 'SerenityApi.Sdk.' + version + '.nupkg']) {
    const digest = createHash('sha256').update(await readFile(join(packages, filename))).digest('hex');
    console.log(filename + ' SHA256 ' + digest);
  }
  run('npm install from local archive', process.execPath, [npmCli, '--prefix', web, 'install', '--offline',
    '--ignore-scripts', '--no-package-lock', join(packages, 'serenity-api-sdk-' + version + '.tgz')]);
  run('TypeScript consumer compile', process.execPath, [join(root, 'clients/typescript-sdk/node_modules/typescript/bin/tsc'),
    '--target', 'es2023', '--module', 'nodenext', '--moduleResolution', 'nodenext', '--strict',
    '--outDir', join(web, 'dist'), join(web, 'consumer.mts')]);
  const csproj = join(net, 'AdministrationConsumer.csproj');
  run('NuGet restore from local archive', 'dotnet', ['restore', csproj, '--source', packages,
    '--packages', join(net, 'restored-packages')]);
  run('.NET consumer compile', 'dotnet', ['build', csproj, '--no-restore', '-o', join(net, 'dist')]);

  const baseArchive = join(scratch, 'baseline.zip');
  const baseSource = join(scratch, 'baseline-source');
  const basePublish = join(scratch, 'baseline-publish');
  await mkdir(baseSource);
  run('archive the pinned baseline', 'git', ['archive', '--format=zip', '--output', baseArchive, baseline]);
  run('expand the baseline source archive', 'tar', ['-xf', baseArchive, '-C', baseSource]);
  const baselineHost = join(baseSource, 'src', 'SerenityApi.Web', 'SerenityApi.Web.csproj');
  run('locked restore of baseline host', 'dotnet', ['restore', baselineHost, '--locked-mode']);
  run('publish the baseline host locally', 'dotnet', ['publish', baselineHost, '--no-restore', '-o', basePublish]);

  const runner = join(root, 'scripts/managed-client-host-proof.mjs');
  const child = spawn(process.execPath, [runner, resolve(process.argv[2]), '--packed-consumers'], {
    cwd: root, env: {
      ...process.env, SAPI_PACKED_CONSUMER_ROOT: scratch,
      SAPI_PACKED_BASELINE_HOST: join(basePublish, 'SerenityApi.Web.dll'),
    },
    windowsHide: true, stdio: 'inherit',
  });
  const [code] = await once(child, 'exit');
  if (code !== 0) throw new Error('Packaged consumer journey failed.');
} finally {
  await rm(scratch, { recursive: true, force: true });
}
