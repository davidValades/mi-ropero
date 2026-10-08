import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';
import test from 'node:test';

test('foreground return refreshes each open editor and disposal removes only its watcher', async () => {
  const window = new EventTarget();
  const document = new EventTarget();
  document.hidden = false;
  const intervals = new Map();
  let next = 0;
  vm.runInNewContext(await readFile(new URL('../../src/Wardrobe.Web/wwwroot/js/ui.js', import.meta.url), 'utf8'), {
    window, document,
    setInterval: callback => { intervals.set(++next, callback); return next; },
    clearInterval: id => intervals.delete(id),
  });
  const calls = [];
  const reference = id => ({ invokeMethodAsync: async method => { calls.push(`${id}:${method}`); } });
  window.wardrobeUi.watchOutfitAvailability('one', reference('one'));
  window.wardrobeUi.watchOutfitAvailability('two', reference('two'));
  window.dispatchEvent(new Event('focus'));
  assert.deepEqual(calls, ['one:RefreshOutfitAvailability', 'two:RefreshOutfitAvailability']);
  calls.length = 0;
  document.hidden = true;
  document.dispatchEvent(new Event('visibilitychange'));
  assert.deepEqual(calls, []);
  window.wardrobeUi.releaseOutfitAvailability('one');
  document.hidden = false;
  document.dispatchEvent(new Event('visibilitychange'));
  assert.deepEqual(calls, ['two:RefreshOutfitAvailability']);
  window.wardrobeUi.releaseOutfitAvailability('two');
  assert.equal(intervals.size, 0);
  calls.length = 0;
  window.dispatchEvent(new Event('focus'));
  assert.deepEqual(calls, []);
});
