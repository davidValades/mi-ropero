(() => {
    const dialogs = new Map();
    const modeMenus = new Map();
    const combinationBars = new Map();
    const releaseDialog = id => { const cleanup = dialogs.get(id); dialogs.delete(id); cleanup?.(); };
    window.wardrobeUi = {
        focusById(id) {
            const target = document.getElementById(id);
            target?.focus();
            const bar = target?.closest('.editor-combination-bar');
            if (!bar || target.closest('.mode-menu')) return;
            const scrollport = bar.closest('.garment-modal');
            const top = Math.max(0, scrollport?.getBoundingClientRect().top ?? 0);
            const bottom = scrollport?.getBoundingClientRect().bottom ?? innerHeight - parseFloat(getComputedStyle(bar).bottom);
            const bounds = bar.getBoundingClientRect();
            if (bounds.height <= bottom - top && bounds.bottom > bottom)
                bar.scrollIntoView({block:'end'});
        },
        focusWithinDialogById(id) { const target = document.getElementById(id); if (target?.closest('[role="dialog"]')) target.focus(); },
        prepareModeKeys(id) {
            const target = document.getElementById(id);
            if (!target || target.dataset.modeKeys) return;
            target.dataset.modeKeys = 'true';
            target.addEventListener('keydown', e => {
                if (['ArrowUp', 'ArrowDown', 'Home', 'End'].includes(e.key)) e.preventDefault();
            });
        },
        prepareModeMenu(id, triggerId) {
            if (modeMenus.has(id)) { modeMenus.get(id).update(); return; }
            const menu = document.getElementById(id), trigger = document.getElementById(triggerId);
            if (!menu || !trigger) return;
            const scrollport = menu.closest('.garment-modal');
            const update = () => {
                if (!menu.isConnected) return;
                const gap = parseFloat(getComputedStyle(document.documentElement).fontSize) * .5;
                const port = scrollport?.getBoundingClientRect();
                const top = Math.max(0, port?.top ?? 0);
                const availableAbove = trigger.getBoundingClientRect().top - gap - top - 8;
                const padding = parseFloat(getComputedStyle(menu).paddingTop) * 2 + 2;
                const optionHeight = Math.max(44, ...[...menu.children].map(option => option.getBoundingClientRect().height));
                // In a short viewport, an enlarged notice can leave too little room above the trigger.
                // Keep a complete option reachable using the dialog's available viewport instead.
                if (availableAbove < optionHeight + padding) {
                    const bottom = Math.min(innerHeight, port?.bottom ?? innerHeight);
                    const left = Math.max(8, port?.left + 8 || 8);
                    const right = Math.min(innerWidth - 8, port ? port.right - 8 : innerWidth - 8);
                    menu.style.position = 'fixed'; menu.style.bottom = 'auto';
                    menu.style.top = `${top + 8}px`;
                    menu.style.left = `${Math.max(left, Math.min(trigger.getBoundingClientRect().left, right - menu.getBoundingClientRect().width))}px`;
                    menu.style.maxHeight = `${Math.max(44, bottom - top - 16)}px`;
                } else {
                    for (const property of ['position','bottom','top','left']) menu.style.removeProperty(property);
                    menu.style.maxHeight = `${availableAbove}px`;
                }
                if (menu.contains(document.activeElement)) document.activeElement.scrollIntoView({block:'nearest'});
            };
            let frame;
            const resize = () => { cancelAnimationFrame(frame); frame = requestAnimationFrame(update); };
            const observer = new ResizeObserver(resize);
            observer.observe(trigger);
            window.addEventListener('resize', resize);
            window.addEventListener('scroll', resize);
            scrollport?.addEventListener('scroll', resize);
            window.visualViewport?.addEventListener('resize', resize);
            modeMenus.set(id, { update, cleanup() {
                cancelAnimationFrame(frame); observer.disconnect();
                window.removeEventListener('resize', resize);
                window.removeEventListener('scroll', resize);
                scrollport?.removeEventListener('scroll', resize);
                window.visualViewport?.removeEventListener('resize', resize);
            } });
            update();
            window.wardrobeUi.prepareModeKeys(id);
        },
        releaseModeMenu(id) { modeMenus.get(id)?.cleanup(); modeMenus.delete(id); },
        prepareCombinationBar(id) {
            const editor = document.getElementById(id), bar = editor?.querySelector('.editor-combination-bar');
            const existing = combinationBars.get(id);
            if (existing?.bar === bar && bar) { existing.update(); return; }
            existing?.cleanup(); combinationBars.delete(id);
            if (!editor || !bar) return;
            const navigation = document.querySelector('.app-navigation');
            const update = () => {
                if (!editor.isConnected) return;
                const gap = parseFloat(getComputedStyle(document.documentElement).fontSize) * .5;
                // The fixed navigation can grow when labels wrap or text is enlarged.
                const height = !editor.closest('.garment-modal') && navigation && getComputedStyle(navigation).position === 'fixed'
                    ? navigation.getBoundingClientRect().height : 0;
                const offset = editor.closest('.garment-modal') ? 0 : height + gap;
                editor.style.setProperty('--editor-navigation-gap', `${offset}px`);
                editor.style.setProperty('--editor-obstruction-height', `${bar.getBoundingClientRect().height + offset + gap}px`);
            };
            const observer = new ResizeObserver(update);
            if (navigation) observer.observe(navigation);
            observer.observe(bar);
            window.addEventListener('resize', update);
            combinationBars.set(id, { bar, update, cleanup() {
                observer.disconnect(); window.removeEventListener('resize', update);
                editor.style.removeProperty('--editor-navigation-gap');
                editor.style.removeProperty('--editor-obstruction-height');
            } });
            update();
        },
        releaseCombinationBar(id) { combinationBars.get(id)?.cleanup(); combinationBars.delete(id); },
        activateDialog(id, returnFocusId) {
            if (dialogs.has(id)) return;
            const dialog = document.getElementById(id);
            if (!dialog) return;
            const previousOverflow = document.body.style.overflow;
            const inert = [];
            for (let node = dialog; node.parentElement; node = node.parentElement) {
                for (const sibling of node.parentElement.children) {
                    if (sibling !== node) { inert.push([sibling, sibling.inert]); sibling.inert = true; }
                }
                if (node.parentElement === document.body) break;
            }
            document.body.style.overflow = 'hidden';
            const controls = () => [...dialog.querySelectorAll('button,input,a[href],summary,select,textarea,[tabindex]')]
                .filter(el => !el.disabled && el.tabIndex >= 0 && el.getClientRects().length && !el.closest('[hidden],[inert]'));
            const keydown = e => {
                if (e.key !== 'Tab') return;
                const all = controls(), first = all[0], last = all.at(-1);
                if (!first) { e.preventDefault(); dialog.focus(); return; }
                if (e.shiftKey && (document.activeElement === first || document.activeElement === dialog) ||
                    !e.shiftKey && (document.activeElement === last || !dialog.contains(document.activeElement))) {
                    e.preventDefault(); (e.shiftKey ? last : first).focus();
                }
            };
            dialog.addEventListener('keydown', keydown);
            // Removed candidate/guard controls otherwise leave focus on BODY, losing Escape.
            const observer = new MutationObserver(() => {
                if (dialog.isConnected && !dialog.contains(document.activeElement)) (controls()[0] ?? dialog).focus();
            });
            observer.observe(dialog, { childList: true, subtree: true });
            dialogs.set(id, () => {
                observer.disconnect();
                dialog.removeEventListener('keydown', keydown);
                for (const [node, wasInert] of inert) node.inert = wasInert;
                document.body.style.overflow = previousOverflow;
                const target = document.getElementById(returnFocusId) ?? document.querySelector('main');
                if (target) { if (!target.hasAttribute('tabindex') && target.tagName === 'MAIN') target.tabIndex = -1; target.focus(); }
            });
            (controls()[0] ?? dialog).focus();
        },
        deactivateDialog: releaseDialog,
        recoverDialogCleanup: releaseDialog
    };
})();
