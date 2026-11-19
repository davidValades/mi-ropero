self.importScripts('./service-worker-assets.js');
self.importScripts('./js/today-push-worker.js');

const shellCachePrefix = 'mi-ropero-shell-';
const shellCacheName = `${shellCachePrefix}${self.assetsManifest.version}`;
const shellAsset = /\.(?:html|css|js|json|wasm|dll|pdb|dat|woff2?)$/i;
const excludedAsset = /^(?:service-worker\.js|service-worker\.published\.js)$/i;
const assetsToCache = self.assetsManifest.assets
    .filter(asset => shellAsset.test(asset.url))
    .filter(asset => !excludedAsset.test(asset.url))
    .map(asset => new Request(asset.url, { integrity: asset.hash, cache: 'no-cache' }));

self.addEventListener('install', event => event.waitUntil(
    caches.open(shellCacheName).then(cache => cache.addAll(assetsToCache)).then(() => self.skipWaiting())
));

self.addEventListener('activate', event => event.waitUntil((async () => {
    const cacheNames = await caches.keys();
    await Promise.all(cacheNames
        .filter(cacheName => cacheName.startsWith(shellCachePrefix) && cacheName !== shellCacheName)
        .map(cacheName => caches.delete(cacheName)));
    await self.clients.claim();
})()));

self.addEventListener('fetch', event => {
    const requestUrl = new URL(event.request.url);
    if (requestUrl.origin !== self.location.origin || requestUrl.pathname.startsWith('/api/')) return;

    if (event.request.mode === 'navigate') {
        event.respondWith(caches.match('index.html').then(cached => cached ?? fetch(event.request)));
        return;
    }

    event.respondWith(caches.match(event.request).then(cached => cached ?? fetch(event.request)));
});
