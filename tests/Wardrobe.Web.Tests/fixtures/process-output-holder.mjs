import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';

if (process.argv[2] === 'hold-output') {
  console.log('Owned descendant keeps the inherited output handles open.');
  setTimeout(() => {}, 60_000);
} else {
  const child = spawn(process.execPath, [fileURLToPath(import.meta.url), 'hold-output'], {
    stdio: ['ignore', 'inherit', 'inherit'],
    detached: true,
    windowsHide: true
  });
  child.once('spawn', () => {
    console.log(`CHILD:${child.pid}`);
    child.unref();
  });
  child.once('error', error => {
    console.error(error);
    process.exitCode = 1;
  });
}
