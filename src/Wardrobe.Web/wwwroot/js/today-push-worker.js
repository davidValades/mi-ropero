(() => {
    self.addEventListener('push', event => {
        let test = false;
        try { test = event.data?.json()?.kind === 'test'; } catch { /* Use the daily message for older payloads. */ }
        event.waitUntil(self.registration.showNotification('Mi Ropero', {
            body: test ? 'Las notificaciones de Mi Ropero están activas.' : 'Tus ideas para hoy te esperan.',
            tag: test ? 'wardrobe-test' : 'wardrobe-today',
            data: { todayReminder: true }
        }));
    });

    self.addEventListener('notificationclick', event => {
        if (!event.notification.data?.todayReminder) return;
        event.notification.close();
        event.waitUntil((async () => {
            const home = new URL('/', self.location.origin).href;
            const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
            const client = windows.find(window => window.url === home);
            if (client) await client.focus();
            else await self.clients.openWindow(home);
        })());
    });
})();
