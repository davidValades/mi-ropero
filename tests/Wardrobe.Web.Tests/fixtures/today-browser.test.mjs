import { test } from 'node:test';
import assert from 'node:assert/strict';
import { getPosition, localDateInZone, isOnline } from '../../../src/Wardrobe.Web/wwwroot/js/today-browser.js';

test('RoundsBeforeReturning excludes precise and ancillary GPS fields', async () => {
  Object.defineProperty(globalThis, 'navigator', { configurable: true, value: { onLine: true, geolocation: {
    getCurrentPosition(ok, fail, options) {
      assert.equal(options.enableHighAccuracy, false); assert.equal(options.maximumAge, 0);
      ok({ coords: { latitude: 40.416775, longitude: -3.70379, accuracy: 7, altitude: 640, speed: 1 } });
    }
  } } });
  assert.deepEqual(await getPosition(), { cell: { latitude: 40.4, longitude: -3.7 }, problem: null });
  assert.equal(isOnline(), true);
});
test('DateUsesProviderZone and invalid zone is unknown', () => {
  assert.equal(localDateInZone('America/Los_Angeles', '2026-10-05T00:30:00Z'), '2026-10-04');
  assert.equal(localDateInZone('bad/zone', '2026-10-05T00:30:00Z'), null);
  assert.equal(localDateInZone('Europe/Madrid', '2026-10-25T01:30:00Z'), '2026-10-25');
});
test('denied unavailable timeout and unsupported are distinct', async () => {
  for (const [code, problem] of [[1, 0], [2, 2], [3, 1]]) {
    Object.defineProperty(globalThis, 'navigator', { configurable: true, value: { geolocation: { getCurrentPosition(ok, fail) { fail({ code }); } } } });
    assert.deepEqual(await getPosition(), { cell: null, problem });
  }
  Object.defineProperty(globalThis, 'navigator', { configurable: true, value: {} });
  assert.deepEqual(await getPosition(), { cell: null, problem: 3 });
});
