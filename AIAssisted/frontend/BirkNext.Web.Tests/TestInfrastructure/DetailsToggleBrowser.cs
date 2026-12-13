using AngleSharp.Dom;
using BirkNext.Ui;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace BirkNext.Web.Tests.TestInfrastructure;

/// <summary>
/// What a browser does with &lt;details&gt; that bUnit does not: a «toggle» event for EVERY change of the open attribute — the user's click,
/// and also each render that adds or removes the attribute (and each element created open). A component that answers its own render's
/// toggle with another state change never settles: the Pipeline Review › Flow flicker (2026-12-13). <see cref="Click"/> plays the user's click,
/// then <see cref="Settle"/> replays those render echoes until nothing changes and reports how many it took.
/// Elements are tracked by <c>keyAttribute</c> (e.g. data-pipeline), the way the browser keeps one element per keyed row.
/// </summary>
internal sealed class DetailsToggleBrowser<TComponent> where TComponent : IComponent
{
    private readonly IRenderedComponent<TComponent> _cut;
    private readonly string _selector;
    private readonly string _keyAttribute;
    private readonly Dictionary<string, bool> _dom = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _rendered = new(StringComparer.Ordinal);

    public DetailsToggleBrowser(IRenderedComponent<TComponent> cut, string selector, string keyAttribute)
    {
        (_cut, _selector, _keyAttribute) = (cut, selector, keyAttribute);
        // Every element counts as just written: one created open fires toggle once too (the first Settle replays it).
        foreach (var (key, _) in Current()) _dom[key] = false;
    }

    /// <summary>Toggle events raised since the last user action (render echoes included).</summary>
    public int Events { get; private set; }

    /// <summary>Whether each tracked details element is open in the (simulated) DOM.</summary>
    public IReadOnlyDictionary<string, bool> Dom => _dom;

    /// <summary>The user clicks the summary of the details element with this key: the element flips, the browser fires toggle; then renders settle.</summary>
    public int Click(string key)
    {
        Events = 0;
        _dom[key] = !_dom.GetValueOrDefault(key);
        Fire(key, _dom[key]);
        return Settle();
    }

    /// <summary>Replays the browser's toggle for every open attribute a render changed, until a render changes none (or <paramref name="maxRounds"/>
    /// is reached). Returns the number of rounds that still had echoes: 0 when a render is final, maxRounds when it loops for ever.</summary>
    public int Settle(int maxRounds = 20)
    {
        for (var round = 0; round < maxRounds; round++)
        {
            var echoes = new List<(string Key, bool Open)>();
            foreach (var (key, open) in Current())
            {
                var written = !_rendered.TryGetValue(key, out var before) || before != open; // Blazor writes only attributes whose value changed
                _rendered[key] = open;
                if (written && _dom.GetValueOrDefault(key) != open) { _dom[key] = open; echoes.Add((key, open)); }
            }
            if (echoes.Count == 0) return round;
            foreach (var (key, open) in echoes) Fire(key, open);
        }
        return maxRounds;
    }

    private void Fire(string key, bool open)
    {
        Events++;
        _cut.InvokeAsync(() => _cut.Find($"{_selector}[{_keyAttribute}='{key}']")
            .TriggerEventAsync("ondetailstoggle", new DetailsToggleEventArgs { Open = open })).GetAwaiter().GetResult();
    }

    private IEnumerable<(string Key, bool Open)> Current() =>
        _cut.FindAll(_selector).Select(e => (e.GetAttribute(_keyAttribute) ?? "", e.HasAttribute("open"))).ToList();
}
