namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (user: move Logging into System Settings): where Logging lives — System Settings → Logging, its view in the address
/// (<c>admin/system-settings?section=logging&amp;tab=levels|live|trace</c>). The old <c>/logging</c> page only redirects here; every in-app link
/// uses these addresses directly.
/// </summary>
public static class LoggingRoutes
{
    public const string SectionId = "logging";
    public const string Levels = "levels";
    public const string Live = "live";
    public const string Trace = "trace";

    /// <summary>The retired page address, kept only as a redirect (old bookmarks and links).</summary>
    public const string LegacyRoute = "logging";

    /// <summary>The System Settings address of a Logging view, relative to the app base (for NavigationManager).</summary>
    public static string Section(string? tab = null) =>
        $"admin/system-settings?section={SectionId}&tab={Uri.EscapeDataString(Normalize(tab))}";

    /// <summary>The same address as a root-relative link (href).</summary>
    public static string Href(string? tab = null) => "/" + Section(tab);

    /// <summary>levels, live or trace; anything else is levels.</summary>
    public static string Normalize(string? tab) =>
        tab?.Trim().ToLowerInvariant() is Live or Trace ? tab.Trim().ToLowerInvariant() : Levels;
}
