function base64UrlToBuffer(value) {
    const padding = '='.repeat((4 - (value.length % 4)) % 4);
    const base64 = (value + padding).replace(/-/g, '+').replace(/_/g, '/');
    const binary = atob(base64);
    const bytes = new Uint8Array(binary.length);
    for (let index = 0; index < binary.length; index++) bytes[index] = binary.charCodeAt(index);
    return bytes.buffer;
}

function bufferToBase64Url(buffer) {
    if (buffer == null) return null;
    const bytes = new Uint8Array(buffer);
    let binary = '';
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/g, '');
}

function fromJson(optionsJson) {
    const options = JSON.parse(optionsJson);
    options.challenge = base64UrlToBuffer(options.challenge);
    if (options.user?.id) options.user.id = base64UrlToBuffer(options.user.id);
    for (const credential of options.excludeCredentials ?? []) credential.id = base64UrlToBuffer(credential.id);
    for (const credential of options.allowCredentials ?? []) credential.id = base64UrlToBuffer(credential.id);
    return options;
}

function credentialToJson(credential) {
    const response = credential.response;
    const serializedResponse = {
        clientDataJSON: bufferToBase64Url(response.clientDataJSON)
    };

    if ('attestationObject' in response) serializedResponse.attestationObject = bufferToBase64Url(response.attestationObject);
    if ('authenticatorData' in response) serializedResponse.authenticatorData = bufferToBase64Url(response.authenticatorData);
    if ('signature' in response) serializedResponse.signature = bufferToBase64Url(response.signature);
    if ('userHandle' in response) serializedResponse.userHandle = bufferToBase64Url(response.userHandle);
    if (typeof response.getTransports === 'function') serializedResponse.transports = response.getTransports();

    return JSON.stringify({
        id: credential.id,
        rawId: bufferToBase64Url(credential.rawId),
        type: credential.type,
        response: serializedResponse,
        clientExtensionResults: credential.getClientExtensionResults?.() ?? {}
    });
}

function ensureSupport() {
    if (!window.PublicKeyCredential || !navigator.credentials) {
        throw new Error('Este navegador no permite iniciar sesión con passkeys.');
    }
}

export async function createPasskey(optionsJson) {
    ensureSupport();
    const credential = await navigator.credentials.create({ publicKey: fromJson(optionsJson) });
    if (!credential) throw new Error('No se creó la passkey.');
    return credentialToJson(credential);
}

export async function getPasskey(optionsJson) {
    ensureSupport();
    const credential = await navigator.credentials.get({ publicKey: fromJson(optionsJson) });
    if (!credential) throw new Error('No se completó la passkey.');
    return credentialToJson(credential);
}

export function postDesktopAuthorization(callbackUrl, state, deviceId, deviceToken, expiresAtUtc) {
    const callback = new URL(callbackUrl);
    if (callback.protocol !== 'http:' || callback.hostname !== '127.0.0.1' ||
        callback.pathname !== '/mi-ropero-pairing/' || callback.search || callback.hash ||
        !Number.isInteger(Number(callback.port)) || Number(callback.port) < 1 || Number(callback.port) > 65535) {
        throw new Error('El destino local del emparejamiento no es válido.');
    }

    const form = document.createElement('form');
    form.method = 'post';
    form.action = callback.href;
    form.hidden = true;
    for (const [name, value] of Object.entries({ state, deviceId, deviceToken, expiresAtUtc })) {
        const input = document.createElement('input');
        input.type = 'hidden';
        input.name = name;
        input.value = value;
        form.append(input);
    }
    document.body.append(form);
    // A non-CORS form POST from HTTPS to HTTP otherwise sends Origin: null.
    // Share only the public web origin (never the pairing URL/query) with the
    // validated loopback receiver, so it can keep checking the exact origin.
    const referrerPolicy = document.createElement('meta');
    referrerPolicy.name = 'referrer';
    referrerPolicy.content = 'origin';
    document.head.append(referrerPolicy);
    form.submit();
}
