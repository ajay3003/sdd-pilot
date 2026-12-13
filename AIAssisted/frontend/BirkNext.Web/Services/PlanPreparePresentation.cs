using BirkNext.TestCoverage;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// Manuell testing → Planlegg og klargjør (2026-11-23): the master-detail case editor. Pure; no I/O.
/// <list type="bullet">
/// <item><b>Scenario first.</b> The plan's cases are listed under their scenario (<see cref="ScenarioPlanning.Groups"/>); a scenario can hold several
/// cases. Nothing is regrouped by guesswork: a hand-written case without a scenario stays under "no scenario".</item>
/// <item><b>Technical content</b> (API operations, page smoke checks, integration journeys, performance, and user stories / requirements about the
/// code base itself — renaming identifiers, build, tests, telemetry names, governing documents) is hidden until "Vis teknisk innhold" is on. A case
/// with an unresolved source conflict, a case a person wrote, and a case already approved or needing clarification are never hidden.</item>
/// <item><b>The editor</b> holds a working copy (<see cref="CaseForm"/>). Only human-owned fields are produced (<see cref="CaseForm.ToEdits"/>):
/// a value equal to the generated one is "no edit", so the generated content and a person's edits never overwrite each other.</item>
/// </list>
/// </summary>
public static partial class PlanPreparePresentation
{
    // ── Labels (Norwegian UI) ──────────────────────────────────────────────────────────────────────────────────

    public static string ReviewLabel(TestCaseReviewState state) => state switch
    {
        TestCaseReviewState.Generated => "Utkast",
        TestCaseReviewState.UnderReview => "Klar for gjennomgang",
        TestCaseReviewState.NeedsClarification => "Venter på svar",
        // 2026-12-07 (user: a tester read «Godkjent» as «the test was run»): approval is of the case's text, so the status says what it allows.
        TestCaseReviewState.Accepted => "Godkjent for kjøring",
        TestCaseReviewState.Excluded => "Fjernet",
        TestCaseReviewState.Superseded => "Erstattet",
        _ => state.ToString(),
    };

    /// <summary>What a review status means, for its tooltip: never a test result.</summary>
    public static string ReviewTitle(TestCaseReviewState state) => state switch
    {
        TestCaseReviewState.Accepted => "Testtilfellet er gjennomgått og klart til å kjøres. Det sier ikke at testen er kjørt: resultater registreres i Testgjennomføring.",
        TestCaseReviewState.NeedsClarification => "Testtilfellet venter på svar på et spørsmål før det kan godkjennes. Det er ikke kjørt.",
        TestCaseReviewState.UnderReview => "Testtilfellet er klart til å gjennomgås. Det er ikke kjørt.",
        TestCaseReviewState.Generated => "Et utkast som ikke er gjennomgått. Det er ikke kjørt.",
        _ => ReviewLabel(state),
    };

    /// <summary>
    /// A change of a case's review status the tester can make, with when to use it (2026-12-07 status-flow audit: four equal buttons, twice, and no
    /// guidance). <see cref="NeedsReason"/>: the server requires a reason (Venter på svar, Fjern fra testplanen). <see cref="Approval"/>: subject to the approval
    /// rules (blockers and the warnings confirmation).
    /// </summary>
    public sealed record StatusMove(string Key, TestCaseReviewState To, string Label, string When, string TestId, bool NeedsReason = false, bool Approval = false, bool Ready = false);

    public static readonly StatusMove MoveReady = new("ready", TestCaseReviewState.UnderReview, "Klar for gjennomgang", "Du er ferdig med testtilfellet, og noen andre skal se over det.", "mtp-ready", Ready: true);
    public static readonly StatusMove MoveAnswered = new("answered", TestCaseReviewState.UnderReview, "Svar mottatt – klar for gjennomgang", "Spørsmålet er besvart, og testtilfellet er oppdatert etter svaret.", "mtp-ready", Ready: true);
    public static readonly StatusMove MoveApprove = new("approve", TestCaseReviewState.Accepted, "Godkjenn for kjøring", "Testtilfellet er riktig og kan kjøres. Det betyr ikke at testen er kjørt.", "mtp-approve", Approval: true);
    public static readonly StatusMove MoveClarify = new("clarify", TestCaseReviewState.NeedsClarification, "Venter på svar …", "Noe må avklares først, for eksempel at spesifikasjonen og appen sier ulike ting. Du skriver spørsmålet og hvem som skal svare.", "mtp-clarify", NeedsReason: true);
    /// <summary>2026-12-08 (user: «Fjern is better than utelatt»; «I like … menu instead of buttons»; no duplicate items): «Fjern fra testplanen» is
    /// offered in the case's ⋯ menu only (not in «Bytt status»); the reason is asked in the bar. The status is «Fjernet».</summary>
    public static readonly StatusMove MoveExclude = new("exclude", TestCaseReviewState.Excluded, "Fjern fra testplanen …", "Vi tester ikke dette i denne testplanen, for eksempel fordi det dekkes et annet sted eller ikke er relevant. Du skriver hvorfor. Historikken, resultatene og koblingene beholdes.", "mtp-exclude", NeedsReason: true);
    public static readonly StatusMove MoveWithdraw = new("withdraw", TestCaseReviewState.UnderReview, "Trekk tilbake godkjenning", "Testtilfellet må endres eller sjekkes på nytt før det kjøres. Det går tilbake til «Klar for gjennomgang».", "mtp-withdraw");
    public static readonly StatusMove MoveInclude = new("include", TestCaseReviewState.UnderReview, "Ta med igjen", "Testtilfellet skal likevel testes. Det går tilbake til «Klar for gjennomgang».", "mtp-include");

    // 2026-12-07 (user: an API call inside a manual ADM case): a step that needs a tool, in a manual case, is said on the step, and one click moves it
    // to the plan's technical twin in Teknisk testing.
    private static readonly System.Text.RegularExpressions.Regex TechnicalAction = new(
        @"\bAPI\b|\bHTTP\b|https?://|\btoken\b|\bcurl\b|\bPostman\b|\bGraphQL\b|\bREST\b|\bendepunkt|\bendpoint|\bstatuskode|\bforespørsel(?:en)? mot\b|\bkall(?:et)? mot\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex StatusCode = new(@"\bHTTP\s*[1-5]\d\d\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Whether a step needs a tool rather than the application's screens: the action names an API call, HTTP, a token, an endpoint or a
    /// tool, or the expected result is an HTTP status code. A note in the expected result («API: SELF_ASSIGNMENT_FORBIDDEN») is not enough.</summary>
    public static bool IsTechnicalStep(string? action, string? expected) =>
        TechnicalAction.IsMatch(action ?? "") || StatusCode.IsMatch(expected ?? "");

    /// <summary>The technical twin of a manual plan in Teknisk testing: the same name, «Manuell» read as «Teknisk» when the name says it.</summary>
    public static string TechnicalTwinName(string planName) => BirkNext.TestPlanning.TestPlanKinds.TwinName(planName, true);

    /// <summary>The twin of a plan in the other workspace (2026-12-07, user: «moving test cases from manual to technical testing by one click»):
    /// to Teknisk testing «Manuell» reads «Teknisk»; back to Manuell testing «Teknisk» reads «Manuell». A name without the word is kept.</summary>
    public static string TwinName(string planName, bool toTechnical) => BirkNext.TestPlanning.TestPlanKinds.TwinName(planName, toTechnical);

    /// <summary>How a moved case is carried out in its new workspace: to Teknisk testing a manual (or undecided) case becomes tool-assisted;
    /// back to Manuell testing an automated case becomes manual. Otherwise unchanged (a manual tester may still use a tool).</summary>
    public static TestExecutionMethod? MovedExecution(TestExecutionMethod? method, bool toTechnical) =>
        toTechnical ? (method is null or TestExecutionMethod.Manual ? TestExecutionMethod.ToolAssisted : method)
        : method is TestExecutionMethod.Automated ? TestExecutionMethod.Manual : method;

    /// <summary>The title of the technical case a step of <paramref name="caseTitle"/> moves to (the same title again = the same case, steps appended).</summary>
    public static string TechnicalCaseTitle(string caseTitle) => $"{caseTitle.Trim()} – teknisk";

    /// <summary>The case in the twin plan a step of <paramref name="caseTitle"/> moves to: «… – teknisk» in Teknisk testing, «… – manuell» back in
    /// Manuell testing (the same title again = the same case, steps appended).</summary>
    public static string TwinCaseTitle(string caseTitle, bool toTechnical) => toTechnical ? TechnicalCaseTitle(caseTitle) : $"{caseTitle.Trim()} – manuell";

    /// <summary>Estimert tid in 5-minute steps (2026-12-07, tester): at least 5, rounded to the nearest 5, at most a day; empty or 0 = not given.</summary>
    public static int? EstimateStep(string? typed) =>
        int.TryParse(typed, out var m) && m > 0 ? Math.Clamp((int)Math.Round(m / 5.0, MidpointRounding.AwayFromZero) * 5, 5, 1440) : null;

    /// <summary>The usual next step from a status (the one primary button), or null when the next step is not a status change (Godkjent: run it).</summary>
    public static StatusMove? NextMove(TestCaseReviewState from) => from switch
    {
        TestCaseReviewState.Generated => MoveReady,
        TestCaseReviewState.UnderReview => MoveApprove,
        TestCaseReviewState.NeedsClarification => MoveAnswered,
        _ => null,
    };

    /// <summary>The other allowed changes from a status (the «Bytt status» menu), the next step excluded. Erstattet is set by BirkNext: none.</summary>
    public static IReadOnlyList<StatusMove> OtherMoves(TestCaseReviewState from) => from switch
    {
        TestCaseReviewState.Generated => [MoveApprove, MoveClarify],
        TestCaseReviewState.UnderReview => [MoveClarify],
        TestCaseReviewState.NeedsClarification => [MoveApprove],
        TestCaseReviewState.Accepted => [MoveWithdraw, MoveClarify],
        _ => [],
    };

    /// <summary>What happens after a status, said in the bar when there is no status step to take.</summary>
    public static string? NextNote(TestCaseReviewState state) => state switch
    {
        TestCaseReviewState.Accepted => "Neste: kjør testen i Testgjennomføring.",
        TestCaseReviewState.Excluded => "Fjernet fra testplanen. «Ta med igjen» i testtilfellets ⋯-meny angrer.",
        TestCaseReviewState.Superseded => "Erstattet av en nyere versjon fra kilden. Det settes av BirkNext.",
        _ => null,
    };

    /// <summary>The status flow, in order, for the «?» help: the main path, then the side paths.</summary>
    public static readonly IReadOnlyList<(TestCaseReviewState State, string When)> FlowMain =
    [
        (TestCaseReviewState.Generated, "Skrives eller er foreslått av BirkNext. Ingen har sett over det."),
        (TestCaseReviewState.UnderReview, "Forfatteren er ferdig. En annen ser over."),
        (TestCaseReviewState.Accepted, "Riktig og klart til å kjøres. Ikke kjørt ennå."),
    ];

    public static readonly IReadOnlyList<(TestCaseReviewState State, string When)> FlowSide =
    [
        (TestCaseReviewState.NeedsClarification, "Et spørsmål må besvares først. Når svaret er kommet: «Svar mottatt – klar for gjennomgang»."),
        (TestCaseReviewState.Excluded, "Fjernet fra testplanen med en begrunnelse (⋯-menyen → «Fjern fra testplanen …»). Historikken beholdes, og «Ta med igjen» angrer."),
    ];

    public static string ReviewTone(TestCaseReviewState state) => state switch
    {
        TestCaseReviewState.Accepted => "ok",
        TestCaseReviewState.UnderReview => "info",
        TestCaseReviewState.NeedsClarification => "warn",
        TestCaseReviewState.Excluded or TestCaseReviewState.Superseded => "muted",
        _ => "neutral",
    };

    /// <summary>The source state in the tester's words, or null when the case is current or was never compared.</summary>
    public static string? SourceLabel(TestCaseDraft c) => c.SourceState switch
    {
        CaseSourceState.Changed => "Kildegrunnlaget er endret",
        CaseSourceState.Removed => "Utgått scenario",
        CaseSourceState.SourceUnavailable => "Kilde mangler",
        CaseSourceState.NotCompared => null, // another specification is selected in Finn og forstå: not a source problem (shown as saved)
        _ => c.SourceChanged ? "Kildegrunnlaget er endret" : null,
    };

    /// <summary>2026-12-08 (user: «Testdata: trenger ikke testdata as default»): a case whose source names no test data and that nobody has
    /// assessed starts as «Trenger ikke testdata»; test data the source names makes it «Trenger testdata». A person's choice always wins.</summary>
    public static TestDataNeed DefaultTestDataNeed(TestCaseDraft c) => c.EffectiveTestDataNeed is not TestDataNeed.Unknown and var n ? n
        : string.IsNullOrWhiteSpace(c.Generated.RequiredTestData) ? TestDataNeed.NotRequired : TestDataNeed.Required;

    /// <summary>Whether the case's «Testdata» value is the default above rather than a stated one (the editor says «standard»).</summary>
    public static bool TestDataNeedIsDefault(TestCaseDraft c) => c.EffectiveTestDataNeed is TestDataNeed.Unknown;

    public static string TestDataNeedLabel(TestDataNeed need) => need switch
    {
        TestDataNeed.Required => "Trenger testdata",
        TestDataNeed.NotRequired => "Trenger ikke testdata",
        _ => "Ikke avklart",
    };

    public static string EvidenceLabel(string kind) => kind switch
    {
        "specification" => "Spesifikasjon", "requirement" => "Krav", "story" => "Brukerhistorie", "guide-scenario" or "guide-step" => "Systemforståelse",
        "source-file" => "Kildefil", "contract-operation" => "API-kontrakt", "journey" => "Integrasjonsflyt", "developer-test" => "Utviklertest",
        "source-evidence" => "Kildebevis", _ => kind,
    };

    // ── Technical content ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>Technical for manual testing: the shared rule (<see cref="ManualTestingRelevance"/>) — about the code base or its operation and
    /// nothing a person could observe. Uncertain text is never technical.</summary>
    public static bool IsTechnicalText(string? text) => ManualTestingRelevance.IsTechnical(text);

    /// <summary>A user story about the code base (renaming identifiers, tests passing, documents agreed …).</summary>
    public static bool IsTechnicalStory(CoverageUserStory? story) => ManualTestingRelevance.StoryReason(story) is not null;

    /// <summary>A functional requirement about the code base, by its wording (null text = unknown = not technical).</summary>
    public static bool IsTechnicalRequirement(string? text) => ManualTestingRelevance.RequirementReason(text) is not null;

    /// <summary>Why a case counts as technical (null = shown by default). Never hides what needs a person's decision.</summary>
    /// <param name="rules">2026-12-04: the project's classification settings (System Settings → Test Planning → Scenario classification). Rules off
    /// or null = exactly the earlier reasons; on = a rule for the case's specification document and story decides first, then the word rule with the
    /// project's words.</param>
    public static string? TechnicalReason(TestCaseDraft c, ScenarioClassificationSettings? rules = null)
    {
        // The saved case's own type decides first (2026-11-25): the list filters the entity it shows.
        if (c.Edits.TestKind is { } chosen) return chosen == ScenarioTestKind.Technical ? "Testtypen er Teknisk" : null;
        if (c.Source.Kind == ScenarioSourceKind.Manual) return null;                       // written by a person
        if (c.HasUnresolvedConflict) return null;                                         // sources disagree: a person decides
        if (c.Review is TestCaseReviewState.Accepted or TestCaseReviewState.NeedsClarification or TestCaseReviewState.UnderReview) return null;
        if (!c.Edits.IsEmpty) return null;                                                // a person already worked on it
        var g = c.Generated;
        var on = rules is { Enabled: true } && (rules.Modules.Count == 0 || rules.Modules.Contains(ScenarioClassification.ModuleOfPath(DocumentOf(g)), StringComparer.OrdinalIgnoreCase));
        if (on && g.Capability is ScenarioOwnership.Specification or E2ERules.TestSpecification && ScenarioClassification.RuleFor(DocumentOf(g), g.Story?.StoryId, rules!) is { } rule)
            return rule.Kind == ScenarioTestKind.Technical ? ScenarioClassification.RuleReason(rule) : null;
        switch (g.Capability)
        {
            case ScenarioOwnership.ApiContract:
                return g.CandidateType == ScenarioCandidateType.SecurityAuthorization && g.Requirements.Count > 0 ? null : "API-operasjon (teknisk)";
            case ScenarioOwnership.UiSource when g.CandidateType == ScenarioCandidateType.UiSmoke:
                return "Sidesjekk (teknisk)";
            case ScenarioOwnership.IntegrationJourneys:
                return "Integrasjonsflyt (teknisk)";
        }
        if (g.CandidateType == ScenarioCandidateType.Performance) return "Ytelse (teknisk)";
        if (on)
        {
            var words = ScenarioClassification.Words.Of(rules);
            if (ManualTestingRelevance.TechnicalReason(words, g.Story?.Title, g.Story?.Description) is not null) return "Brukerhistorien gjelder kodebasen";
            return ManualTestingRelevance.TechnicalReason(words, c.EffectiveTitle) is not null ? "Scenarioet gjelder kodebasen" : null;
        }
        if (IsTechnicalStory(g.Story)) return "Brukerhistorien gjelder kodebasen";
        if (IsTechnicalText(c.EffectiveTitle)) return "Scenarioet gjelder kodebasen";
        return null;
    }

    /// <summary>The specification document a generated case comes from (its story's, otherwise the first cited Markdown document).</summary>
    private static string? DocumentOf(TestCaseContent g) =>
        g.Story?.SpecificationPath is { Length: > 0 } path ? path
        : g.Evidence.Select(e => e.Reference is { Length: > 0 } r ? (r.IndexOf('#') is var h and > 0 ? r[..h] : r) : null).FirstOrDefault(r => r is not null && r.EndsWith(".md", StringComparison.OrdinalIgnoreCase));

    /// <summary>One scenario of the plan as the master list shows it.</summary>
    public sealed record ScenarioRow(string Key, string Title, string? StoryId, string? StoryTitle, List<TestCaseDraft> Cases, bool Technical)
    {
        /// <summary>The acceptance scenario badge («AC 2»), from the same saved identity the detail heading uses; null when there is none.</summary>
        public string? Ac { get; init; }
        /// <summary>The scenario's cases name more than one acceptance scenario: no number is chosen (shown as «AC ?»).</summary>
        public bool AcAmbiguous { get; init; }
        /// <summary>2026-12-08: a row of cases without a scenario («Skrevet for hånd», «Uten scenario»): its key is not a scenario a new case can belong to.</summary>
        public bool Unresolved { get; init; }
    }

    /// <summary>2026-12-08 (user: «Testtilfelle can be without parent or with parent»): the scenarios a new case can be placed under, in list order.</summary>
    public static List<(string Key, string Title)> ScenarioChoices(TestPlanDraft plan) =>
        [.. Rows(plan, showTechnical: true).Rows.Where(r => !r.Unresolved).DistinctBy(r => r.Key).Select(r => (r.Key, r.Title))];

    /// <summary>
    /// The acceptance scenario of a scenario row (2026-11-25), grounded in the saved source identity — the same <c>Generated.Story</c> +
    /// <c>Generated.NumberInStory</c> that <see cref="CaseEditorPresentation.ScenarioHeading"/> shows in the detail: the scenario's own source case
    /// first, otherwise its other source cases. Exactly one (story, number) that belongs to the row's story → «AC n». None (hand-written cases, a
    /// scenario without a number) → no badge. More than one, or a number under another story → ambiguous, never a guess. Never from list position,
    /// ordering, titles or requirement numbers.
    /// </summary>
    public static (string? Label, bool Ambiguous) AcOf(TestCaseDraft? primary, IEnumerable<TestCaseDraft> cases, CoverageUserStory? story)
    {
        var sources = (primary is not null ? new[] { primary } : []).Concat(cases)
            .Where(c => c.Source.Kind != ScenarioSourceKind.Manual && c.Generated.Story is not null && c.Generated.NumberInStory is not null)
            .Select(c => (StoryKey: c.Generated.Story!.Key, Number: c.Generated.NumberInStory!.Value))
            .Distinct().ToList();
        if (sources.Count == 0) return (null, false);
        if (sources.Count > 1 || story is null || sources[0].StoryKey != story.Key) return (null, true);
        return (ScenarioWorkspacePresentation.AcLabel(sources[0].Number), false);
    }

    /// <summary>The plan's scenarios with their visible cases (technical ones only when <paramref name="showTechnical"/>), filtered by
    /// <paramref name="query"/> (title, story, requirement id); and how many cases are hidden as technical.</summary>
    /// <summary>One test case handed over from Testoversikt: its plan and its case identity (<see cref="IdOf"/>).</summary>
    public sealed record CaseRef(Guid PlanId, string CaseId);

    /// <summary>
    /// A case population handed over from a Testoversikt figure (V12, 2026-11-27): exactly the cases the figure counted, in every plan they are in.
    /// Planlegg og klargjør shows only these cases of the open plan (technical ones included: they were counted) and names the other plans.
    /// </summary>
    public sealed record CaseSelection(string Label, List<CaseRef> Cases)
    {
        public IReadOnlySet<string> In(Guid planId) => Cases.Where(c => c.PlanId == planId).Select(c => c.CaseId).ToHashSet(StringComparer.Ordinal);

        /// <summary>The other plans holding selected cases, with their count (plan order as handed over).</summary>
        public IReadOnlyList<(Guid PlanId, int Count)> OtherPlans(Guid planId) =>
            [.. Cases.Where(c => c.PlanId != planId).GroupBy(c => c.PlanId).Select(g => (g.Key, g.Count()))];
    }

    /// <param name="states">2026-12-01: only cases in these review states (the status bar's filter); null = every state.</param>
    public static (List<ScenarioRow> Rows, int HiddenTechnical) Rows(TestPlanDraft plan, bool showTechnical, string? query = null, IReadOnlySet<string>? onlyCases = null,
        IReadOnlySet<TestCaseReviewState>? states = null, ScenarioClassificationSettings? rules = null)
    {
        var q = query?.Trim() ?? "";
        var rows = new List<ScenarioRow>();
        var hidden = 0;
        foreach (var group in ScenarioPlanning.Groups(plan))
        {
            var cases = group.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).ToList();
            // A handed-over selection narrows to exactly its cases; a counted technical case is shown (never hidden from its own selection).
            if (onlyCases is not null) cases = [.. cases.Where(c => onlyCases.Contains(IdOf(c)))];
            if (states is not null) cases = [.. cases.Where(c => states.Contains(c.Review))];
            var technical = onlyCases is null ? cases.Where(c => TechnicalReason(c, rules) is not null).ToList() : [];
            var visible = showTechnical ? cases : cases.Except(technical).ToList();
            hidden += cases.Count - visible.Count;
            if (visible.Count == 0) continue;
            // 2026-12-03: hand-written cases without a scenario are listed per test group (one row per suite, in plan order), so a plan written by hand
            // (M03, Admin) shows its groups instead of one «Uten scenario» row holding every case.
            if (group.Unresolved && plan.Suites.Count > 1)
            {
                foreach (var bySuite in visible.GroupBy(c => c.SuiteId))
                {
                    var inSuite = bySuite.ToList();
                    if (q.Length > 0 && !Matches(q, HandWrittenTitle, null, null, inSuite)) continue;
                    rows.Add(new(group.Key, HandWrittenTitle, null, null, inSuite, inSuite.All(c => TechnicalReason(c, rules) is not null)) { Unresolved = true });
                }
                continue;
            }
            var story = group.Primary?.Generated.Story ?? cases.Select(c => c.Generated.Story).FirstOrDefault(s => s is not null);
            var title = group.Unresolved ? "Uten scenario" : ScenarioBrowserPresentation.Concise(group.Title);
            var (ac, acAmbiguous) = group.Unresolved ? (null, false) : AcOf(group.Primary, cases, story);
            if (q.Length > 0 && !Matches(q, title, story?.StoryId, story?.Title, visible) && !(ac is not null && Compact(ac).Contains(Compact(q), StringComparison.OrdinalIgnoreCase))) continue;
            rows.Add(new(group.Key, title, story?.StoryId, story?.Title, visible, technical.Count == cases.Count && cases.Count > 0) { Ac = ac, AcAmbiguous = acAmbiguous, Unresolved = group.Unresolved });
        }
        return (rows, hidden);
    }

    /// <summary>The row title of hand-written cases in a test group (they have no scenario).</summary>
    public const string HandWrittenTitle = "Skrevet for hånd";

    private static string Compact(string s) => s.Replace(" ", "", StringComparison.Ordinal);

    /// <summary>2026-12-01: the plan's active cases per review state, in working order (for the status bar). Superseded cases are not counted.</summary>
    public static List<(TestCaseReviewState State, int Count)> StateCounts(TestPlanDraft plan) =>
        [.. plan.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).GroupBy(c => c.Review).OrderBy(g => g.Key switch
        {
            TestCaseReviewState.NeedsClarification => 0, TestCaseReviewState.Generated => 1, TestCaseReviewState.UnderReview => 2,
            TestCaseReviewState.Accepted => 3, _ => 4,
        }).Select(g => (g.Key, g.Count()))];

    /// <summary>2026-12-01: more than half of the plan's active cases are technical (a test-pack plan) — then the list shows technical content from
    /// the start unless the tester chose otherwise.</summary>
    public static bool MostlyTechnical(TestPlanDraft plan, ScenarioClassificationSettings? rules = null)
    {
        var active = plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Superseded or TestCaseReviewState.Excluded)).ToList();
        return active.Count > 0 && active.Count(c => TechnicalReason(c, rules) is not null) * 2 > active.Count;
    }

    private static bool Matches(string q, string title, string? storyId, string? storyTitle, IEnumerable<TestCaseDraft> cases) =>
        title.Contains(q, StringComparison.OrdinalIgnoreCase) || (storyId ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
        || (storyTitle ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)
        || cases.Any(c => c.EffectiveTitle.Contains(q, StringComparison.OrdinalIgnoreCase) || RequirementIds(c).Any(r => r.Contains(q, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The functional requirements (FR) the case's own evidence names, plus the ones a tester linked; never inherited from the story.</summary>
    public static List<string> RequirementIds(TestCaseDraft c) =>
        [.. c.Generated.Evidence.Where(e => e.Kind == "requirement").Select(e => e.Reference)
            .Concat(c.RequirementLinks.Select(l => l.RequirementId))
            .Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// The specifications a saved plan's cases were prepared from, when none of them is the specification selected now (2026-11-25): a plan prepared for
    /// SkoleService stays as it is, but it is never presented as belonging to HendelseAdapter. Null when nothing is selected, the plan names no
    /// specification, or the selected one is among them.
    /// </summary>
    /// <summary>The specification files the plan's cases come from (each case's own source), in plan order.</summary>
    public static IReadOnlyList<string> PlanSpecifications(TestPlanDraft plan) =>
        [.. plan.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).Select(c => c.Generated.Story?.SpecificationPath ?? SpecificationPathOfEvidence(c) ?? SpecificationFolderEvidence.SpecificationOf(c.Generated.Evidence.Select(e => e.Reference)))
            .OfType<string>().Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string? SpecificationPathOfEvidence(TestCaseDraft c) =>
        c.Generated.Evidence.Select(e => e.Reference).FirstOrDefault(r => r.IndexOf('#') > 0 && r[..r.IndexOf('#')].EndsWith(".md", StringComparison.OrdinalIgnoreCase)) is { } r
            ? r[..r.IndexOf('#')] : null;

    /// <summary>One neutral line about where the plan's cases come from (2026-11-25): never a warning — a saved plan is independent of the
    /// specification selected in Finn og forstå.</summary>
    public static string? PlanSourceLine(TestPlanDraft plan) => PlanSpecifications(plan) switch
    {
        [] => null,
        [var one] => $"Inneholder testtilfeller fra {ModuleOrPath(one)}.",
        var many => $"Inneholder testtilfeller fra {many.Count} spesifikasjoner: {string.Join(", ", many.Select(ModuleOrPath))}.",
    };

    private static string ModuleOrPath(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 && parts[1].Equals("specs", StringComparison.OrdinalIgnoreCase) ? $"{parts[0]} ({parts[2]})" : path;
    }

    public static IReadOnlyList<string>? OtherSpecifications(TestPlanDraft plan, string? selectedPath)
    {
        if (string.IsNullOrWhiteSpace(selectedPath)) return null;
        static string N(string p) => p.Replace('\\', '/').Trim().ToLowerInvariant();
        var paths = plan.Cases.Select(c => c.Generated.Story?.SpecificationPath).OfType<string>().Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (paths.Count == 0) return null;
        var selected = N(selectedPath);
        return paths.Any(p => N(p) == selected || N(p).EndsWith("/" + selected, StringComparison.Ordinal) || selected.EndsWith("/" + N(p), StringComparison.Ordinal)) ? null : paths;
    }

    /// <summary>Whether a case's title only repeats its scenario's (same words, ignoring case, spacing and punctuation): the list then shows it once.</summary>
    public static bool SameAsScenario(string? caseTitle, string? scenarioTitle)
    {
        static string N(string? t) => new string((t ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var (a, b) = (N(caseTitle), N(scenarioTitle));
        return a.Length > 0 && a == b;
    }

    /// <summary>« · N godkjent» for a group: the approval of the cases, counted — a group is never «Godkjent» because one case is.</summary>
    /// <summary>
    /// The step whose expected result «Samlet forventet resultat» only repeats (2026-12-07, user: it «copies step 4's expected result word for
    /// word»), as its number; null when it says something of its own or is empty. Compared without case, spacing or a final full stop, in both languages.
    /// </summary>
    public static int? RepeatsLastStep(CaseForm form)
    {
        if (form.Steps.Count == 0 || string.IsNullOrWhiteSpace(form.ExpectedResult)) return null;
        static string N(string? t) => string.Join(' ', (t ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ').ToLowerInvariant();
        var last = form.Steps[^1];
        var same = N(form.ExpectedResult) == N(last.Expected)
            && (string.IsNullOrWhiteSpace(form.TranslatedExpected) || N(form.TranslatedExpected) == N(last.TranslatedExpected) || N(form.TranslatedExpected) == N(last.Expected));
        return same ? form.Steps.Count : null;
    }

    public static string ApprovalSummary(IReadOnlyCollection<TestCaseDraft> cases)
    {
        var approved = cases.Count(c => c.Review == TestCaseReviewState.Accepted);
        return cases.Count > 1 && approved > 0 ? $" · {approved} av {cases.Count} godkjent" : "";
    }

    /// <summary>Stable id of a case within a plan (the server's own identity: scenario id of its source).</summary>
    public static string IdOf(TestCaseDraft c) => c.Source.ScenarioId;

    // ── Readiness for review ───────────────────────────────────────────────────────────────────────────────

    /// <summary>What still blocks "Klar for gjennomgang", in plain Norwegian (empty = may be marked ready). Uses the saved case.</summary>
    public static List<string> ReadyProblems(TestCaseDraft c)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(c.EffectiveTitle)) problems.Add("Testtilfellet mangler tittel.");
        var steps = c.EffectiveSteps;
        if (steps.Count == 0 || steps.All(string.IsNullOrWhiteSpace)) problems.Add("Legg til minst ett teststeg.");
        var stepExpected = c.EffectiveStepExpected;
        if (string.IsNullOrWhiteSpace(c.EffectiveExpected) && stepExpected.All(e => e is null)) problems.Add("Skriv forventet resultat (for testtilfellet eller for et steg).");
        if (c.HasUnresolvedConflict) problems.Add("Kildene er uenige om forventet resultat: avklar konflikten først.");
        return problems;
    }

    /// <summary>
    /// 2026-12-13 (status honesty): what the preview's «Klargjøringsstatus» counts — the approval problems (<see cref="ReadyProblems"/>) and what
    /// keeps an approved case from running: a hindrance, a changed or removed source, and the open testability items (e.g. required Test Data
    /// not linked). «ingen kjente mangler» only when this list is empty.
    /// </summary>
    public static List<string> PreviewProblems(TestCaseDraft c)
    {
        var problems = ReadyProblems(c);
        if (c.Edits.BlockedBy is { Length: > 0 } hindrance) problems.Add($"Hindring: {hindrance.Trim()}");
        if (c.SourceState == CaseSourceState.Changed) problems.Add("Kilden er endret siden testtilfellet ble skrevet.");
        if (c.SourceState == CaseSourceState.Removed) problems.Add("Utgått scenario: finnes ikke lenger i gjeldende kildeversjon.");
        if (c.EffectiveTestDataNeed == TestDataNeed.Required && c.TestData.Count == 0) problems.Add("Testdata kreves, men ingen er koblet.");
        foreach (var b in c.Testability.Blockers.Where(b => !string.IsNullOrWhiteSpace(b)))
            if (TestabilityBlocker(b) is { } text) problems.Add(text);
        return [.. problems.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>A backend testability blocker in plain Norwegian; null when the preview already says it in its own words.</summary>
    private static string? TestabilityBlocker(string b) => b.Trim() switch
    {
        "No approved Test Data linked" => "Testdata kreves, men ingen er koblet.",
        "Linked Test Data is not approved or no longer exists" => "Koblet testdata er ikke godkjent eller finnes ikke lenger.",
        "Test Data need not assessed" => "Det er ikke avgjort om testtilfellet trenger testdata.",
        "Expected behaviour is not established by a reviewed source" => "Forventet resultat er ikke bekreftet av en gjennomgått kilde.",
        "No test steps" => null,
        "Verification method not identified" => "Det er ikke beskrevet hvordan testeren ser resultatet.",
        "The actual outcome cannot be observed (no observation method)" => "Det er ikke beskrevet hvordan testeren ser resultatet.",
        "No authorized input method linked (confirm an executable scenario or input channel)" => "Ingen bekreftet måte å utføre testen på er koblet.",
        "A reviewer asked for clarification." => "Venter på svar fra en som gjennomgår.",
        var x when x.StartsWith("Blocked by a prerequisite:", StringComparison.Ordinal) || x.StartsWith("Utgått scenario", StringComparison.Ordinal) => null,
        var x => x,
    };

    /// <summary>The preview's status line, from <see cref="PreviewProblems"/>: never «Godkjent for kjøring … ingen kjente mangler» while something is open.</summary>
    public static string PreviewStatus(TestCaseDraft c, IReadOnlyCollection<string> problems) =>
        (c.Review == TestCaseReviewState.Accepted ? problems.Count == 0 ? "Godkjent for kjøring (ikke kjørt ennå)" : "Godkjent for kjøring – ikke klar" : "Ikke godkjent")
        + " · " + (problems.Count == 0 ? "ingen kjente mangler (lagret versjon)" : $"{problems.Count} {(problems.Count == 1 ? "mangel" : "mangler")} (lagret versjon)");

    // ── Editor working copy ────────────────────────────────────────────────────────────────────────────────

    public sealed class StepRow
    {
        public string Action { get; set; } = "";
        public string Expected { get; set; } = "";
        /// <summary>The step in the translation language (shown when the case has a translation).</summary>
        public string TranslatedAction { get; set; } = "";
        public string TranslatedExpected { get; set; } = "";
        /// <summary>Stable key for rendering while steps move (never sent).</summary>
        public Guid Key { get; } = Guid.NewGuid();
    }

    /// <summary>The editor's working copy of one case. <see cref="IsDirty"/> compares with the saved case it was opened from.</summary>
    /// <summary>2026-12-03: an estimate in the tester's words: «45 min», «1 t 30 min», «6 t 45 min».</summary>
    public static string Duration(int minutes) => minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} t" : $"{minutes / 60} t {minutes % 60} min";

    /// <summary>The plan's estimated test effort: the estimates of its active (not excluded) cases, and how many cases have one.</summary>
    public static (int Minutes, int Estimated, int Cases) Estimate(TestPlanDraft plan)
    {
        var active = plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)).ToList();
        return (active.Sum(c => c.Edits.EstimateMinutes ?? 0), active.Count(c => c.Edits.EstimateMinutes is > 0), active.Count);
    }

    public sealed class CaseForm
    {
        public string CaseId { get; init; } = "";
        /// <summary>2026-12-03: the estimate for one execution, in minutes (null = not estimated).</summary>
        public int? EstimateMinutes { get; set; }
        /// <summary>2026-12-03: the test data in the tester's words, and comments on the case.</summary>
        public string TestDataDescription { get; set; } = "";
        public string Comments { get; set; } = "";
        /// <summary>2026-12-03: the case's priority (P1/P2/P3 or another stated one; "" = not stated): its own, else its user story's.</summary>
        public string Priority { get; set; } = "";
        public string Title { get; set; } = "";
        public string Purpose { get; set; } = "";
        public string Preconditions { get; set; } = "";
        public string ExpectedResult { get; set; } = "";
        public TestDataNeed TestDataNeed { get; set; }
        /// <summary>Manuell or Teknisk for this case (null = «Ikke angitt»; an older case is never given one it was not given).</summary>
        public ScenarioTestKind? TestKind { get; set; }
        /// <summary>The case's test level and scenario type (2026-11-26): its own values, set by a person; moving the case to another suite never changes them.</summary>
        public ScenarioTestLevel? TestLevel { get; set; }
        /// <summary>The case's held Scenariotype. Since 2026-12-10 it has no field: it follows Testtype when the tester changes the type
        /// (<see cref="ToEdits"/>); an untouched case keeps what it holds.</summary>
        public ScenarioRequirementType? ScenarioType { get; set; }
        /// <summary>The Testtype the form was opened with (carried by a move): Scenariotype follows only a type the tester changed.</summary>
        public TestCaseType? LoadedTestType { get; set; }
        /// <summary>How the result is observed, written by a person (2026-11-25); the readiness «Verifiseringsmetode» needs it.</summary>
        public string ObservationMethod { get; set; } = "";
        /// <summary>Access, environment and systems the test needs, written by a person («Tilgang og miljø»).</summary>
        public string EnvironmentPrerequisites { get; set; } = "";
        /// <summary>What stops the test from starting now (responsible / note included as the tester writes it); empty = nothing recorded.</summary>
        public string BlockedBy { get; set; } = "";
        /// <summary>Technical Testing V2 (2026-11-28): the technical details of a technical case («tech.*» template values, TechnicalCaseTemplates),
        /// key without prefix → value. Shown only for a case typed «Teknisk»; never required.</summary>
        public Dictionary<string, string> Technical { get; set; } = new(StringComparer.Ordinal);
        /// <summary>2026-12-07: the case's one «Testtype» (null = the type its scenario gives, <see cref="TestCaseDraft.EffectiveType"/>); it picks the
        /// type's detail section (<see cref="CaseTypeSections"/>). «Utførelse» (null = not decided), the performance fields, «Roller» and «Avhengigheter».</summary>
        public TestCaseType? TestType { get; set; }
        public TestExecutionMethod? ExecutionMethod { get; set; }
        public PerformanceCaseDetails? Performance { get; set; }
        public string Roles { get; set; } = "";
        public string Dependencies { get; set; } = "";
        /// <summary>«Ta vare på» (2026-12-08): the evidence to keep from the run (<see cref="TestCaseFields.EvidenceKey"/>).</summary>
        public string Evidence { get; set; } = "";
        /// <summary>The type the form shows: its own, else the scenario's (set by <see cref="From"/>).</summary>
        public TestCaseType DerivedType { get; set; }
        public TestCaseType EffectiveType => TestType ?? DerivedType;
        /// <summary>The level the scenario's type stands for (an integration or end-to-end scenario), used while the case has no Testnivå.</summary>
        public ScenarioTestLevel? DerivedLevel { get; set; }
        /// <summary>The detail section the case shows (<see cref="CaseTypeSections.SectionOf"/>).</summary>
        public TestCaseType SectionType => CaseTypeSections.SectionOf(EffectiveType, TestLevel ?? DerivedLevel);
        public List<StepRow> Steps { get; set; } = [];
        /// <summary>Linked Test Data assets (immutable asset ids; values are never copied).</summary>
        public List<string> TestDataAssetIds { get; set; } = [];
        /// <summary>The Norwegian translation as the reviewer sees and edits it (null = the case has none).</summary>
        public string? TranslatedTitle { get; set; }
        public string TranslatedPurpose { get; set; } = "";
        public string TranslatedPreconditions { get; set; } = "";
        public string TranslatedExpected { get; set; } = "";
        public bool HasTranslation => TranslatedTitle is not null;

        /// <summary>Everything a tester wrote on <paramref name="source"/> (not its id, title, derived type or translation), for a case moved to
        /// another plan. Steps are copied as new rows.</summary>
        public void CopyContentFrom(CaseForm source)
        {
            EstimateMinutes = source.EstimateMinutes; TestDataDescription = source.TestDataDescription; Comments = source.Comments; Priority = source.Priority;
            Purpose = source.Purpose; Preconditions = source.Preconditions; ExpectedResult = source.ExpectedResult; TestDataNeed = source.TestDataNeed;
            TestKind = source.TestKind; TestLevel = source.TestLevel; ScenarioType = source.ScenarioType; Evidence = source.Evidence; // a retired field is not copied
            EnvironmentPrerequisites = source.EnvironmentPrerequisites; BlockedBy = source.BlockedBy; Technical = new(source.Technical, StringComparer.Ordinal);
            TestType = source.TestType; LoadedTestType = source.LoadedTestType; ExecutionMethod = source.ExecutionMethod; Performance = source.Performance; Roles = source.Roles; Dependencies = source.Dependencies;
            Steps = source.Steps.Select(r => new StepRow { Action = r.Action, Expected = r.Expected }).ToList();
            TestDataAssetIds = [.. source.TestDataAssetIds];
        }

        public static CaseForm From(TestCaseDraft c)
        {
            var form = FromOriginal(c);
            form.TestDataAssetIds = [.. c.TestData.Select(d => d.AssetId)];
            if (c.Translation(ScenarioPlanning.Norwegian) is { } nb)
            {
                form.TranslatedTitle = nb.Title ?? "";
                form.TranslatedPurpose = nb.Purpose ?? "";
                form.TranslatedPreconditions = nb.Preconditions ?? "";
                form.TranslatedExpected = nb.ExpectedResult ?? "";
                for (var i = 0; i < form.Steps.Count; i++)
                {
                    form.Steps[i].TranslatedAction = nb.Steps.ElementAtOrDefault(i) ?? "";
                    form.Steps[i].TranslatedExpected = nb.StepExpected.ElementAtOrDefault(i) ?? "";
                }
            }
            return form;
        }

        private static CaseForm FromOriginal(TestCaseDraft c) => new CaseForm
        {
            CaseId = IdOf(c),
            EstimateMinutes = c.Edits.EstimateMinutes,
            TestDataDescription = c.Edits.TestDataDescription ?? "",
            Priority = c.Edits.Priority ?? c.Generated.Story?.Priority ?? "",
            Comments = c.Edits.Comments ?? "",
            Title = c.EffectiveTitle,
            Purpose = c.EffectivePurpose,
            Preconditions = c.EffectivePreconditions ?? "",
            ExpectedResult = c.EffectiveExpected ?? "",
            TestDataNeed = DefaultTestDataNeed(c),
            TestKind = c.Edits.TestKind,
            TestLevel = c.Edits.TestLevel,
            ScenarioType = c.Edits.ScenarioType,
            // An older protected case's «Dokumentasjon: …» is its «Ta vare på»; saving moves it there.
            ObservationMethod = TestCaseFields.Evidence(c.Edits) is not null && c.Edits.TemplateValues?.ContainsKey(TestCaseFields.EvidenceKey) != true ? "" : c.Edits.ObservationMethod ?? "",
            Evidence = TestCaseFields.Evidence(c.Edits) ?? "",
            EnvironmentPrerequisites = c.Edits.EnvironmentPrerequisites ?? "",
            BlockedBy = c.Edits.BlockedBy ?? "",
            Technical = (c.Edits.TemplateValues ?? []).Where(kv => kv.Key.StartsWith(TechnicalCaseTemplates.Prefix, StringComparison.Ordinal))
                .ToDictionary(kv => kv.Key[TechnicalCaseTemplates.Prefix.Length..], kv => kv.Value, StringComparer.Ordinal),
            Steps = [.. c.EffectiveSteps.Select((s, i) => new StepRow { Action = s, Expected = c.EffectiveStepExpected.ElementAtOrDefault(i) ?? "" })],
            TestType = c.Edits.TestType is TestCaseType.NotClassified ? null : c.Edits.TestType,
            DerivedType = ScenarioCandidateTypes.ToTestCaseType(c.Generated.CandidateType),
            ExecutionMethod = c.Edits.ExecutionMethod,
            Performance = c.Edits.Performance,
            Roles = c.Edits.Roles ?? "",
            Dependencies = c.Edits.Dependencies ?? "",
        }.Normalized();

        /// <summary>2026-12-10 (user: «why 2 fields with same combobox items»): an older case's Integrasjon / Ende-til-ende type is shown as its
        /// Testnivå with Testtype Funksjonell (saved so with the next «Lagre»); the scenario's type is offered the same way.</summary>
        private CaseForm Normalized()
        {
            (TestType, TestLevel) = CaseTypeSections.Normalize(TestType, TestLevel);
            DerivedLevel = CaseTypeSections.Normalize(DerivedType, null).Level;
            DerivedType = CaseTypeSections.TypeOf(DerivedType);
            LoadedTestType = TestType;
            return this;
        }

        /// <summary>The translation after this form, or the held one unchanged (same instance) when the reviewer changed nothing. The server
        /// decides origin (machine to edited) and binds it to the original text; a translation is never created here from nothing.</summary>
        public TestCaseTranslation? ToTranslation(TestCaseDraft saved)
        {
            var held = saved.Translation(ScenarioPlanning.Norwegian);
            if (held is null || TranslatedTitle is null) return held;
            var steps = Kept;
            var next = held with
            {
                Title = Blank(TranslatedTitle), Purpose = Blank(TranslatedPurpose), Preconditions = Blank(TranslatedPreconditions), ExpectedResult = Blank(TranslatedExpected),
                Steps = [.. steps.Select(r => r.TranslatedAction.Trim())], StepExpected = [.. steps.Select(r => Blank(r.TranslatedExpected))],
            };
            return SameText(held, next) ? held : next;
        }

        private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        /// <summary>2026-12-02 («Forkast endringer» did nothing): compared trimmed, like the steps and every other field of the form. The editor trims
        /// what it holds, so a saved translation with surrounding whitespace (translator output often ends with a newline) differed from the form
        /// the moment the case opened — the case was «unsaved» for ever: discard restored it and it was still unsaved, and «Lagre» stayed enabled.</summary>
        private static bool SameText(TestCaseTranslation a, TestCaseTranslation b) =>
            Same(a.Title, b.Title) && Same(a.Purpose, b.Purpose) && Same(a.Preconditions, b.Preconditions) && Same(a.ExpectedResult, b.ExpectedResult)
            && SameList(a.Steps, b.Steps) && SameList(a.StepExpected, b.StepExpected);

        private static bool Same(string? a, string? b) => (a ?? "").Trim() == (b ?? "").Trim();

        /// <summary>Step texts compared with a missing entry equal to an empty one (2026-11-26): a stored translation without step texts ([]) and the
        /// editor's empty translated steps ("", "") are the same text. Before, such a case counted as changed the moment it opened.</summary>
        private static bool SameList(IReadOnlyList<string?> a, IReadOnlyList<string?> b)
        {
            for (var i = 0; i < Math.Max(a.Count, b.Count); i++)
                if (((i < a.Count ? a[i] : null) ?? "").Trim() != ((i < b.Count ? b[i] : null) ?? "").Trim()) return false;
            return true;
        }

        public void AddStep() => Steps.Add(new StepRow());

        /// <summary>Planlegg UX v2 (2026-11-26): a new empty step directly below <paramref name="index"/> (at the end when out of range).</summary>
        public int InsertStepAfter(int index)
        {
            var at = index < 0 || index >= Steps.Count ? Steps.Count : index + 1;
            Steps.Insert(at, new StepRow());
            return at;
        }

        /// <summary>A copy of the step (both languages) directly below it; the copy is a new row with its own key.</summary>
        public void DuplicateStep(int index)
        {
            if (index < 0 || index >= Steps.Count) return;
            var s = Steps[index];
            Steps.Insert(index + 1, new StepRow { Action = s.Action, Expected = s.Expected, TranslatedAction = s.TranslatedAction, TranslatedExpected = s.TranslatedExpected });
        }

        public void RemoveStep(int index) { if (index >= 0 && index < Steps.Count) Steps.RemoveAt(index); }

        /// <summary>Moves a step up (-1) or down (+1); a move past either end does nothing.</summary>
        public void MoveStep(int index, int delta)
        {
            var to = index + delta;
            if (index < 0 || index >= Steps.Count || to < 0 || to >= Steps.Count) return;
            (Steps[index], Steps[to]) = (Steps[to], Steps[index]);
        }

        private List<StepRow> Kept => [.. Steps.Where(s => !string.IsNullOrWhiteSpace(s.Action) || !string.IsNullOrWhiteSpace(s.Expected))];

        /// <summary>The human-owned edits after this form: unchanged fields keep the case's existing edit (or none); a value equal to the
        /// generated one means "no edit". Fields the form does not show (test type, risk, template values …) are kept as they are.</summary>
        public TestCaseEdits ToEdits(TestCaseDraft saved)
        {
            var g = saved.Generated;
            var steps = Kept;
            var actions = steps.Select(s => s.Action.Trim()).ToList();
            var expected = steps.Select(s => string.IsNullOrWhiteSpace(s.Expected) ? null : s.Expected.Trim()).ToList();
            var generatedExpected = g.Steps.Select((_, i) => i < g.StepExpected.Count && !string.IsNullOrWhiteSpace(g.StepExpected[i]) ? g.StepExpected[i]!.Trim() : null).ToList();
            var stepsSame = actions.SequenceEqual(g.Steps.Select(s => s.Trim())) && expected.SequenceEqual(generatedExpected);
            return saved.Edits with
            {
                Title = TestPlanSuggestionsPresentation.TextEdit(g.Title, Title),
                Purpose = TestPlanSuggestionsPresentation.TextEdit(g.Purpose, Purpose),
                Preconditions = TestPlanSuggestionsPresentation.TextEdit(g.Preconditions, Preconditions),
                ExpectedResult = TestPlanSuggestionsPresentation.TextEdit(g.ExpectedResult, ExpectedResult),
                Steps = stepsSame ? null : actions,
                StepExpected = stepsSame ? null : expected,
                // The «Trenger ikke testdata» default is not stored as a decision (it follows the source if it later names data).
                TestDataNeed = TestDataNeed == g.TestDataNeed || TestDataNeedIsDefault(saved) && TestDataNeed == DefaultTestDataNeed(saved) ? null : TestDataNeed,
                TestKind = TestKind,
                TestLevel = TestLevel,
                ScenarioType = TestType is { } chosenType && chosenType != TestCaseType.NotClassified && chosenType != LoadedTestType ? CaseTypeSections.RequirementTypeOf(chosenType) : ScenarioType,
                ObservationMethod = Blank(ObservationMethod),
                EnvironmentPrerequisites = Blank(EnvironmentPrerequisites),
                BlockedBy = Blank(BlockedBy),
                TemplateValues = WithTechnical(saved.Edits.TemplateValues, Technical, Evidence),
                TestType = TestType,
                ExecutionMethod = ExecutionMethod,
                Performance = PerformanceOrNull(Performance),
                Roles = Blank(Roles),
                Dependencies = Blank(Dependencies),
                EstimateMinutes = EstimateMinutes is > 0 and <= 1440 ? EstimateMinutes : null,
                TestDataDescription = Blank(TestDataDescription),
                Comments = Blank(Comments),
                // The story's own priority chosen again is no edit (the case keeps following its story); anything else is the case's own.
                Priority = Blank(Priority) is not { } chosen ? null
                    : saved.Edits.Priority is null && string.Equals(chosen, saved.Generated.Story?.Priority, StringComparison.OrdinalIgnoreCase) ? null : chosen,
            };
        }

        /// <summary>The case's template values with its «tech.*» part replaced by the form's (other template values kept; blanks dropped).</summary>
        private static Dictionary<string, string>? WithTechnical(Dictionary<string, string>? existing, Dictionary<string, string> technical, string evidence)
        {
            var merged = (existing ?? []).Where(kv => !kv.Key.StartsWith(TechnicalCaseTemplates.Prefix, StringComparison.Ordinal) && kv.Key != TestCaseFields.EvidenceKey)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            foreach (var (k, v) in technical) if (!string.IsNullOrWhiteSpace(v)) merged[TechnicalCaseTemplates.Prefix + k] = v.Trim();
            if (!string.IsNullOrWhiteSpace(evidence)) merged[TestCaseFields.EvidenceKey] = evidence.Trim();
            return merged.Count > 0 ? merged : null;
        }

        /// <summary>The performance fields with blanks as null; nothing filled in (and no subtype) = no performance details.</summary>
        public static PerformanceCaseDetails? PerformanceOrNull(PerformanceCaseDetails? p)
        {
            if (p is null) return null;
            var trimmed = CaseTypeSections.PerformanceFields.Aggregate(p, (x, f) => f.Set(x, Blank(f.Get(x))));
            return trimmed.Subtype == PerformanceTestSubtype.NotSet && CaseTypeSections.PerformanceFields.All(f => f.Get(trimmed) is null)
                && trimmed.PerformanceReviewReference is null ? null : trimmed;
        }

        private static string TechnicalKey(Dictionary<string, string> t) =>
            string.Join("|", t.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value.Trim()}"));

        /// <summary>Whether the form differs from the saved case (what "unsaved changes" means).</summary>
        public bool IsDirty(TestCaseDraft saved)
        {
            var now = From(saved);
            return !string.Equals(Title.Trim(), now.Title.Trim(), StringComparison.Ordinal)
                || !string.Equals(Purpose.Trim(), now.Purpose.Trim(), StringComparison.Ordinal)
                || !string.Equals(Preconditions.Trim(), now.Preconditions.Trim(), StringComparison.Ordinal)
                || !string.Equals(ExpectedResult.Trim(), now.ExpectedResult.Trim(), StringComparison.Ordinal)
                || TestDataNeed != now.TestDataNeed
                || EstimateMinutes != now.EstimateMinutes
                || !string.Equals(TestDataDescription.Trim(), now.TestDataDescription.Trim(), StringComparison.Ordinal)
                || !string.Equals(Comments.Trim(), now.Comments.Trim(), StringComparison.Ordinal)
                || !string.Equals(Priority.Trim(), now.Priority.Trim(), StringComparison.OrdinalIgnoreCase)
                || TestKind != now.TestKind
                || TestLevel != now.TestLevel
                || ScenarioType != now.ScenarioType
                || !string.Equals(ObservationMethod.Trim(), now.ObservationMethod.Trim(), StringComparison.Ordinal)
                || !string.Equals(Evidence.Trim(), now.Evidence.Trim(), StringComparison.Ordinal)
                || !string.Equals(EnvironmentPrerequisites.Trim(), now.EnvironmentPrerequisites.Trim(), StringComparison.Ordinal)
                || !string.Equals(BlockedBy.Trim(), now.BlockedBy.Trim(), StringComparison.Ordinal)
                || TechnicalKey(Technical) != TechnicalKey(now.Technical)
                || TestType != now.TestType || ExecutionMethod != now.ExecutionMethod
                || !Equals(PerformanceOrNull(Performance), PerformanceOrNull(now.Performance))
                || !string.Equals(Roles.Trim(), now.Roles.Trim(), StringComparison.Ordinal)
                || !string.Equals(Dependencies.Trim(), now.Dependencies.Trim(), StringComparison.Ordinal)
                || !TestDataAssetIds.Order(StringComparer.Ordinal).SequenceEqual(now.TestDataAssetIds.Order(StringComparer.Ordinal))
                || !Kept.Select(s => (s.Action.Trim(), s.Expected.Trim())).SequenceEqual(now.Kept.Select(s => (s.Action.Trim(), s.Expected.Trim())))
                || !ReferenceEquals(ToTranslation(saved), saved.Translation(ScenarioPlanning.Norwegian));
        }
    }

    /// <summary>
    /// 2026-12-07 (user): the plan's own hindrance — the same «Hindring» on at least two of the plan's active cases (a seeded plan gives every case
    /// its plan's). Shown once as a banner over the plan, not as a status on every case. Null when no hindrance is shared.
    /// </summary>
    public static (string Text, int Cases, int Total)? PlanBlocker(TestPlanDraft plan)
    {
        var active = plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)).ToList();
        var top = active.Select(c => c.Edits.BlockedBy?.Trim()).Where(b => !string.IsNullOrEmpty(b))
            .GroupBy(b => b!, StringComparer.Ordinal).OrderByDescending(g => g.Count()).FirstOrDefault();
        return top is { } g && g.Count() >= 2 ? (g.Key, g.Count(), active.Count) : null;
    }

    /// <summary>Whether a case's hindrance is the plan's (said once by the banner).</summary>
    /// <summary>2026-12-09: the first sentence of a blocker (up to the first «. » or «: », at most 160 characters) for a one-line banner.</summary>
    public static string FirstSentence(string text)
    {
        var t = text.Trim();
        var end = t.IndexOf(". ", StringComparison.Ordinal);
        var first = end > 0 ? t[..(end + 1)] : t;
        return first.Length <= 160 ? first : first[..157].TrimEnd() + " …";
    }

    public static bool IsPlanBlocker(TestPlanDraft? plan, string? blockedBy) =>
        plan is not null && !string.IsNullOrWhiteSpace(blockedBy) && PlanBlocker(plan) is { } p && string.Equals(p.Text, blockedBy.Trim(), StringComparison.Ordinal);

    /// <summary>
    /// 2026-12-07 (user): what a NEW case starts with — the plan's common Testtype, Utførelse, Verktøy and Miljø (each when at least 60 % of the
    /// plan's active cases share it). Nothing is chosen when the plan has no common value. Labels say what was filled in.
    /// </summary>
    public static IReadOnlyList<string> ApplyPlanDefaults(TestPlanDraft plan, CaseForm form)
    {
        var active = plan.Cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)).ToList();
        var filled = new List<string>();
        if (active.Count == 0) return filled;
        T? Common<T>(IEnumerable<T?> values) where T : class
        {
            var top = values.Where(v => v is not null).GroupBy(v => v!).OrderByDescending(g => g.Count()).FirstOrDefault();
            return top is { } g && g.Count() * 10 >= active.Count * 6 ? g.Key : null;
        }
        if (form.TestType is null && Common(active.Select(c => c.Edits.TestType is { } t and not TestCaseType.NotClassified ? t.ToString() : null)) is { } type
            && Enum.TryParse<TestCaseType>(type, out var tt)) { form.TestType = tt; filled.Add("testtype " + CaseTypeSections.Label(tt)); }
        if (form.ExecutionMethod is null && Common(active.Select(c => c.Edits.ExecutionMethod is { } m and not TestExecutionMethod.NotDecided ? m.ToString() : null)) is { } method
            && Enum.TryParse<TestExecutionMethod>(method, out var em)) { form.ExecutionMethod = em; filled.Add("utførelse " + CaseTypeSections.MethodLabel(em).ToLowerInvariant()); }
        foreach (var (key, label) in new[] { (CaseTools.Key, "verktøy"), ("environment", "miljø") })
            if (string.IsNullOrWhiteSpace(form.Technical.GetValueOrDefault(key))
                && Common(active.Select(c => c.Edits.TemplateValues?.GetValueOrDefault(TechnicalCaseTemplates.Prefix + key) is { Length: > 0 } v ? v : null)) is { } value)
            { form.Technical[key] = value; filled.Add($"{label} {value}"); }
        return filled;
    }

    /// <summary>The save request with one case's form applied (all other cases sent as stored).</summary>
    public static SaveTestPlanDraftRequest SaveWith(TestPlanDraft plan, CaseForm form)
    {
        var changed = TestPlanSuggestionsPresentation.WithCase(plan, form.CaseId, c =>
        {
            var next = c with
            {
                Edits = form.ToEdits(c),
                TestData = [.. form.TestDataAssetIds.Distinct(StringComparer.Ordinal).Select(id => c.TestData.FirstOrDefault(d => d.AssetId == id) ?? new TestCaseDataLink { AssetId = id, Alias = id })],
            };
            return form.ToTranslation(c) is { } t && !ReferenceEquals(t, c.Translation(ScenarioPlanning.Norwegian)) ? next.WithTranslation(ScenarioPlanning.Norwegian, t) : next;
        });
        return TestPlanSuggestionsPresentation.ToSaveRequest(changed);
    }
}

/// <summary>Plan-level labels for Planlegg og klargjør and the saved-plan list.</summary>
public static partial class PlanPreparePresentation
{
    /// <summary>A Test Data asset as the picker shows it: its name, whether it is approved, and the environment it is recorded for — what the catalogue
    /// knows, nothing more (an asset in the catalogue is not proof the data exists in QA).</summary>
    public static string TestDataOptionLabel(TestDataOption o) =>
        $"{o.Alias}{(o.Label is { Length: > 0 } l ? $" — {l}" : "")} · {(string.Equals(o.Approval, "Approved", StringComparison.OrdinalIgnoreCase) ? "godkjent" : "ikke godkjent")}"
        + (o.Environment is { Length: > 0 } env ? $" · miljø: {env}" : " · miljø ikke oppgitt");

    public sealed record HistoryEntry(DateTimeOffset At, string By, string What);

    /// <summary>A case's edit and review history in the tester's words, newest first (field names translated; anything else shown as recorded).</summary>
    public static IReadOnlyList<HistoryEntry> CaseHistory(TestCaseDraft c) =>
        c.EditHistory.Select(e => new HistoryEntry(e.At, e.Editor, "Endret: " + string.Join(", ", e.Fields.Select(FieldLabel))))
            .Concat(c.ReviewHistory.Select(r => new HistoryEntry(r.At, r.Reviewer, $"Vurdering: {ReviewLabel(r.State)}{(string.IsNullOrWhiteSpace(r.Rationale) ? "" : $" — {r.Rationale}")}")))
            .OrderByDescending(h => h.At).ToList();

    public static string FieldLabel(string field) => field switch
    {
        "Title" => "tittel", "Purpose" => "formål", "Preconditions" => "forutsetninger", "Steps" => "teststeg", "Step results" => "forventet per steg",
        "Expected result" => "forventet resultat", "Observation method" => "slik ser du resultatet", "Environment" => "tilgang og miljø", "Test type" => "type",
        "Execution method" => "gjennomføringsmåte", "Manual or technical" => "testtype (manuell/teknisk)", "Test Data need" => "testdatabehov", "Blocked by" => "hindring",
        "Priority" => "prioritet", "Roles" => "roller", "Dependencies" => "avhengigheter", "Template values" => "malverdier", "Performance" => "ytelse",
        _ when field.StartsWith("Test type: ", StringComparison.Ordinal) => "testtype satt til " + (field.EndsWith("Technical", StringComparison.Ordinal) ? "teknisk" : "manuell"),
        _ => field,
    };

    /// <summary>2026-12-02: the list label of a case whose title IS its scenario's (the scenario title is not repeated): its test type in Norwegian,
    /// numbered when the scenario has more than one («Ende-til-ende-test», «Funksjonell test 2») — never the same «Testtilfellet» on every row.</summary>
    public static string SameTitleCaseLabel(TestCaseDraft c, IReadOnlyList<TestCaseDraft> siblings)
    {
        var label = c.EffectiveType switch
        {
            TestCaseType.Functional => "Funksjonell test",
            TestCaseType.Integration => "Integrasjonstest",
            TestCaseType.EndToEnd => "Ende-til-ende-test",
            TestCaseType.Performance => "Ytelsestest",
            TestCaseType.Security => "Sikkerhetstest",
            TestCaseType.ApiContract => "API-/kontraktstest",
            TestCaseType.Accessibility => "UU-test",
            TestCaseType.Privacy => "Personverntest",
            _ => "Testtilfelle",
        };
        return siblings.Count > 1 ? $"{label} {siblings.ToList().IndexOf(c) + 1}" : label;
    }

    public static string CaseKindLabel(ScenarioTestKind? kind) => kind switch
    {
        ScenarioTestKind.Manual => "Manuell",
        ScenarioTestKind.Technical => "Teknisk",
        ScenarioTestKind.Both => "Begge",
        _ => "Ikke angitt",
    };

    /// <summary>
    /// What the scenario suggests for a case's type (2026-11-25), never a decision for the case: a reviewer's Manuell/Teknisk decision from Finn og
    /// forstå (<see cref="Reviewed"/>; may be preselected), else the scenario's execution suitability as Finn og forstå shows it (labels only; nothing
    /// is preselected, so «Manuell + teknisk» leaves both open). Null for a case written without a scenario.
    /// </summary>
    public sealed record KindSuggestion(ScenarioTestKind? Reviewed, string? ReviewedBy, IReadOnlyList<string> Approaches);

    public static KindSuggestion? SuggestKind(TestCaseDraft? scenarioCase, ScenarioTestKindDecision? decision)
    {
        if (scenarioCase is null && decision is null) return null;
        var approaches = scenarioCase is null ? [] : TestDesignAdvisor.Suitability(TestDesignAdvisor.FactsOf(scenarioCase)).Approaches
            .Select(a => TestDesignAdvisor.ApproachLabel(a.Approach)).Distinct().Take(3).ToList();
        return new KindSuggestion(decision?.Kind, decision?.By, approaches);
    }

    /// <summary>
    /// 2026-12-02 (classification prefill): what the SOURCE supports for a case's Testtype, Testnivå and Scenariotype — each with where it comes
    /// from, or null with the reason it is left open. Shown as «Forslag» next to an unset field and applied only when the tester chooses it
    /// («Bruk forslagene»); a value the tester set is never replaced. Never guessed:
    /// <list type="bullet">
    /// <item>Testtype: a reviewer's Manuell/Teknisk decision, else the shared test-work classification (<see cref="TestWorkClassifier"/>, the same
    /// rule as the E2E figures). «Begge»/hybrid and «needs classification» propose nothing: a case is one or the other, the tester decides.
    /// Integration or E2E alone never implies Teknisk, and a missing automated test never implies Manuell.</item>
    /// <item>Testnivå: the candidate type the discovery states (<see cref="TestLevelClassifier.Of"/>); «Uavklart» proposes nothing.</item>
    /// <item>Scenariotype: <see cref="ScenarioTypeClassifier.Classify"/> when its basis is not Unresolved.</item>
    /// </list>
    /// </summary>
    public sealed record ClassificationSuggestion(ScenarioTestKind? Kind, string KindBasis, ScenarioTestLevel? Level, string LevelBasis,
        ScenarioRequirementType? Type, string TypeBasis)
    {
        public bool Any => Kind is not null || Level is not null || Type is not null;
    }

    // ── Source passages (2026-12-06) ──────────────────────────────────────────────────────────────────────────

    /// <summary>A passage's state for tests and styling: changed, gone, current, new (no baseline yet) or not compared.</summary>
    public static string PassageState(CaseDocumentLink l) =>
        !l.Compared ? "not-compared" : l.Changed ? "changed" : l.Gone ? "gone" : !l.Found ? "missing" : l.BaselineFingerprint is null ? "new" : "current";

    public static string PassageStateText(CaseDocumentLink l) => PassageState(l) switch
    {
        "not-compared" => "Ikke sammenlignet — importer kildene på nytt",
        "changed" => "Endret i kilden — må gjennomgås",
        "gone" => "Fjernet fra kilden — må gjennomgås",
        "missing" => "Finnes ikke i gjeldende kilde",
        "new" => "Følges fra neste lagring",
        _ => "Uendret",
    };

    public static string PassageTone(CaseDocumentLink l) => PassageState(l) switch
    {
        "changed" or "gone" or "missing" => "warn",
        "current" => "ok",
        _ => "muted",
    };

    /// <summary>The basis of the default for a manual case (2026-12-08, user: «all Manual tests … Funksjonell and Ende til ende»).</summary>
    public const string ManualDefaultBasis = "standard for manuelle tester: en person tester funksjonen ende til ende gjennom brukergrensesnittet";

    /// <param name="chosenKind">The case's own Testform when the tester has chosen one (it beats the suggested kind).</param>
    /// <remarks>2026-12-08 (user): a manual case is suggested «Funksjonell» and «Ende til ende» unless the source says otherwise — a quality the
    /// scenario names (Ikke-funksjonell, Blandet) keeps its classifier suggestion and reason, and an integration boundary the discovery states is
    /// kept. Only a suggestion, shown like the Miljø suggestion and applied with «Bruk»; nothing is stored until «Lagre».</remarks>
    public static ClassificationSuggestion SuggestClassification(DiscoveredScenario? scenario, TestCaseDraft c, ScenarioTestKindDecision? decision,
        ScenarioTestKind? chosenKind = null)
    {
        ScenarioTestKind? kind = null; string kindBasis;
        if (decision?.Kind is ScenarioTestKind.Manual or ScenarioTestKind.Technical)
        { kind = decision.Kind; kindBasis = $"vurdert i Finn og forstå{(decision.By is { Length: > 0 } by ? $" ({by})" : "")}"; }
        else if (scenario is null) kindBasis = "scenarioet er ikke i gjeldende scenarioer";
        else
        {
            var work = TestWorkClassifier.Classify(scenario, decision?.Kind);
            kind = work.Category switch
            {
                TestWorkCategory.ManualBusiness or TestWorkCategory.ManualE2E => ScenarioTestKind.Manual,
                TestWorkCategory.Hybrid or TestWorkCategory.NeedsClassification => null,
                _ => ScenarioTestKind.Technical,
            };
            kindBasis = work.Category switch
            {
                TestWorkCategory.Hybrid => "scenarioet passer både for manuell og teknisk test — velg for testtilfellet",
                TestWorkCategory.NeedsClassification => "kilden sier ikke nok til å foreslå testtype",
                _ => $"kilden klassifiserer scenarioet som «{TestWorkClassifier.Label(work.Category)}»",
            };
        }
        var level = TestLevelClassifier.Of(c.Generated.CandidateType ?? scenario?.Type);
        var type = scenario is null ? null : ScenarioTypeClassifier.Classify(scenario);
        ScenarioTestLevel? lv = level.Level == ScenarioTestLevel.Unclassified ? null : level.Level;
        var lvBasis = level.Explanation;
        ScenarioRequirementType? ty = type is null || type.Basis == ScenarioTypeBasis.Unresolved ? null : type.Type;
        var tyBasis = type?.Explanation ?? "scenarioet er ikke i gjeldende scenarioer";
        if ((chosenKind ?? kind) is ScenarioTestKind.Manual)
        {
            if (lv is null or ScenarioTestLevel.Component) { lv = ScenarioTestLevel.EndToEnd; lvBasis = ManualDefaultBasis; }
            if (ty is null or ScenarioRequirementType.Unclassified) { ty = ScenarioRequirementType.Functional; tyBasis = ManualDefaultBasis; }
        }
        return new(kind, kindBasis, lv, lvBasis, ty, tyBasis);
    }

    public static string SuggestionText(KindSuggestion? s) => s switch
    {
        { Reviewed: ScenarioTestKind.Both } => $"Scenarioet er vurdert som både manuelt og teknisk i Finn og forstå{(s.ReviewedBy is { Length: > 0 } both ? $" ({both})" : "")}. Velg testtype for dette testtilfellet.",
        { Reviewed: { } k } => $"Scenarioet er vurdert som {CaseKindLabel(k).ToLowerInvariant()} i Finn og forstå{(s.ReviewedBy is { Length: > 0 } by ? $" ({by})" : "")}. Et forslag — du velger for testtilfellet.",
        { Approaches.Count: > 0 } => $"Anbefalt for scenarioet: {string.Join(" · ", s.Approaches)}. Velg testtype for testtilfellet.",
        _ => "Velg testtype for testtilfellet.",
    };

    /// <summary>The translation's state in the tester's words, or null when the case has none.</summary>
    public static (string Text, string Tone)? TranslationStatus(TestCaseDraft c)
    {
        if (ScenarioPlanning.OriginalIsNorwegian(c)) return ("Skrevet på norsk", "ok");
        if (c.Translation(ScenarioPlanning.Norwegian) is not { } nb) return null;
        if (ScenarioPlanning.StateOf(c) == TranslationState.SourceChanged) return ("Må gjennomgås — originalen er endret etter oversettelsen", "warn");
        return nb.Origin switch
        {
            TranslationOrigin.Machine => ("Maskinoversatt — ikke gjennomgått", "info"),
            TranslationOrigin.MachineEdited => ("Maskinoversatt og redigert", "ok"),
            _ => ("Skrevet av en person", "ok"),
        };
    }

    /// <summary>Whether the plan has text with no Norwegian translation yet: a case (not superseded) or one of its user stories.</summary>
    public static bool MissingTranslation(TestPlanDraft plan)
    {
        var stories = (plan.StoryTranslations ?? []).Where(t => t.Language == ScenarioPlanning.Norwegian).Select(t => t.StoryKey).ToHashSet(StringComparer.Ordinal);
        var cases = plan.Cases.Where(c => c.Review != TestCaseReviewState.Superseded).ToList();
        // 2026-12-03: a case or user story written in Norwegian needs no Norwegian translation.
        return cases.Any(c => c.Translation(ScenarioPlanning.Norwegian) is null && !ScenarioPlanning.OriginalIsNorwegian(c))
            || cases.Select(c => c.Generated.Story).OfType<BirkNext.TestCoverage.CoverageUserStory>().DistinctBy(s => s.Key)
                .Any(s => !stories.Contains(s.Key) && !NorwegianText.Looks(string.Join("\n", new[] { s.Title, s.Description }.Where(t => !string.IsNullOrWhiteSpace(t)))));
    }

    /// <summary>The server refused a change because the plan moved on (someone saved in between).</summary>
    public static bool IsStale(string? error) => error is not null
        && (error.Contains("changed by someone else", StringComparison.OrdinalIgnoreCase) || error.Contains("is at revision", StringComparison.OrdinalIgnoreCase));

    /// <summary>A server message in the tester's words (stale saves and archived plans are the common ones).</summary>
    public static string Friendly(string? error, string fallback) => error switch
    {
        null or "" => fallback,
        var e when e.Contains("changed by someone else", StringComparison.OrdinalIgnoreCase) || e.Contains("is at revision", StringComparison.OrdinalIgnoreCase)
            => "Planen er endret et annet sted siden du åpnet den. Endringene dine er ikke lagret; last siden på nytt og gjør dem igjen.",
        var e => e,
    };

    public static string LifecycleLabel(TestPlanLifecycle state) => state switch { TestPlanLifecycle.Archived => "Arkivert", TestPlanLifecycle.Deleted => "Slettet", _ => "Aktiv" };
}

/// <summary>Plan facts and the expected-result basis (never "verified" unless a person decided it).</summary>
public static partial class PlanPreparePresentation
{
    /// <summary>Distinct scenarios the plan's cases belong to (hand-written cases without a scenario are not counted).</summary>
    /// <summary>The plan's scenario occurrences (FUN-015, 2026-11-27): the same shared definition as Testplaner and Testgjennomføring, so a
    /// scenario planned without a test case counts and a scenario with two cases counts once.</summary>
    public static int ScenarioCount(TestPlanDraft plan) => PlanOccurrences.Of(plan).Count;

    /// <summary>Why the expected result is what it is: the source that states it, and whether a person confirmed it.</summary>
    public static string ExpectedBasisText(TestCaseDraft c)
    {
        if (c.ConflictResolution is { } resolved) return $"Avklart av {resolved.ResolvedBy} {resolved.ResolvedAt.ToLocalTime():yyyy-MM-dd}: {resolved.Rationale}";
        if (c.HasUnresolvedConflict) return "Kildene er uenige — avklar konflikten.";
        if (c.Edits.ExpectedResult is not null) return "Skrevet av testeren" + (c.Review == TestCaseReviewState.Accepted ? " og godkjent." : "; bekreftes når testtilfellet godkjennes.");
        var confirmed = c.Review == TestCaseReviewState.Accepted ? " Bekreftet ved godkjenning." : " Bekreftes når testtilfellet godkjennes.";
        return c.Generated.ExpectedBasis switch
        {
            ExpectedResultBasis.Specification => "Står i spesifikasjonen (akseptansekriterium eller krav)." + confirmed,
            ExpectedResultBasis.Contract => "Dokumentert i API-kontrakten." + confirmed,
            ExpectedResultBasis.ReviewedGuide => "Står i en gjennomgått systembeskrivelse (Systemforståelse)." + confirmed,
            ExpectedResultBasis.UnreviewedGuide => "Fra en systembeskrivelse som ikke er gjennomgått — må bekreftes.",
            ExpectedResultBasis.ReviewerClarified => "Avklart av en gjennomganger.",
            ExpectedResultBasis.SourceDerived => "Foreslått fra kildekoden. Implementasjonen er ingen fasit — bekreft eller avklar.",
            ExpectedResultBasis.NeedsClarification => "Kilden er uklar om forventet resultat.",
            _ => "Ikke oppgitt i kilden — skriv forventet resultat selv eller avklar.",
        };
    }
}
