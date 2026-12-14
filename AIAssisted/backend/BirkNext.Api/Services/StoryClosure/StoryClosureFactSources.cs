using Path = System.IO.Path;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.DependencyReview;
using BirkNext.Dependencies;
using BirkNext.Integrations;
using BirkNext.PipelineReview;
using BirkNext.StoryClosure;

namespace BirkNext.Api.Services.StoryClosure;

// ── Extension point: Pipeline Review test-project facts ────────────────────────────────────────────────────────────────────────────────────

/// <summary>What the check asks Pipeline Review about the pipelines that touch the change.</summary>
public sealed record ClosurePipelineTestQuery(PipelineReviewResult? Review, IReadOnlyList<ClosurePipelineRun> Pipelines, string? EnvironmentId, Guid? SnapshotId);

/// <summary>
/// Pipeline Review's test facts for the pipelines that touch the change: which test projects each pipeline runs, builds without running, neither
/// builds nor runs, or runs on opt-in, whether it publishes the results, and its test-step risks (a likely failing step is a Blocker; results not
/// published, unresolved targets and solutions without tests are limits). Read from <see cref="PipelineReviewResult.TestRuns"/>
/// (<see cref="PipelineTestRunReadiness"/>); evidence analysed before those were read falls back to the review's test steps.
/// </summary>
public interface IClosurePipelineTestFacts
{
    Task<(List<ClosureTestProject> Projects, string Source, List<ClosureCheck> Extra)> ForAsync(ClosurePipelineTestQuery query, CancellationToken ct);
}

public sealed partial class PipelineReviewClosureTestFacts(TimeProvider? clock = null) : IClosurePipelineTestFacts
{
    public const string SourceName = "Pipeline Review (test steps)";
    public const string TestRunsSourceName = "Pipeline Review (test runs)";

    private static readonly HashSet<ValidationCategory> TestCategories =
    [
        ValidationCategory.Unit, ValidationCategory.Integration, ValidationCategory.Api, ValidationCategory.E2E, ValidationCategory.Frontend, ValidationCategory.Accessibility,
        ValidationCategory.Performance, ValidationCategory.Contract, ValidationCategory.Smoke, ValidationCategory.Test,
    ];

    public Task<(List<ClosureTestProject> Projects, string Source, List<ClosureCheck> Extra)> ForAsync(ClosurePipelineTestQuery query, CancellationToken ct)
    {
        var (projects, extra) = FromTestRuns(query, (clock ?? TimeProvider.System).GetUtcNow());
        return Task.FromResult(projects is null ? (Project(query), SourceName, new List<ClosureCheck>()) : (projects, TestRunsSourceName, extra));
    }

    /// <summary>The per-pipeline test runs of Pipeline Review, or null projects when the review has none for these pipelines (older evidence).</summary>
    public static (List<ClosureTestProject>? Projects, List<ClosureCheck> Extra) FromTestRuns(ClosurePipelineTestQuery query, DateTimeOffset checkedAt)
    {
        if (query.Review is not { TestRuns.Count: > 0 } review) return (null, []);
        var projects = new List<ClosureTestProject>();
        var extra = new List<ClosureCheck>();
        var matched = false;
        foreach (var run in query.Pipelines)
        {
            var summary = review.TestRuns.FirstOrDefault(t => run.File is { Length: > 0 } f && t.File.Length > 0 && Same(t.File, f))
                ?? review.TestRuns.FirstOrDefault(t => t.PipelineName.Equals(run.Pipeline, StringComparison.OrdinalIgnoreCase));
            if (summary is null) continue;
            matched = true;
            bool? publishes = summary.Observations.Any(o => o.Id is PipelineTestObservationIds.ResultsNotPublished or PipelineTestObservationIds.ResultsNotProduced) ? false
                : summary.Steps.Any(s => s.ResultsPublished) ? true : null;
            void Add(string project, TestProjectRunKind kind, string? variable = null)
            {
                if (projects.Any(x => x.Pipeline == run.Pipeline && x.Project.Equals(project, StringComparison.OrdinalIgnoreCase))) return;
                projects.Add(new ClosureTestProject(run.Pipeline, project, kind, kind == TestProjectRunKind.Runs ? publishes : null, TestRunsSourceName, variable));
            }
            foreach (var o in summary.OptIns) Add(o.TestProject, TestProjectRunKind.OptIn, o.Setting);
            foreach (var p in summary.Runs) Add(p, TestProjectRunKind.Runs);
            foreach (var p in summary.BuiltNotRun) Add(p, TestProjectRunKind.BuiltOnly);
            foreach (var p in summary.NotBuiltOrRun) Add(p, TestProjectRunKind.NotBuiltOrRun);
            // The risks the projects above do not already say, through the shared readiness facts (never greener: Blocker → Failed, Limit → Limited).
            foreach (var f in PipelineTestRunReadiness.Facts(summary).Where(f => f.Label is not (PipelineTestRunFactLabels.Runs or PipelineTestRunFactLabels.BuiltNotRun
                         or PipelineTestRunFactLabels.NotBuiltOrRun or PipelineTestRunFactLabels.OptIn)))
                extra.Add(ToCheck(f, ClosureGroups.Tests, "tests-" + PipelineTestRunReadiness.Area + "-" + StoryClosureRules.Slug(run.Pipeline + "-" + f.Label + "-" + extra.Count),
                    TestRunsSourceName, checkedAt, ClosureLinks.PipelineReview, "Open Pipeline Review"));
        }
        return matched ? (projects, extra) : (null, []);
    }

    /// <summary>A shared readiness fact as a closure check: Ok → Verified, Blocker → Failed, Limit → Limited, Info → Info.</summary>
    public static ClosureCheck ToCheck(BirkNext.Readiness.ReadinessFact f, string group, string id, string source, DateTimeOffset? at, string? fixHref, string? fixLabel)
    {
        var status = f.Kind switch
        {
            BirkNext.Readiness.ReadinessFactKind.Ok => ClosureCheckStatus.Verified,
            BirkNext.Readiness.ReadinessFactKind.Blocker => ClosureCheckStatus.Failed,
            BirkNext.Readiness.ReadinessFactKind.Limit => ClosureCheckStatus.Limited,
            _ => ClosureCheckStatus.Info,
        };
        var problem = status is ClosureCheckStatus.Failed or ClosureCheckStatus.Limited;
        return new ClosureCheck
        {
            Id = id, Group = group, Label = f.Label, Value = f.Detail is { Length: > 0 } d ? d : StoryClosureStatus.Text(status), Status = status, Source = source, CheckedAt = at,
            Comment = f.Text + ".", FixLabel = problem ? fixLabel : null, FixHref = problem ? fixHref : null,
        };
    }

    public static List<ClosureTestProject> Project(ClosurePipelineTestQuery query)
    {
        if (query.Review is not { } review) return [];
        var list = new List<ClosureTestProject>();
        foreach (var run in query.Pipelines)
        {
            var pipeline = review.Pipelines.FirstOrDefault(p => !p.IsTemplate && (run.File is { Length: > 0 } f && Same(p.File, f)
                || p.Name.Equals(run.Pipeline, StringComparison.OrdinalIgnoreCase) || (p.DefinitionName ?? "").Equals(run.Pipeline, StringComparison.OrdinalIgnoreCase)));
            if (pipeline is null) continue;
            foreach (var t in review.Tests.Where(t => t.Pipeline == pipeline.Id && TestCategories.Contains(t.Category)))
            {
                var project = t.Targets.FirstOrDefault(x => x.Length > 0) ?? t.Name;
                var variable = t.Condition is { Length: > 0 } c && OptInVariable().Match(c) is { Success: true } m ? m.Groups["v"].Value : null;
                var kind = t.Condition is { Length: > 0 } ? TestProjectRunKind.OptIn : TestProjectRunKind.Runs;
                if (list.Any(x => x.Pipeline == run.Pipeline && x.Project.Equals(project, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new ClosureTestProject(run.Pipeline, project, kind, null, SourceName, variable));
            }
        }
        return list;
    }

    private static bool Same(string a, string b)
    {
        var x = StoryClosureRules.Normalize(a);
        var y = StoryClosureRules.Normalize(b);
        return x.Equals(y, StringComparison.OrdinalIgnoreCase) || x.EndsWith("/" + y, StringComparison.OrdinalIgnoreCase) || y.EndsWith("/" + x, StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex(@"variables\[?['.]?(?<v>[A-Za-z_][A-Za-z0-9_]*)")] private static partial Regex OptInVariable();
}

// ── Extension point: Dependency Review facts ───────────────────────────────────────────────────────────────────────────────────────────────

public sealed record ClosureDependencyQuery(IqrSourceSnapshot? Snapshot, IReadOnlyList<string> ChangedFiles);

/// <summary>
/// Dependency Review's facts for the packages the story touched: declared versions of the imported source, open advisories from the newest
/// Dependency Health runs, other modules on other versions, and the supply-chain checks of the newest Dependency Review run for this source
/// (<see cref="DependencySupplyChainFacts"/>: in-source version differences, indirect-package coverage, build settings such as NoWarn /
/// TreatWarningsAsErrors / NuGetAudit, vulnerability ignore files) as <see cref="ClosureDependencyFacts.Extra"/>.
/// </summary>
public interface IClosureDependencyFacts
{
    Task<ClosureDependencyFacts> ForAsync(ClosureDependencyQuery query, CancellationToken ct);
}

public sealed class DependencyReviewClosureFacts(IDependencyHealthService health, IDependencyReviewService? reviews = null) : IClosureDependencyFacts
{
    public const string SupplyChainSource = "Dependency Review (supply-chain checks)";

    public async Task<ClosureDependencyFacts> ForAsync(ClosureDependencyQuery query, CancellationToken ct)
    {
        if (query.Snapshot?.DependencyEvidence is not { } evidence)
            return new ClosureDependencyFacts { Available = false, Note = query.Snapshot is null ? "no imported source" : "the imported source has no dependency evidence (analyse it again)" };
        var runs = new List<DependencyHealthRun>();
        try
        {
            foreach (var s in (await health.HistoryAsync(ct)).OrderByDescending(r => r.CompletedAt).Take(5))
                if (await health.GetAsync(s.RunId, ct) is { } run) runs.Add(run);
        }
        catch (Exception e) when (e is InvalidOperationException or JsonException) { }
        var facts = Build(evidence.Dependencies, query.ChangedFiles, runs);
        DependencyReviewResult? review = null;
        if (reviews is not null)
            try
            {
                var history = await reviews.HistoryAsync(ct);
                var pick = history.Where(h => query.Snapshot.Id != Guid.Empty && h.PrimarySnapshotId == query.Snapshot.Id).OrderByDescending(h => h.CompletedAt).FirstOrDefault()
                    ?? history.OrderByDescending(h => h.CompletedAt).FirstOrDefault();
                if (pick is not null) review = await reviews.GetAsync(pick.RunId, ct);
            }
            catch (Exception e) when (e is InvalidOperationException or JsonException) { }
        return WithSupplyChain(facts, review);
    }

    /// <summary>Adds the review's supply-chain checks (never a Blocker; «not known» is a limit). Without a review run: one «Not verified» row.
    /// With a review, its indirect-package fact replaces the Dependency Health «indirect» row (one fact, one place).</summary>
    public static ClosureDependencyFacts WithSupplyChain(ClosureDependencyFacts facts, DependencyReviewResult? review)
    {
        var extra = new List<ClosureCheck>(facts.Extra);
        if (review is null)
        {
            extra.Add(new ClosureCheck
            {
                Id = "deps-supply-chain", Group = ClosureGroups.Dependencies, Label = "Supply-chain checks", Status = ClosureCheckStatus.NotVerified,
                Value = "Not verified: no Dependency Review run for the imported source", Source = SupplyChainSource,
                Comment = "Leverandørkjede (versjonsforskjeller, indirekte pakker, byggeinnstillinger, ignore-filer) er ikke sjekket i Dependency Review.",
                Detail = "Run Dependency Review to check version differences, indirect packages, build settings and ignore files.",
                FixLabel = "Open Dependency Review", FixHref = ClosureLinks.DependencyReview,
            });
            return facts with { Extra = extra };
        }
        var source = $"{SupplyChainSource}, {review.Label}".TrimEnd(',', ' ');
        var n = 0;
        foreach (var f in DependencySupplyChainFacts.For(review))
            extra.Add(PipelineReviewClosureTestFacts.ToCheck(f, ClosureGroups.Dependencies, $"deps-{f.Area}-{n++}", source, review.CompletedAt, ClosureLinks.DependencyReview, "Open Dependency Review"));
        return facts with { Extra = extra, IndirectChecked = true };
    }

    /// <summary>Touched packages = declared in a changed file; other modules = the same package at another version elsewhere; advisories from
    /// the newest Dependency Health run that holds the package at that version (never looked up online here).</summary>
    public static ClosureDependencyFacts Build(IReadOnlyList<DeclaredDependency> declared, IReadOnlyList<string> changedFiles, IReadOnlyList<DependencyHealthRun> runs)
    {
        static bool Matches(string owner, string changed)
        {
            var a = StoryClosureRules.Normalize(owner);
            var b = StoryClosureRules.Normalize(changed);
            return a.Equals(b, StringComparison.OrdinalIgnoreCase) || a.EndsWith("/" + b, StringComparison.OrdinalIgnoreCase) || b.EndsWith("/" + a, StringComparison.OrdinalIgnoreCase);
        }
        var touched = declared.Where(d => d.CurrentValue is { Length: > 0 } && changedFiles.Any(c => Matches(d.OwnerFile, c))).ToList();
        var topFolder = CommonTopFolder(declared.Select(d => StoryClosureRules.Normalize(d.OwnerFile)));
        var packages = new List<ClosurePackage>();
        var notChecked = new List<string>();
        DateTimeOffset? checkedAt = null;
        bool? indirect = null;
        foreach (var group in touched.GroupBy(d => d.PackageName, StringComparer.OrdinalIgnoreCase))
        {
            var version = group.GroupBy(d => d.CurrentValue!).OrderByDescending(g => g.Count()).First().Key;
            var others = declared.Where(d => d.PackageName.Equals(group.Key, StringComparison.OrdinalIgnoreCase) && d.CurrentValue is { Length: > 0 } v && v != version
                    && !changedFiles.Any(c => Matches(d.OwnerFile, c)))
                .GroupBy(d => (Module: Module(d.OwnerFile, topFolder), d.CurrentValue!))
                .Select(g => new ModuleVersion(g.Key.Module, g.Key.Item2, g.Select(x => x.OwnerFile).Distinct(StringComparer.OrdinalIgnoreCase).Count()))
                .OrderBy(m => m.Module, StringComparer.OrdinalIgnoreCase).ToList();
            var run = runs.FirstOrDefault(r => r.Items.Any(i => Same(i, group.Key, version)));
            var item = run?.Items.First(i => Same(i, group.Key, version));
            var open = item?.Security.State == AdvisoryState.Affected
                ? item.Security.Advisories.Where(a => !a.Withdrawn && a.AffectsObservedVersion != false).Select(a => a.Id).DefaultIfEmpty("advisory").ToList()
                : [];
            if (item is null || item.Security.State is AdvisoryState.AdvisorySourceUnavailable or AdvisoryState.NotAssessed or AdvisoryState.VersionNotComparable)
                notChecked.Add($"{group.Key} {version}");
            if (run is not null)
            {
                checkedAt = checkedAt is { } c && c > run.CompletedAt ? c : run.CompletedAt;
                indirect = (indirect ?? false) || run.Items.Any(i => i.Dependency.Relationship == DependencyRelationship.Transitive);
            }
            packages.Add(new ClosurePackage
            {
                Package = group.Key, Version = version, Projects = [.. group.Select(d => Path.GetFileNameWithoutExtension(d.OwnerFile)).Distinct(StringComparer.OrdinalIgnoreCase)],
                OpenAdvisories = open, OtherModules = others,
            });
        }
        return new ClosureDependencyFacts
        {
            Available = true, Source = "Dependency Review (imported source) and Dependency Health", CheckedAt = checkedAt, Packages = packages,
            AdvisoriesNotChecked = notChecked, IndirectChecked = indirect,
        };
    }

    private static bool Same(DependencyHealthItem i, string package, string version) =>
        i.Dependency.PackageName.Equals(package, StringComparison.OrdinalIgnoreCase) && string.Equals(i.Dependency.Version, version, StringComparison.OrdinalIgnoreCase);

    /// <summary>The module of a project file: its first folder (below the archive's own top folder when every file shares one).</summary>
    public static string Module(string ownerFile, string? topFolder)
    {
        var parts = StoryClosureRules.Normalize(ownerFile).Split('/');
        var skip = topFolder is not null && parts.Length > 1 && parts[0].Equals(topFolder, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        return parts.Length - skip > 1 ? parts[skip] : Path.GetFileNameWithoutExtension(ownerFile);
    }

    private static string? CommonTopFolder(IEnumerable<string> paths)
    {
        var firsts = paths.Where(p => p.Contains('/')).Select(p => p[..p.IndexOf('/')]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return firsts.Count == 1 ? firsts[0] : null;
    }
}
