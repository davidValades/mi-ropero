let callback;
let controllerChanged;
let onVisible;
let available = false;

export async function initialize(dotnet) {
    callback = dotnet;
    if (!('serviceWorker' in navigator)) return false;
    let controlled = !!navigator.serviceWorker.controller;
    controllerChanged = () => {
        if (controlled) {
            available = true;
            callback?.invokeMethodAsync('UpdateAvailable').catch(() => {});
        }
        controlled = true;
    };
    navigator.serviceWorker.addEventListener('controllerchange', controllerChanged);
    onVisible = () => {
        if (document.visibilityState === 'visible')
            navigator.serviceWorker.getRegistration().then(registration => registration?.update()).catch(() => {});
    };
    document.addEventListener('visibilitychange', onVisible);
    onVisible();
    return available;
}

export function reload() { location.reload(); }

export function dispose() {
    if (controllerChanged) navigator.serviceWorker.removeEventListener('controllerchange', controllerChanged);
    if (onVisible) document.removeEventListener('visibilitychange', onVisible);
    callback = null;
}
