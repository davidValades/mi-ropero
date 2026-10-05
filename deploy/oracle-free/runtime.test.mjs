import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import test from 'node:test';

const execute = promisify(execFile);
const repository = fileURLToPath(new URL('../../', import.meta.url));
const docker = async (...args) => {
  const { stdout, stderr } = await execute('docker', args, {
    cwd: repository,
    timeout: 900_000,
    maxBuffer: 16 * 1024 * 1024,
  });
  return (args[0] === 'logs' ? stdout + stderr : stdout).trim();
};
const pause = milliseconds => new Promise(resolve => setTimeout(resolve, milliseconds));

test('production container starts with Madrid calendar and preserves winter and summer offsets', { timeout: 1_000_000 }, async t => {
  const name = `wardrobe-runtime-smoke-${randomUUID()}`;
  const image = `${name}:test`;
  let container;
  try {
    await docker('build', '--file', 'deploy/oracle-free/Dockerfile', '--tag', image, '.');
    t.diagnostic('Built the real production Dockerfile');
    container = await docker('run', '--detach', '--name', name,
      '--publish', '127.0.0.1::8080',
      '--env', 'Wardrobe__TimeZoneId=Europe/Madrid',
      '--env', 'Database__Provider=Sqlite',
      '--env', 'Database__ApplyMigrationsOnStart=false',
      '--env', 'ConnectionStrings__Wardrobe=Data Source=/tmp/wardrobe-runtime-smoke.db',
      '--env', 'Storage__Provider=FileSystem',
      '--env', 'Storage__RootPath=/var/lib/wardrobe/photos',
      image);
    const binding = await docker('port', container, '8080/tcp');
    assert.match(binding, /^127\.0\.0\.1:\d+$/);
    let healthy = false;
    for (let attempt = 0; attempt < 60; attempt++) {
      if (await docker('inspect', '--format', '{{.State.Running}}', container) !== 'true') break;
      try {
        const response = await fetch(`http://${binding}/health`, { signal: AbortSignal.timeout(1_000) });
        if (response.ok && (await response.json()).status === 'ok') {
          healthy = true;
          break;
        }
      } catch { /* Startup may still be binding the port. */ }
      await pause(500);
    }
    assert.ok(healthy, `Production API did not become healthy:\n${(await docker('logs', container)).slice(-6_000)}`);

    // Literal UTC instants in January and July 2026; Madrid must not fall back to UTC or a fixed offset.
    const offsets = await docker('run', '--rm', '--entrypoint', 'sh', image, '-c',
      'TZ=Europe/Madrid date -d @1767225600 "+%Y-%m-%d %H:%M %z"; TZ=Europe/Madrid date -d @1782864000 "+%Y-%m-%d %H:%M %z"');
    assert.deepEqual(offsets.split(/\r?\n/), ['2026-01-01 01:00 +0100', '2026-07-01 02:00 +0200']);
  } finally {
    if (container) await docker('rm', '--force', container);
    await docker('image', 'rm', image).catch(() => {});
  }
});
