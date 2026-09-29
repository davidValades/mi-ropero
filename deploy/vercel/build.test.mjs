import assert from 'node:assert/strict';
import test from 'node:test';
import { createBuildOutputConfig } from './build.mjs';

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
