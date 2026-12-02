using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

// ── Plan-local scenario edits (2026-12-02) ─────────────────────────────────────────────────────────────────────────────────────────────────
// A tester may reword a scenario INSIDE one test plan (title, Gitt/Når/Så, expected result). The edit belongs to that plan only: the
// specification, Finn og forstå, Testoversikt and every other plan keep the source's text, and the plan's test cases keep their own (separately
// editable) text. The scenario's identity, its method choice (Manuell/Teknisk/Begge) and its readiness decisions stay global. The edit records
// the source text it was made from, so a later source change is shown beside it («kilden er endret etter den lokale endringen») instead of being
// lost or silently overwritten. «Tilbakestill til kilden» removes the edit.

/// <summary>A scenario's wording as one plan holds it. A null field means «as the source states it».</summary>
public sealed record PlanScenarioEdit
{
    public string ScenarioKey { get; init; } = "";
    public string? Title { get; init; }
    public string? Given { get; init; }
    public string? When { get; init; }
    public string? Then { get; init; }
    public string? ExpectedResult { get; init; }
    /// <summary>The source text this edit was made from (<see cref="ScenarioPlanning.ScenarioFingerprint"/>).</summary>
    public string SourceFingerprint { get; init; } = "";
    public string By { get; init; } = "";
    public DateTimeOffset At { get; init; }

    [JsonIgnore] public bool IsEmpty => Title is null && Given is null && When is null && Then is null && ExpectedResult is null;
}

/// <summary>A scenario's text: as the source states it, or as the plan shows it.</summary>
public sealed record ScenarioText(string Title, string? Given, string? When, string? Then, string? ExpectedResult);

public static partial class ScenarioPlanning
{
    public const int MaxScenarioEdits = 2000;
    public const int MaxScenarioTitle = 300;
    public const int MaxScenarioField = 4000;

    /// <summary>The scenario's text as the source states it: from the plan's own generated case of that scenario. Null for a scenario the plan
    /// holds no generated case of (hand-written cases only, the unresolved group).</summary>
    public static ScenarioText? SourceScenario(TestPlanDraft plan, string scenarioKey)
    {
        if (scenarioKey.Length == 0 || Groups(plan).FirstOrDefault(g => g.Key == scenarioKey)?.Primary is not { } primary) return null;
        var (given, when, then) = ScenarioFields(primary);
        return new ScenarioText(primary.Generated.Title, given, when, then, primary.Generated.ExpectedResult);
    }

    public static PlanScenarioEdit? ScenarioEditOf(TestPlanDraft plan, string scenarioKey) =>
        plan.ScenarioEdits?.FirstOrDefault(e => e.ScenarioKey == scenarioKey && !e.IsEmpty);

    /// <summary>The scenario's text as this plan shows it: the plan's edit over the source.</summary>
    public static ScenarioText? EffectiveScenario(TestPlanDraft plan, string scenarioKey)
    {
        if (SourceScenario(plan, scenarioKey) is not { } source) return null;
        return ScenarioEditOf(plan, scenarioKey) is not { } e ? source
            : new ScenarioText(e.Title ?? source.Title, e.Given ?? source.Given, e.When ?? source.When, e.Then ?? source.Then, e.ExpectedResult ?? source.ExpectedResult);
    }

    public static string ScenarioFingerprint(ScenarioText source) =>
        Sha(string.Join("\u001f", source.Title, source.Given ?? "", source.When ?? "", source.Then ?? "", source.ExpectedResult ?? ""));

    /// <summary>The plan has an edit of this scenario and the source text changed after it was made.</summary>
    public static bool ScenarioSourceChangedSinceEdit(TestPlanDraft plan, string scenarioKey) =>
        ScenarioEditOf(plan, scenarioKey) is { } e && SourceScenario(plan, scenarioKey) is { } source && e.SourceFingerprint != ScenarioFingerprint(source);

    /// <summary>
    /// The edit a tester's wanted text makes: only the fields that differ from the source are kept (a field put back to the source's text is no
    /// longer an edit); null when nothing differs (= «Tilbakestill til kilden»).
    /// </summary>
    public static PlanScenarioEdit? ScenarioEdit(ScenarioText source, ScenarioText wanted, string scenarioKey)
    {
        static string? Clean(string? text, int max) => string.IsNullOrWhiteSpace(text) ? null : text.Trim()[..Math.Min(text.Trim().Length, max)];
        static string? Differs(string? wanted, string? source) => wanted is null ? null : string.Equals(wanted, source?.Trim(), StringComparison.Ordinal) ? null : wanted;
        var edit = new PlanScenarioEdit
        {
            ScenarioKey = scenarioKey,
            Title = Differs(Clean(wanted.Title, MaxScenarioTitle), source.Title),
            Given = Differs(Clean(wanted.Given, MaxScenarioField), source.Given),
            When = Differs(Clean(wanted.When, MaxScenarioField), source.When),
            Then = Differs(Clean(wanted.Then, MaxScenarioField), source.Then),
            ExpectedResult = Differs(Clean(wanted.ExpectedResult, MaxScenarioField), source.ExpectedResult),
            SourceFingerprint = ScenarioFingerprint(source),
        };
        return edit.IsEmpty ? null : edit;
    }

    /// <summary>The plan's edits with <paramref name="edit"/> for <paramref name="scenarioKey"/> (null removes it).</summary>
    public static List<PlanScenarioEdit> WithScenarioEdit(TestPlanDraft plan, string scenarioKey, PlanScenarioEdit? edit) =>
        [.. (plan.ScenarioEdits ?? []).Where(e => e.ScenarioKey != scenarioKey), .. edit is null ? Array.Empty<PlanScenarioEdit>() : [edit]];
}
