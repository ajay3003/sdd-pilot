using BirkNext.SourceArchitecture;
using BirkNext.TestPlanning;
using BirkNext.SourceEvidence;

namespace BirkNext.Dependencies;

/// <summary>One module a package update could affect: the projects (or Dockerfiles) that use the package there, what is connected to it one step away,
/// and the saved test cases to run.</summary>
public sealed record PackageImpactModule(string Module, List<string> UsedIn, List<string> ConnectedTo, int Cases, int Approved, int Manual, int Technical,
    List<string> Plans)
{
    /// <summary>2026-12-08 «Evidence status»: the latest result of each case, from BirkNext's own runs only (testplan and Technical Testing runs;
    /// never Azure DevOps pipeline results). A result older than the reviewed source snapshot is <see cref="RunBeforeSnapshot"/>, never «passed».</summary>
    public int Passed { get; init; }
    public int Failed { get; init; }
    public int Blocked { get; init; }
    public int NeverRun { get; init; }
    /// <summary>Cases whose latest result is older than the source snapshot the review read: the code has changed since — run again.</summary>
    public int RunBeforeSnapshot { get; init; }
    /// <summary>The environments the counted results were recorded in.</summary>
    public List<string> Environments { get; init; } = [];
}

/// <summary>
/// 2026-12-08 (user: «what if this package gets a major update?» — audit + risk analysis, then «implement»): what a package update could affect,
/// from the CURRENT snapshot only (a Renovate proposal is not a snapshot). Files only: the stored review, the source snapshot's architecture and the
/// saved testplans; never Azure DevOps.
/// </summary>
public sealed record PackageImpact
{
    public string Package { get; init; } = "";
    public List<PackageImpactModule> Modules { get; init; } = [];
    /// <summary>Projects or files using the package that could not be tied to a module (R2: listed, never dropped).</summary>
    public List<string> NotLinked { get; init; } = [];
    /// <summary>True when the package is used in (nearly) every module (R4): the answer is «all modules», not a list to read through.</summary>
    public bool NearlyAllModules { get; init; }
    /// <summary>Whether the testplans could be read (a project chosen in Manual Testing).</summary>
    public bool TestplansRead { get; init; }
    /// <summary>Whether the snapshot had an architecture to find connections in.</summary>
    public bool ArchitectureRead { get; init; }
    public DateTimeOffset? ReviewedAt { get; init; }
    public DateTimeOffset? SnapshotAnalyzedAt { get; init; }
    public DateTimeOffset? TestplansReadAt { get; init; }
    /// <summary>What the answer cannot see, in plain words (R1, R3, R5).</summary>
    public List<string> Notes { get; init; } = [];
}

/// <summary>A repository of the review with a previous import: the pair Impact Analysis compares («See what the change affects»).</summary>
public sealed record SnapshotChangePair(string Repository, Guid Previous, DateTimeOffset PreviousAt, Guid Latest, DateTimeOffset LatestAt, bool ReviewedIsLatest)
{
    public string ImpactAnalysisHref => $"/impact-analysis?baseline={Previous}&current={Latest}";
}

public static class DependencyPackageImpact
{
    /// <summary>
    /// 2026-12-08 (user: «After a re-import (for example M2LB.Common), «Se hva endringen påvirker» opens Impact Analysis on the previous vs the new
    /// snapshot»): per repository of the review (primary and related, never merged), its newest snapshot and the one before it. A repository imported
    /// once has no pair. <see cref="SnapshotChangePair.ReviewedIsLatest"/> is false when a newer import exists than the one this review read.
    /// </summary>
    public static IReadOnlyList<SnapshotChangePair> ChangePairs(ReviewSourceScope? scope, IEnumerable<ReviewSourceSnapshot> snapshots)
    {
        if (scope is null) return [];
        var all = snapshots.ToList();
        var pairs = new List<SnapshotChangePair>();
        foreach (var entry in new[] { scope.Primary }.Concat(scope.Related).Where(e => e.SnapshotId != Guid.Empty))
        {
            var key = all.FirstOrDefault(s => s.SnapshotId == entry.SnapshotId)?.RepositoryKey ?? entry.RepositoryKey;
            var same = all.Where(s => s.RepositoryKey == key).OrderByDescending(s => s.AnalyzedAt).ThenByDescending(s => s.SnapshotId).ToList();
            if (same.Count < 2 || pairs.Any(p => p.Latest == same[0].SnapshotId)) continue;
            pairs.Add(new(same[0].Repository, same[1].SnapshotId, same[1].AnalyzedAt, same[0].SnapshotId, same[0].AnalyzedAt, same[0].SnapshotId == entry.SnapshotId));
        }
        return pairs;
    }

    /// <summary>Where the review's package usage, the architecture and the testplans may be read apart before the dates are called out (R5).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(1);

    public const string OwnRunsOnly = "Results are BirkNext's own testplan and Technical Testing runs; pipeline results in Azure DevOps are not read.";
    public const string DirectOnly = "Direct references only: a package pulled in through another package is not seen.";
    public const string NotAGuarantee = "Tests to run, not a guarantee: a major update can break code that no test case covers.";

    private static string[] Segments(string path) => path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
    private static string Normal(string path) => string.Join('/', Segments(path));
    private static string Name(string path) => Segments(path) is { Length: > 0 } s ? (s[^1].EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? s[^1][..^7] : s[^1] == "Dockerfile" && s.Length > 1 ? $"{s[^2]}/Dockerfile" : s[^1]) : path;

    /// <summary>
    /// The impact of <paramref name="package"/>. The module of a project: its architecture component's module, else the first folder of its path —
    /// and with testplans read, only when that names one of Testoversikt's modules (the shared <see cref="ModuleStructure.MatchModule"/> rule, the
    /// project's spelling). One step out: every component of another module that depends on, publishes to or consumes from the module's components.
    /// </summary>
    public static PackageImpact Build(string package, DependencyReviewResult review, ArchitectureSnapshot? architecture, ManualTestingOverview? testplans,
        DateTimeOffset? snapshotAnalyzedAt = null)
    {
        var uses = review.Repositories.SelectMany(r => r.Dependencies)
            .Where(d => string.Equals(d.PackageName, package, StringComparison.OrdinalIgnoreCase))
            .SelectMany(d => d.ReferencedBy.Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) is var projects && projects.Any() ? projects : [d.OwnerFile])
            .Where(p => !string.IsNullOrWhiteSpace(p)).Select(Normal).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var known = testplans is null ? null
            : testplans.Specifications.Select(s => s.Module).Concat(testplans.Cases.Select(c => c.Module))
                .Where(m => m is { Length: > 0 } && m != ModuleStructure.ProjectWide && m != ModuleStructure.Unassigned).Distinct(StringComparer.Ordinal).ToList();
        var components = architecture?.Components ?? [];
        string? ModuleOfName(string? name) => string.IsNullOrWhiteSpace(name) ? null : known is null ? name.Trim() : ModuleStructure.MatchModule(name, known);
        string? ModuleOfComponent(ArchitectureComponent c) =>
            ModuleOfName(c.Module) ?? (c.SourceProject.Length > 0 ? ModuleOfName(Segments(c.SourceProject).FirstOrDefault()) : null);
        string? ModuleOfPath(string path) =>
            components.FirstOrDefault(c => c.SourceProject.Length > 0 && string.Equals(Normal(c.SourceProject), path, StringComparison.OrdinalIgnoreCase)) is { } c && ModuleOfComponent(c) is { } m
                ? m : ModuleOfName(Segments(path).FirstOrDefault());

        var byModule = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var notLinked = new List<string>();
        foreach (var path in uses)
        {
            if (ModuleOfPath(path) is { } m) (byModule.TryGetValue(m, out var l) ? l : byModule[m] = []).Add(Name(path));
            else notLinked.Add(path);
        }

        // One step out (R3: shared projects reach their consumers): components of OTHER modules joined to this module's components.
        var moduleOf = components.ToDictionary(c => c.Id, c => ModuleOfComponent(c), StringComparer.OrdinalIgnoreCase);
        var nameOf = components.ToDictionary(c => c.Id, c => c.Name.Length > 0 ? c.Name : c.Id, StringComparer.OrdinalIgnoreCase);
        var links = new List<(string A, string B)>();
        foreach (var d in architecture?.Dependencies ?? [])
            if (d.ToId is { } to && moduleOf.ContainsKey(d.FromComponentId) && moduleOf.ContainsKey(to)) links.Add((d.FromComponentId, to));
        foreach (var ch in architecture?.MessagingChannels ?? [])
            foreach (var p in ch.Producers) foreach (var c in ch.Consumers)
                if (moduleOf.ContainsKey(p.ComponentId) && moduleOf.ContainsKey(c.ComponentId)) links.Add((p.ComponentId, c.ComponentId));
        List<string> Connected(string module) => [.. links
            .SelectMany(l => new[] { (Mine: l.A, Other: l.B), (Mine: l.B, Other: l.A) })
            .Where(x => moduleOf[x.Mine] == module && moduleOf[x.Other] != module)
            .Select(x => moduleOf[x.Other] is { } om ? $"{nameOf[x.Other]} ({om})" : nameOf[x.Other])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase)];

        var cases = testplans?.Cases ?? [];
        var modules = byModule.OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase).Select(kv =>
        {
            var cs = cases.Where(c => c.Module == kv.Key).ToList();
            bool Before(OverviewCase c) => snapshotAnalyzedAt is { } s && c.ExecutedAt is { } at && at < s;
            var current = cs.Where(c => c.Execution is { } e && e != ScenarioExecutionStatus.NotRun && !Before(c)).ToList();
            return new PackageImpactModule(kv.Key, [.. kv.Value.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], Connected(kv.Key), cs.Count,
                cs.Count(c => c.Review == TestCaseReviewState.Accepted), cs.Count(c => c.EffectiveTestKind == ScenarioTestKind.Manual),
                cs.Count(c => c.EffectiveTestKind == ScenarioTestKind.Technical), [.. cs.Select(c => c.PlanName).Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCulture)])
            {
                Passed = current.Count(c => c.Execution == ScenarioExecutionStatus.Passed), Failed = current.Count(c => c.Execution == ScenarioExecutionStatus.Failed),
                Blocked = current.Count(c => c.Execution == ScenarioExecutionStatus.Blocked),
                NeverRun = cs.Count(c => c.Execution is null or ScenarioExecutionStatus.NotRun),
                RunBeforeSnapshot = cs.Count(c => c.Execution is { } e && e != ScenarioExecutionStatus.NotRun && Before(c)),
                Environments = [.. current.Select(c => c.ExecutedIn).OfType<string>().Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            };
        }).ToList();

        var notes = new List<string> { NotAGuarantee, DirectOnly, OwnRunsOnly };
        if (testplans is null) notes.Add("Testplans not read: choose a project in Manual Testing to see the test cases to run.");
        if (architecture is null) notes.Add("The source snapshot has no architecture, so connected modules are not shown.");
        var dates = new[] { review.CompletedAt, snapshotAnalyzedAt, testplans?.ComputedAt }.OfType<DateTimeOffset>().Where(d => d != default).ToList();
        if (dates.Count > 1 && dates.Max() - dates.Min() > StaleAfter)
            notes.Add("The review, the source snapshot and the testplans were read at different times; re-run the review after a new import.");
        return new PackageImpact
        {
            Package = package, Modules = modules, NotLinked = notLinked,
            NearlyAllModules = known is { Count: >= 4 } && modules.Count >= Math.Ceiling(known.Count * 0.75),
            TestplansRead = testplans is not null, ArchitectureRead = architecture is not null,
            ReviewedAt = review.CompletedAt, SnapshotAnalyzedAt = snapshotAnalyzedAt, TestplansReadAt = testplans?.ComputedAt, Notes = notes,
        };
    }
}
