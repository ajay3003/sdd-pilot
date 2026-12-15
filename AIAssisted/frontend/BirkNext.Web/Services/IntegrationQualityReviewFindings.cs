using BirkNext.Integrations;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps an Integration Quality Review result and authored-document limits to the shared review template.</summary>
public static class IntegrationQualityReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(IntegrationReviewResult result, IReadOnlyList<ReviewFinding>? openDependencies = null)
    {
        var findings = result.Findings.Select(f => new ReviewFinding(f.Key, ShortTitle(f.Title), Severity(f.Severity), IntegrationReviewLabels.Domain(f.Domain))
        {
            Environments = result.EnvironmentName.Length == 0 ? [] : [ReviewFindings.EnvironmentLabel(result.EnvironmentName)],
            Fix = f.Recommendation,
            Tip = f.Title,
            Nodes = [.. f.AffectedIntegrations.Select(id => $"integration:{id}")],
            Evidence = [.. f.Evidence.Select(text => new ReviewEvidence(text))],
        }).ToList();
        if (openDependencies is not null) findings.AddRange(openDependencies);
        return findings;
    }

    public static ReviewCoverage Coverage(IntegrationReviewResult result, IReadOnlyList<ReviewFinding>? openDependencies = null)
    {
        var total = result.Domains.Sum(d => d.ChecksTotal);
        var checkedCount = result.Domains.Sum(d => d.ChecksAssessed);
        var gaps = result.Domains.SelectMany(d => d.Missing.Select(m => new ReviewNotChecked(IntegrationReviewLabels.Domain(d.Domain), m)))
            .Concat(result.Domains.Where(d => d.KeyLimitation is { Length: > 0 }).Select(d => new ReviewNotChecked(IntegrationReviewLabels.Domain(d.Domain), d.KeyLimitation!)))
            .ToList();
        if (openDependencies is { Count: > 0 })
            gaps.Add(new ReviewNotChecked("External dependency confirmation", $"{openDependencies.Count} item(s) still await confirmation."));
        return new ReviewCoverage(Math.Min(checkedCount, total), total)
        {
            Unit = "checks",
            NotChecked = gaps,
        };
    }

    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) DiagramFor(IntegrationReviewResult result,
        IReadOnlyList<ReviewFinding>? openDependencies = null)
    {
        var nodes = result.ConfigurationSnapshot.Integrations.Where(i => i.Enabled)
            .Select(i => new Diagram.DiagramNode($"integration:{i.Id}", i.DisplayName, "integration")).ToList();
        foreach (var affected in result.Findings.SelectMany(f => f.AffectedIntegrations).Distinct(StringComparer.OrdinalIgnoreCase))
            if (nodes.All(n => n.Id != $"integration:{affected}")) nodes.Add(new Diagram.DiagramNode($"integration:{affected}", affected, "integration"));
        var edges = result.Systems.SelectMany(system => system.Topics.Where(topic => !string.IsNullOrWhiteSpace(topic.IntegrationId))
            .Select(topic => new Diagram.DiagramEdge($"system:{system.SystemName}", $"integration:{topic.IntegrationId}", IntegrationReviewLabels.Domain(IntegrationReviewDomain.MessageFlow))))
            .ToList();
        foreach (var system in result.Systems)
            if (nodes.All(n => n.Id != $"system:{system.SystemName}")) nodes.Add(new Diagram.DiagramNode($"system:{system.SystemName}", system.SystemName, "system"));
        return (nodes, edges);
    }

    public static IReadOnlyList<string> Evidence(IntegrationReviewResult? result, IntegrationReviewReadiness? readiness = null)
    {
        var kinds = result?.Systems.Select(system => system.Kind) ?? readiness?.Systems.Select(system => system.Kind) ?? [];
        return kinds.Select(IntegrationConfigurationRules.KindLabel).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<string> EvidenceLimits(IntegrationReviewResult? result, IntegrationReviewReadiness? readiness = null)
    {
        var kinds = result?.Systems.Select(system => system.Kind) ?? readiness?.Systems.Select(system => system.Kind) ?? [];
        return kinds.Where(kind => kind == IntegrationKind.Other).Select(_ => "Integration type could not be read").Distinct(StringComparer.Ordinal).ToArray();
    }

    private static ReviewSeverity Severity(IntegrationFindingSeverityV2 severity) => severity switch
    {
        IntegrationFindingSeverityV2.Critical => ReviewSeverity.Critical,
        IntegrationFindingSeverityV2.High => ReviewSeverity.High,
        IntegrationFindingSeverityV2.Medium => ReviewSeverity.Medium,
        IntegrationFindingSeverityV2.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static string ShortTitle(string title)
    {
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? title : string.Join(' ', words.Take(6));
    }
}
