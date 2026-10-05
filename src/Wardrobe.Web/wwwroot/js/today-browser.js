export function getPosition() {
    if (!globalThis.navigator?.geolocation) return Promise.resolve({ cell: null, problem: 3 });
    return new Promise(resolve => navigator.geolocation.getCurrentPosition(position => {
        const { latitude, longitude } = position.coords;
        if (!Number.isFinite(latitude) || !Number.isFinite(longitude) || Math.abs(latitude) > 90 || Math.abs(longitude) > 180) {
            resolve({ cell: null, problem: 4 }); return;
        }
        const round = value => Math.sign(value) * Math.round(Math.abs(value) * 10) / 10;
        resolve({ cell: { latitude: round(latitude), longitude: round(longitude) }, problem: null });
    }, error => resolve({ cell: null, problem: error.code === 1 ? 0 : error.code === 3 ? 1 : 2 }),
    { enableHighAccuracy: false, maximumAge: 0, timeout: 8000 }));
}
export function localDateInZone(timeZone, instantUtcIso) {
    try {
        const parts = new Intl.DateTimeFormat('en-US', { ...(timeZone ? { timeZone } : {}), year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date(instantUtcIso));
        const part = name => parts.find(p => p.type === name)?.value;
        return `${part('year')}-${part('month')}-${part('day')}`;
    } catch { return null; }
}
export function isOnline() { return globalThis.navigator?.onLine !== false; }
