using BirkNext.RuntimeAuthentication;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// Frontend Quality Review before a run, as the four setup steps the page shows above Run: target &amp; sign-in → what to check → readiness →
/// pages. Derived from the page's existing landing state (readiness, capability rows, domains, scope, resolved runtime authentication, browser
/// evidence) — no second readiness model. A configured mode that is not used says why; unavailable checks are never passed.
/// 2026-12-13 (user: «Should all UI part below "Run Frontend Quality Review" be above the button?»): the steps ARE the setup sections — each
/// opens to its controls, folds to its one-line answer — and Run follows them; run and findings are no longer steps of the list.
/// </summary>
public static class FrontendQualityWorkflow
{
    /// <summary>The Run button's tooltip: what Run does, and that a finished run is not a finished review.</summary>
    public const string RunNote = "Runs the included engines against the active Target Environment. Nothing is changed on the site. "
        + "A finished run is not a finished review: read the findings and do the manual checks it lists.";

    public static string ScopeLabel(FrontendReviewAccessScope scope) => scope switch
    {
        FrontendReviewAccessScope.PublicOnly => "Public only",
        FrontendReviewAccessScope.AuthenticatedOnly => "Authenticated only",
        _ => "Public + authenticated",
    };

    /// <summary>Why the selected scope includes signed-in pages but no engine will sign in (null when they agree).</summary>
    public static string? ScopeAuthenticationMismatch(FrontendReviewAccessScope scope, RuntimeAuthenticationResolution? authentication) =>
        scope != FrontendReviewAccessScope.PublicOnly && authentication is { Effective: RuntimeAuthenticationMode.None } a
            ? (a.Requested == RuntimeAuthenticationMode.Auto ? $"The default is None ({a.Reason.TrimEnd('.')})." : "Authentication None is selected.")
              + $" The review scope is {ScopeLabel(scope)}, but with None no engine signs in, so only public pages are reviewed in this run; signed-in pages are reported as not assessed, never passed."
              + " Select Attended to review signed-in pages (set up sign-in under System Settings → Target Environments → Authentication to make Attended the default). Authenticated API traffic captured by the proxy is not signed-in page content."
            : null;

    /// <param name="loading">The active Target Environment is not loaded yet: every step waits.</param>
    /// <param name="signInRequired">The environment's effective sign-in requirement (null: not determined). «Public only · no sign-in needed» is said
    /// only when it is false; otherwise Public only leaves signed-in pages out, and the step says so.</param>
    /// <param name="report">The tool readiness the title pill and the card show: when it has limits, the Readiness step says «Ready with limits»
    /// too, so the steps, the card and the pill never disagree.</param>
    public static IReadOnlyList<GuidedStep> Derive(string? targetUrl, FrontendReviewAccessScope scope, WcagAssessmentProfile? wcag, RuntimeAuthenticationResolution? authentication,
        IReadOnlyList<FrontendQualityCapabilityRow> capabilities, IReadOnlyList<FrontendQualityDimensionCard> dimensions, FrontendQualityReviewReadiness readiness,
        GuidedStep pages, bool loading = false, bool? signInRequired = false, BirkNext.Ui.ReadinessReport? report = null)
    {
        if (loading)
            return
            [
                new("target", "Target and sign-in", GuidedStepState.Waiting, "Loading", "Loading the active Target Environment…"),
                new("checks", "What to check", GuidedStepState.Waiting, "Loading", "Shown once the Target Environment is loaded."),
                new("readiness", "Readiness", GuidedStepState.Waiting, "Loading", "Shown once the Target Environment is loaded."),
                new("pages", "Pages", GuidedStepState.Waiting, "Loading", "Shown once the Target Environment is loaded."),
            ];

        var steps = new List<GuidedStep> { Target(targetUrl, scope, authentication, signInRequired), Checks(wcag, capabilities, dimensions) };

        var withLimits = report is { State: BirkNext.Ui.ToolReadinessState.ReadyWithLimits };
        steps.Add(readiness.Level switch
        {
            FrontendQualityReviewReadinessLevel.Ready or FrontendQualityReviewReadinessLevel.Limited when withLimits =>
                new("readiness", "Readiness", GuidedStepState.Done, "Ready with limits", report!.Line),
            FrontendQualityReviewReadinessLevel.Ready => new("readiness", "Readiness", GuidedStepState.Done, readiness.Title, readiness.Message),
            FrontendQualityReviewReadinessLevel.Limited => new("readiness", "Readiness", GuidedStepState.Done, "Ready with limitations", readiness.Message),
            FrontendQualityReviewReadinessLevel.Blocked => new("readiness", "Readiness", GuidedStepState.Blocked, readiness.Title, readiness.Message),
            _ => new("readiness", "Readiness", GuidedStepState.Waiting, "Checking", "Readiness is checked once the Target Environment and the captured pages are loaded."),
        });
        steps.Add(pages);

        var first = steps.FindIndex(s => s.State == GuidedStepState.Current);
        return [.. steps.Select((s, i) => i > first && first >= 0 && s.State == GuidedStepState.Current ? s with { State = GuidedStepState.Waiting } : s)];
    }

    private static GuidedStep Target(string? targetUrl, FrontendReviewAccessScope scope, RuntimeAuthenticationResolution? authentication, bool? signInRequired)
    {
        const string id = "target", title = "Target and sign-in";
        if (string.IsNullOrWhiteSpace(targetUrl))
            return new(id, title, GuidedStepState.Current, "No Frontend URL", "Save a Frontend URL for the active Target Environment (Change target).");
        if (scope == FrontendReviewAccessScope.PublicOnly && signInRequired == false)
            return new(id, title, GuidedStepState.Done, ScopeLabel(scope), $"{targetUrl} · {ScopeLabel(scope)} · no sign-in needed. The scope is never widened for you.");
        if (scope == FrontendReviewAccessScope.PublicOnly)
            // 2026-12-13 (job «readiness limits»): Public only on an environment that requires (or may require) sign-in is a limit, never «no sign-in needed».
            return new(id, title, GuidedStepState.Done, $"{ScopeLabel(scope)} · signed-in pages not covered",
                $"{targetUrl} · {ScopeLabel(scope)} · this environment {(signInRequired == true ? "requires" : "may require")} sign-in, so only public pages are reviewed; "
                + "signed-in pages are reported as not assessed, never passed. Set up sign-in under System Settings → Target Environments → Authentication to include them. The scope is never widened for you.");
        if (authentication is null)
            return new(id, title, GuidedStepState.Waiting, "Checking sign-in", $"{targetUrl} · {ScopeLabel(scope)} · checking which sign-in applies…");
        if (ScopeAuthenticationMismatch(scope, authentication) is not null)
            return new(id, title, GuidedStepState.Current, "Signed-in pages not reviewed",
                $"{targetUrl} · {ScopeLabel(scope)} · sign-in None: only public pages are reviewed in this run; signed-in pages are reported as not assessed, never passed. Select Attended to include them.");
        var mode = RuntimeAuthenticationPolicy.ModeLabel(authentication.Effective);
        return new(id, title, GuidedStepState.Done, $"{ScopeLabel(scope)} · {mode}", $"{targetUrl} · {ScopeLabel(scope)} · signs in with {mode}. The scope is never widened for you.");
    }

    private static GuidedStep Checks(WcagAssessmentProfile? wcag, IReadOnlyList<FrontendQualityCapabilityRow> capabilities, IReadOnlyList<FrontendQualityDimensionCard> dimensions)
    {
        const string id = "checks", title = "What to check";
        var summary = new FrontendQualityPreRunEngineSummary(capabilities);
        var required = summary.RequiredLimitations;
        if (required.Count > 0)
            return new(id, title, GuidedStepState.Current, $"{required.Count} required check{(required.Count == 1 ? "" : "s")} unavailable",
                $"Unavailable: {string.Join(", ", required.Select(r => r.DisplayName))}. A required check that cannot run is never shown as passed. The engines are listed in this step.");
        var optional = summary.OptionalLimitations;
        var areas = dimensions.Count(d => d.State != FrontendQualityDimensionState.NotIncluded);
        var engines = capabilities.Count(r => r.IsActive);
        var parts = new List<string> { $"{areas} of {dimensions.Count} review areas" };
        if (wcag is not null) parts.Add($"accessibility against {wcag.DisplayName} ({wcag.CriterionIds.Count} criteria)");
        parts.Add($"{engines} engine{(engines == 1 ? "" : "s")} in this run");
        var text = string.Join(" · ", parts) + ".";
        if (optional.Count > 0)
            text += $" Not available this run, reported as limitations and never as passed: {string.Join(", ", optional.Select(r => r.DisplayName))}.";
        return new(id, title, GuidedStepState.Done, optional.Count > 0 ? $"{optional.Count} optional unavailable" : $"{areas} areas · {engines} engine{(engines == 1 ? "" : "s")}", text);
    }

    /// <summary>The Pages step: which pages the run reviews, or what stops it.</summary>
    /// <param name="usesBrowserEvidence">An engine that reads captured pages is on for this Target Environment.</param>
    /// <param name="blocker">Why the chosen pages cannot run (Require live evidence, or no single open page for «current page only»).</param>
    public static GuidedStep Pages(bool usesBrowserEvidence, bool evidenceLoaded, FrontendBrowserEvidence? evidence, string? error, bool currentPageOnly, string? blocker)
    {
        const string id = "pages", title = "Pages";
        if (!usesBrowserEvidence)
            return new(id, title, GuidedStepState.Done, "Frontend URL", "The review reads the Frontend URL. No engine that reads captured pages is on for this Target Environment.");
        if (!evidenceLoaded)
            return new(id, title, GuidedStepState.Waiting, "Loading", "Loading the captured pages…");
        if (blocker is not null)
            return new(id, title, GuidedStepState.Blocked, "Cannot run", blocker);
        if (error is not null)
            return new(id, title, GuidedStepState.Done, "Frontend URL only", error);
        if (evidence is not { Pages.Count: > 0 } e)
            return new(id, title, GuidedStepState.Done, "Frontend URL only", "No captured pages yet, so the review reads the Frontend URL. Capture pages in Browser Discovery to review more of the site.");
        if (currentPageOnly && e.CurrentPage is { } page)
            return new(id, title, GuidedStepState.Done, "Current page", $"Only the page open in the paired browser: {page.Route}.");
        return new(id, title, GuidedStepState.Done, $"{e.Pages.Count} page{(e.Pages.Count == 1 ? "" : "s")}",
            $"All {e.Pages.Count} captured page{(e.Pages.Count == 1 ? "" : "s")} ({e.LivePages} live, {e.HistoricalPages} captured earlier).");
    }

    /// <summary>The Run bar's one line: «Reviews 10 pages · 6 checks · 7 engines · Public only».</summary>
    public static string RunSummary(bool usesBrowserEvidence, FrontendBrowserEvidence? evidence, bool currentPageOnly, int checks, int engines, FrontendReviewAccessScope scope, bool partial)
    {
        var pages = currentPageOnly && evidence?.CurrentPage is { } page ? $"Reviews the current page ({page.Route})"
            : usesBrowserEvidence && evidence is { Pages.Count: > 0 } e ? $"Reviews {e.Pages.Count} page{(e.Pages.Count == 1 ? "" : "s")}"
            : "Reviews the Frontend URL";
        return $"{pages} · {checks} check{(checks == 1 ? "" : "s")} · {engines} engine{(engines == 1 ? "" : "s")} · {ScopeLabel(scope)}{(partial ? " (partial)" : "")}";
    }
}
