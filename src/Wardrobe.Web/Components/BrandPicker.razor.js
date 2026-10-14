const DISMISS = 'DismissBrandPicker';
export function initialize(root, reference) {
    const abort = new AbortController();
    root.addEventListener('keydown', e => {
        if (e.target.matches('[role="combobox"]') && !e.isComposing && ['ArrowDown', 'ArrowUp', 'Enter', 'Escape'].includes(e.key)) {
            e.preventDefault();
        }
    }, { signal: abort.signal });
    async function dismiss() {
        try { await reference.invokeMethodAsync(DISMISS); } catch { /* component disposed */ }
    }
    root.addEventListener('focusout', async e => {
        if (!root.contains(e.relatedTarget)) await dismiss();
    }, { signal: abort.signal });
    document.addEventListener('pointerdown', async e => {
        if (!root.contains(e.target)) await dismiss();
    }, { signal: abort.signal });
    return DotNet.createJSObjectReference({ dispose() { abort.abort(); } });
}

export function reveal(root) {
    const results = root.querySelector('.brand-results');
    if (!results) return;
    const modal = root.closest('.garment-modal');
    if (!modal) { root.scrollIntoView({ block: 'nearest' }); return; }
    const top = (modal.querySelector('.garment-modal-head')?.getBoundingClientRect().bottom ?? modal.getBoundingClientRect().top) + 8;
    const actions = modal.querySelector('.metadata-actions');
    const bottom = Math.min(actions?.getBoundingClientRect().top ?? Infinity, modal.getBoundingClientRect().bottom) - 12;
    results.style.maxHeight = Math.max(80, Math.min(320, bottom - top - 112)) + 'px';
    const rect = root.getBoundingClientRect();
    const delta = rect.bottom > bottom ? rect.height > bottom - top ? rect.top - top : rect.bottom - bottom
        : rect.top < top ? rect.top - top : 0;
    if (Math.abs(delta) > 1) modal.scrollTop += delta;
    const active = results.querySelector('[aria-selected="true"]');
    if (active) {
        const row = active.getBoundingClientRect(); const box = results.getBoundingClientRect();
        if (row.bottom > box.bottom) results.scrollTop += row.bottom - box.bottom;
        else if (row.top < box.top) results.scrollTop -= box.top - row.top;
    }
}
