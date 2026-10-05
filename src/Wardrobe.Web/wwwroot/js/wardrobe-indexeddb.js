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
        outfits: {},
        favoriteItemIds: [],
        wearHistory: [],
        pendingBasePayloads: {},
        wearVersions: {},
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
    state.wearVersions = { ...state.wearVersions };
    for (const wear of state.wearHistory) {
        const id = `${wear.itemId}|${wear.date}`;
        state.wearVersions[id] = Math.max(state.wearVersions[id] ?? 0, wear.version ?? 0);
    }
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
        stateStore.put({ id: stateKey, value: next.state });
        outboxStore.clear();
        for (const operation of next.outbox ?? []) outboxStore.put(operation);
        await done;
        return true;
    } finally { database.close(); }
}

export async function saveSnapshot(snapshotJson, outboxJson) {
    const snapshot = JSON.parse(snapshotJson);
    const outbox = JSON.parse(outboxJson);
    const database = await openDatabase();
    const transaction = database.transaction(['state', 'outbox'], 'readwrite');
    transaction.objectStore('state').put({ id: stateKey, value: snapshot });
    const outboxStore = transaction.objectStore('outbox');
    outboxStore.clear();
    for (const operation of outbox) outboxStore.put(operation);
    await transactionDone(transaction);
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
    transaction.objectStore('state').clear();
    transaction.objectStore('outbox').clear();
    transaction.objectStore('media-index').clear();
    await transactionDone(transaction);
}
