import assert from 'node:assert/strict';
import test from 'node:test';

let moduleId = 0;
const nativeFetch = globalThis.fetch;
const nativeCreate = URL.createObjectURL;
const nativeRevoke = URL.revokeObjectURL;
const essentialName = 'mi-ropero-media-essential-v1';
const demandName = 'mi-ropero-media-on-demand-v1';
const tick = () => new Promise(resolve => setImmediate(resolve));
function deferred() {
    let resolve;
    const promise = new Promise(done => { resolve = done; });
    return { promise, resolve };
}

async function fixture(t) {
    const stores = new Map();
    const created = [], revoked = [], requests = [];
    const state = { fetch: async () => new Response('photo'), blobFailure: false };
    globalThis.self = { location: { origin: 'https://wardrobe.test' } };
    globalThis.caches = {
        async open(name) {
            if (!stores.has(name)) stores.set(name, new Map());
            const data = stores.get(name);
            return {
                async match(url) {
                    const result = data.get(url)?.clone();
                    if (result && state.blobFailure) {
                        state.blobFailure = false;
                        result.blob = async () => { throw new Error('blob read failed'); };
                    }
                    return result;
                },
                async put(url, response) { data.set(url, response.clone()); }
            };
        },
        async delete(name) { return stores.delete(name); }
    };
    globalThis.fetch = async (url, options) => {
        requests.push({ url, options });
        return state.fetch(url);
    };
    URL.createObjectURL = blob => { const url = nativeCreate(blob); created.push(url); return url; };
    URL.revokeObjectURL = url => { revoked.push(url); nativeRevoke(url); };
    t.after(() => {
        for (const url of created) nativeRevoke(url);
        globalThis.fetch = nativeFetch;
        URL.createObjectURL = nativeCreate;
        URL.revokeObjectURL = nativeRevoke;
        delete globalThis.caches;
        delete globalThis.self;
    });
    const module = await import(new URL(`../../src/Wardrobe.Web/wwwroot/js/media-cache.js?case=${++moduleId}`, import.meta.url));
    const cached = (name, sha) => stores.get(name)?.has(`https://wardrobe.test/api/media/${sha}`) ?? false;
    return { module, state, created, revoked, requests, cached };
}

test('ConcurrentRequestsFetchOnceAndPromoteEssentialDemand', async t => {
    const f = await fixture(t);
    const response = deferred();
    f.state.fetch = () => response.promise;
    const first = f.module.ensure('same', false);
    const second = f.module.ensure('same', true);
    await tick();
    response.resolve(new Response('shared-photo'));
    assert.equal((await first).isAvailable, true);
    assert.equal((await second).isAvailable, true);
    assert.equal(f.requests.length, 1, 'one download for concurrent demands');
    assert.equal(f.cached(essentialName, 'same'), true);
    await f.module.clearOnDemand();
    assert.equal(await f.module.contains('same'), true);
});

test('SharedObjectUrlSurvivesOneReleaseAndIsRevokedAfterTheLast', async t => {
    const f = await fixture(t);
    await f.module.ensure('shared', true);
    const [first, second] = await Promise.all([
        f.module.getCachedObjectUrl('shared'), f.module.getCachedObjectUrl('shared')
    ]);
    assert.equal(first, second, 'consumers share one blob URL');
    assert.equal(f.created.length, 1);
    f.module.releaseObjectUrl(first);
    assert.equal(await (await nativeFetch(second)).text(), 'photo');
    assert.equal(f.revoked.length, 0);
    f.module.releaseObjectUrl(second);
    assert.deepEqual(f.revoked, [first]);
    await assert.rejects(nativeFetch(first));
    const next = await f.module.getCachedObjectUrl('shared');
    assert.notEqual(next, first, 'a later consumer reads the retained offline cache');
    f.module.releaseObjectUrl(next);
    assert.equal(f.requests.length, 1);
});

test('NetworkFailureCanRetryWithoutPoisoningOtherImages', async t => {
    const f = await fixture(t);
    f.state.fetch = async () => new Response('', { status: 401 });
    assert.equal((await f.module.ensure('retry', true)).isAvailable, false);
    f.state.fetch = async () => { throw new Error('offline'); };
    await assert.rejects(f.module.ensure('retry', true), /offline/);
    f.state.fetch = async () => new Response('recovered');
    assert.equal((await f.module.ensure('retry', true)).isDownloadedNow, true);
    assert.equal((await f.module.ensure('other', true)).isAvailable, true);
    assert.equal(f.requests.length, 4);
});

test('FailedObjectUrlReadCanRetry', async t => {
    const f = await fixture(t);
    await f.module.ensure('blob-retry', true);
    f.state.blobFailure = true;
    await assert.rejects(f.module.getCachedObjectUrl('blob-retry'), /blob read failed/);
    const url = await f.module.getCachedObjectUrl('blob-retry');
    assert.equal(await (await nativeFetch(url)).text(), 'photo');
    f.module.releaseObjectUrl(url);
    assert.deepEqual(f.revoked, [url]);
});

test('ClearingOnDemandKeepsAnInUseUrlButReleasesItsMemoryLater', async t => {
    const f = await fixture(t);
    await f.module.ensure('detail', false);
    const url = await f.module.getCachedObjectUrl('detail');
    await f.module.clearOnDemand();
    assert.equal(await f.module.contains('detail'), false);
    assert.equal(await (await nativeFetch(url)).text(), 'photo');
    f.module.releaseObjectUrl(url);
    assert.deepEqual(f.revoked, [url]);
    assert.equal(await f.module.getCachedObjectUrl('detail'), null);
});

test('CachedOnDemandAssetCanBePromotedWithoutAnotherDownload', async t => {
    const f = await fixture(t);
    await f.module.ensure('promote', false);
    const result = await f.module.ensure('promote', true);
    assert.equal(result.isDownloadedNow, false);
    assert.equal(f.requests.length, 1);
    await f.module.clearOnDemand();
    assert.equal(await f.module.contains('promote'), true);
});
