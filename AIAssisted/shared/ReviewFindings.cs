using BirkNext.Readiness;

namespace BirkNext.Reviews;

// 2026-12-15 (user: «Similarly, a review template common to all review pages»): the ONE way every review feeds the kit ReviewPage. A review's
// adapter (in BirkNext.Web) turns its own result into ReviewFinding + ReviewCoverage; the template merges duplicates, groups by severity and area,
// and builds the summary from the same list through the shared ReadinessEngine, so the summary can never be greener than the findings.
// Pure: no I/O, no dependencies besides ReadinessEngine.cs (compiled into BirkNext.Ui next to it). Rules: AIAssisted/docs/ui-rules.md (rules 0, 6, 12).

/// <summary>How serious a finding is. The kit colours them (Critical/High danger, Medium warning, Low info, Info neutral).</summary>
public enum ReviewSeverity { Critical, High, Medium, Low, Info }

/// <summary>Where a finding comes from: a short text, and optionally the file and line (shown only through the kit SourceRef, rule 4).</summary>
public sealed record ReviewEvidence(string Text, string? File = null, int Line = 0, string? Href = null);

/// <summary>
/// One finding as every review page shows it: a short title (at most 6 words where possible), a severity, an area (the second grouping), the
/// environments it was seen in (QA upper case; production is never shown), the evidence behind it (the «Where this comes from» fold-out) and one fix.
/// </summary>
public sealed record ReviewFinding(string Id, string Title, ReviewSeverity Severity, string Area)
{
    public IReadOnlyList<string> Environments { get; init; } = [];
    public IReadOnlyList<ReviewEvidence> Evidence { get; init; } = [];
    /// <summary>The one action that fixes it (plain words).</summary>
    public string? Fix { get; init; }
    /// <summary>Where the fix is done (a link); null when the fix is a description only.</summary>
    public string? FixHref { get; init; }
    /// <summary>The longer explanation (the card's tooltip, never visible text).</summary>
    public string? Tip { get; init; }
    /// <summary>The ids of the «What was reviewed» diagram nodes the finding concerns; a click on one of them filters the findings.</summary>
    public IReadOnlyList<string> Nodes { get; init; } = [];
}

/// <summary>Something the review could not check, and why.</summary>
public sealed record ReviewNotChecked(string What, string Why);

/// <summary>
/// How much the review checked: «checked X of Y» plus what was not checked and why. Partial coverage means a review without findings is
/// «Ready with limits», never green.
/// </summary>
public sealed record ReviewCoverage(int Checked, int Total)
{
    public IReadOnlyList<ReviewNotChecked> NotChecked { get; init; } = [];
    /// <summary>What the counted items are («routes», «repositories», «checks»).</summary>
    public string Unit { get; init; } = "checks";
    public bool Partial => Checked < Total || NotChecked.Count > 0;
    public string Line => $"Checked {Checked} of {Total} {Unit}";
}

/// <summary>The summary of a review result: the engine's state and line, and the counts per severity, all from the same findings.</summary>
public sealed record ReviewSummary(ReadinessEvaluation Evaluation, IReadOnlyDictionary<ReviewSeverity, int> Counts, ReviewCoverage? Coverage)
{
    public ReadinessState State => Evaluation.State;
    public string Line => Evaluation.Summary;
    public int Total => Counts.Values.Sum();
    /// <summary>Green: no finding to act on and everything checked.</summary>
    public bool IsGreen => State == ReadinessState.Ready;
}

public static class ReviewFindings
{
    /// <summary>The kit order of the severity groups.</summary>
    public static readonly IReadOnlyList<ReviewSeverity> SeverityOrder = [ReviewSeverity.Critical, ReviewSeverity.High, ReviewSeverity.Medium, ReviewSeverity.Low, ReviewSeverity.Info];

    public static string Label(ReviewSeverity severity) => severity switch
    {
        ReviewSeverity.Critical => "Critical",
        ReviewSeverity.High => "High",
        ReviewSeverity.Medium => "Medium",
        ReviewSeverity.Low => "Low",
        _ => "Info",
    };

    /// <summary>Production is never shown (rule 11); an unknown name stays.</summary>
    public static bool IsProduction(string environment) =>
        environment.Trim().ToLowerInvariant() is "prod" or "production" or "prd" or "produksjon";

    /// <summary>An environment as a badge says it: QA, TEST, TT02 and other short names in upper case; longer names as written.</summary>
    public static string EnvironmentLabel(string environment)
    {
        var e = environment.Trim();
        return e.Length <= 4 ? e.ToUpperInvariant() : e;
    }

    /// <summary>
    /// Rule 12: identical findings (same title, severity, area and fix) seen in several environments become ONE finding with every environment;
    /// evidence and diagram nodes are joined. Production environments are dropped. The first finding's id and order are kept.
    /// </summary>
    public static IReadOnlyList<ReviewFinding> Merge(IEnumerable<ReviewFinding>? findings)
    {
        var merged = new List<ReviewFinding>();
        var index = new Dictionary<(string, ReviewSeverity, string, string), int>();
        foreach (var finding in findings ?? [])
        {
            var key = (finding.Title.Trim(), finding.Severity, finding.Area.Trim(), (finding.Fix ?? "").Trim());
            var environments = finding.Environments.Where(e => !string.IsNullOrWhiteSpace(e) && !IsProduction(e)).Select(EnvironmentLabel);
            if (index.TryGetValue(key, out var at))
            {
                var first = merged[at];
                merged[at] = first with
                {
                    Environments = first.Environments.Concat(environments).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Evidence = first.Evidence.Concat(finding.Evidence).Distinct().ToList(),
                    Nodes = first.Nodes.Concat(finding.Nodes).Distinct(StringComparer.Ordinal).ToList(),
                };
                continue;
            }
            index[key] = merged.Count;
            merged.Add(finding with { Environments = environments.Distinct(StringComparer.OrdinalIgnoreCase).ToList() });
        }
        return merged;
    }

    /// <summary>
    /// The summary from the findings and the coverage, through the shared ReadinessEngine (rule 6): a Critical or High finding is a blocker
    /// (Not ready), a Medium or Low finding or partial coverage is a limit (Ready with limits), Info changes nothing. «No findings» is green only
    /// when everything was checked.
    /// </summary>
    public static ReviewSummary Summarize(IEnumerable<ReviewFinding>? findings, ReviewCoverage? coverage, DateTimeOffset? checkedAt = null)
    {
        var list = Merge(findings);
        var counts = SeverityOrder.ToDictionary(s => s, s => list.Count(f => f.Severity == s));
        var facts = new List<ReadinessFact>();
        var serious = counts[ReviewSeverity.Critical] + counts[ReviewSeverity.High];
        if (serious > 0) facts.Add(ReadinessFact.Blocker("findings", serious == 1 ? "1 critical or high finding" : $"{serious} critical or high findings"));
        var review = counts[ReviewSeverity.Medium] + counts[ReviewSeverity.Low];
        if (review > 0) facts.Add(ReadinessFact.Limit("findings", review == 1 ? "1 finding to review" : $"{review} findings to review"));
        if (coverage is { Partial: true } partial)
            facts.Add(ReadinessFact.Limit("coverage", partial.Line, partial.NotChecked.Count == 0 ? null : $"not checked: {string.Join(", ", partial.NotChecked.Select(n => n.What))}"));
        if (counts[ReviewSeverity.Info] > 0) facts.Add(ReadinessFact.Info("findings", $"{counts[ReviewSeverity.Info]} for information"));
        // 2026-12-15 (Messaging Review BLOCKER: a green «Nothing to check» over «detected, not reviewed»): with nothing to act on but partial
        // coverage, the line says «Partly reviewed» and names what was not checked; never «No findings» alone, and never green.
        var limitsLine = review > 0 ? ReadinessEngine.ReadyWithLimitsLabel
            : coverage is { Partial: true } gap ? (gap.NotChecked.Count > 0 ? $"Partly reviewed: not checked — {string.Join(", ", gap.NotChecked.Select(n => n.What))}" : "Partly reviewed")
            : list.Count == 0 ? "No findings" : ReadinessEngine.ReadyWithLimitsLabel;
        var evaluation = ReadinessEngine.Evaluate(facts, new ReadinessLines(Ready: "No findings; everything was checked", Limits: limitsLine), checkedAt);
        return new ReviewSummary(evaluation, counts, coverage);
    }
}
