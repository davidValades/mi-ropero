const essentialCacheName = 'mi-ropero-media-essential-v1';
const onDemandCacheName = 'mi-ropero-media-on-demand-v1';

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
    const cached = await findCachedResponse(url);
    if (cached) {
        if (essential && !cached.essential) {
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

    const target = await caches.open(essential ? essentialCacheName : onDemandCacheName);
    await target.put(url, response.clone());
    return { isAvailable: true, isDownloadedNow: true, error: null };
}

export async function contains(sha256) {
    return (await findCachedResponse(mediaUrl(sha256))) !== null;
}

export async function getCachedObjectUrl(sha256) {
    const cached = await findCachedResponse(mediaUrl(sha256));
    if (!cached) return null;
    return URL.createObjectURL(await cached.response.blob());
}

export async function clearOnDemand() {
    await caches.delete(onDemandCacheName);
}
