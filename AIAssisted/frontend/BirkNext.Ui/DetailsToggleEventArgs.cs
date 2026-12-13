using Microsoft.AspNetCore.Components;

namespace BirkNext.Ui;

/// <summary>The native «toggle» event of a details element, with the state the element is in when the event is handled.
/// The plain toggle event carries no state, and the browser fires it for every change of the open attribute: the user's click and
/// Blazor's own render alike. Guessing the new state («!Open») turned each render into another toggle and the disclosure flickered
/// open/closed for ever (Pipeline Review › Flow, 2026-12-13). Registered in BirkNext.Ui.lib.module.js.</summary>
public sealed class DetailsToggleEventArgs : EventArgs
{
    /// <summary>Whether the details element is open now.</summary>
    public bool Open { get; set; }
}

/// <summary>Binds <c>@ondetailstoggle</c> (browser event: toggle) to <see cref="DetailsToggleEventArgs"/>. The class must be called EventHandlers:
/// under any other name the Razor compiler does not see the event and silently writes «@ondetailstoggle» as a plain text attribute.</summary>
[EventHandler("ondetailstoggle", typeof(DetailsToggleEventArgs), enableStopPropagation: true, enablePreventDefault: true)]
public static partial class EventHandlers
{
}
