// 2026-12-03: paste a screenshot (Ctrl+V) into a test case or a test execution. Only images (PNG, JPEG, GIF, WebP) are taken from the clipboard;
// the bytes go to .NET, which uploads them with the same rules as a chosen file. Nothing is read from the clipboard until the person pastes.
window.birknextPaste = {
    attach: function (element, dotNetRef) {
        if (!element || element.__birknextPaste) return;
        const handler = async function (e) {
            const items = (e.clipboardData && e.clipboardData.items) || [];
            for (let i = 0; i < items.length; i++) {
                const item = items[i];
                if (item.kind !== 'file' || !/^image\/(png|jpeg|gif|webp)$/.test(item.type)) continue;
                const file = item.getAsFile();
                if (!file) continue;
                e.preventDefault();
                if (file.size > 10 * 1024 * 1024) { await dotNetRef.invokeMethodAsync('OnPasteRefused', 'Bildet er større enn 10 MB.'); return; }
                const bytes = new Uint8Array(await file.arrayBuffer());
                await dotNetRef.invokeMethodAsync('OnPasted', item.type, bytes);
                return;
            }
            await dotNetRef.invokeMethodAsync('OnPasteRefused', 'Utklippstavlen inneholder ikke et bilde. Ta et skjermbilde (for eksempel Windows + Shift + S) og lim det inn her.');
        };
        element.addEventListener('paste', handler);
        element.__birknextPaste = handler;
    },
    detach: function (element) {
        if (element && element.__birknextPaste) {
            element.removeEventListener('paste', element.__birknextPaste);
            delete element.__birknextPaste;
        }
    }
};
