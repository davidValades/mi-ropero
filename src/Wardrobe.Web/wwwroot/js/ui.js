(() => {
    const dialogs = new Map();
    window.wardrobeUi = {
        focusById(id) { document.getElementById(id)?.focus(); },
        focusWithinDialogById(id) { const target = document.getElementById(id); if (target?.closest('[role="dialog"]')) target.focus(); },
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
        deactivateDialog(id) { const cleanup = dialogs.get(id); dialogs.delete(id); cleanup?.(); }
    };
})();
