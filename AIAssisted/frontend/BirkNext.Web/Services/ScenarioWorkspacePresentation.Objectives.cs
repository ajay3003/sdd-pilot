using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Web.Services;

/// <summary>The parts of <see cref="ScenarioWorkspacePresentation"/> that need the case editor and page routes (browser only). The rest of the class is also
/// compiled into the API (V4 round 2: complete Finn og forstå counts), which does not have the case editor.</summary>
public static partial class ScenarioWorkspacePresentation
{
    /// <summary>The Independent Test objectives of a story and which of its scenarios appear to address each (literal content words; a hint, never a verdict).</summary>
    public static IReadOnlyList<PlanPreparePresentation.ObjectiveCoverage> Objectives(CoverageUserStory story, IReadOnlyList<S.Item> scenarios) =>
        PlanPreparePresentation.ObjectiveCoverageOf(story, scenarios.Select(i => (Label: $"{ScenarioLabel(i)} — {i.Title}",
            Text: string.Join(" ", new[] { i.Candidate.Title, i.Candidate.Purpose, i.Candidate.ExpectedBehaviour ?? "" }.Concat(i.Candidate.Preconditions)
                .Concat(i.Candidate.Steps.Select(s => $"{s.Action} {s.Expected}")).Concat(i.Candidate.Template.Select(t => t.Value ?? ""))))));

    /// <summary>The deep link to one saved case in Planlegg og klargjør (the plan opens with that case selected).</summary>
    public static string CaseHref(PreparedCaseTrace c) =>
        $"{ManualTestingPresentation.PlanRoute}?draft={c.DraftId}&case={Uri.EscapeDataString(c.CaseId)}";

    public static string RelationLabel(RequirementLink l) => l.Relation switch
    {
        Relation.Explicit => l.ConfirmedOn.Count > 0 ? "Nevnt i kilden · bekreftet" : "Nevnt i kilden",
        Relation.Confirmed => "Bekreftet av tester",
        _ => l.Level is { } level ? SuggestionLabel(level, l.Explanation) : "Foreslått",
    };

    /// <summary>B–D in tester words; a rule-level match ("Same rule: …") is named as the same rule with the same outcome.</summary>
    public static string SuggestionLabel(RequirementSuggestionLevel level, string reason) =>
        level == RequirementSuggestionLevel.Semantic && reason.StartsWith("Same rule:", StringComparison.Ordinal) ? "Foreslått · C · Samme regel (samme utfall)"
        : "Foreslått · " + PlanPreparePresentation.LevelLabelNb(level);

    /// <summary>
    /// Requirements suggested (B–D) for the scenarios of one story and not linked to any of them: shown apart from coverage, never counted. Only for
    /// a chosen story (a bounded number of scenarios); the reason per scenario is in the scenario's own detail.
    /// </summary>
    public static List<SuggestedRequirementRow> Suggested(IReadOnlyList<S.Item> scenarios, IReadOnlyCollection<ProjectRequirementOption>? catalog, PreparedCaseTraceView? trace,
        IReadOnlyCollection<string> linked)
    {
        if (catalog is not { Count: > 0 }) return [];
        var linkedSet = new HashSet<string>(linked, StringComparer.OrdinalIgnoreCase);
        return [.. scenarios
            .SelectMany(i => Requirements(i.Candidate, catalog, CasesOf(i.Candidate, trace)).Where(l => l.Relation == Relation.Suggested && !linkedSet.Contains(l.Id))
                .Select(l => (Link: l, Scenario: i.Candidate.NumberInStory is { } n ? $"scenario {n}" : i.Title)))
            .GroupBy(x => x.Link.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SuggestedRequirementRow(g.Key, g.First().Link.Title, RelationLabel(g.OrderBy(x => x.Link.Level).First().Link), [.. g.Select(x => x.Scenario).Distinct()],
                g.All(x => x.Link.Level == RequirementSuggestionLevel.Weak)))
            .OrderBy(r => r.Id, RequirementIdComparer.Instance)];
    }
}
