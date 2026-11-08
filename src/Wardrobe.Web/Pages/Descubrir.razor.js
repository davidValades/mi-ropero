import { watchTodayInvalidation, releaseTodayInvalidation } from '/js/wardrobe-indexeddb.js';
let cleanup;
const ON_SWIPE = 'SwipeDiscover';
export function initialize(root, reference) {
    dispose();
    const abort = new AbortController();
    const options = { signal: abort.signal };
    let drag = null;
    const notify = async () => { try { await reference.invokeMethodAsync('DiscoverInvalidated'); } catch { } };
    const handle = watchTodayInvalidation({ invokeMethodAsync: notify });
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') notify(); }, options);
    const reset = card => { if (card) { card.style.removeProperty('transform'); card.removeAttribute('data-direction'); card.classList.remove('is-dragging'); } };
    root.addEventListener('dragstart', e => { if (e.target.closest('[data-discover-card]')) e.preventDefault(); }, options);
    root.addEventListener('pointerdown', e => {
        const card = e.target.closest('[data-discover-card]');
        if (!card || e.button !== 0 || card.dataset.busy === 'true' || card.dataset.canVote !== 'true' || e.target.closest('button,a,select')) return;
        drag = { card, id:e.pointerId, x:e.clientX, y:e.clientY, horizontal:false, cancelled:false };
    }, options);
    root.addEventListener('pointermove', e => {
        if (!drag || drag.id !== e.pointerId || drag.cancelled) return;
        const dx = e.clientX-drag.x, dy = e.clientY-drag.y;
        if (!drag.horizontal && Math.abs(dy)>12 && Math.abs(dy)>Math.abs(dx)) { drag.cancelled=true; reset(drag.card); return; }
        if (!drag.horizontal && Math.abs(dx)>12 && Math.abs(dx)>Math.abs(dy)*1.2) {
            drag.horizontal=true;
            try { drag.card.setPointerCapture(e.pointerId); } catch { }
        }
        if (!drag.horizontal) return;
        e.preventDefault();
        drag.card.classList.add('is-dragging');
        drag.card.dataset.direction = dx>0 ? 'right' : 'left';
        const rotate = matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : Math.max(-7,Math.min(7,dx/25));
        drag.card.style.transform = `translateX(${dx}px) rotate(${rotate}deg)`;
    }, { ...options, passive:false });
    root.addEventListener('pointerup', async e => {
        if (!drag || drag.id !== e.pointerId) return;
        const current = drag; drag=null;
        const dx=e.clientX-current.x, dy=e.clientY-current.y;
        const threshold=Math.max(64,Math.min(100,current.card.clientWidth*.24));
        try {
            if (!current.cancelled && current.horizontal && Math.abs(dx)>=threshold && Math.abs(dx)>Math.abs(dy)*1.2)
                await reference.invokeMethodAsync(ON_SWIPE,current.card.dataset.discoverCard,dx>0);
        } catch { }
        finally { reset(current.card); }
    }, options);
    const cancel = () => { reset(drag?.card); drag=null; };
    root.addEventListener('pointercancel',cancel,options);
    window.addEventListener('blur',cancel,options);
    cleanup = () => { cancel(); abort.abort(); releaseTodayInvalidation(handle); };
}
export function dispose() { cleanup?.(); cleanup=null; }
