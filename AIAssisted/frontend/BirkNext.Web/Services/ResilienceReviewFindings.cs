using BirkNext.Resilience;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Adapts resilience layers and readiness endpoint coverage to the shared review model.</summary>
public static class ResilienceReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(ResilienceReviewResult result, ResilienceOverview overview)
    {
        var findings = overview.Findings.Select(f => new ReviewFinding(f.Key, ShortTitle(f.Title),
            f.Warning ? ReviewSeverity.Medium : ReviewSeverity.Low, "Resilience")
        {
            Fix = Fix(f.Kind), Tip = f.Detail,
            Nodes = [ServiceNode(f.Service), ServiceNode(f.Dependency)],
            Evidence = [.. f.Evidence.Select(e => new ReviewEvidence(e.Fact, e.File, e.Line))],
        }).ToList();

        foreach (var evidence in result.HealthDependencyEvidence.Where(e => e.DeliberateLimit is null))
            findings.Add(new ReviewFinding($"R-HDEP:{evidence.File}:{evidence.Line}", "Ready endpoint skips dependency checks", ReviewSeverity.Medium, "Health")
            {
                Fix = "Check the dependencies used by the service",
                Tip = "Reports ready even if the database or message bus is down.",
                Nodes = [.. evidence.DependenciesNotChecked.Select(DependencyNode)],
                Evidence = [new("Readiness endpoint", evidence.File, evidence.Line)],
            });
        return findings;
    }

    public static ReviewCoverage Coverage(ResilienceReviewResult result)
    {
        var layers = Enum.GetValues<ResilienceLayer>();
        var unread = result.Layers.Where(l => !l.Read).Select(l => new ReviewNotChecked(ResilienceText.LayerName(l.Layer), l.Note ?? "This layer was not reviewed."));
        var deliberate = result.HealthDependencyEvidence.Where(e => e.DeliberateLimit is not null)
            .Select(e => new ReviewNotChecked("Readiness dependencies", e.DeliberateLimit!));
        return new ReviewCoverage(result.Layers.Count(l => l.Read), layers.Length)
        {
            Unit = "layers",
            NotChecked = [.. unread, .. deliberate],
        };
    }

    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) DiagramFor(ResilienceReviewResult result, ResilienceOverview overview)
    {
        var facts = overview.Layers.Where(l => l.Read).SelectMany(l => l.Facts).Where(f => ResilienceProduction.Shown(f) && f.AppliesTo(overview.Environment)).ToList();
        var services = facts.SelectMany(f => new[] { f.Service, f.Dependency }).Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var nodes = services.Select(s => new Diagram.DiagramNode(ServiceNode(s), s, "service")).ToList();
        var edges = facts.Where(f => !string.IsNullOrWhiteSpace(f.Dependency)).Select(f => new Diagram.DiagramEdge(ServiceNode(f.Service), ServiceNode(f.Dependency),
            string.Join(" · ", new[] { ResilienceText.Timeout(f), ResilienceText.Retries(f), ResilienceText.CircuitBreaker(f), ResilienceText.Fallback(f) }
                .Where(s => !string.IsNullOrWhiteSpace(s))))).ToList();
        foreach (var evidence in result.HealthDependencyEvidence)
        {
            var endpoint = $"health:{evidence.Endpoint}";
            if (nodes.All(n => n.Id != endpoint)) nodes.Add(new Diagram.DiagramNode(endpoint, evidence.Endpoint, "health"));
            foreach (var dependency in evidence.DependenciesNotChecked)
            {
                var dependencyNode = DependencyNode(dependency);
                if (nodes.All(n => n.Id != dependencyNode)) nodes.Add(new Diagram.DiagramNode(dependencyNode, dependency, "dependency"));
                edges.Add(new Diagram.DiagramEdge(endpoint, dependencyNode, "Not checked"));
            }
        }
        return (nodes, edges);
    }

    public static IReadOnlyList<string> Evidence(ResilienceReviewResult? result) => result is null ? [] : ["Resilience"];

    private static string ServiceNode(string service) => $"service:{service}";
    private static string DependencyNode(string dependency) => $"dependency:{dependency}";

    private static string ShortTitle(string title)
    {
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? title : string.Join(" ", words.Take(6));
    }

    private static string Fix(ResilienceFindingKind kind) => kind switch
    {
        ResilienceFindingKind.RetryAmplification => "Reduce retries across the call path",
        ResilienceFindingKind.TimeoutOrder => "Shorten the inner timeout",
        ResilienceFindingKind.NoTimeout => "Set a timeout for the call",
        ResilienceFindingKind.RetryOnPost => "Add an idempotency key or remove retries",
        _ => "Review the circuit breaker settings",
    };
}
