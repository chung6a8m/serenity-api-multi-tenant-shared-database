import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { fileURLToPath } from 'node:url';

if (!process.argv[2]) throw new Error('Pass the directory of playwright-core 1.57.0.');
const runner = fileURLToPath(new URL('./managed-client-host-proof.mjs', import.meta.url));
const child = spawn(process.execPath, [runner, process.argv[2], '--sdk'], { stdio: 'inherit', windowsHide: true });
const [code] = await once(child, 'exit');
process.exitCode = code ?? 1;
