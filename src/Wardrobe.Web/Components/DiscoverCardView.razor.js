export async function decode(urls) {
    return await Promise.all(urls.map(url => new Promise(resolve => {
        if (!url) return resolve(false);
        const img = new Image();
        const timer = setTimeout(() => finish(false), 8000);
        let settled = false;
        function finish(ok) { if (settled) return; settled = true; clearTimeout(timer); img.onload = img.onerror = null; resolve(ok); }
        img.onload = () => finish(true);
        img.onerror = () => finish(false);
        img.src = url;
    })));
}
