import { watchTodayInvalidation, releaseTodayInvalidation } from '/js/wardrobe-indexeddb.js';
let cleanup;
let voteMotion;
const ON_SWIPE = 'SwipeDiscover';
const ON_SUPERLIKE = 'SuperLikeDiscover';
const GESTURE_SLOP = 16;
export function initialize(root, reference) {
    dispose();
    window.scrollTo(0, 0);
    document.querySelector('.app-navigation')?.classList.remove('is-scroll-hidden');
    const abort = new AbortController();
    const options = { signal: abort.signal };
    let drag = null;
    let leaving = null;
    let arrival = null;
    let alive = true;
    let holdTimer;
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
        card.classList.remove('is-dragging', 'is-leaving', 'is-superlike-ready');
    };
    const release = current => {
        current.touchEvents?.abort();
        if (current.touch) return;
        try { if (current.card.hasPointerCapture(current.id)) current.card.releasePointerCapture(current.id); } catch { }
    };
    const restore = key => {
        if (!leaving || leaving.key !== key) return;
        const previous = leaving; leaving = null;
        previous.animation?.cancel();
        reset(previous.card);
    };
    voteMotion = {
        async dismiss(key, liked, superLiked = false) {
            const card = root.querySelector('[data-discover-card]');
            if (!alive || !card || card.dataset.discoverCard !== key || leaving) return;
            arrival?.cancel(); arrival = null;
            const from = getComputedStyle(card).transform;
            card.classList.remove('is-dragging');
            card.classList.add('is-leaving');
            card.dataset.direction = superLiked ? 'up' : liked ? 'right' : 'left';
            card.style.setProperty('--swipe-progress', '1');
            const sign = liked ? 1 : -1;
            // Use the untransformed page geometry so releasing near an edge never
            // changes the destination. The full card travels beyond the viewport.
            const distance = innerWidth + card.offsetWidth;
            const frames = reduced()
                ? [{ opacity:1 }, { opacity:0 }]
                : [{ transform:from, opacity:1 }, { transform:superLiked ? `translate3d(0, -${innerHeight + card.offsetHeight}px, 0) rotate(0deg)` : `translate3d(${sign * distance}px, -36px, 0) rotate(${sign * 22}deg)`, opacity:.15 }];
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
        if (drag && !drag.card.isConnected) cancel();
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
    root.addEventListener('keydown', e => {
        if (['ArrowLeft','ArrowRight','ArrowUp'].includes(e.key) && e.target.closest('[data-discover-card]') && !e.target.closest('button,a,input,select')) e.preventDefault();
    }, options);
    root.addEventListener('dragstart', e => { if (e.target.closest('[data-discover-card]')) e.preventDefault(); }, options);
    root.addEventListener('contextmenu', e => { if (e.target.closest('[data-discover-card]')) e.preventDefault(); }, options);
    const start = (target, x, y, id, touch) => {
        const card = target.closest('[data-discover-card]');
        if (!card || drag || leaving || card.dataset.busy === 'true' || card.dataset.canVote !== 'true' || target.closest('button,a,select')) return;
        arrival?.cancel(); arrival = null;
        const current = drag = { card, id, x, y, touch, startScrollY:scrollY, horizontal:false, up:false, armed:false, cancelled:false };
        if (card.dataset.canSuperlike === 'true') holdTimer = setTimeout(() => {
            if (alive && drag === current && !current.cancelled && !current.horizontal && Math.abs(scrollY-current.startScrollY)<2) {
                current.armed = true; card.classList.add('is-superlike-ready');
            }
        }, 320);
        return current;
    };
    const move = (x, y, prevent) => {
        if (!drag || drag.cancelled) return;
        const dx = x-drag.x, dy = y-drag.y;
        if (!drag.horizontal && (drag.up || Math.abs(dy)>Math.abs(dx)*1.2) && Math.abs(scrollY-drag.startScrollY)>=2) {
            drag.cancelled=true; clearTimeout(holdTimer); reset(drag.card); return;
        }
        // Small touchmoves may be delivered before the browser commits to a
        // scroll. Use the same tolerance for holding and choosing a gesture;
        // the former 8px/12px gap permanently disarmed an otherwise valid hold.
        if (!drag.armed && Math.max(Math.abs(dx),Math.abs(dy)) > GESTURE_SLOP) clearTimeout(holdTimer);
        if (!drag.horizontal && !drag.up && Math.abs(dy)>GESTURE_SLOP && Math.abs(dy)>Math.abs(dx)*1.2) {
            if (drag.armed && dy<0) drag.up=true;
            else { drag.cancelled=true; clearTimeout(holdTimer); reset(drag.card); return; }
        }
        if (!drag.horizontal && !drag.up && Math.abs(dx)>GESTURE_SLOP && Math.abs(dx)>Math.abs(dy)*1.2) {
            drag.horizontal=true;
            clearTimeout(holdTimer);
            if (!drag.touch) try { drag.card.setPointerCapture(drag.id); } catch { }
        }
        if (!drag.horizontal && !drag.up) return;
        prevent();
        drag.card.classList.add('is-dragging');
        drag.card.dataset.direction = drag.up ? 'up' : dx>0 ? 'right' : 'left';
        drag.card.style.setProperty('--swipe-progress', String(Math.min(1, drag.up ? Math.max(0,-dy)/80 : Math.abs(dx)/threshold(drag.card))));
        const rotate = reduced() || drag.up ? 0 : Math.max(-14,Math.min(14,dx/18));
        const lift = reduced() ? 0 : drag.up ? Math.min(0,dy) : Math.max(-24,Math.min(24,dy*.3));
        drag.card.style.transform = `translate3d(${reduced() || drag.up ? 0 : dx}px, ${lift}px, 0) rotate(${rotate}deg)`;
    };
    const end = async (x, y) => {
        if (!drag) return;
        const current = drag; drag=null;
        clearTimeout(holdTimer);
        const dx=x-current.x, dy=y-current.y;
        release(current);
        try {
            if (!current.cancelled && current.up && current.armed && Math.abs(scrollY-current.startScrollY)<2 && -dy>=80 && Math.abs(dy)>Math.abs(dx)*1.2)
                await reference.invokeMethodAsync(ON_SUPERLIKE,current.card.dataset.discoverCard);
            else if (!current.cancelled && current.horizontal && Math.abs(dx)>=threshold(current.card) && Math.abs(dx)>Math.abs(dy)*1.2)
                await reference.invokeMethodAsync(ON_SWIPE,current.card.dataset.discoverCard,dx>0);
        } catch { }
        finally { reset(current.card); }
    };
    const cancel = () => { clearTimeout(holdTimer); const current=drag; drag=null; if (current) { release(current); reset(current.card); } };
    // Native touch events let an ordinary vertical swipe scroll. Only a
    // deliberately held upward gesture (or a horizontal swipe) prevents scroll.
    const touchMove = e => {
        if (!drag?.touch || e.touches.length !== 1) { if (e.touches.length > 1) cancel(); return; }
        const point=Array.from(e.touches).find(p=>p.identifier===drag.id);
        // Once the hold owns the gesture, block even its first sub-threshold
        // movement. Letting that move scroll cannot be undone by a later move.
        if (point && drag.armed && !drag.cancelled) e.preventDefault();
        if (point) move(point.clientX,point.clientY,()=>e.preventDefault());
    };
    const touchEnd = e => {
        if (!drag?.touch) return;
        const point=Array.from(e.changedTouches).find(p=>p.identifier===drag.id);
        if (!point) return;
        if (drag.armed || drag.horizontal || drag.up) e.preventDefault();
        void end(point.clientX,point.clientY);
    };
    root.addEventListener('touchstart', e => {
        if (e.touches.length !== 1) { cancel(); return; }
        const point=e.changedTouches[0];
        const current=start(e.target,point.clientX,point.clientY,point.identifier,true);
        if (!current) return;
        // Touch events keep their original target, even when a loaded photo
        // replaces its skeleton. Follow that target until release or cancel;
        // delegated listeners on root would lose the rest of the gesture.
        current.touchEvents=new AbortController();
        const touchOptions={ signal:current.touchEvents.signal, passive:false };
        e.target.addEventListener('touchmove',touchMove,touchOptions);
        e.target.addEventListener('touchend',touchEnd,touchOptions);
        e.target.addEventListener('touchcancel',cancel,{ ...touchOptions, passive:true });
    }, { ...options, passive:true });
    root.addEventListener('pointerdown', e => { if (e.pointerType !== 'touch' && e.button === 0) start(e.target,e.clientX,e.clientY,e.pointerId,false); }, options);
    root.addEventListener('pointermove', e => { if (drag && !drag.touch && drag.id === e.pointerId) move(e.clientX,e.clientY,()=>e.preventDefault()); }, { ...options, passive:false });
    root.addEventListener('pointerup', e => { if (drag && !drag.touch && drag.id === e.pointerId) void end(e.clientX,e.clientY); }, options);
    root.addEventListener('pointercancel', () => { if (!drag?.touch) cancel(); }, options);
    // Touch starts with implicit capture on the photo/label. Ignore its loss
    // when capture transfers to the card for horizontal dragging.
    root.addEventListener('lostpointercapture', e => { if (drag && !drag.touch && drag.card === e.target && drag.id === e.pointerId) cancel(); }, options);
    window.addEventListener('blur',cancel,options);
    cleanup = () => { alive=false; cancel(); observer.disconnect(); arrival?.cancel(); if (leaving) restore(leaving.key); voteMotion=null; abort.abort(); releaseTodayInvalidation(handle); };
}
export async function dismiss(key, liked, superLiked = false) { await voteMotion?.dismiss(key, liked, superLiked); }
export function restore(key) { voteMotion?.restore(key); }
export function dispose() { cleanup?.(); cleanup=null; }
