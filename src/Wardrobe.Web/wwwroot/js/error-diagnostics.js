(() => {
    // In-memory only: no network requests, browser storage or automatic reports.
    const entries = [];
    const output = document.getElementById('error-diagnostic-text');
    const originalError = console.error;
    const prefix = 'Diagnóstico local v1\n';

    function describe(value) {
        try {
            return String(value?.stack ?? value?.message ?? value ?? '').replace(/https?:\/\/[^\s<>"']+/gi, raw => {
                try { const url = new URL(raw); return url.origin + url.pathname; }
                catch { return '[URL omitida]'; }
            }).replace(/Bearer\s+[a-z0-9._~+\/-]+=*/gi, 'Bearer [omitido]');
        } catch { return '[Detalle no disponible]'; }
    }

    function record(value) {
        try {
            const text = describe(value).slice(0, 1400);
            if (!text) return;
            entries.push(`${new Date().toISOString()}\nRuta: ${location.pathname}\n${text}`);
            if (entries.length > 3) entries.shift();
            if (output) output.textContent = prefix + entries.join('\n\n');
        } catch { /* Diagnostics must not interrupt the app's error handling. */ }
    }

    console.error = function (...args) {
        try {
            const text = args.map(describe).join('\n');
            if (/Microsoft\.AspNetCore\.Components\.(WebAssembly\.Rendering\.WebAssemblyRenderer|RenderTree\.Renderer)/.test(text)) record(text);
        } catch { /* Preserve the original console even when formatting fails. */ }
        return originalError.apply(this, args);
    };
    window.addEventListener('error', event => record(event.error ?? event.message));
    window.addEventListener('unhandledrejection', event => record(event.reason));
})();
