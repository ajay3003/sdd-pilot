namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-13 (user: move Logging into System Settings): where Logging lives. Split the same day (user-approved): three places, each where it is used —
/// <list type="bullet">
/// <item>Log levels (levels, seed panel, stored logs): System Settings › Configuration › Logging (<c>admin/system-settings?section=logging</c>).</item>
/// <item>Live log: System Settings › Diagnostics › Live log (<c>admin/system-settings?section=live-log</c>).</item>
/// <item>Unattended login trace: «Last run» right below «Validate unattended login», in Target Environments › Authentication
/// (<c>admin/system-settings?section=target-environments&amp;tab=auth&amp;focus=unattended-trace</c>).</item>
/// </list>
/// The old <c>/logging</c> page and the old <c>…section=logging&amp;tab=live|trace</c> addresses only redirect; every in-app link uses these addresses directly.
/// </summary>
public static class LoggingRoutes
{
    public const string SectionId = "logging";
    public const string LiveSectionId = "live-log";

    /// <summary>The former tab keys of the Logging section (2026-12-13, before the split); old links and bookmarks still carry them.</summary>
    public const string Levels = "levels";
    public const string Live = "live";
    public const string Trace = "trace";

    /// <summary>The <c>focus=</c> value that opens Target Environments › Authentication on the unattended login and scrolls to «Last run».</summary>
    public const string TraceFocus = "unattended-trace";

    /// <summary>The retired page address, kept only as a redirect (old bookmarks and links).</summary>
    public const string LegacyRoute = "logging";

    /// <summary>System Settings › Logging (log levels), relative to the app base (for NavigationManager).</summary>
    public static string LevelsSection() => $"admin/system-settings?section={SectionId}";

    /// <summary>System Settings › Diagnostics › Live log.</summary>
    public static string LiveSection() => $"admin/system-settings?section={LiveSectionId}";

    /// <summary>The unattended login's «Last run» (steps and screenshots), next to its setup.</summary>
    public static string TraceSection() => $"admin/system-settings?section=target-environments&tab=auth&focus={TraceFocus}";

    /// <summary>Where an old view key (levels, live, trace; anything else is levels) lives now.</summary>
    public static string Section(string? view = null) => Normalize(view) switch
    {
        Live => LiveSection(),
        Trace => TraceSection(),
        _ => LevelsSection(),
    };

    /// <summary>The same address as a root-relative link (href).</summary>
    public static string Href(string? view = null) => "/" + Section(view);

    /// <summary>levels, live or trace; anything else is levels.</summary>
    public static string Normalize(string? tab) =>
        tab?.Trim().ToLowerInvariant() is Live or Trace ? tab.Trim().ToLowerInvariant() : Levels;
}
