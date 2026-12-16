using BirkNext.AzureEnvironment;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps read-only environment observations and access limits into the shared review summary.</summary>
public static class AzureEnvironmentReviewFindings
{
    private static readonly AzureCapabilityState[] LimitedStates =
        [AzureCapabilityState.Partial, AzureCapabilityState.NotAuthorized, AzureCapabilityState.Throttled, AzureCapabilityState.Failed, AzureCapabilityState.NotAssessed];

    public static IReadOnlyList<string> Evidence => ["Azure"];

    public static IReadOnlyList<ReviewFinding>? Findings(AzureEnvironmentSnapshot? snapshot)
    {
        if (snapshot is null) return null;

        var findings = snapshot.Observations.Where(o => o.ForReview).Select(o => new ReviewFinding(
            $"observation:{o.ResourceId}:{o.Key}", "Observed configuration needs review", ReviewSeverity.Medium, AzureEnvironmentPresentation.Area(o.Area))
        {
            Fix = "Review this observation against the environment's intended design",
            Tip = o.Statement,
            Nodes = [ResourceNode(o.ResourceId)],
            Evidence = [new ReviewEvidence(o.ResourceName + ": " + o.Key + ". " + o.Statement)],
        }).ToList();

        findings.AddRange(snapshot.Capabilities.Where(c => LimitedStates.Contains(c.State)).Select(c => new ReviewFinding(
            $"capability:{c.Area}:{c.SubscriptionId}", "Environment area needs review", ReviewSeverity.Medium, c.Area.ToString())
        {
            Fix = "Check access and review the evidence limit before drawing conclusions",
            Tip = c.Detail,
            Nodes = [CapabilityNode(c.Area)],
            Evidence = [new ReviewEvidence(c.Operation + ": " + c.Detail)],
        }));

        return ReviewFindings.Merge(findings);
    }

    public static ReviewCoverage? Coverage(AzureEnvironmentSnapshot? snapshot)
    {
        if (snapshot is null) return null;
        var checkedItems = snapshot.Capabilities.Count(c => c.State is AzureCapabilityState.Available or AzureCapabilityState.NotApplicable);
        var total = snapshot.Capabilities.Count;
        var notChecked = snapshot.Capabilities.Where(c => LimitedStates.Contains(c.State))
            .Select(c => new ReviewNotChecked(c.Area.ToString(), c.Detail)).ToList();
        if (total == 0)
        {
            total = 1;
            notChecked.Add(new ReviewNotChecked("Environment capabilities", "No capability results were recorded."));
        }
        if (snapshot.Status != AzureAnalysisStatus.Complete)
            notChecked.Add(new ReviewNotChecked("Snapshot status", "Some parts of the selected environment could not be assessed."));
        notChecked.AddRange(snapshot.Limitations.Select(limit => new ReviewNotChecked("Environment scope", limit)));
        return new ReviewCoverage(checkedItems, total) { Unit = "areas", NotChecked = notChecked };
    }

    public static IReadOnlyList<Diagram.DiagramNode> Nodes(AzureEnvironmentSnapshot? snapshot)
    {
        if (snapshot is null) return [];
        var resources = snapshot.Resources.Select(r => new Diagram.DiagramNode(ResourceNode(r.Id), r.Name, "resource", r.CategoryDetail));
        var capabilities = snapshot.Capabilities.Select(c => new Diagram.DiagramNode(CapabilityNode(c.Area), c.Area.ToString(), "area", c.Detail));
        return [.. resources.Concat(capabilities).DistinctBy(n => n.Id)];
    }

    public static IReadOnlyList<Diagram.DiagramEdge> Edges(AzureEnvironmentSnapshot? snapshot) => snapshot is null ? []
        : [.. snapshot.Relationships.Where(r => snapshot.Resources.Any(x => AzureIds.Same(x.Id, r.FromId)) && snapshot.Resources.Any(x => AzureIds.Same(x.Id, r.ToId)))
            .Select(r => new Diagram.DiagramEdge(ResourceNode(r.FromId), ResourceNode(r.ToId), AzureEnvironmentText.Label(r.Kind)))];

    public static IReadOnlyList<string>? EvidenceLimits(AzureEnvironmentSnapshot? snapshot, bool featureUnavailable)
    {
        var limits = new List<string>();
        if (featureUnavailable) limits.Add("This analysis capability is unavailable for live evaluation");
        if (snapshot is not null && snapshot.Status != AzureAnalysisStatus.Complete) limits.Add("Some environment areas could not be read");
        return limits.Count == 0 ? null : limits;
    }

    public static string ResourceNode(string id) => "resource:" + id;
    private static string CapabilityNode(AzureCapabilityArea area) => "capability:" + area;
}
