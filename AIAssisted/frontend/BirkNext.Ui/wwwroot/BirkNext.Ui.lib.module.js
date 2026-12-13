// BirkNext UI kit JS initializer (loaded by Blazor for every app that references the kit).
// «detailstoggle»: the native toggle event of <details> with the element's real open state, so the kit's Details can tell
// the user's click from the echo of its own render (see DetailsToggleEventArgs.cs). Registering after the first render is fine:
// Blazor attaches the browser listener for handlers that already exist.
function registerDetailsToggle(blazor) {
    const b = blazor ?? globalThis.Blazor;
    if (!b || typeof b.registerCustomEventType !== 'function' || globalThis.__birknextUiDetailsToggle) return;
    b.registerCustomEventType('detailstoggle', {
        browserEventName: 'toggle',
        createEventArgs: e => ({ open: !!(e.target && e.target.open) }),
    });
    globalThis.__birknextUiDetailsToggle = true;
}

export function beforeStart() { registerDetailsToggle(); }
export function afterStarted(blazor) { registerDetailsToggle(blazor); }
