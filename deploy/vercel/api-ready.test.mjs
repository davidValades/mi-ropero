import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import test from 'node:test';
import { waitForLaundryApi } from './api-ready.mjs';

async function withHealth(responses, action) {
  let requests = 0;
  const server = createServer((request, response) => {
    const fixture = responses[Math.min(requests++, responses.length - 1)];
    response.writeHead(fixture.status ?? 200, { 'content-type': 'application/json' });
    response.end(JSON.stringify(fixture.body));
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  try {
    await action(`http://127.0.0.1:${server.address().port}/health`, () => requests);
  } finally {
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
  }
}

test('allows publishing only after health advertises the selective laundry protocol', async () => {
  await withHealth([{ body: { status: 'ok', outfitLaundryProtocol: 2 } }], async url => {
    await waitForLaundryApi(url, { attempts: 1, delayMs: 0 });
  });
});

test('waits through old API and cold-start failure until compatible API arrives', async () => {
  await withHealth([
    { status: 503, body: { status: 'unavailable' } },
    { body: { status: 'ok', wearUndoProtocol: 1 } },
    { body: { status: 'ok', outfitLaundryProtocol: 1 } },
    { body: { status: 'ok', outfitLaundryProtocol: 2 } },
  ], async (url, requests) => {
    await waitForLaundryApi(url, { attempts: 4, delayMs: 0 });
    assert.equal(requests(), 4);
  });
});

test('fails closed when server never exposes the required capability', async () => {
  await withHealth([{ body: { status: 'ok', outfitLaundryProtocol: 0 } }], async (url, requests) => {
    await assert.rejects(waitForLaundryApi(url, { attempts: 2, delayMs: 0 }), /not ready/);
    assert.equal(requests(), 2);
  });
});

test('does not accept an error response or a string protocol as compatibility', async () => {
  await withHealth([
    { status: 500, body: { status: 'ok', outfitLaundryProtocol: 2 } },
    { body: { status: 'ok', outfitLaundryProtocol: '2' } },
  ], async url => {
    await assert.rejects(waitForLaundryApi(url, { attempts: 2, delayMs: 0 }), /not ready/);
  });
});
