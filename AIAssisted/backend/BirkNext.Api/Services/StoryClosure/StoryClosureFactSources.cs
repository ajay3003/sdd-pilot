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
/// EXTENSION POINT (Pipeline Review test projects): which test projects each pipeline runs, builds only or runs on opt-in, and whether it publishes
/// TRX. Today <see cref="PipelineReviewClosureTestFacts"/> reads Pipeline Review's test steps (category, targets, condition; TRX publishing not
/// known). When Pipeline Review gains per-pipeline test-project facts, register an implementation that reads them instead — the rules, the page
/// and the proposals (TRX published, E2E built but not run) already use <see cref="ClosureTestProject.Kind"/> and <see cref="ClosureTestProject.PublishesTrx"/>.
/// </summary>
public interface IClosurePipelineTestFacts
{
    Task<(List<ClosureTestProject> Projects, string Source)> ForAsync(ClosurePipelineTestQuery query, CancellationToken ct);
}

public sealed partial class PipelineReviewClosureTestFacts : IClosurePipelineTestFacts
{
    public const string SourceName = "Pipeline Review (test steps)";

    private static readonly HashSet<ValidationCategory> TestCategories =
    [
        ValidationCategory.Unit, ValidationCategory.Integration, ValidationCategory.Api, ValidationCategory.E2E, ValidationCategory.Frontend, ValidationCategory.Accessibility,
        ValidationCategory.Performance, ValidationCategory.Contract, ValidationCategory.Smoke, ValidationCategory.Test,
    ];

    public Task<(List<ClosureTestProject> Projects, string Source)> ForAsync(ClosurePipelineTestQuery query, CancellationToken ct) => Task.FromResult((Project(query), SourceName));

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
/// EXTENSION POINT (Dependency Review): the packages the story touched, their open advisories, the other modules on other versions, whether
/// indirect packages were checked, and further facts as checks (<see cref="ClosureDependencyFacts.Extra"/>: suppressed NuGet warnings such as
/// NoWarn NU1608, TreatWarningsAsErrors, NuGetAudit settings, ignore-file entries such as .vulnerable-packages-ignore). Today
/// <see cref="DependencyReviewClosureFacts"/> reads the declared versions of the imported source and the newest stored Dependency Health runs.
/// To add Dependency Review's newer facts, decorate or replace this registration; nothing else changes.
/// </summary>
public interface IClosureDependencyFacts
{
    Task<ClosureDependencyFacts> ForAsync(ClosureDependencyQuery query, CancellationToken ct);
}

public sealed class DependencyReviewClosureFacts(IDependencyHealthService health) : IClosureDependencyFacts
{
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
        return Build(evidence.Dependencies, query.ChangedFiles, runs);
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
