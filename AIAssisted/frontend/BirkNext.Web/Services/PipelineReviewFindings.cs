using BirkNext.PipelineReview;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>Maps pipeline source evidence to the shared review model.</summary>
public static class PipelineReviewFindings
{
    public static IReadOnlyList<ReviewFinding> Findings(PipelineReviewResult? result)
    {
        if (result is null) return [];
        var hiddenPipelines = result.Pipelines.Where(IsProductionPipeline).SelectMany(p => new[] { p.Id, p.Name })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var findings = result.Findings.Where(f => !BirkNext.SourceDomains.InfrastructureProduction.Marked(f.Title)
                && !BirkNext.SourceDomains.InfrastructureProduction.Marked(f.Explanation)
                && !BirkNext.SourceDomains.InfrastructureProduction.Marked(f.Environment)
                && !f.Evidence.Any(e => BirkNext.SourceDomains.InfrastructureProduction.Marked(e.File))
                && !f.Pipelines.Any(hiddenPipelines.Contains))
            .Select(f => new ReviewFinding(f.Id, ShortTitle(f.Title), Severity(f.Severity), f.Category.ToString())
        {
            Environments = f.Environment is { Length: > 0 } environment && !BirkNext.SourceDomains.InfrastructureProduction.Marked(environment)
                ? [ReviewFindings.EnvironmentLabel(environment)] : [],
            Evidence = [.. f.Evidence.Select(e => new ReviewEvidence(e.Note ?? e.Step ?? f.Title, e.File, e.Line))],
            Fix = f.SuggestedAction,
            Tip = string.Join(" ", new[] { f.WhyItMatters, f.Explanation }.Where(s => !string.IsNullOrWhiteSpace(s))),
            Nodes = [.. f.Pipelines.SelectMany(p => NodeIds(result, p))],
        }).ToList();

        foreach (var pipeline in result.Pipelines.Where(IsManualQaOnly))
            findings.Add(new ReviewFinding($"P-MANQA:{pipeline.Id}", "QA deploy requires manual start", ReviewSeverity.Low, "Deployment")
            {
                Environments = ["QA"],
                Fix = "Add an automatic trigger for QA deployments",
                Tip = "QA is only updated when someone starts the pipeline by hand.",
                Nodes = NodeIds(result, pipeline.Name),
                Evidence = [new("Manual-only QA pipeline", pipeline.File)],
            });

        return findings;
    }

    public static PipelineReviewResult WithoutProduction(PipelineReviewResult result)
    {
        static bool Prod(string? value) => BirkNext.SourceDomains.InfrastructureProduction.Marked(value);
        var sourcePipelines = result.Pipelines;
        var hidden = sourcePipelines.Where(p => Prod(p.Name) || Prod(p.File)
                || p.Environments.Count > 0 && p.Environments.All(Prod))
            .SelectMany(p => new[] { p.Id, p.Name }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool VisiblePipeline(string? id) => !string.IsNullOrWhiteSpace(id) && !hidden.Contains(id) && !Prod(id);
        var pipelines = sourcePipelines.Where(p => VisiblePipeline(p.Id)).Select(p => p with { Environments = [.. p.Environments.Where(e => !Prod(e))] }).ToList();
        var pipelineIds = pipelines.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Security-check lines carry the pipeline's display name (ctx.Name), while the review rows above carry IDs. Keep only
        // lines belonging to the visible pipelines, using both identifiers where a pipeline happens to use its ID as its name.
        var visiblePipelineNames = pipelines.SelectMany(p => new[] { p.Id, p.Name }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deployments = result.Deployments.Where(d => d.EnvironmentKind != BirkNext.SourceDomains.SourceEnvironmentKind.Production
            && !Prod(d.Environment) && VisiblePipeline(d.Pipeline)).ToList();
        var deploymentIds = deployments.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nodes = result.Nodes.Where(n => !Prod(n.Label) && !Prod(n.Evidence?.File)
            && (n.PipelineId is null || pipelineIds.Contains(n.PipelineId))).ToList();
        var nodeIds = nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var findings = result.Findings.Where(f => !Prod(f.Environment) && !f.Evidence.Any(e => Prod(e.File) || Prod(e.Note))
            && !f.Pipelines.Any(hidden.Contains)).ToList();
        var tests = result.Tests.Where(t => pipelineIds.Contains(t.Pipeline) && !Prod(t.Name) && !t.Targets.Any(Prod))
            .Select(t => t with { Gates = [.. t.Gates.Where(deploymentIds.Contains)] }).ToList();
        var columns = result.TestMatrix.Columns.Where(c => !hidden.Contains(c) && !Prod(c)).ToList();
        var matrix = result.TestMatrix with { Columns = columns, Rows = [.. result.TestMatrix.Rows.Select(r => r with { Cells = r.Cells.Where(c => columns.Contains(c.Key, StringComparer.OrdinalIgnoreCase)).ToDictionary(c => c.Key, c => c.Value) })], Notes = [.. result.TestMatrix.Notes.Where(n => !Prod(n))] };
        var checks = result.SecurityChecks.Select(c =>
        {
            var lines = c.Lines.Where(l => !Prod(l.Environment) && !Prod(l.File) && !Prod(l.Pipeline) && visiblePipelineNames.Contains(l.Pipeline)).ToList();
            var judged = lines.Where(l => l.Result != PipelineCheckResult.NotApplicable).ToList();
            var state = judged.Any(l => l.Result == PipelineCheckResult.Fail) ? PipelineCheckResult.Fail
                : judged.Any(l => l.Result == PipelineCheckResult.Pass) ? PipelineCheckResult.Pass : PipelineCheckResult.NotFound;
            return c with { Lines = lines, Result = state, Summary = "Configuration evidence for the environments shown." };
        }).ToList();
        var testRuns = result.TestRuns.Where(t => pipelineIds.Contains(t.Pipeline) && !Prod(t.Summary) && !Prod(t.File))
            .Select(t => t with { Steps = [.. t.Steps.Where(s => !Prod(s.Step) && !Prod(s.Command) && !Prod(s.Evidence.File))] }).ToList();
        return result with
        {
            Pipelines = pipelines,
            DependencyAutomation = [.. result.DependencyAutomation.Where(d => pipelineIds.Contains(d.Pipeline) && !Prod(d.Detail))],
            Nodes = nodes,
            Edges = [.. result.Edges.Where(e => nodeIds.Contains(e.FromId) && nodeIds.Contains(e.ToId))],
            Story = [.. result.Story.Where(s => s.Section != FlowSection.Production && !Prod(s.Text) && !Prod(s.Detail))],
            DeliveryPath = [.. result.DeliveryPath.Where(p => !Prod(p))],
            Deployments = deployments,
            Tests = tests,
            TestMatrix = matrix,
            Environments = [.. result.Environments.Where(e => !Prod(e.Environment))
                .Select(e => e with { Deployments = [.. e.Deployments.Where(deploymentIds.Contains)], Pipelines = [.. e.Pipelines.Where(pipelineIds.Contains)] })],
            Progression = [.. result.Progression.Where(p => !Prod(p.From) && !Prod(p.To))],
            Dependencies = [.. result.Dependencies.Where(d => pipelineIds.Contains(d.FromPipeline) && pipelineIds.Contains(d.ToPipeline) && !Prod(d.Basis))],
            PathCoverage = [.. result.PathCoverage.Where(p => !Prod(p.Area) && !Prod(p.Path))
                .Select(p => p with { Pipelines = [.. p.Pipelines.Where(c => pipelineIds.Contains(c.Pipeline) && !Prod(c.Basis))] })],
            Findings = findings,
            SecurityChecks = checks,
            TestRuns = testRuns,
            UnresolvedTemplates = [.. result.UnresolvedTemplates.Where(t => pipelineIds.Contains(t.Pipeline) && !Prod(t.Template) && !Prod(t.Evidence.File))],
            Limitations = [.. result.Limitations.Where(l => !Prod(l))],
            Metadata = result.Metadata with
            {
                Detail = Prod(result.Metadata.Detail) ? "Optional runtime metadata is available." : result.Metadata.Detail,
                Definitions = [.. result.Metadata.Definitions.Where(d => !Prod(d.Name) && !Prod(d.YamlPath))],
                Environments = [.. result.Metadata.Environments.Where(e => !Prod(e.Name))],
            },
        };
    }
    public static PathProbeResult WithoutProduction(PathProbeResult result) => result with
    {
        Pipelines = [.. result.Pipelines.Where(p => !BirkNext.SourceDomains.InfrastructureProduction.Marked(p.PipelineName)
            && !p.Deployments.Any(d => BirkNext.SourceDomains.InfrastructureProduction.Marked(d.Environment)))
            .Select(p => p with { Deployments = [.. p.Deployments.Where(d => !BirkNext.SourceDomains.InfrastructureProduction.Marked(d.Environment))] })],
        Notes = [.. result.Notes.Where(n => !BirkNext.SourceDomains.InfrastructureProduction.Marked(n))],
    };

    public static PipelineReviewComparison WithoutProduction(PipelineReviewComparison result) => result with
    {
        Changes = [.. result.Changes.Where(c => !BirkNext.SourceDomains.InfrastructureProduction.Marked(c.Pipeline)
            && !BirkNext.SourceDomains.InfrastructureProduction.Marked(c.Detail) && !BirkNext.SourceDomains.InfrastructureProduction.Marked(c.Interpretation))],
    };
    public static bool IsManualQaOnly(ReviewedPipeline pipeline)
    {
        if (IsProductionPipeline(pipeline)) return false;
        if (!pipeline.Environments.Any(e => e.Equals("QA", StringComparison.OrdinalIgnoreCase))) return false;
        var declarations = pipeline.Triggers.Select(t => $"{t.Kind} {t.Text}").ToList();
        var noPush = declarations.Any(t => t.Contains("trigger: none", StringComparison.OrdinalIgnoreCase));
        var noPullRequest = declarations.Any(t => t.Contains("pr: none", StringComparison.OrdinalIgnoreCase));
        return noPush && noPullRequest;
    }

    public static ReviewCoverage? Coverage(PipelineReviewResult? result)
    {
        if (result is null) return null;
        var visible = result.Pipelines.Where(p => !IsProductionPipeline(p)).ToList();
        var hiddenNames = result.Pipelines.Where(IsProductionPipeline).SelectMany(p => new[] { p.Id, p.Name }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gaps = result.Findings.Where(f => f.IsAssessmentGap
            && !BirkNext.SourceDomains.InfrastructureProduction.Marked(f.Environment)
            && !f.Evidence.Any(e => BirkNext.SourceDomains.InfrastructureProduction.Marked(e.File))
            && !f.Pipelines.Any(hiddenNames.Contains)).ToList();
        var total = visible.Count;
        return new ReviewCoverage(Math.Max(0, total - gaps.Count), total)
        {
            Unit = "pipelines",
            NotChecked = [.. gaps.Select(f => new ReviewNotChecked(ShortTitle(f.Title), f.Explanation.Length > 0 ? f.Explanation : f.WhyItMatters))],
        };
    }

    public static (IReadOnlyList<Diagram.DiagramNode> Nodes, IReadOnlyList<Diagram.DiagramEdge> Edges) DiagramFor(PipelineReviewResult? result)
    {
        if (result is null) return ([], []);
        var hiddenPipelines = result.Pipelines.Where(IsProductionPipeline).Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nodes = result.Nodes.Where(n => !BirkNext.SourceDomains.InfrastructureProduction.Marked(n.Label)
                && !hiddenPipelines.Contains(n.PipelineId ?? "")
                && !BirkNext.SourceDomains.InfrastructureProduction.Marked(n.Evidence?.File))
            .Select(n => new Diagram.DiagramNode(n.Id, n.Label, n.Kind.ToString().ToLowerInvariant())).ToList();
        var ids = nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var edges = result.Edges.Where(e => ids.Contains(e.FromId) && ids.Contains(e.ToId))
            .Select(e => new Diagram.DiagramEdge(e.FromId, e.ToId, e.Kind.ToString())).ToList();
        return (nodes, edges);
    }

    public static IReadOnlyList<string> Evidence(PipelineReviewResult? result) => result is null ? []
        : [.. result.Pipelines.Select(p => BirkNext.SourceDomains.SourceDomainText.Label(p.Platform)).Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static IReadOnlyList<string> NodeIds(PipelineReviewResult result, string pipeline)
    {
        var match = result.Pipelines.FirstOrDefault(p => p.Id.Equals(pipeline, StringComparison.OrdinalIgnoreCase)
            || p.Name.Equals(pipeline, StringComparison.OrdinalIgnoreCase));
        var ids = result.Nodes.Where(n => match is not null &&
                (n.PipelineId?.Equals(match.Id, StringComparison.OrdinalIgnoreCase) == true
                 || n.Id.Equals(match.Id, StringComparison.OrdinalIgnoreCase)
                 || n.Label.Equals(match.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(n => n.Id).Distinct(StringComparer.Ordinal).ToList();
        return ids.Count > 0 ? ids : [$"pipeline:{match?.Id ?? pipeline}"];
    }

    private static bool IsProductionPipeline(ReviewedPipeline pipeline) =>
        BirkNext.SourceDomains.InfrastructureProduction.Marked(pipeline.Name)
        || BirkNext.SourceDomains.InfrastructureProduction.Marked(pipeline.File)
        || pipeline.Environments.Count > 0 && pipeline.Environments.All(BirkNext.SourceDomains.InfrastructureProduction.Marked);
    private static ReviewSeverity Severity(PipelineFindingSeverity severity) => severity switch
    {
        PipelineFindingSeverity.High => ReviewSeverity.High,
        PipelineFindingSeverity.Medium => ReviewSeverity.Medium,
        PipelineFindingSeverity.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    private static string ShortTitle(string title)
    {
        var words = title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words.Length <= 6 ? title : string.Join(" ", words.Take(6));
    }
}
