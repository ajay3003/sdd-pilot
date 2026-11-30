using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Tests;

/// <summary>
/// Events on a component that keeps rendering while its background loads finish (grouping, story status, debounced queries, counts …). An element
/// found on the test thread can be re-rendered before the event is dispatched; its event-handler id is then unknown and the event is refused
/// (UnknownEventHandlerIdException) — and bUnit also records the refusal as an unhandled renderer error, so a retry cannot repair it. Finding the
/// element and raising the event therefore happen as ONE step on the renderer's dispatcher: no render can come in between, so the element is the
/// current render's and the event is dispatched exactly once. No sleeps, no retries.
/// </summary>
internal static class StableEvents
{
    public static void Raise<TComponent>(IRenderedComponent<TComponent> cut, Func<IElement> find, Action<IElement> raise) where TComponent : IComponent =>
        cut.InvokeAsync(() => raise(find())).GetAwaiter().GetResult();

    public static void Click<TComponent>(IRenderedComponent<TComponent> cut, Func<IElement> find) where TComponent : IComponent =>
        Raise(cut, find, e => e.Click());
}
