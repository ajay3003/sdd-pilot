using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// «Does the page keep re-rendering when nobody touches it?» (2026-12-13, the Pipeline Review › Flow › aspire-validation flicker): a
/// MutationObserver on the whole document plus a capture listener for details «toggle» events. <see cref="AssertStableAsync"/> waits until the
/// DOM has been idle for <c>idleMs</c> (loads, toasts and focus moves finish), then watches a further <c>windowMs</c> and expects no change at all.
/// A render loop never goes idle: the wait fails and the message lists what kept changing (mutation type and the nearest data-testid).
/// The observer survives client-side navigation; a full page load installs it again.
/// </summary>
public static class StableRender
{
    public sealed record Result(int Mutations, int Toggles, IReadOnlyList<string> Samples)
    {
        public override string ToString() => $"{Mutations} DOM mutations, {Toggles} toggle events{(Samples.Count > 0 ? " · " + string.Join(" | ", Samples) : "")}";
    }

    private const string Install = """
        () => {
          if (window.__bnStable) return;
          const s = window.__bnStable = { mutations: 0, toggles: 0, samples: [], last: performance.now() };
          const where = n => {
            const e = n && n.nodeType === 1 ? n : n && n.parentElement;
            if (!e) return '?';
            const t = e.closest('[data-testid]');
            return e.tagName.toLowerCase() + (t ? '@' + t.getAttribute('data-testid') + (t.dataset.pipeline ? '[' + t.dataset.pipeline + ']' : '') : '');
          };
          const note = text => { s.last = performance.now(); if (s.samples.length < 12 && !s.samples.includes(text)) s.samples.push(text); };
          new MutationObserver(list => { for (const m of list) { s.mutations++; note(m.type + (m.attributeName ? ':' + m.attributeName : '') + ' ' + where(m.target)); } })
            .observe(document.documentElement, { subtree: true, childList: true, attributes: true, characterData: true });
          document.addEventListener('toggle', e => { s.toggles++; note('toggle ' + where(e.target)); }, true);
        }
        """;

    private const string Reset = "() => { const s = window.__bnStable; s.mutations = 0; s.toggles = 0; s.samples = []; }";
    private const string Read = "() => { const s = window.__bnStable; return [s.mutations, s.toggles, ...s.samples]; }";

    /// <summary>Waits for <paramref name="idleMs"/> without any DOM change (at most <paramref name="maxWaitMs"/>), then counts changes for
    /// <paramref name="windowMs"/>. Throws when the page never goes idle, with what kept changing.</summary>
    public static async Task<Result> MeasureAsync(IPage page, int idleMs = 1500, int windowMs = 3000, int maxWaitMs = 30000)
    {
        await page.EvaluateAsync(Install);
        await page.EvaluateAsync(Reset);
        try
        {
            await page.WaitForFunctionAsync("ms => performance.now() - window.__bnStable.last >= ms", idleMs,
                new() { Timeout = maxWaitMs, PollingInterval = 100 });
        }
        catch (TimeoutException)
        {
            var busy = await ReadAsync(page);
            throw new InvalidOperationException($"The page never stayed unchanged for {idleMs} ms within {maxWaitMs} ms (a render loop or a poll): {busy}");
        }
        await page.EvaluateAsync(Reset);
        await page.WaitForTimeoutAsync(windowMs);
        return await ReadAsync(page);
    }

    /// <summary>Asserts the page is idle: no DOM mutation and no toggle event in a <paramref name="windowMs"/> window after it settled.
    /// Returns the measurement for the report.</summary>
    public static async Task<Result> AssertStableAsync(IPage page, string where, int idleMs = 1500, int windowMs = 3000, int maxWaitMs = 30000)
    {
        var result = await MeasureAsync(page, idleMs, windowMs, maxWaitMs);
        result.Mutations.Should().Be(0, $"{where} must not change while nobody touches it ({result})");
        result.Toggles.Should().Be(0, $"{where}: no disclosure opens or closes by itself ({result})");
        return result;
    }

    private static async Task<Result> ReadAsync(IPage page)
    {
        var raw = await page.EvaluateAsync<System.Text.Json.JsonElement>(Read);
        var items = raw.EnumerateArray().ToList();
        return new(items[0].GetInt32(), items[1].GetInt32(), [.. items.Skip(2).Select(i => i.GetString() ?? "")]);
    }
}
