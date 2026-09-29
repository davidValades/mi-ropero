import assert from 'node:assert/strict';
import { mkdtemp, mkdir, readFile, readdir, rm, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { createBuildOutputConfig, packageStaticOutput } from './build.mjs';

test('routes API requests to the configured origin without caching', () => {
  const config = createBuildOutputConfig('https://wardrobe-api.onrender.com');

  assert.deepEqual(config.routes[0], {
    src: '^/api/(.*)$',
    dest: 'https://wardrobe-api.onrender.com/api/$1',
    headers: { 'cache-control': 'no-store' },
    transforms: [
      {
        type: 'request.headers',
        op: 'set',
        target: { key: 'x-vercel-enable-rewrite-caching' },
        args: '0',
      },
    ],
  });
});

test('routes health checks to the API before static and SPA handling', () => {
  const config = createBuildOutputConfig('https://wardrobe-api.onrender.com');

  assert.deepEqual(config.routes[1], {
    src: '^/health$',
    dest: 'https://wardrobe-api.onrender.com/health',
    headers: { 'cache-control': 'no-store' },
    transforms: [
      {
        type: 'request.headers',
        op: 'set',
        target: { key: 'x-vercel-enable-rewrite-caching' },
        args: '0',
      },
    ],
  });
  assert.deepEqual(config.routes[2], { handle: 'filesystem' });
  assert.deepEqual(config.routes[3], { src: '^/(.*)$', dest: '/index.html' });
});

test('rejects API origins that could redirect routes outside an HTTPS origin', () => {
  for (const invalidOrigin of [
    'http://wardrobe-api.onrender.com',
    'https://wardrobe-api.onrender.com/api',
    'https://user:password@wardrobe-api.onrender.com',
    'https://wardrobe-api.onrender.com?forward=elsewhere',
  ]) {
    assert.throws(() => createBuildOutputConfig(invalidOrigin), TypeError, invalidOrigin);
  }
});

test('packages only published wwwroot and leaves server files and secrets out of public output', async () => {
  const temporaryRoot = await mkdtemp(path.join(os.tmpdir(), 'wardrobe-vercel-package-test-'));
  const publishRoot = path.join(temporaryRoot, 'publish');
  const staticSource = path.join(publishRoot, 'wwwroot');
  const outputRoot = path.join(temporaryRoot, 'output');
  const privateMarker = 'private-server-value-do-not-publish';

  try {
    await mkdir(staticSource, { recursive: true });
    await writeFile(path.join(staticSource, 'index.html'), '<main>Wardrobe</main>');
    await writeFile(path.join(publishRoot, 'Wardrobe.Api.dll'), privateMarker);
    await writeFile(path.join(publishRoot, 'appsettings.Production.json'), privateMarker);

    await packageStaticOutput(staticSource, outputRoot, 'https://wardrobe-api.onrender.com');

    const publicDirectory = path.join(outputRoot, 'static');
    assert.deepEqual(await readdir(publicDirectory), ['index.html']);
    assert.equal(await readFile(path.join(publicDirectory, 'index.html'), 'utf8'), '<main>Wardrobe</main>');
    const emittedConfig = await readFile(path.join(outputRoot, 'config.json'), 'utf8');
    assert.match(emittedConfig, /https:\/\/wardrobe-api\.onrender\.com/);
    assert.doesNotMatch(emittedConfig, new RegExp(privateMarker));
  } finally {
    await rm(temporaryRoot, { recursive: true, force: true });
  }
});
