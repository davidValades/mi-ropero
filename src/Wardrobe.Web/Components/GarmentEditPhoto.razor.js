const instances = new WeakMap();

export function initialize(element) {
    dispose(element);
    const form = element.closest('form, .garment-information');
    if (!form) return;
    const header = element.querySelector('.edit-photo-context');
    const scroller = element.closest('.garment-modal');
    const modalHeading = scroller?.querySelector('.garment-modal-head');
    const controller = new AbortController();
    const reduced = matchMedia('(prefers-reduced-motion: reduce)');
    if (scroller) scroller.scrollTop = 0;
    let frame = 0;
    const update = () => {
        frame = 0;
        if (!element.isConnected || !header.clientWidth) return;
        const y = scroller ? scroller.scrollTop : window.scrollY;
        const rootTop = scroller ? scroller.getBoundingClientRect().top : 0;
        const headingHeight = modalHeading && getComputedStyle(modalHeading).position === 'sticky' ? modalHeading.getBoundingClientRect().height : 0;
        const viewportHeight = window.visualViewport?.height ?? window.innerHeight;
        const short = viewportHeight < 480 || (scroller && scroller.clientHeight - headingHeight < 180);
        const padding = scroller ? parseFloat(getComputedStyle(scroller).paddingTop) || 0 : 0;
        const top = Math.max(0, headingHeight - padding);
        const width = Math.min(200, header.clientWidth * .65);
        const largeHeight = width * 1.25;
        const start = form.getBoundingClientRect().top + y - rootTop - top;
        const progress = short || reduced.matches ? 1 : Math.max(0, Math.min(1, (y - start) / Math.max(120, largeHeight - 60)));
        const eased = progress * progress * (3 - 2 * progress);
        element.style.setProperty('--edit-photo-top', `${top}px`);
        element.style.setProperty('--edit-photo-width', `${width}px`);
        element.style.setProperty('--edit-photo-reserve', `${short || reduced.matches ? 0 : Math.max(0, largeHeight - 72 + 16)}px`);
        element.style.setProperty('--edit-photo-scale', `${1 + (48 / width - 1) * eased}`);
        element.style.setProperty('--edit-photo-x', `${(header.clientWidth - width) / 2 * (1 - eased) + 8 * eased}px`);
        element.style.setProperty('--edit-photo-progress', `${eased}`);
        element.style.setProperty('--edit-photo-panel', `${Math.min(1, eased * 4)}`);
        element.style.setProperty('--edit-photo-y', `${2 + 4 * eased}px`);
        element.classList.toggle('edit-photo-static', short);
    };
    const schedule = () => { if (!frame) frame = requestAnimationFrame(update); };
    const options = { signal: controller.signal, passive: true };
    (scroller ?? window).addEventListener('scroll', schedule, options);
    window.addEventListener('resize', schedule, options);
    window.visualViewport?.addEventListener('resize', schedule, options);
    reduced.addEventListener('change', schedule, { signal: controller.signal });
    const resize = new ResizeObserver(schedule);
    resize.observe(header);
    if (modalHeading) resize.observe(modalHeading);
    if (scroller) resize.observe(scroller);
    instances.set(element, { controller, resize, cancel: () => { if (frame) cancelAnimationFrame(frame); } });
    update();
}

export function dispose(element) {
    const state = instances.get(element);
    if (!state) return;
    state.controller.abort();
    state.resize.disconnect();
    state.cancel();
    instances.delete(element);
}
