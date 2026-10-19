const essentialCacheName = 'mi-ropero-media-essential-v1';
const onDemandCacheName = 'mi-ropero-media-on-demand-v1';
const downloads = new Map();
const objectUrls = new Map();
const objectUrlsByValue = new Map();

function mediaUrl(sha256) {
    return new URL(`/api/media/${encodeURIComponent(sha256)}`, self.location.origin).toString();
}

async function findCachedResponse(url) {
    const essential = await caches.open(essentialCacheName);
    const essentialResponse = await essential.match(url);
    if (essentialResponse) return { response: essentialResponse, essential };

    const onDemand = await caches.open(onDemandCacheName);
    const onDemandResponse = await onDemand.match(url);
    return onDemandResponse ? { response: onDemandResponse, onDemand } : null;
}

export async function ensure(sha256, essential) {
    const url = mediaUrl(sha256);
    let download = downloads.get(url);
    if (!download) {
        download = { essential, promise: null };
        downloads.set(url, download);
        download.promise = downloadMedia(url, download);
    } else if (essential) download.essential = true;
    try {
        const result = await download.promise;
        // An essential consumer can arrive after an on-demand write has started.
        // Promote before resolving that consumer, including cache-hit races.
        if (essential && result.isAvailable) {
            const cached = await findCachedResponse(url);
            if (cached && !cached.essential) {
                const target = await caches.open(essentialCacheName);
                await target.put(url, cached.response.clone());
            }
        }
        return result;
    } finally {
        if (downloads.get(url) === download) downloads.delete(url);
    }
}

async function downloadMedia(url, download) {
    const cached = await findCachedResponse(url);
    if (cached) {
        if (download.essential && !cached.essential) {
            const essentialCache = await caches.open(essentialCacheName);
            await essentialCache.put(url, cached.response.clone());
        }
        return { isAvailable: true, isDownloadedNow: false, error: null };
    }

    const response = await fetch(url, { credentials: 'same-origin', cache: 'no-store' });
    if (!response.ok) {
        return {
            isAvailable: false,
            isDownloadedNow: false,
            error: response.status === 401
                ? 'Necesitas volver a iniciar sesión para descargar esta foto.'
                : 'La foto no está disponible en este armario.'
        };
    }

    const target = await caches.open(download.essential ? essentialCacheName : onDemandCacheName);
    await target.put(url, response.clone());
    return { isAvailable: true, isDownloadedNow: true, error: null };
}

export async function contains(sha256) {
    return (await findCachedResponse(mediaUrl(sha256))) !== null;
}

export async function getCachedObjectUrl(sha256) {
    const key = mediaUrl(sha256);
    let entry = objectUrls.get(key);
    if (!entry) {
        entry = { key, references: 0, url: null, promise: null };
        objectUrls.set(key, entry);
        entry.promise = (async () => {
            const cached = await findCachedResponse(key);
            if (!cached) return null;
            entry.url = URL.createObjectURL(await cached.response.blob());
            objectUrlsByValue.set(entry.url, entry);
            return entry.url;
        })();
    }
    entry.references++;
    try {
        const url = await entry.promise;
        if (!url) releaseEntry(entry);
        return url;
    } catch (error) {
        releaseEntry(entry);
        throw error;
    }
}

function releaseEntry(entry) {
    if (--entry.references !== 0) return;
    if (objectUrls.get(entry.key) === entry) objectUrls.delete(entry.key);
    if (entry.url) {
        objectUrlsByValue.delete(entry.url);
        URL.revokeObjectURL(entry.url);
    }
}

export function releaseObjectUrl(url) {
    const entry = objectUrlsByValue.get(url);
    if (entry) releaseEntry(entry);
}

export async function clearOnDemand() {
    await caches.delete(onDemandCacheName);
}
