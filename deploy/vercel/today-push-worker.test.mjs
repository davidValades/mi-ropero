import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { runInNewContext } from 'node:vm';

const source = readFileSync(new URL('../../src/Wardrobe.Web/wwwroot/js/today-push-worker.js', import.meta.url), 'utf8');

function worker(windows = []) {
    const handlers = new Map();
    const notices = [];
    const opened = [];
    const self = {
        location: { origin: 'https://wardrobe.example' },
        addEventListener: (name, handler) => handlers.set(name, handler),
        registration: { showNotification: async (title, options) => notices.push({ title, ...options }) },
        clients: { matchAll: async () => windows, openWindow: async url => opened.push(url) }
    };
    runInNewContext(source, { self, URL });
    const fire = async (name, event) => {
        let lifetime;
        handlers.get(name)({ ...event, waitUntil: promise => { lifetime = promise; } });
        await lifetime;
    };
    return { fire, notices, opened };
}

test('scheduled, test and malformed pushes always show a visible notification', async () => {
    const { fire, notices } = worker();
    await fire('push', { data: { json: () => ({ kind: 'today' }) } });
    await fire('push', { data: { json: () => ({ kind: 'test' }) } });
    await fire('push', { data: { json: () => { throw new SyntaxError(); } } });

    assert.deepEqual(notices.map(({ title, tag }) => [title, tag]), [
        ['Mi Ropero', 'wardrobe-today'],
        ['Mi Ropero', 'wardrobe-test'],
        ['Mi Ropero', 'wardrobe-today']
    ]);
    assert.match(notices[0].body, /ideas para hoy/);
    assert.match(notices[1].body, /están activas/);
});

test('opening the reminder focuses the app or opens its home on the same origin', async () => {
    let focused = false;
    let closed = 0;
    const notification = { data: { todayReminder: true, url: 'https://outside.example/' }, close: () => closed++ };
    const existing = worker([{ url: 'https://wardrobe.example/', focus: async () => { focused = true; } }]);
    await existing.fire('notificationclick', { notification });
    assert.equal(focused, true);
    assert.deepEqual(existing.opened, []);

    const absent = worker();
    await absent.fire('notificationclick', { notification });
    assert.deepEqual(absent.opened, ['https://wardrobe.example/']);
    assert.equal(closed, 2);
});
