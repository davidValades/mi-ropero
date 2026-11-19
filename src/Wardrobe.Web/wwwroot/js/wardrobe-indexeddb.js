const databaseName = 'mi-ropero';
const databaseVersion = 1;
const stateKey = 'snapshot';

function requestResult(request) {
    return new Promise((resolve, reject) => {
        request.onsuccess = () => resolve(request.result);
        request.onerror = () => reject(request.error ?? new Error('No se pudo completar IndexedDB.'));
    });
}

function transactionDone(transaction) {
    return new Promise((resolve, reject) => {
        transaction.oncomplete = () => resolve();
        transaction.onerror = () => reject(transaction.error ?? new Error('No se pudo guardar la copia local.'));
        transaction.onabort = () => reject(transaction.error ?? new Error('La actualización local se canceló.'));
    });
}

async function openDatabase() {
    const request = indexedDB.open(databaseName, databaseVersion);
    request.onupgradeneeded = () => {
        const database = request.result;
        if (!database.objectStoreNames.contains('state')) database.createObjectStore('state', { keyPath: 'id' });
        if (!database.objectStoreNames.contains('outbox')) database.createObjectStore('outbox', { keyPath: 'operationId' });
        if (!database.objectStoreNames.contains('media-index')) database.createObjectStore('media-index', { keyPath: 'sha256' });
    };
    return requestResult(request);
}

function emptyState() {
    return {
        cursor: 0,
        deviceId: null,
        isOfflineEligible: false,
        garments: {},
        brands: {},
        brandCatalogRevision: 0,
        brandCatalogInitialized: false,
        outfitPreferences: {},
        canonicalOutfitPreferences: {},
        outfitPreferencesInitialized: false,
        outfitPreferenceRevision: 0,
        recommendationProtocol: 0,
        superLikeProtocol: 0,
        superLikeCatalogInitialized: false,
        recommendationCapabilityDeviceId: null,
        outfits: {},
        favoriteItemIds: [],
        wearHistory: [],
        pendingBasePayloads: {},
        wearVersions: {},
        wearLooks: [],
        wearLookVersions: {},
        wearSources: {},
        wearLookProjections: {},
        pendingUndoLaundry: {},
        changeReviews: []
    };
}

export async function read() {
    const database = await openDatabase();
    try {
        const transaction = database.transaction(['state', 'outbox'], 'readonly');
        const done = transactionDone(transaction);
        const stateRequest = requestResult(transaction.objectStore('state').get(stateKey));
        const outboxRequest = requestResult(transaction.objectStore('outbox').getAll());
        const [state, outbox] = await Promise.all([stateRequest, outboxRequest]);
        await done;
        return JSON.stringify({ state: upgradeLegacyStyleSnapshot(state?.value ?? null), outbox });
    } finally { database.close(); }
}

function upgradeLegacyStyleSnapshot(state) {
    if (!state || !Object.values(state.garments ?? {}).some(garment => !Object.hasOwn(garment, 'styleProfile'))) return state;
    // Old clients could consume reviewed revisions without preserving the new field.
    // Refetch once, and compare the same upgraded view during CAS; do not change queued edits.
    return { ...state, cursor: 0, garments: Object.fromEntries(Object.entries(state.garments).map(([id, garment]) =>
        [id, Object.hasOwn(garment, 'styleProfile') ? garment : { ...garment, styleProfile: 0 }])) };
}

function canonical(value) {
    if (Array.isArray(value)) return value.map(canonical);
    if (value !== null && typeof value === 'object')
        return Object.fromEntries(Object.keys(value).sort().map(key => [key, canonical(value[key])]));
    return value;
}

function comparableEnvelope(envelope) {
    const defaults = emptyState();
    const upgraded = upgradeLegacyStyleSnapshot(envelope.state);
    const state = Object.fromEntries(Object.keys(defaults).map(key => [key, upgraded?.[key] ?? defaults[key]]));
    const pendingUndoIds = new Set((envelope.outbox ?? []).filter(operation => operation.kind === 3).map(operation => operation.operationId));
    state.pendingUndoLaundry = Object.fromEntries(Object.entries(state.pendingUndoLaundry).filter(([id]) => pendingUndoIds.has(id)));
    state.changeReviews = state.changeReviews.map(review => ({ ...review,
        remoteAbsenceConfirmed: review.remoteAbsenceConfirmed ?? false }));
    for (const collection of ['outfitPreferences', 'canonicalOutfitPreferences'])
        state[collection] = Object.fromEntries(Object.entries(state[collection]).map(([key, value]) =>
            [key, { ...value, isSuperLike: value.isSuperLike ?? false, superLikeProtocol: value.superLikeProtocol ?? 0, preferenceProtocol: value.preferenceProtocol ?? 0,
                previousPreferenceOperationId: value.previousPreferenceOperationId ?? null }]));
    // Missing nullable fields in older caches have the same meaning as
    // the explicit null emitted by the C# reader. Normalize only comparison;
    // retain real holds and do not force a catalog refresh or rewrite on read.
    state.garments = Object.fromEntries(Object.entries(state.garments).map(([id, garment]) =>
        [id, { ...garment, laundry: garment.laundry ?? null, styleAttributes: garment.styleAttributes ?? null,
            brandId: garment.brandId ?? null, brandSelectionProtocol: garment.brandSelectionProtocol ?? 0,
            photos: (garment.photos ?? []).map(photo => ({ ...photo,
                sourceSha256: photo.sourceSha256 ?? null, sourceBytes: photo.sourceBytes ?? null,
                sourceContentType: photo.sourceContentType ?? null })) }]));
    state.wearVersions = { ...state.wearVersions };
    for (const wear of state.wearHistory) {
        const id = `${wear.itemId}|${wear.date}`;
        state.wearVersions[id] = Math.max(state.wearVersions[id] ?? 0, wear.version ?? 0);
    }
    // Match LocalWardrobeState.Normalize when a pending companion is recovered
    // from an older/incomplete cache. Comparison must use the same view as read.
    const looks = new Map(state.wearLooks.map(look => [look.id, look]));
    state.wearLookVersions = { ...state.wearLookVersions };
    state.wearLookProjections = Object.fromEntries(Object.entries(state.wearLookProjections).map(([id, projection]) =>
        [id, { ...projection, memberSources: projection.memberSources ?? {} }]));
    for (const look of looks.values())
        state.wearLookVersions[look.id] = Math.max(state.wearLookVersions[look.id] ?? 0, look.version ?? 0);
    const captureMembers = (look, manifest) => {
        const members = {};
        if (!Array.isArray(look.itemIds)) return members;
        for (const id of look.itemIds) {
            const entity = `${id}|${look.date}`;
            const source = state.wearSources[entity];
            const original = source && source.lookId === look.id && manifest.includes(source.operationId);
            if (original)
                members[id] = { operationId: source?.operationId ?? null, version: state.wearVersions[entity] ?? 0 };
        }
        return members;
    };
    // Match the C# migration while original local sources still exist. Partial
    // legacy provenance is not enough to bind a capture to a later replacement.
    for (const look of looks.values()) {
        const previous = state.wearLookProjections[look.id];
        if (Object.keys(previous?.memberSources ?? {}).length > 0 || look.isDeleted ||
            !Array.isArray(look.itemIds) || look.itemIds.length === 0) continue;
        const originals = look.itemIds.map(id => state.wearSources[`${id}|${look.date}`]);
        if (originals.some(source => !source || source.lookId !== look.id)) continue;
        const manifest = previous?.sourceOperationIds?.length > 0 ? previous.sourceOperationIds
            : originals.map(source => source.operationId).sort();
        state.wearLookProjections[look.id] = { ...previous,
            phase: previous?.phase ?? (look.version > 0 ? 3 : 0),
            sourceOperationIds: manifest,
            hidden: previous?.hidden ?? false,
            memberSources: captureMembers(look, manifest) };
    }
    for (const operation of envelope.outbox ?? []) {
        if (operation.kind !== 4) continue;
        const payload = JSON.parse(operation.payloadJson);
        if (!payload.look || (state.wearLookVersions[payload.look.id] ?? 0) > 0) continue;
        const previous = state.wearLookProjections[payload.look.id];
        const members = Object.keys(previous?.memberSources ?? {}).length > 0 ? previous.memberSources
            : captureMembers(payload.look, payload.groupOperationIds);
        looks.set(payload.look.id, payload.look);
        state.wearLookVersions[payload.look.id] ??= 0;
        state.wearLookProjections[payload.look.id] = {
            ...previous,
            phase: previous?.phase ?? 0,
            sourceOperationIds: payload.groupOperationIds,
            hidden: false,
            memberSources: members
        };
    }
    for (const [id, projection] of Object.entries(state.wearLookProjections)) {
        state.wearLookProjections[id] = { ...projection,
            hidden: projection.phase === 0 && projection.sourceOperationIds.length > 0 &&
                projection.sourceOperationIds.every(source => Object.values(state.wearSources)
                    .some(wear => wear.operationId === source && wear.isCurrent && wear.isUndone)) };
    }
    state.wearLooks = [...looks.values()].sort((a, b) => a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
    state.favoriteItemIds = [...new Set(state.favoriteItemIds)].sort();
    const outbox = (envelope.outbox ?? []).map(operation => {
        const fraction = operation.clientChangedAtUtc.match(/\.(\d+)/)?.[1] ?? '';
        return { ...operation, operationId: operation.operationId.toLowerCase(), deviceId: operation.deviceId.toLowerCase(),
            clientChangedAtUtc: `${Date.parse(operation.clientChangedAtUtc)}:${fraction.padEnd(7, '0').slice(3)}` };
    }).sort((a, b) => a.operationId < b.operationId ? -1 : a.operationId > b.operationId ? 1 : 0);
    return JSON.stringify(canonical({ state, outbox }));
}

export async function trySaveSnapshot(expectedEnvelopeJson, nextEnvelopeJson) {
    const expected = JSON.parse(expectedEnvelopeJson);
    const next = JSON.parse(nextEnvelopeJson);
    const database = await openDatabase();
    try {
        const transaction = database.transaction(['state', 'outbox'], 'readwrite');
        const done = transactionDone(transaction);
        const stateStore = transaction.objectStore('state');
        const outboxStore = transaction.objectStore('outbox');
        const [stored, outbox] = await Promise.all([
            requestResult(stateStore.get(stateKey)), requestResult(outboxStore.getAll())
        ]);
        if (comparableEnvelope({ state: stored?.value ?? null, outbox }) !== comparableEnvelope(expected)) {
            await done;
            return false;
        }
        const identityChanged = changedTodayIdentity(stored?.value, next.state);
        if (identityChanged) await invalidateToday(stateStore);
        stateStore.put({ id: stateKey, value: next.state });
        outboxStore.clear();
        for (const operation of next.outbox ?? []) outboxStore.put(operation);
        await done;
        if (identityChanged) notifyToday();
        return true;
    } finally { database.close(); }
}

export async function saveSnapshot(snapshotJson, outboxJson) {
    const snapshot = JSON.parse(snapshotJson);
    const outbox = JSON.parse(outboxJson);
    const database = await openDatabase();
    const transaction = database.transaction(['state', 'outbox'], 'readwrite');
    const done = transactionDone(transaction);
    const stateStore = transaction.objectStore('state');
    const old = await requestResult(stateStore.get(stateKey));
    const identityChanged = changedTodayIdentity(old?.value, snapshot);
    if (identityChanged) await invalidateToday(stateStore);
    stateStore.put({ id: stateKey, value: snapshot });
    const outboxStore = transaction.objectStore('outbox');
    outboxStore.clear();
    for (const operation of outbox) outboxStore.put(operation);
    await done;
    database.close();
    if (identityChanged) notifyToday();
}

export async function enqueue(operationJson) {
    const operation = JSON.parse(operationJson);
    const database = await openDatabase();
    const transaction = database.transaction('outbox', 'readwrite');
    transaction.objectStore('outbox').put(operation);
    await transactionDone(transaction);
}

export async function markApplied(operationIds, cursor) {
    const database = await openDatabase();
    const transaction = database.transaction(['state', 'outbox'], 'readwrite');
    const stateStore = transaction.objectStore('state');
    const stored = await requestResult(stateStore.get(stateKey));
    const nextState = stored?.value ?? emptyState();
    nextState.cursor = Math.max(nextState.cursor ?? 0, cursor);
    stateStore.put({ id: stateKey, value: nextState });
    const outboxStore = transaction.objectStore('outbox');
    for (const operationId of operationIds) outboxStore.delete(operationId);
    await transactionDone(transaction);
}

export function localCoverDate() {
    const date = new Date();
    return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

export async function readCoverPreference() {
    const database = await openDatabase();
    try {
        return (await requestResult(database.transaction('state', 'readonly').objectStore('state').get('catalog-covers')))?.value ?? null;
    } finally { database.close(); }
}

export async function saveCoverPreference(value) {
    const database = await openDatabase();
    try {
        const transaction = database.transaction('state', 'readwrite');
        transaction.objectStore('state').put({ id: 'catalog-covers', value });
        await transactionDone(transaction);
    } finally { database.close(); }
}

export async function clearForSignOut() {
    const database = await openDatabase();
    const transaction = database.transaction(['state', 'outbox', 'media-index'], 'readwrite');
    const done = transactionDone(transaction);
    const store = transaction.objectStore('state');
    const old = await requestResult(store.get(todayKey));
    const generation = nextTodayGeneration(old?.value);
    store.clear();
    store.put({ id: todayKey, value: emptyToday(null, generation) });
    transaction.objectStore('outbox').clear();
    transaction.objectStore('media-index').clear();
    await done;
    database.close();
    notifyToday();
    void import('./today-notifications.js').then(module => module.unsubscribe()).catch(() => {});
}

const todayKey = 'today-weather';
const emptyToday = (deviceId, generation = 0) => ({ schemaVersion: 1, deviceId, generation, selection: { mode: 0, area: null }, forecast: null });
function nextTodayGeneration(record) {
    const generation = record?.generation ?? 0;
    if (!Number.isSafeInteger(generation) || generation < 0 || generation >= Number.MAX_SAFE_INTEGER) throw new Error('No se pudo invalidar Hoy.');
    return generation + 1;
}
function changedTodayIdentity(before, after) { return (before?.deviceId ?? null) !== (after?.deviceId ?? null) || !!before?.isOfflineEligible !== !!after?.isOfflineEligible; }
async function invalidateToday(store) {
    const record = await requestResult(store.get(todayKey));
    store.put({ id: todayKey, value: emptyToday(null, nextTodayGeneration(record?.value)) });
}
function validTodayCell(cell) {
    return cell && Number.isFinite(cell.latitude) && Number.isFinite(cell.longitude) && Math.abs(cell.latitude) <= 90 && Math.abs(cell.longitude) <= 180 &&
        Math.abs(cell.latitude * 10 - Math.round(cell.latitude * 10)) < 0.000001 && Math.abs(cell.longitude * 10 - Math.round(cell.longitude * 10)) < 0.000001;
}
function validTodaySelection(selection) {
    return selection && [0, 1, 2].includes(selection.mode) && (selection.mode === 0 ? selection.area === null : validTodayCell(selection.area?.cell) && typeof selection.area.label === 'string');
}
function todayRecord(value, deviceId, allowed) {
    if (!value) return emptyToday(allowed ? deviceId : null);
    if (value.schemaVersion !== 1 || !Number.isSafeInteger(value.generation) || value.generation < 0 || !validTodaySelection(value.selection)) throw new Error('La configuración de Hoy no es válida.');
    return allowed && value.deviceId === deviceId ? value : emptyToday(allowed ? deviceId : null, value.generation);
}
async function todayTransaction(deviceId, update) {
    const database = await openDatabase();
    try {
        const transaction = database.transaction('state', update ? 'readwrite' : 'readonly');
        const done = transactionDone(transaction); const store = transaction.objectStore('state');
        const [root, raw] = await Promise.all([requestResult(store.get(stateKey)), requestResult(store.get(todayKey))]);
        const allowed = root?.value?.isOfflineEligible === true && root.value.deviceId === deviceId;
        const record = todayRecord(raw?.value, deviceId, allowed);
        const result = update ? update(store, record, allowed) : JSON.stringify(record);
        await done;
        return result;
    } finally { database.close(); }
}
export async function readToday(deviceId) { return todayTransaction(deviceId, null); }
export async function changeTodaySelection(deviceId, generation, selectionJson) {
    const selection = JSON.parse(selectionJson); if (!validTodaySelection(selection)) throw new Error('Zona no válida.');
    const result = await todayTransaction(deviceId, (store, record, allowed) => {
        if (!allowed || record.generation !== generation) return null;
        const sameCell = JSON.stringify(canonical(record.selection.area?.cell)) === JSON.stringify(canonical(selection.area?.cell));
        const next = { ...record, deviceId, generation: nextTodayGeneration(record), selection, forecast: sameCell ? record.forecast : null };
        store.put({ id: todayKey, value: next }); return JSON.stringify(next);
    });
    if (result) notifyToday(); return result;
}
export async function saveTodayForecast(deviceId, generation, selectionJson, forecastJson) {
    const selection = JSON.parse(selectionJson); const forecast = JSON.parse(forecastJson);
    if (!validTodaySelection(selection) || selection.mode === 0 || !validTodayCell(forecast.area?.cell) || typeof forecast.timeZone !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(forecast.day) || !Number.isFinite(Date.parse(forecast.downloadedAtUtc))) return false;
    return todayTransaction(deviceId, (store, record, allowed) => {
        if (!allowed || record.generation !== generation || JSON.stringify(canonical(record.selection)) !== JSON.stringify(canonical(selection)) ||
            JSON.stringify(canonical(selection.area.cell)) !== JSON.stringify(canonical(forecast.area.cell))) return false;
        store.put({ id: todayKey, value: { ...record, forecast } }); return true;
    });
}
export async function forgetToday(deviceId, generation) {
    const result = await todayTransaction(deviceId, (store, record, allowed) => {
        if (!allowed || record.generation !== generation) return null;
        const next = emptyToday(deviceId, nextTodayGeneration(record)); store.put({ id: todayKey, value: next }); return JSON.stringify(next);
    });
    if (result) notifyToday(); return result;
}
let todayChannel;
const todayWatchers = new Map(); let todayHandle = 0;
function ensureTodayChannel() {
    if (!todayChannel && typeof BroadcastChannel !== 'undefined') {
        todayChannel = new BroadcastChannel('mi-ropero-today-invalidation');
        todayChannel.onmessage = () => { for (const watcher of todayWatchers.values()) watcher.invokeMethodAsync('TodayInvalidated').catch(() => {}); };
    }
}
function notifyToday() { ensureTodayChannel(); todayChannel?.postMessage('invalidated'); }
function todayFocused() { for (const watcher of todayWatchers.values()) watcher.invokeMethodAsync('TodayInvalidated').catch(() => {}); }
export function watchTodayInvalidation(dotNetRef) { ensureTodayChannel(); if (!todayWatchers.size) globalThis.addEventListener('focus', todayFocused); const handle = ++todayHandle; todayWatchers.set(handle, dotNetRef); return handle; }
export function releaseTodayInvalidation(handle) { todayWatchers.delete(handle); if (!todayWatchers.size) globalThis.removeEventListener('focus', todayFocused); }
