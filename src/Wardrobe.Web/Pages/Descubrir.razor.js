import { watchTodayInvalidation, releaseTodayInvalidation } from '/js/wardrobe-indexeddb.js';
let cleanup;
let voteMotion;
const ON_SWIPE = 'SwipeDiscover';
export function initialize(root, reference) {
    dispose();
    const abort = new AbortController();
    const options = { signal: abort.signal };
    let drag = null;
    let leaving = null;
    let arrival = null;
    let alive = true;
    const reduced = () => matchMedia('(prefers-reduced-motion: reduce)').matches;
    const threshold = card => Math.max(64, Math.min(100, card.clientWidth * .24));
    const notify = async () => { try { await reference.invokeMethodAsync('DiscoverInvalidated'); } catch { } };
    const handle = watchTodayInvalidation({ invokeMethodAsync: notify });
    document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') notify(); }, options);
    const reset = card => {
        if (!card) return;
        card.style.removeProperty('transform');
        card.style.removeProperty('--swipe-progress');
        card.removeAttribute('data-direction');
        card.classList.remove('is-dragging', 'is-leaving');
    };
    const release = current => {
        try { if (current.card.hasPointerCapture(current.id)) current.card.releasePointerCapture(current.id); } catch { }
    };
    const restore = key => {
        if (!leaving || leaving.key !== key) return;
        const previous = leaving; leaving = null;
        previous.animation?.cancel();
        reset(previous.card);
    };
    voteMotion = {
        async dismiss(key, liked) {
            const card = root.querySelector('[data-discover-card]');
            if (!alive || !card || card.dataset.discoverCard !== key || leaving) return;
            arrival?.cancel(); arrival = null;
            const from = getComputedStyle(card).transform;
            card.classList.remove('is-dragging');
            card.classList.add('is-leaving');
            card.dataset.direction = liked ? 'right' : 'left';
            card.style.setProperty('--swipe-progress', '1');
            const sign = liked ? 1 : -1;
            // Use the untransformed page geometry so releasing near an edge never
            // changes the destination. The full card travels beyond the viewport.
            const distance = innerWidth + card.offsetWidth;
            const frames = reduced()
                ? [{ opacity:1 }, { opacity:0 }]
                : [{ transform:from, opacity:1 }, { transform:`translate3d(${sign * distance}px, -36px, 0) rotate(${sign * 22}deg)`, opacity:.15 }];
            const animation = card.animate(frames, { duration:reduced() ? 70 : 340, easing:'cubic-bezier(.22,.65,.35,1)', fill:'forwards' });
            leaving = { key, card, animation };
            try { await animation.finished; } catch { /* navigation or identity changed */ }
        },
        restore
    };
    // Initialization can happen after the first card has already rendered.
    // Its photo updates must never be mistaken for the arrival of a new card.
    const initialCard = root.querySelector('[data-discover-card]');
    if (initialCard) initialCard.dataset.arrived = 'true';
    const observer = new MutationObserver(() => {
        if (drag && !drag.card.isConnected) { release(drag); reset(drag.card); drag = null; }
        if (leaving && !leaving.card.isConnected) restore(leaving.key);
        const card = root.querySelector('[data-discover-card]');
        if (!card || card === arrival?.effect?.target || card.dataset.arrived) return;
        card.dataset.arrived = 'true';
        if (drag?.card === card || leaving?.card === card) return;
        if (!reduced()) {
            arrival?.cancel();
            arrival = card.animate([{ opacity:.25, transform:'translateY(8px) scale(.98)' }, { opacity:1, transform:'none' }], { duration:220, easing:'cubic-bezier(.2,.75,.3,1)' });
        }
    });
    observer.observe(root, { childList:true, subtree:true });
    root.addEventListener('dragstart', e => { if (e.target.closest('[data-discover-card]')) e.preventDefault(); }, options);
    root.addEventListener('pointerdown', e => {
        const card = e.target.closest('[data-discover-card]');
        if (!card || drag || leaving || e.button !== 0 || card.dataset.busy === 'true' || card.dataset.canVote !== 'true' || e.target.closest('button,a,select')) return;
        arrival?.cancel(); arrival = null;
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
        drag.card.style.setProperty('--swipe-progress', String(Math.min(1, Math.abs(dx) / threshold(drag.card))));
        const rotate = reduced() ? 0 : Math.max(-14,Math.min(14,dx/18));
        const lift = reduced() ? 0 : Math.max(-24,Math.min(24,dy*.3));
        drag.card.style.transform = `translate3d(${reduced() ? 0 : dx}px, ${lift}px, 0) rotate(${rotate}deg)`;
    }, { ...options, passive:false });
    root.addEventListener('pointerup', async e => {
        if (!drag || drag.id !== e.pointerId) return;
        const current = drag; drag=null;
        const dx=e.clientX-current.x, dy=e.clientY-current.y;
        release(current);
        try {
            if (!current.cancelled && current.horizontal && Math.abs(dx)>=threshold(current.card) && Math.abs(dx)>Math.abs(dy)*1.2)
                await reference.invokeMethodAsync(ON_SWIPE,current.card.dataset.discoverCard,dx>0);
        } catch { }
        finally { reset(current.card); }
    }, options);
    const cancel = () => { const current=drag; drag=null; if (current) { release(current); reset(current.card); } };
    root.addEventListener('pointercancel',cancel,options);
    // Touch starts with implicit capture on the photo/label. Ignore its loss
    // when capture transfers to the card for horizontal dragging.
    root.addEventListener('lostpointercapture', e => { if (drag?.card === e.target && drag.id === e.pointerId) cancel(); }, options);
    window.addEventListener('blur',cancel,options);
    cleanup = () => { alive=false; cancel(); observer.disconnect(); arrival?.cancel(); if (leaving) restore(leaving.key); voteMotion=null; abort.abort(); releaseTodayInvalidation(handle); };
}
export async function dismiss(key, liked) { await voteMotion?.dismiss(key, liked); }
export function restore(key) { voteMotion?.restore(key); }
export function dispose() { cleanup?.(); cleanup=null; }
