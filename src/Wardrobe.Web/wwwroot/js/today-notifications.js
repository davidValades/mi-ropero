const listeners = new WeakMap();
const timeZone = () => Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
const pushSupported = () => isSecureContext && 'Notification' in globalThis &&
    'PushManager' in globalThis && 'serviceWorker' in navigator;

async function subscriptionId(subscription) {
    if (!subscription) return null;
    const bytes = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(subscription.endpoint));
    return Array.from(new Uint8Array(bytes), byte => byte.toString(16).padStart(2, '0')).join('');
}

export async function inspect() {
    const supported = pushSupported();
    const registration = supported ? await navigator.serviceWorker.getRegistration() : null;
    const subscription = registration?.active ? await registration.pushManager.getSubscription() : null;
    return { supported, ready: Boolean(registration?.active), permission: supported ? Notification.permission : null,
        subscriptionId: await subscriptionId(subscription), timeZone: timeZone() };
}

export async function wire(button, receiver, publicKey) {
    unwire(button);
    const registration = await navigator.serviceWorker.getRegistration();
    if (!registration?.active) throw new Error('El servicio de notificaciones aún no está listo.');
    const base64 = publicKey.replace(/-/g, '+').replace(/_/g, '/');
    const key = Uint8Array.from(atob(base64.padEnd(Math.ceil(base64.length / 4) * 4, '=')), char => char.charCodeAt(0));
    let running = false;
    const listener = async () => {
        if (running || button.disabled) return;
        running = true;
        let details = null;
        let permission = Notification.permission;
        try {
            // subscribe must start in the native click, before any .NET callback or network await.
            const subscription = button.dataset.subscribe === 'true'
                ? await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: key })
                : await registration.pushManager.getSubscription();
            const json = subscription?.toJSON();
            if (json?.endpoint && json.keys?.p256dh && json.keys?.auth) {
                details = { endpoint: json.endpoint, p256dh: json.keys.p256dh, auth: json.keys.auth,
                    subscriptionId: await subscriptionId(subscription), timeZone: timeZone() };
            }
        } catch {
            permission = Notification.permission;
        }
        try { await receiver.invokeMethodAsync('SubscriptionSelected', details, permission); }
        catch { /* The settings panel may have closed while the browser asked for permission. */ }
        finally { running = false; }
    };
    button.addEventListener('click', listener);
    listeners.set(button, listener);
}

export function unwire(button) {
    if (!button) return;
    const listener = listeners.get(button);
    if (listener) button.removeEventListener('click', listener);
    listeners.delete(button);
}

export async function unsubscribe() {
    const registration = await navigator.serviceWorker?.getRegistration();
    const subscription = await registration?.pushManager?.getSubscription();
    if (subscription) await subscription.unsubscribe();
}
