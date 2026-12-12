using BirkNext.Dependencies;
using BirkNext.FindingDecisions;
using BirkNext.PipelineReview;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>The reason and optional comment of a dismissal, from the decision dialog.</summary>
public sealed record FindingDismissal(FindingDismissReason Reason, string? Comment);

/// <summary>The stored decisions of one tool and project, applied to findings by key + current fingerprint.</summary>
public sealed class FindingDecisionBook(string tool, string scope, IEnumerable<FindingDecisionRecordView> decisions)
{
    private readonly Dictionary<string, FindingDecisionRecordView> _byKey = decisions.GroupBy(d => d.FindingKey, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.DecidedAt).First(), StringComparer.Ordinal);

    public string Tool { get; } = tool;
    public string Scope { get; } = scope;

    public FindingDecisionView View(string key, string fingerprint) => FindingDecisionRules.Evaluate(_byKey.GetValueOrDefault(key), fingerprint);
    public FindingDecisionBook With(FindingDecisionRecordView decision) => new(Tool, Scope, [.. _byKey.Values.Where(d => d.FindingKey != decision.FindingKey), decision]);
    public FindingDecisionBook Without(string key) => new(Tool, Scope, _byKey.Values.Where(d => d.FindingKey != key));
}

/// <summary>
/// 2026-12-12: finding identity, fingerprint and scope for accept / dismiss on Dependency Review and Pipeline Review, and the counts that leave
/// dismissed findings out. Pure.
/// <list type="bullet">
/// <item>Dependency Review: scope = the review's primary source (the project, e.g. «m2lb»); key = the finding's repository + rule + package rule
///   number (+ title, + an ordinal only if that still repeats); fingerprint = title, severity, detail and evidence.</item>
/// <item>Pipeline Review: scope = the snapshot's repository (or archive name without .zip); key = the finding's stable id (category + key hash, the
///   same across snapshots); fingerprint = title, severity, evidence state, explanation, environment and pipelines (not file line numbers).</item>
/// </list>
/// </summary>
public static class FindingDecisionPresentation
{
    // ── Dependency Review ───────────────────────────────────────────────────────────────────────────────────────────────

    public static string DependencyScope(DependencyReviewResult result) =>
        FindingDecisionRules.Scope(result.SourceScope?.Primary.Repository is { Length: > 0 } primary ? primary : result.Repositories.FirstOrDefault()?.Repository);

    /// <summary>The decidable findings (Needs review / Warning; coverage limitations are information, never decided) with their stable keys.</summary>
    public static IReadOnlyDictionary<DependencyFinding, string> DependencyKeys(DependencyReviewResult result)
    {
        var keys = new Dictionary<DependencyFinding, string>(ReferenceEqualityComparer.Instance);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var items = result.Repositories.SelectMany(r => r.Findings.Where(f => f.Severity != DependencyFindingSeverity.Info).Select(f => (r.Repository, Finding: f))).ToList();
        var baseCounts = items.GroupBy(x => BaseKey(x.Repository, x.Finding), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var (repository, finding) in items)
        {
            var key = BaseKey(repository, finding);
            if (baseCounts[key] > 1) key += "|" + finding.Title;
            var unique = key;
            for (var n = 2; !used.Add(unique); n++) unique = $"{key}|{n}";
            keys[finding] = unique;
        }
        return keys;
    }

    private static string BaseKey(string repository, DependencyFinding f) => $"{repository}|{f.RuleId}|#{f.RuleIndex?.ToString() ?? "-"}";

    public static string DependencyFingerprint(DependencyFinding f) =>
        FindingDecisionRules.Fingerprint([f.Title, f.Severity.ToString(), f.Detail, .. f.Evidence]);

    /// <summary>The review with dismissed findings left out — for every count and summary that means «open findings».</summary>
    public static DependencyReviewResult WithoutDismissed(DependencyReviewResult result, FindingDecisionBook? book)
    {
        if (book is null) return result;
        var keys = DependencyKeys(result);
        bool Dismissed(DependencyFinding f) => keys.TryGetValue(f, out var key) && book.View(key, DependencyFingerprint(f)).State == FindingDecisionState.Dismissed;
        return result with { Repositories = [.. result.Repositories.Select(r => r.Findings.Any(Dismissed) ? r with { Findings = [.. r.Findings.Where(f => !Dismissed(f))] } : r)] };
    }

    // ── Pipeline Review ─────────────────────────────────────────────────────────────────────────────────────────────────

    public static string PipelineScope(PipelineReviewSourceOption? source) =>
        FindingDecisionRules.Scope(source?.Repository is { Length: > 0 } repository ? repository
            : source?.ArchiveName is { Length: > 0 } archive ? (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? archive[..^4] : archive) : null);

    public static string PipelineFingerprint(PipelineReviewFinding f) =>
        FindingDecisionRules.Fingerprint([f.Title, f.Severity.ToString(), f.EvidenceState.ToString(), f.Explanation, f.Environment, string.Join(",", f.Pipelines.Order(StringComparer.Ordinal))]);

    public static FindingDecisionView View(FindingDecisionBook? book, PipelineReviewFinding f) => book?.View(f.Id, PipelineFingerprint(f)) ?? FindingDecisionView.None;

    public static PipelineReviewResult WithoutDismissed(PipelineReviewResult result, FindingDecisionBook? book) =>
        book is null || !result.Findings.Any(f => View(book, f).State == FindingDecisionState.Dismissed) ? result
            : result with { Findings = [.. result.Findings.Where(f => View(book, f).State != FindingDecisionState.Dismissed)] };

    // ── Filter ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The decision filter's options with their counts (the default first).</summary>
    public static IReadOnlyList<ToggleGroup.ToggleItem> FilterItems(IReadOnlyCollection<FindingDecisionState> states) =>
    [
        new(nameof(FindingDecisionFilter.OpenAndAccepted), $"Open & accepted ({states.Count(s => s != FindingDecisionState.Dismissed)})"),
        new(nameof(FindingDecisionFilter.Open), $"Open ({states.Count(s => s == FindingDecisionState.Open)})"),
        new(nameof(FindingDecisionFilter.Accepted), $"Accepted ({states.Count(s => s == FindingDecisionState.Accepted)})"),
        new(nameof(FindingDecisionFilter.Dismissed), $"Dismissed ({states.Count(s => s == FindingDecisionState.Dismissed)})"),
        new(nameof(FindingDecisionFilter.All), $"All ({states.Count})"),
    ];

    public static FindingDecisionFilter ParseFilter(string? value) => Enum.TryParse<FindingDecisionFilter>(value, out var f) ? f : FindingDecisionFilter.OpenAndAccepted;
}
