using BirkNext.CriticalE2E;

namespace BirkNext.Web.Services;

/// <summary>
/// Manual Testing's view of UI Test Automation (2026-12-04): one badge per scenario or test case that was chosen for automation. Read from
/// UI Test Automation (one source of truth); Norwegian like the rest of Manual Testing.
/// </summary>
public static class PlanAutomationPresentation
{
    /// <summary>The badge for one target over all environments: a problem anywhere first (Må sjekkes), then Automatisert anywhere, then the rest.</summary>
    public static PlanAutomationStatus? Of(IReadOnlyList<PlanAutomationStatus> statuses, AutomationTargetKind kind, string? targetId)
    {
        if (string.IsNullOrEmpty(targetId)) return null;
        var mine = statuses.Where(s => s.Kind == kind && s.TargetId == targetId).ToList();
        if (mine.Count == 0) return null;
        return mine.OrderBy(s => s.State switch
        {
            AutomationLinkState.NeedsCheck => 0,
            AutomationLinkState.Automated => 1,
            AutomationLinkState.InProgress => 2,
            _ => 3,
        }).First();
    }

    public static string Label(PlanAutomationStatus status) => AutomationLinkRules.NorwegianLabel(status.State);

    /// <summary>The badge's tone in Manual Testing's status classes (msb-tone-…).</summary>
    public static string Tone(PlanAutomationStatus status) => status.State switch
    {
        AutomationLinkState.Automated => "ok",
        AutomationLinkState.NeedsCheck => "warn",
        AutomationLinkState.InProgress => "info",
        _ => "muted",
    };

    /// <summary>The tooltip: every environment with its state and reason, and where to change it.</summary>
    public static string Title(IReadOnlyList<PlanAutomationStatus> statuses, AutomationTargetKind kind, string targetId)
    {
        var lines = statuses.Where(s => s.Kind == kind && s.TargetId == targetId)
            .Select(s => $"{AutomationLinkRules.NorwegianLabel(s.State)}{(s.FlowName is null ? "" : $" · flyt «{s.FlowName}» v{s.FlowVersion}")}: {s.Reason}");
        return string.Join("\n", lines) + "\nStyres i UI Test Automation.";
    }
}
