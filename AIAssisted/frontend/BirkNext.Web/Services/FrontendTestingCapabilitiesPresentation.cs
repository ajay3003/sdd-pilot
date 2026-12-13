using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>Where one testing capability of this BirkNext installation stands. Supported is never Available.</summary>
public enum FrontendTestingCapabilityState
{
    Available,
    Unavailable,
    RequiresSetup,
    NotSupported,
    /// <summary>The status could not be read (backend unreachable or not loaded yet).</summary>
    NotDetected,
    /// <summary>Depends on a Target Environment's own setup (authentication, paired browser); never judged here.</summary>
    TargetDependent,
}

/// <summary>
/// One capability: what it is, which review methods use it (one-to-many, no provider lock-in), its state, why, and at most one next action.
/// </summary>
public sealed record FrontendTestingCapability(
    string Id,
    string Group,
    string Name,
    string Description,
    IReadOnlyList<string> UsedBy,
    FrontendTestingCapabilityState State,
    string Reason,
    string? NextAction = null)
{
    /// <summary>2026-12-13: the technical name shown small under the plain <see cref="Name"/> («Playwright» under «Browser DOM»).</summary>
    public string? TechnicalName { get; init; }
    /// <summary>The review engines behind <see cref="FrontendTestingCapability.UsedBy"/>, to check whether a target has any of them switched on.</summary>
    public IReadOnlyList<FrontendQualityEngineId> Engines { get; init; } = [];
}

/// <summary>
/// 2026-12-13 (Frontend Testing Capabilities overhaul): one capability as a kit CheckRow — its kit state, the status words and tooltip, an
/// optional note for the active target and at most one fix (a link with <see cref="FixHref"/>, otherwise an action on this page).
/// </summary>
public sealed record FrontendTestingCapabilityRow(
    FrontendTestingCapability Capability,
    CheckState Status,
    string StatusText,
    string StatusTooltip,
    string? FixText,
    string? FixHref,
    bool NotConfiguredForTarget = false);

/// <summary>
/// Frontend Testing Capabilities: what this BirkNext installation can do, read from the capability status the page already loads.
/// It is not target readiness (Target Environments), not the review planner (Frontend Quality Review decides what runs at review time) and
/// not per-target configuration (Frontend Review Engines). It probes no remote target and runs nothing.
/// </summary>
public static class FrontendTestingCapabilitiesPresentation
{
    public const string Title = "Frontend Testing Capabilities";

    public const string Intro =
        "Shows which testing capabilities this BirkNext installation provides and which review methods use them. It does not say whether a target is ready or what a review will run: Frontend Quality Review decides that at review time. Which engines a target may use is configured separately under Frontend Review Engines.";

    public static readonly IReadOnlyList<string> Groups =
        ["Browser", "Performance", "Accessibility", "Security", "HTTP & network", "Authenticated testing", "Supporting runtime"];

    /// <summary>How to read this page, in four sentences that each separate two things people conflate.</summary>
    public static readonly IReadOnlyList<(string Term, string Meaning)> Reading =
    [
        ("Supported vs Available", "Supported means BirkNext can use the capability; Available means it is ready on this installation right now."),
        ("Installation vs target", "This page describes the installation. Whether a specific target can be tested is shown in Target Environments."),
        ("Capability vs review", "A capability being available does not run anything. Frontend Quality Review plans and runs engines per review."),
        ("Target-dependent", "Authenticated testing and the Browser Companion are set up per Target Environment, so their state is shown there, not here."),
    ];

    public static string StateLabel(FrontendTestingCapabilityState state) => state switch
    {
        FrontendTestingCapabilityState.Available => "Available",
        FrontendTestingCapabilityState.Unavailable => "Unavailable",
        FrontendTestingCapabilityState.RequiresSetup => "Requires setup",
        FrontendTestingCapabilityState.NotSupported => "Not supported",
        FrontendTestingCapabilityState.TargetDependent => "Set up per target",
        _ => "Not detected",
    };

    public static string Tone(FrontendTestingCapabilityState state) => state switch
    {
        FrontendTestingCapabilityState.Available => "ready",
        FrontendTestingCapabilityState.Unavailable or FrontendTestingCapabilityState.RequiresSetup => "needs-action",
        _ => "muted",
    };

    private static string Engine(FrontendQualityEngineId id) => FrontendQualityActiveEngines.DisplayName(id);

    /// <summary>Builds every capability from the loaded status report. A null report means the status could not be read.</summary>
    public static IReadOnlyList<FrontendTestingCapability> Build(FrontendQualityEngineStatusReportDto? status)
    {
        (FrontendTestingCapabilityState, string, string?) FromEngine(FrontendQualityEngineIdDto id, string readyReason)
        {
            if (status is null) return (FrontendTestingCapabilityState.NotDetected, "The capability status could not be read from the BirkNext backend.", "Refresh local capabilities");
            var engine = status.Engines.FirstOrDefault(e => e.EngineId == id);
            if (engine is null) return (FrontendTestingCapabilityState.NotDetected, "This backend does not report the capability.", null);
            if (!engine.Layer1Allowed) return (FrontendTestingCapabilityState.NotSupported, "Not allowed by this installation's policy.", null);
            if (!engine.Layer2Enabled) return (FrontendTestingCapabilityState.RequiresSetup, "Switched off for this installation.", "Turn it on under Technical details (Edit settings)");
            if (engine.Layer3Readiness?.IsAvailable != true)
                return (FrontendTestingCapabilityState.Unavailable,
                    engine.Layer3Readiness?.StatusReason is { Length: > 0 } reason ? reason : "Its local runtime prerequisite is not available.", "Refresh local capabilities");
            return (FrontendTestingCapabilityState.Available, readyReason, null);
        }

        var (browserState, browserReason, browserAction) = FromEngine(FrontendQualityEngineIdDto.BrowserRuntime, "The BirkNext browser can render pages and expose their DOM.");
        var (axeState, axeReason, axeAction) = FromEngine(FrontendQualityEngineIdDto.Accessibility, "Accessibility rules can run in a Browser DOM.");
        var (lhState, lhReason, lhAction) = FromEngine(FrontendQualityEngineIdDto.Lighthouse, "Node runtime and a Chromium/CDP target are available for lab runs.");
        var (zapState, zapReason, zapAction) = FromEngine(FrontendQualityEngineIdDto.PassiveSecurity, "The passive scanner container can start. It never runs an active scan.");

        return
        [
            new("browser-dom", "Browser", "Browser DOM", "A browser BirkNext controls, used to render pages and read their DOM.",
                [Engine(FrontendQualityEngineId.BrowserRuntime), Engine(FrontendQualityEngineId.Accessibility)], browserState, browserReason, browserAction)
                { TechnicalName = "Playwright", Engines = [FrontendQualityEngineId.BrowserRuntime, FrontendQualityEngineId.Accessibility] },
            new("lighthouse", "Performance", "Lab performance measurement", "Node runtime plus a Chromium/CDP target for Lighthouse lab measurements.",
                [Engine(FrontendQualityEngineId.Lighthouse)], lhState, lhReason, lhAction)
                { TechnicalName = "Lighthouse (Node + Chromium/CDP)", Engines = [FrontendQualityEngineId.Lighthouse] },
            new("axe", "Accessibility", "Accessibility rules", "Automated WCAG rule checks run inside a Browser DOM.",
                [Engine(FrontendQualityEngineId.Accessibility)], axeState, axeReason, axeAction)
                { TechnicalName = "axe-core", Engines = [FrontendQualityEngineId.Accessibility] },
            new("zap", "Security", "Passive security scanner", "Observes responses for security issues without attacking the target.",
                [Engine(FrontendQualityEngineId.PassiveSecurity)], zapState, zapReason, zapAction)
                { TechnicalName = "OWASP ZAP (container)", Engines = [FrontendQualityEngineId.PassiveSecurity] },
            new("http", "HTTP & network", "Public HTTP client", "Anonymous HTTP requests to a target's public pages and assets, made by the BirkNext backend.",
                [Engine(FrontendQualityEngineId.StaticSecurity), Engine(FrontendQualityEngineId.PassivePerformance)],
                status is null ? FrontendTestingCapabilityState.NotDetected : FrontendTestingCapabilityState.Available,
                status is null ? "The BirkNext backend could not be reached." : "Built into the BirkNext backend; no setup needed.",
                status is null ? "Refresh local capabilities" : null)
                { TechnicalName = "HttpClient in BirkNext.Api", Engines = [FrontendQualityEngineId.StaticSecurity, FrontendQualityEngineId.PassivePerformance] },
            new("authenticated", "Authenticated testing", "Authenticated session", "Signed-in testing through a proxy or browser that a Target Environment sets up.",
                [Engine(FrontendQualityEngineId.BrowserRuntime), Engine(FrontendQualityEngineId.Accessibility), Engine(FrontendQualityEngineId.BrowserQuality), Engine(FrontendQualityEngineId.PerformanceQuality)],
                FrontendTestingCapabilityState.TargetDependent, "Configured and checked per Target Environment under Authentication.", "Open Target Environments → Authentication")
                { TechnicalName = "Local HTTPS proxy / dedicated Edge" },
            new("companion", "Supporting runtime", "Browser Companion", "The paired browser extension that records page and runtime evidence.",
                [Engine(FrontendQualityEngineId.BrowserQuality), Engine(FrontendQualityEngineId.PerformanceQuality)],
                FrontendTestingCapabilityState.TargetDependent, "Paired per Target Environment in Browser Discovery.", "Open Target Environments → Browser Discovery")
                { TechnicalName = "Browser extension" },
        ];
    }

    /// <summary>"N available · N need setup · N unavailable · N set up per target", never counting a target-dependent capability as missing.</summary>
    public static string Summary(IReadOnlyCollection<FrontendTestingCapability> capabilities)
    {
        int Count(params FrontendTestingCapabilityState[] states) => capabilities.Count(c => states.Contains(c.State));
        return $"{Count(FrontendTestingCapabilityState.Available)} available · {Count(FrontendTestingCapabilityState.RequiresSetup)} need setup · " +
            $"{Count(FrontendTestingCapabilityState.Unavailable, FrontendTestingCapabilityState.NotDetected, FrontendTestingCapabilityState.NotSupported)} unavailable · " +
            $"{Count(FrontendTestingCapabilityState.TargetDependent)} set up per target";
    }

    /// <summary>"What needs setup": every installation capability that is not available and has something to do about it.</summary>
    public static IReadOnlyList<FrontendTestingCapability> NeedsSetup(IReadOnlyCollection<FrontendTestingCapability> capabilities) =>
        capabilities.Where(c => c.State is FrontendTestingCapabilityState.RequiresSetup or FrontendTestingCapabilityState.Unavailable or FrontendTestingCapabilityState.NotDetected).ToList();

    /// <summary>Where a target-dependent next action leads. Null for actions handled on this page.</summary>
    public static string? ActionHref(FrontendTestingCapability capability) => capability.Id switch
    {
        "authenticated" => FrontendQualityTargetAccess.TargetEnvironmentsHref + "&tab=auth",
        "companion" => FrontendQualityTargetAccess.TargetEnvironmentsHref + "&tab=browser",
        _ => null,
    };

    // ── 2026-12-13 (Frontend Testing Capabilities overhaul): the page as kit rows, one headline from the counts ──────────────────────────────

    /// <summary>The Technical details action of a capability that is switched off: handled on this page, never a link.</summary>
    public const string TurnOnAction = "Turn it on under Technical details (Edit settings)";
    public const string RefreshAction = "Refresh local capabilities";

    /// <summary>
    /// One kit row per capability. Available is green only when nothing qualifies it: when the active Target Environment has none of the
    /// capability's review methods switched on, Frontend Quality Review reports it unavailable there, so the row says «Available here · not
    /// configured for &lt;target&gt;» as Info with a link to that target's engines. Needs setup is Warning; a runtime that is missing is Failed
    /// (the check ran and the answer is no); a status that could not be read, or a policy that does not allow it, is Unavailable; set up per
    /// target is Info with a link to the target setting.
    /// </summary>
    public static IReadOnlyList<FrontendTestingCapabilityRow> Rows(IReadOnlyList<FrontendTestingCapability> capabilities, FrontendAnalysisProfile? target) =>
        capabilities.Select(c => Row(c, target)).ToList();

    public static FrontendTestingCapabilityRow Row(FrontendTestingCapability c, FrontendAnalysisProfile? target)
    {
        var href = ActionHref(c);
        return c.State switch
        {
            FrontendTestingCapabilityState.Available when target is not null && c.Engines.Count > 0
                                                         && !c.Engines.Any(e => FrontendQualityActiveEngines.IsEnabled(e, target.Features)) =>
                new(c, CheckState.Info, $"Available here · not configured for {TargetName(target)}",
                    $"Ready on this installation, but {TargetName(target)} has none of its review methods switched on, so Frontend Quality Review reports it unavailable there.",
                    "Open Frontend Review Engines", FrontendQualityTargetAccess.FrontendReviewEnginesHref, NotConfiguredForTarget: true),
            FrontendTestingCapabilityState.Available =>
                new(c, CheckState.Passed, "Available", "Ready on this installation right now.", null, null),
            FrontendTestingCapabilityState.RequiresSetup =>
                new(c, CheckState.Warning, "Needs setup", "Supported, but switched off for this installation.", c.NextAction, href),
            FrontendTestingCapabilityState.Unavailable =>
                new(c, CheckState.Failed, "Unavailable", "Switched on, but its local runtime is missing on this computer.", c.NextAction, href),
            FrontendTestingCapabilityState.NotSupported =>
                new(c, CheckState.Unavailable, "Not allowed", "This installation's policy does not allow it; not a fault.", c.NextAction, href),
            FrontendTestingCapabilityState.TargetDependent =>
                new(c, CheckState.Info, "Set up per target", "Set up and checked per Target Environment, so its state is shown there.", c.NextAction, href),
            _ =>
                new(c, CheckState.Unavailable, "Not detected", "The status could not be read; this is not a failure.", c.NextAction, href),
        };
    }

    private static string TargetName(FrontendAnalysisProfile target) => string.IsNullOrWhiteSpace(target.Name) ? "the active target" : target.Name;

    private static bool IsLocal(FrontendTestingCapabilityRow r) => r.Capability.State != FrontendTestingCapabilityState.TargetDependent;

    /// <summary>The headline over the rows and its kit state, from the row counts alone — it can never contradict the rows.</summary>
    public static (string Headline, CheckState Status) Describe(IReadOnlyList<FrontendTestingCapabilityRow> rows)
    {
        var local = rows.Where(IsLocal).ToList();
        var available = local.Count(r => r.Capability.State == FrontendTestingCapabilityState.Available);
        var setup = local.Count(r => r.Status == CheckState.Warning);
        var missing = local.Count(r => r.Status == CheckState.Failed);
        var unreadable = local.Count(r => r.Status == CheckState.Unavailable);
        var notConfigured = local.Count(r => r.NotConfiguredForTarget);
        var perTarget = rows.Count - local.Count;
        if (local.Count == 0) return (perTarget > 0 ? $"{perTarget} set up per target — nothing to check here" : "No capabilities reported", CheckState.Info);
        if (local.All(r => r.Capability.State == FrontendTestingCapabilityState.NotDetected))
            return ("Local capabilities could not be read — nothing is claimed available", CheckState.Unavailable);

        var tail = new List<string>();
        if (notConfigured > 0) tail.Add($"{notConfigured} not configured for the active target");
        if (perTarget > 0) tail.Add($"{perTarget} set up per target");
        var suffix = tail.Count > 0 ? " · " + string.Join(" · ", tail) : "";
        if (setup == 0 && missing == 0 && unreadable == 0)
            return (local.Count == 1 ? $"The local capability is available{suffix}" : $"All {local.Count} local capabilities available{suffix}", CheckState.Passed);

        var problems = new List<string>();
        if (setup > 0) problems.Add($"{setup} {(setup == 1 ? "needs" : "need")} setup");
        if (missing > 0) problems.Add($"{missing} unavailable");
        if (unreadable > 0) problems.Add($"{unreadable} not detected or not allowed");
        var status = missing > 0 ? CheckState.Failed : setup > 0 ? CheckState.Warning : CheckState.Unavailable;
        return ($"{available} of {local.Count} local capabilities available — {string.Join(", ", problems)}{suffix}", status);
    }

    /// <summary>The count tags beside the headline: available always, then only what is there.</summary>
    public static IReadOnlyList<StatusCount> Counts(IReadOnlyList<FrontendTestingCapabilityRow> rows)
    {
        var local = rows.Where(IsLocal).ToList();
        var list = new List<StatusCount>
        {
            new($"{local.Count(r => r.Capability.State == FrontendTestingCapabilityState.Available)} available", CheckState.Passed, "Ready on this installation right now.", "ftc-count-available"),
        };
        void Add(int n, string text, CheckState state, string tooltip, string id) { if (n > 0) list.Add(new($"{n} {text}", state, tooltip, id)); }
        var setup = local.Count(r => r.Status == CheckState.Warning);
        Add(setup, setup == 1 ? "needs setup" : "need setup", CheckState.Warning, "Supported, but switched off for this installation.", "ftc-count-setup");
        Add(local.Count(r => r.Status == CheckState.Failed), "unavailable", CheckState.Failed, "Switched on, but the local runtime is missing.", "ftc-count-unavailable");
        Add(local.Count(r => r.Status == CheckState.Unavailable), "not detected or not allowed", CheckState.Unavailable, "Could not be read, or not allowed by policy; not a failure.", "ftc-count-not-detected");
        Add(local.Count(r => r.NotConfiguredForTarget), "not configured for the active target", CheckState.Info, "Available here, but the active Target Environment has none of its review methods switched on.", "ftc-count-not-configured");
        Add(rows.Count - local.Count, "set up per target", CheckState.Info, "Set up and checked per Target Environment, not here.", "ftc-count-per-target");
        return list;
    }

    /// <summary>The one-line summary of a group («1 needs setup · 1 available») and its worst state (a problem opens the group).</summary>
    public static (string Line, CheckState Status) Group(IReadOnlyList<FrontendTestingCapabilityRow> rows)
    {
        if (rows.Count == 0) return ("No capabilities", CheckState.Info);
        var parts = rows.GroupBy(r => r.StatusText).Select(g => $"{g.Count()} {char.ToLowerInvariant(g.Key[0])}{g.Key[1..]}").ToList();
        return (rows.Count == 1 ? rows[0].StatusText : string.Join(" · ", parts), CheckStateStyle.Worst(rows.Select(r => r.Status)));
    }

    /// <summary>The kit state of a browser automation diagnostic tone (ready, info, warning, muted, attention).</summary>
    public static CheckState DiagnosticToneState(string tone) => tone switch
    {
        "ready" => CheckState.Passed,
        "info" => CheckState.Info,
        "warning" => CheckState.Warning,
        "muted" => CheckState.NotRun,
        _ => CheckState.Failed,
    };
}
