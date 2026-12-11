using BirkNext.Ui;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11 (user: «Remember to add tooltips when needed»; FQR overhaul with API Quality Review as the model): the kit colour of every
/// Frontend Quality Review status tag, and the one-sentence tooltip of every tag or status whose meaning is not obvious from its word.
/// The tones are the page's long-standing ones (ready, attention, warning, info, muted, blocked); the class fqr-pill-{tone} stays on the tag.
/// </summary>
public static class FrontendQualityTags
{
    public static UiColor Color(string? tone) => tone switch
    {
        "ready" => UiColor.Success,
        "attention" or "blocked" => UiColor.Danger,
        "warning" => UiColor.Warning,
        "info" => UiColor.Info,
        _ => UiColor.Neutral,
    };

    public static UiColor SeverityColor(FrontendQualitySeverity severity) => severity switch
    {
        FrontendQualitySeverity.Critical or FrontendQualitySeverity.High => UiColor.Danger,
        FrontendQualitySeverity.Medium => UiColor.Warning,
        FrontendQualitySeverity.Low => UiColor.Info,
        _ => UiColor.Neutral,
    };

    public const string SeverityTip = "Technical severity: how serious the problem is for users. Severity alone never blocks a release; the release policy decides.";
    public const string RequiredTip = "Required: the release decision needs this engine. If it cannot run, the review is never shown as passed.";
    public const string OptionalTip = "Optional: adds evidence when it runs. When it cannot run, it is reported as a limitation, never as a pass.";
    public const string SatisfiedTip = "Satisfied: every required engine ran and assessed the target.";
    public const string RequiredBlockingTip = "Blocking: at least one required engine did not assess the target, so the review cannot be complete.";
    public const string NonBlockingTip = "Non-blocking: optional engines that did not run are limitations; they do not stop the release decision.";
    public const string CoverageTip = "Coverage: how much of the review scope the engines assessed. Partial means some required or optional areas were not assessed; nothing unassessed counts as passed.";
    public const string ReleaseImpactTip = "Release impact: Blocking when the release policy names this issue or engine; otherwise it is reported without stopping the release.";
    public const string HumanReviewTip = "Human review required: automated evidence cannot decide this; a person must check it before release.";
    public const string ManualAssessmentTip = "Manual assessment required: these WCAG criteria can only be judged by a person. This is what the criteria require, not a gap in the automated review.";
    public const string AutomationTip = "Automation: whether the automated engines ran to the end, ran with failures or did not run.";
    public const string ResultStateTip = "The review's result for the release: from the issues found, the release policy and how complete the coverage was.";
    public const string DerivedTip = "Derived: a conclusion drawn from evidence that is reported elsewhere; it is not counted as a separate problem.";
    public const string InformationalTip = "Informational: an observation that asks for nothing.";
    public const string DomainTip = "The review domain this belongs to.";
    public const string PriorityTip = "Priority of the recommendation, from the severity and the number of issues it resolves.";
    public const string CapabilityStateTip = "Whether this engine can run now in this Target Environment (and why not).";
    public const string CoverageStateTip = "Whether the review can reach this surface of the target now.";
    public const string DimensionStateTip = "What the review can say about this domain with the engines and evidence available now.";
    public const string DomainResultTip = "The domain's result in this run. Its issues are under Issues and its source findings under Evidence.";
    public const string TargetStatusTip = "Whether the active Target Environment's frontend URL is set and can be reviewed.";
    public const string AuthStatusTip = "Whether a signed-in browser session is connected, so signed-in pages can be reviewed.";
    public const string LiveSessionTip = "Live: the Browser Companion is connected now, so the review can use the page as it is rendered right now.";
    public const string EngineAvailabilityTip = "Available: the engine is allowed, enabled and ready on this machine. Unavailable: one of those is not true; Technical details says which.";
    public const string LayerAllowedTip = "Layer 1: whether the engine is allowed in this deployment.";
    public const string LayerReadyTip = "Layer 3: whether the engine's runtime is ready on this machine.";
    public const string AuthModeTip = "Whether the engine can review signed-in pages with the configured authentication mode.";
}
