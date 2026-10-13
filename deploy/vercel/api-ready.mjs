import { setTimeout as delay } from 'node:timers/promises';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { createBuildOutputConfig } from './build.mjs';

export async function waitForLaundryApi(healthUrl, options = {}) {
  const { attempts = 90, delayMs = 10000 } = options;
  for (let attempt = 0; attempt < attempts; attempt++) {
    try {
      const response = await fetch(healthUrl, {
        redirect: 'error', cache: 'no-store', signal: AbortSignal.timeout(10000),
      });
      if (response.ok) {
        const health = await response.json();
        // Protocol 2 adds per-garment automatic-laundry eligibility.  Publishing
        // a client that emits that marker against protocol 1 would silently put
        // non-washable garments into laundry, so this release must fail closed.
        if (health.status === 'ok'
          && Number.isInteger(health.outfitLaundryProtocol)
          && health.outfitLaundryProtocol >= 2) return;
      } else {
        await response.body?.cancel();
      }
    } catch {
      // Cold starts and transient failures must not authorize publishing.
    }
    if (attempt + 1 < attempts) await delay(delayMs);
  }
  throw new Error('Compatible laundry API is not ready.');
}

if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
  try {
    const origin = process.env.WARDROBE_API_ORIGIN ?? '';
    createBuildOutputConfig(origin); // Same strict HTTPS origin validation as packaging.
    await waitForLaundryApi(new URL('/health', origin));
    console.log('Compatible laundry API verified; frontend publishing may proceed.');
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
