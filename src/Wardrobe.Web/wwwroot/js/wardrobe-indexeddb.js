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
        wearHistory: []
    };
}

export async function read() {
    const database = await openDatabase();
    const transaction = database.transaction(['state', 'outbox'], 'readonly');
    const state = await requestResult(transaction.objectStore('state').get(stateKey));
    const outbox = await requestResult(transaction.objectStore('outbox').getAll());
    await transactionDone(transaction);
    return JSON.stringify({ state: state?.value ?? null, outbox });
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

export async function clearForSignOut() {
    const database = await openDatabase();
    const transaction = database.transaction(['state', 'outbox', 'media-index'], 'readwrite');
    transaction.objectStore('state').clear();
    transaction.objectStore('outbox').clear();
    transaction.objectStore('media-index').clear();
    await transactionDone(transaction);
}
