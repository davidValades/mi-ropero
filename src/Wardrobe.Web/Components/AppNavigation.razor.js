const instances = new WeakMap();

const NAVIGATE = 'NavigateFromGesture';

export function initialize(nav, callback) {
    dispose(nav);
    const controller = new AbortController();
    const options = { signal: controller.signal };
    // Touch browsers do not consistently expose :active while a finger is down.
    // Delegate icon feedback only; do not prevent events or invoke any action.
    let pressed = null;
    let pressedPointer = null;
    let pressGeneration = 0;
    const clearPress = event => {
        if (event && event.pointerId !== pressedPointer) return;
        pressGeneration++;
        pressed?.classList.remove('is-icon-pressed');
        pressed = null;
        pressedPointer = null;
    };
    document.addEventListener('pointerdown', event => {
        if (!event.isPrimary || event.button !== 0) return;
        clearPress();
        const target = event.target instanceof Element ? event.target.closest('a:not([aria-disabled=true]),button:enabled,summary') : null;
        if (!target?.querySelector('.motion-icon')) return;
        pressed = target;
        pressedPointer = event.pointerId;
        // Commit removal before re-adding so repeated quick taps replay cleanly.
        void pressed.offsetWidth;
        pressed.classList.add('is-icon-pressed');
    }, options);
    document.addEventListener('pointerup', event => {
        if (event.pointerId !== pressedPointer || !pressed) return;
        const generation = pressGeneration;
        const icon = pressed.querySelector('.motion-icon');
        pressedPointer = null;
        const finish = async () => {
            try { await Promise.all(icon.getAnimations({ subtree: true }).map(animation => animation.finished)); }
            catch { /* Cancellation/disposal is expected; never hold navigation. */ }
            finally { if (generation === pressGeneration && pressedPointer === null) clearPress(); }
        };
        void finish();
    }, options);
    document.addEventListener('pointercancel', clearPress, options);
    window.addEventListener('blur', () => clearPress(), options);
    controller.signal.addEventListener('abort', () => clearPress(), { once: true });
    const links = [...nav.querySelectorAll('a')];
    let pointer = null;
    let candidate = null;
    let suppressClick = false;
    let startX = 0;
    let startY = 0;
    let moved = false;
    let pointerType = null;
    let scrollAnchor = window.scrollY;
    const mobile = matchMedia('(max-width: 47.999rem)');
    const showNavigation = () => { nav.classList.remove('is-scroll-hidden'); scrollAnchor = window.scrollY; };
    const onScroll = () => {
        const maxY = Math.max(0, document.documentElement.scrollHeight - window.innerHeight);
        const y = Math.max(0, Math.min(window.scrollY, maxY));
        if (!mobile.matches || pointer !== null || nav.querySelector('a:focus-visible') || y < 80) { showNavigation(); return; }
        const delta = y - scrollAnchor;
        // Give downward reading room; returning to navigation takes less travel.
        if (Math.abs(delta) < (delta > 0 ? 96 : 24)) return;
        if (delta > 0 && y < 180) return;
        nav.classList.toggle('is-scroll-hidden', delta > 0);
        scrollAnchor = y;
    };
    window.addEventListener('scroll', onScroll, { ...options, passive: true });
    nav.addEventListener('focusin', showNavigation, options);
    mobile.addEventListener('change', showNavigation, options);

    const place = (link, x = null) => {
        if (!link) return;
        const box = nav.getBoundingClientRect();
        const rect = link.getBoundingClientRect();
        const left = x === null ? rect.left - box.left : Math.max(6, Math.min(box.width - rect.width - 6, x - box.left - rect.width / 2));
        nav.style.setProperty('--bubble-x', `${left}px`);
        nav.style.setProperty('--bubble-y', `${rect.top - box.top}px`);
        nav.style.setProperty('--bubble-width', `${rect.width}px`);
        nav.style.setProperty('--bubble-height', `${rect.height}px`);
    };
    const restore = () => place(links.find(link => link.getAttribute('aria-current') === 'page') ?? links[0]);
    const preview = link => links.forEach(item => item.classList.toggle('is-gesture-target', item === link));
    const nearest = x => links.reduce((best, link) => {
        const center = item => { const r = item.getBoundingClientRect(); return r.left + r.width / 2; };
        return Math.abs(center(link) - x) < Math.abs(center(best) - x) ? link : best;
    }, links[0]);
    const end = (event, cancelled) => {
        if (event.pointerId !== pointer) return;
        const target = candidate;
        const rect = nav.getBoundingClientRect();
        const inside = event.clientX >= rect.left && event.clientX <= rect.right && event.clientY >= rect.top - 24 && event.clientY <= rect.bottom + 24;
        pointer = null;
        nav.classList.remove('is-dragging');
        preview(null);
        if (nav.hasPointerCapture(event.pointerId)) nav.releasePointerCapture(event.pointerId);
        const handled = moved || pointerType === 'touch';
        suppressClick = !cancelled && handled;
        if (!cancelled && handled && inside && target) {
            // Settle at the released destination, without a flash back to the old tab.
            place(target);
            // Handle touch release directly: browsers can omit/delay the click
            // after a cancelled drag. Consume any compatibility click, too.
            const navigate = async () => {
                try { await callback.invokeMethodAsync(NAVIGATE, target.getAttribute('href')); }
                catch { restore(); }
            };
            void navigate();
        } else restore();
    };
    nav.addEventListener('pointerdown', event => {
        // A fresh interaction is never a compatibility click from the previous
        // touch, even after resizing to the desktop navigation layout.
        suppressClick = false;
        if (!event.isPrimary || event.button !== 0 || !matchMedia('(max-width: 47.999rem)').matches || !event.target.closest('a')) return;
        pointer = event.pointerId;
        pointerType = event.pointerType;
        candidate = nearest(event.clientX);
        startX = event.clientX;
        startY = event.clientY;
        moved = false;
    }, options);
    nav.addEventListener('pointermove', event => {
        if (event.pointerId !== pointer) return;
        if (!moved && Math.abs(event.clientX - startX) < 7) return;
        if (!moved && Math.abs(event.clientY - startY) > Math.abs(event.clientX - startX)) { pointer = null; restore(); return; }
        moved = true;
        nav.setPointerCapture(pointer);
        nav.classList.add('is-dragging');
        candidate = nearest(event.clientX);
        preview(candidate);
        place(candidate, event.clientX);
    }, options);
    nav.addEventListener('pointerup', event => end(event, false), options);
    nav.addEventListener('dragstart', event => event.preventDefault(), options);
    nav.addEventListener('pointercancel', event => end(event, true), options);
    nav.addEventListener('lostpointercapture', event => {
        // Touch implicitly captures on the starting link. Transferring capture to
        // the nav bubbles a loss from that child; it is NOT a cancelled gesture.
        if (event.target !== nav || event.pointerId !== pointer) return;
        pointer = null;
        nav.classList.remove('is-dragging');
        preview(null);
        clearPress();
        restore();
    }, options);
    nav.addEventListener('click', event => {
        if (suppressClick && event.detail !== 0) { event.preventDefault(); event.stopImmediatePropagation(); suppressClick = false; }
    }, { ...options, capture: true });
    nav.addEventListener('contextmenu', event => {
        // A held touch belongs to this gesture, not the browser's link preview.
        if (pointer !== null && pointerType === 'touch') event.preventDefault();
    }, options);
    const cancelGesture = () => {
        const captured = pointer;
        pointer = null;
        nav.classList.remove('is-dragging');
        preview(null);
        if (captured !== null && nav.hasPointerCapture(captured)) nav.releasePointerCapture(captured);
        restore();
    };
    window.addEventListener('blur', cancelGesture, options);
    controller.signal.addEventListener('abort', cancelGesture, { once: true });
    const mutation = new MutationObserver(() => { showNavigation(); if (pointer === null) restore(); });
    mutation.observe(nav, { subtree: true, attributes: true, attributeFilter: ['aria-current'] });
    const resize = new ResizeObserver(() => { if (pointer === null) restore(); });
    resize.observe(nav);
    nav.classList.add('has-gesture');
    restore();
    instances.set(nav, { controller, mutation, resize });
}

export function dispose(nav) {
    const state = instances.get(nav);
    if (!state) return;
    state.controller.abort();
    state.mutation.disconnect();
    state.resize.disconnect();
    nav.classList.remove('has-gesture', 'is-dragging', 'is-scroll-hidden');
    instances.delete(nav);
}
