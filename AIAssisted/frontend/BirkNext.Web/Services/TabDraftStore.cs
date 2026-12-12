using System.Text.Json;
using Microsoft.JSInterop;

namespace BirkNext.Web.Services;

/// <summary>
/// Unsaved, per-tab work that should survive a reload of the page (a scenario selection, export field values not yet saved as the project's
/// settings). Kept in the browser tab's sessionStorage only: it is never shared, never sent to the API and is gone when the tab closes. Storage
/// can be unavailable (private window, blocked site data, prerendering); every read and write then quietly does nothing and the page works as
/// before.
/// </summary>
public static class TabDraftStore
{
    public const string Prefix = "birknext.tab.";

    public static string SelectionKey(string projectKey) => $"{Prefix}tps-selection.{projectKey}";

    public static string ExportSettingsKey(string projectKey) => $"{Prefix}adx-settings.{projectKey}";

    /// <summary>Finn og forstå's search, filters and work queue for this tab and project (kept when the tester comes back from Plan &amp; prepare).</summary>
    public static string DiscoverFilterKey(string projectKey) => $"{Prefix}mtd-filter.{projectKey}";

    /// <summary>
    /// The same, for one workspace: Manual Testing and Technical Testing each remember their own search and filters (Technical under
    /// «technical|project»). Every page that hands Finn og forstå a filter writes it here, for the workspace it opens (2026-12-12: the drill-throughs
    /// wrote the manual key while Technical Testing read its own, so «Test nå» and the figures lost their selection there).
    /// </summary>
    public static string DiscoverFilterKey(string projectKey, bool technical) => DiscoverFilterKey(technical ? $"technical|{projectKey}" : projectKey);

    /// <summary>Finn og forstå's working context for this tab and project: the user story group, the open scenario and the tab (restored on return).</summary>
    public static string DiscoverContextKey(string projectKey) => $"{Prefix}mtd-context.{projectKey}";

    /// <summary>Planlegg og klargjør's «Vis teknisk innhold» for this tab and project: the tester's explicit choice survives F5 (BUG-003, 2026-11-27).</summary>
    public static string PlanTechnicalKey(string projectKey) => $"{Prefix}mtp-technical.{projectKey}";

    /// <summary>Testoversikt's open follow-up list, its search, filters and open groups for this tab and project (UX-107: restored on return).</summary>
    public static string OverviewFollowUpKey(string projectKey) => $"{Prefix}mto-followup.{projectKey}";

    /// <summary>The test cases a Testoversikt figure handed over to Planlegg og klargjør (V12, 2026-11-27): exactly that population, across plans.</summary>
    public static string PlanCaseSelectionKey(string projectKey) => $"{Prefix}mtp-cases.{projectKey}";

    public static async Task<T?> ReadAsync<T>(IJSRuntime js, string key)
    {
        try
        {
            var raw = await js.InvokeAsync<string?>("sessionStorage.getItem", key);
            return string.IsNullOrWhiteSpace(raw) ? default : JsonSerializer.Deserialize<T>(raw);
        }
        catch (Exception e) when (e is JSException or JsonException or InvalidOperationException or TaskCanceledException or NotSupportedException) { return default; }
    }

    public static async Task WriteAsync<T>(IJSRuntime js, string key, T value)
    {
        try { await js.InvokeVoidAsync("sessionStorage.setItem", key, JsonSerializer.Serialize(value)); }
        catch (Exception e) when (e is JSException or InvalidOperationException or TaskCanceledException or NotSupportedException) { }
    }

    public static async Task RemoveAsync(IJSRuntime js, string key)
    {
        try { await js.InvokeVoidAsync("sessionStorage.removeItem", key); }
        catch (Exception e) when (e is JSException or InvalidOperationException or TaskCanceledException or NotSupportedException) { }
    }
}
