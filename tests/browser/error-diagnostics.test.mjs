import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';
import test from 'node:test';

async function load() {
  const output = { textContent: '' };
  const calls = [];
  const events = new Map();
  const sideEffects = [];
  const forbidden = () => { sideEffects.push('attempt'); throw new Error('Diagnostics must not transmit or persist data'); };
  const context = {
    document: { getElementById: id => id === 'error-diagnostic-text' ? output : null },
    window: { addEventListener: (name, handler) => events.set(name, handler) },
    location: { pathname: '/armario', search: '?token=route-secret' },
    console: { error: (...args) => calls.push(args) },
    URL, Date, fetch: forbidden, localStorage: { setItem: forbidden }, sessionStorage: { setItem: forbidden },
    navigator: { sendBeacon: forbidden }, indexedDB: { open: forbidden },
  };
  await vm.runInNewContext(await readFile(new URL('../../src/Wardrobe.Web/wwwroot/js/error-diagnostics.js', import.meta.url), 'utf8'), context);
  return { output, calls, events, context, sideEffects };
}

test('renderer errors remain local and preserve original console arguments', async () => {
  const { output, calls, context, sideEffects } = await load();
  const error = 'crit: Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer: element.closest failed';
  context.console.error(error);
  assert.deepEqual(calls, [[error]]);
  assert.match(output.textContent, /element.closest failed/);
  assert.match(output.textContent, /Ruta: \/armario/);
  assert.doesNotMatch(output.textContent, /route-secret/);
  assert.deepEqual(sideEffects, []);
});

test('browser errors and promise failures show bounded text with URL credentials removed', async () => {
  const { output, events, sideEffects } = await load();
  events.get('error')({ error: new Error('Failed https://user:password@example.com/file.js?token=secret#key') });
  assert.match(output.textContent, /example.com\/file.js/);
  assert.doesNotMatch(output.textContent, /password|token=secret|#key/);
  events.get('unhandledrejection')({ reason: '<script>alert(1)</script>' + 'x'.repeat(20_000) });
  assert.match(output.textContent, /<script>alert\(1\)<\/script>/);
  assert.ok(output.textContent.length <= 6_000);
  assert.deepEqual(sideEffects, []);
});

test('history is bounded and a new page load starts without previous diagnostics', async () => {
  const { output, context } = await load();
  for (let i = 0; i < 10; i++) context.console.error(`Microsoft.AspNetCore.Components.WebAssembly.Rendering.WebAssemblyRenderer: renderer-error-${i}`);
  assert.doesNotMatch(output.textContent, /renderer-error-0/);
  assert.match(output.textContent, /renderer-error-9/);
  const fresh = await load();
  assert.doesNotMatch(fresh.output.textContent, /renderer-error/);
});

test('unrelated console errors are forwarded without entering the diagnostic', async () => {
  const { output, context, calls } = await load();
  context.console.error('crit: unrelated background service JSException');
  assert.equal(calls.length, 1);
  assert.equal(output.textContent, '');
});

test('each recorded error reports the route at the time of failure', async () => {
  const { output, context, events } = await load();
  context.location.pathname = '/outfits';
  events.get('error')({ message: 'Failed after navigation' });
  assert.match(output.textContent, /Ruta: \/outfits/);
  assert.doesNotMatch(output.textContent, /Ruta: \/armario/);
});
