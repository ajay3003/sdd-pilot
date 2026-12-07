using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// The scenario-first browser of Manual Testing → Discover &amp; understand (2026-11-23). Pure: it reads the stored discovery result and the saved
/// plans, never changes either, and never invents a story id, a requirement link, a status or a count.
/// <list type="bullet">
/// <item><b>Relevance</b> reuses the deterministic ownership rule (<see cref="ScenarioOwnership"/>): manual-testing scenarios are shown by default;
/// technical ones (API operations, page checks, contract authorization checks) are one filter away. Business integration journeys, authorization
/// checks a requirement names, scenarios with a source conflict and anything the rule cannot classify are never hidden.</item>
/// <item><b>Titles</b> put the real user story id first when the source has one, and drop a redundant "A user …" introduction only in the narrow
/// cases where that is grammatically safe. The original title stays in the details; identities are untouched.</item>
/// <item><b>Status</b> uses existing semantics: suggested, prepared (a saved case exists), approved, needs clarification, source changed, removed.</item>
/// </list>
/// </summary>
public static partial class ScenarioBrowserPresentation
{
    public const int PageSize = 40;

    /// <summary>Manual (shown by default) or Technical (behind "Vis tekniske scenarioer").</summary>
    /// <summary>Manual or technical; <see cref="Both"/> only from a reviewer's «Begge» decision (never suggested automatically).</summary>
    public enum Relevance { Manual, Technical, Both }

    public static Relevance RelevanceOf(DiscoveredScenario c, ScenarioOwnershipInfo o)
    {
        if (c.Conflicts.Count > 0) return Relevance.Manual;            // contradicting sources need a person
        // A scenario under a user story about the code base, or about the code base itself (shared rule; uncertain text is never technical).
        if (ManualTestingRelevance.StoryReason(c.Story) is not null || ManualTestingRelevance.TechnicalReason(c.Title, c.Purpose, c.ExpectedBehaviour) is not null)
            return Relevance.Technical;
        if (o.ManualRelevant || o.NeedsReview) return Relevance.Manual; // uncertain is never hidden
        if (o.Purpose == ScenarioPurpose.IntegrationFunctional) return Relevance.Manual; // business integration flows
        if (o.Purpose == ScenarioPurpose.SecurityTechnical && c.RequirementIds.Count > 0) return Relevance.Manual; // functional authorization a requirement names
        return Relevance.Technical;
    }

    // ── Titles ──────────────────────────────────────────────────────────────────────────────────────────────

    [GeneratedRegex(@"^(?:A|An|The)\s+(?:user|system|tester|caseworker|citizen|reporter)\s+(?<verb>[a-z]{3,}s)\s+(?<rest>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex EnglishSubject();

    [GeneratedRegex(@"^(?:En|Ei|Et|Den|Brukeren|Saksbehandleren|Innbyggeren)\s*(?:bruker|saksbehandler|innbygger)?\s+(?<verb>[a-zæøå]{3,}er)\s+(?<rest>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex NorwegianSubject();

    [GeneratedRegex(@"^(?:a|an|the|en|ei|et)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingArticle();

    /// <summary>
    /// A concise title: "US6 — Submit valid attendance report" from "A user submits a valid attendance report" under the source's user story US6.
    /// Only a subject in the short list followed by a third-person (English "-s") or present-tense (Norwegian "-er") verb is dropped; anything
    /// else is kept as written. The story id is the one the specification authored (never derived from an ordinal).
    /// </summary>
    public static string DisplayTitle(DiscoveredScenario c)
    {
        var title = Concise(c.Title.Trim());
        return c.Story?.StoryId is { Length: > 0 } story ? $"{story} — {title}" : title;
    }

    public static string Concise(string title)
    {
        if (EnglishSubject().Match(title) is { Success: true } en && BaseForm(en.Groups["verb"].Value) is { } verb)
            return Capital(verb) + " " + LeadingArticle().Replace(en.Groups["rest"].Value, "");
        if (NorwegianSubject().Match(title) is { Success: true } nb && nb.Groups["verb"].Value.Length >= 5)
            return Capital(nb.Groups["verb"].Value[..^2]) + " " + LeadingArticle().Replace(nb.Groups["rest"].Value, "");
        return title;
    }

    /// <summary>The base form of a regular English third-person verb ("submits" → "submit", "passes" → "pass"); null when it is not safely regular
    /// ("applies", "goes", "focus", "is"), so the title is then kept as written.</summary>
    private static string? BaseForm(string verb) =>
        verb.EndsWith("ies", StringComparison.Ordinal) || verb.EndsWith("oes", StringComparison.Ordinal) ? null
        : new[] { "sses", "shes", "ches", "xes", "zes" }.Any(e => verb.EndsWith(e, StringComparison.Ordinal)) ? verb[..^2]
        : verb.EndsWith("ss", StringComparison.Ordinal) || verb.EndsWith("us", StringComparison.Ordinal) || verb.EndsWith("is", StringComparison.Ordinal) ? null
        : verb[..^1];

    private static string Capital(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    // ── Status ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Saved test cases of one scenario across the project's plans (by candidate id or the scenario's source identity).</summary>
    public sealed record Prepared(int Cases, int Approved, bool SourceChanged, bool Removed, bool Conflict);

    public static Dictionary<string, Prepared> PreparedCases(IEnumerable<DiscoveredScenario> candidates, IEnumerable<TestPlanDraft> plans)
    {
        var all = plans.SelectMany(p => p.Cases).Where(c => c.Review is not (TestCaseReviewState.Excluded)).ToList();
        var result = new Dictionary<string, Prepared>(StringComparer.Ordinal);
        foreach (var c in candidates)
        {
            var mine = all.Where(x => x.ParentScenario == c.CandidateId
                || x.Source.Kind == ScenarioSourceKind.ProjectDiscovery && c.SourceIdentity.Length > 0 && x.Generated.SourceIdentity == c.SourceIdentity).ToList();
            if (mine.Count == 0) continue;
            result[c.CandidateId] = new(mine.Count(x => x.Review != TestCaseReviewState.Superseded), mine.Count(x => x.Review == TestCaseReviewState.Accepted),
                mine.Any(x => x.SourceState == CaseSourceState.Changed), mine.All(x => x.Review == TestCaseReviewState.Superseded || x.SourceState == CaseSourceState.Removed),
                mine.Any(x => x.HasUnresolvedConflict));
        }
        return result;
    }

    public sealed record Status(string Key, string Text, string Tone);

    public static readonly IReadOnlyList<(string Key, string Label)> Statuses =
    [
        ("suggested", "Foreslått"), ("prepared", "Under arbeid"), ("approved", "Godkjent"), ("clarify", "Mangler grunnlag"), ("changed", "Kildegrunnlag endret"),
    ];

    public static Status StatusOf(DiscoveredScenario c, Prepared? prepared)
    {
        if (c.Conflicts.Count > 0 || prepared?.Conflict == true) return new("clarify", "Mangler grunnlag", "bad");
        if (prepared?.SourceChanged == true) return new("changed", "Kildegrunnlag endret", "warn");
        if (c.NeedsClarification || c.Gaps.Any(g => g.Kind == EvidenceGapKind.BusinessExpectationUnclear)) return new("clarify", "Mangler grunnlag", "warn");
        if (prepared is { Approved: > 0 } p && p.Approved >= p.Cases) return new("approved", "Godkjent", "ok");
        if (prepared is { Cases: > 0 }) return new("prepared", "Under arbeid", "info");
        return new("suggested", "Foreslått", "muted");
    }

    // ── Collection ──────────────────────────────────────────────────────────────────────────────────────────

    public sealed record Item(DiscoveredScenario Candidate, ScenarioOwnershipInfo Owner, Relevance Relevance, string Title, string Area, Status Status, Prepared? Prepared,
        ScenarioWorkItem? Work = null)
    {
        private ExecutionSuitability? _suitability;
        /// <summary>How the scenario can be executed (computed once per item, from its own text; a recommendation, not a label).</summary>
        public ExecutionSuitability Suitability => _suitability ??= TestDesignAdvisor.Suitability(TestDesignAdvisor.FactsOf(Candidate));
        public string Id => Candidate.CandidateId;
        public string TypeLabel => ScenarioCandidateTypes.Label(Candidate.Type);
        public bool In(ScenarioWorkQueue queue) => Work?.Queues.Contains(queue) == true;
        /// <summary>The automatic suggestion when a reviewer chose the kind (2026-11-25); null = <see cref="Relevance"/> is the suggestion.</summary>
        public Relevance? AutomaticRelevance { get; init; }
        /// <summary>«Hva er allerede kontrollert?» for the list and its filter (set by the page; null = not computed).</summary>
        public TechnicalCoveragePresentation.State? Tech { get; init; }
        public bool KindDecided => AutomaticRelevance is not null;
        /// <summary>The acceptance scenario's type (2026-11-26, the shared classifier with reviewers' decisions); null when the item is not an
        /// acceptance scenario of the specification (a requirement without one, or a proposal from contracts or code).</summary>
        public ScenarioTypeResult? TypeResult { get; init; }
        /// <summary>The task status of the scenario's user story (from the shared status engine); null when not loaded or the scenario has no story.</summary>
        public UserStoryTaskStatus? StoryStatus { get; init; }
        /// <summary>The type group the scenario belongs to: its type, «Krav uten akseptansescenario» or «Andre forslag».</summary>
        public string TypeKey => TypeResult?.Type.ToString() ?? (IsRequirementOnly(Candidate) ? RequirementGroup : OtherGroup);
        /// <summary>The test level the evidence states (2026-11-26; its own dimension, never the type or the method).</summary>
        public TestLevelResult Level => TestLevelClassifier.Of(Candidate.Type);
        public Relevance Suggested => AutomaticRelevance ?? Relevance;
        /// <summary>2026-12-04: why the automatic suggestion is what it is, from the project's classification settings (null = not computed).</summary>
        public ClassificationResult? Classification { get; init; }
    }

    public static Relevance RelevanceOf(ScenarioTestKind kind) => kind switch { ScenarioTestKind.Technical => Relevance.Technical, ScenarioTestKind.Both => Relevance.Both, _ => Relevance.Manual };

    /// <summary>
    /// 2026-12-04 (System Settings → Test Planning → Scenario classification): the automatic suggestion of every item by the project's settings —
    /// the rules when they are on, exactly the earlier suggestion when they are off. Null settings (a host without them) leave the items as they
    /// are. Idempotent; a reviewer's choice is applied after this (<see cref="WithTestKinds"/>), so it always wins.
    /// </summary>
    public static List<Item> WithClassification(IReadOnlyList<Item> items, ScenarioClassificationSettings? settings) =>
        settings is null ? [.. items] : [.. items.Select(i =>
        {
            var r = ClassifyOnce(i.Candidate, settings);
            return i with { Relevance = RelevanceOf(r.Kind), AutomaticRelevance = null, Classification = r };
        })];

    /// <summary>The classification of a scenario object under one settings object, computed once: the page classifies the whole population when
    /// it builds the list and again on every refresh (<see cref="Enrich"/>), with the same scenarios and settings (2026-12-07). New settings (a
    /// saved change is a new object) classify again.</summary>
    private static ClassificationResult ClassifyOnce(DiscoveredScenario c, ScenarioClassificationSettings settings)
    {
        if (Classified.TryGetValue(c, out var known) && ReferenceEquals(known.Settings, settings)) return known.Result;
        var r = ScenarioClassification.Classify(c, settings);
        Classified.AddOrUpdate(c, new(settings, r));
        return r;
    }

    private sealed record KnownClassification(ScenarioClassificationSettings Settings, ClassificationResult Result);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DiscoveredScenario, KnownClassification> Classified = new();

    /// <summary>
    /// Applies reviewers' manual/technical decisions (2026-11-25): <paramref name="decided"/> maps a scenario id to the chosen kind for the scenarios
    /// of <paramref name="specificationPath"/>. Idempotent: an item keeps its automatic suggestion beside the decision, and an item without a decision
    /// (or outside the specification) shows the suggestion. Takes plain values, never grouping state: grouping stays navigation only.
    /// </summary>
    /// <param name="byIdentity">V4 round 5: the decisions per stable source identity (<see cref="StoryGroupingEngine.TestKindDecisionsByIdentity"/>).
    /// A scenario's decision is found by its identity first — its candidate id differs between discoveries of different selections — and by its
    /// candidate id only for decisions without an identity.</param>
    /// <param name="project">2026-12-07: the project's choices per source identity (<see cref="Enrichment.ProjectKindDecisions"/>), for every scenario
    /// the open specification's own choices do not cover.</param>
    public static List<Item> WithTestKinds(IReadOnlyList<Item> items, IReadOnlyDictionary<string, ScenarioTestKind> decided, string? specificationPath,
        IReadOnlyDictionary<string, ScenarioTestKind?>? byIdentity = null, IReadOnlyDictionary<string, ScenarioTestKind>? project = null) =>
        [.. items.Select(i =>
        {
            var auto = i.Suggested;
            var inScope = specificationPath is not null && i.Candidate.Story?.SpecificationPath is { } p && BirkNext.Specifications.SpecificationCatalogRules.SamePath(p, specificationPath);
            ScenarioTestKind? k = null;
            if (inScope && byIdentity is not null && i.Candidate.SourceIdentity is { Length: > 0 } sid && byIdentity.TryGetValue(sid, out var byId)) k = byId; // null = back to the suggestion
            else if (inScope && decided.TryGetValue(i.Id, out var byCandidate)) k = byCandidate;
            // Not decided in the open specification's own document (or another specification): the project's choice, as the boards apply it.
            else if (project is { Count: > 0 } && i.Candidate.SourceIdentity is { Length: > 0 } pid && project.TryGetValue(pid, out var byProject)) k = byProject;
            return k is not null
                ? i with { Relevance = k switch { ScenarioTestKind.Technical => Relevance.Technical, ScenarioTestKind.Both => Relevance.Both, _ => Relevance.Manual }, AutomaticRelevance = auto }
                : i with { Relevance = auto, AutomaticRelevance = null };
        })];

    /// <summary>Why the automatic suggestion is what it is, in the tester's words.</summary>
    public static string SuggestionReason(Item i)
    {
        if (i.Classification is { } classified) return classified.Reason;
        if (i.Candidate.Conflicts.Count > 0) return "Kildene er uenige, så en person må se på det.";
        if (ManualTestingRelevance.StoryReason(i.Candidate.Story) is { } story) return $"Brukerhistorien: {story}.";
        if (ManualTestingRelevance.TechnicalReason(i.Candidate.Title, i.Candidate.Purpose, i.Candidate.ExpectedBehaviour) is { } text) return text + ".";
        return i.Suggested == Relevance.Manual ? "Atferd en tester kan observere." : "Teknisk kontrakt eller ikke-funksjonell kontroll.";
    }

    public static string KindLabel(Relevance r) => r switch { Relevance.Technical => "Teknisk", Relevance.Both => "Begge", _ => "Manuell" };

    /// <summary>The stored decision value for a relevance (the scenario control's options).</summary>
    public static ScenarioTestKind KindOf(Relevance r) => r switch { Relevance.Technical => ScenarioTestKind.Technical, Relevance.Both => ScenarioTestKind.Both, _ => ScenarioTestKind.Manual };

    /// <summary>The three test-kind views (2026-11-25): only manual (default), only technical, or both.</summary>
    public enum KindView { Manual, Technical, All }

    public static KindView ViewOf(Filter f) => f.OnlyTechnical ? KindView.Technical : f.Technical || f.All ? KindView.All : KindView.Manual;

    public static Filter WithView(Filter f, KindView v) => v switch
    {
        KindView.Technical => f with { Technical = true, OnlyTechnical = true, All = false },
        KindView.All => f with { Technical = true, OnlyTechnical = false, All = false },
        _ => f with { Technical = false, OnlyTechnical = false, All = false },
    };

    /// <summary>
    /// The collection from the server's work queues (<see cref="ScenarioWorkQueueView"/>): one dictionary lookup per scenario, no client-side join
    /// over plans and cases. Saved-case counts come from the queue view's coverage (every plan of the application, cases matched by identity).
    /// </summary>
    public static List<Item> Items(IReadOnlyList<DiscoveredScenario> candidates, IReadOnlyDictionary<string, ScenarioWorkItem> work)
    {
        var prepared = new Dictionary<string, Prepared>(StringComparer.Ordinal);
        foreach (var (id, w) in work)
            if (w.Coverage is { } k && (k.Current > 0 || k.SourceChanged > 0 || k.Conflicts > 0))
                prepared[id] = new Prepared(k.Current, k.Approved, k.SourceChanged > 0, false, k.Conflicts > 0);
        return [.. Items(candidates, prepared).Select(i => work.TryGetValue(i.Id, out var w) ? i with { Work = w } : i)];
    }

    // ── Work queues ─────────────────────────────────────────────────────────────────────────────────────────────

    public static readonly IReadOnlyList<(ScenarioWorkQueue? Queue, string Label)> Queues =
    [
        (ScenarioWorkQueue.Recommended, "Anbefalt å forberede"), (ScenarioWorkQueue.NeedsClarification, "Mangler grunnlag"),
        (ScenarioWorkQueue.Prepared, "Allerede forberedt"), (ScenarioWorkQueue.SourceChanged, "Kildegrunnlag endret"), (null, "Alle scenarioer"),
    ];

    public static string QueueLabel(ScenarioWorkQueue? queue) => Queues.First(q => q.Queue == queue).Label;

    /// <summary>How many scenarios each queue holds under the other filters (search, area, type, status, story, requirement, technical content), and
    /// how many those filters show in all — one pass, computed when a filter changes (never per render).</summary>
    public static (Dictionary<ScenarioWorkQueue, int> Queues, int All) QueueCounts(IReadOnlyList<Item> items, Filter f)
    {
        var shown = Apply(items, f with { Queue = null }).Shown;
        var counts = Enum.GetValues<ScenarioWorkQueue>().ToDictionary(q => q, _ => 0);
        foreach (var i in shown)
            foreach (var q in i.Work?.Queues ?? [])
                counts[q]++;
        return (counts, shown.Count);
    }

    public static List<Item> Items(IReadOnlyList<DiscoveredScenario> candidates, IReadOnlyDictionary<string, Prepared> prepared) =>
        [.. candidates.Select(c =>
        {
            var owner = ScenarioOwnership.Of(c);
            prepared.TryGetValue(c.CandidateId, out var p);
            return new Item(c, owner, RelevanceOf(c, owner), DisplayTitle(c), string.IsNullOrWhiteSpace(c.Area) ? c.SourceCategory : c.Area!, StatusOf(c, p), p);
        }).OrderBy(i => i.Candidate.Story?.Ordinal ?? int.MaxValue).ThenBy(i => i.Candidate.NumberInStory ?? int.MaxValue).ThenBy(i => i.Area, StringComparer.CurrentCultureIgnoreCase)
          .ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>All filters compose. <see cref="Queue"/> null = every scenario (Finn og forstå starts on <see cref="DefaultView"/>).</summary>
    public sealed record Filter(string Query = "", string? Area = null, string? Type = null, string? Status = null, string? Story = null, string? Requirement = null, bool Technical = false, bool All = false,
        ScenarioWorkQueue? Queue = null, string? Priority = null, ExecutionApproach? Approach = null, bool OnlyTechnical = false, string? Tech = null,
        string[]? Identities = null, string? Selection = null, string? ScenarioType = null, string? ImplementationStatus = null, string? TestLevel = null,
        string? PlanStatus = null, Guid? Plan = null, string? System = null, bool ScreenSuggestions = false);

    /// <summary>
    /// 2026-12-02 (user report: «Barnespesifikke roller: «Aktiver»», «Bekreft», «Opprett», «Deaktiver» in the default scenario list): a suggestion read
    /// from the UI source that states NO expected result — in practice a button with a click handler («page: "label"», what it does unknown, the
    /// suggestion engine's own confidence «Low») — is an unconfirmed candidate, not a scenario. Hidden from the default view (said with its count),
    /// shown with «Vis forslag fra skjermbilder». A UI scenario WITH an expected result (a search, a validation, a required field) is a scenario.
    /// </summary>
    public static bool IsScreenSuggestion(DiscoveredScenario c) =>
        c.CapabilityId == ScenarioOwnership.UiSource && string.IsNullOrWhiteSpace(c.ExpectedBehaviour);

    // ── Saved test plan membership (2026-11-26) ──
    // From the server's stored plans (ScenarioCaseCoverage.Memberships), never from a selection, a prepared-case count or a developer test.

    /// <summary>«Testplanstatus»: in an active plan, not in one, only archived; «in/not in the chosen plan» need <see cref="Filter.Plan"/>.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> PlanStatusFilters =
    [
        ("inplan", "I aktiv testplan"), ("notinplan", "Ikke i aktiv testplan"), ("archived", "Kun arkivert"), ("inchosen", "I valgt testplan"), ("notinchosen", "Ikke i valgt testplan"),
    ];

    public static IReadOnlyList<ScenarioPlanMembership> Memberships(Item i) => i.Work?.Coverage?.Memberships ?? [];

    public static bool InActivePlan(Item i) => Memberships(i).Any(m => m.Active);

    public static bool MatchesPlanStatus(Item i, string? status, Guid? plan) => status switch
    {
        null => true,
        "inplan" => InActivePlan(i),
        "notinplan" => !InActivePlan(i),
        "archived" => Memberships(i) is { Count: > 0 } ms && ms.All(m => !m.Active),
        "inchosen" => plan is { } p && Memberships(i).Any(m => m.Active && m.PlanId == p),
        "notinchosen" => plan is { } p2 && !Memberships(i).Any(m => m.Active && m.PlanId == p2),
        _ => true,
    };

    /// <summary>The project's active plans that hold at least one scenario of the list (for the «Testplan» chooser), by current name.</summary>
    public static IReadOnlyList<(Guid Id, string Name)> ActivePlans(IEnumerable<Item> items) => ActivePlans(items.SelectMany(Memberships));

    /// <summary>V4 round 8: the active plans of the COMPLETE discovery (the work queues cover every scenario, not only the 2,000 loaded): a plan
    /// whose scenarios all lie beyond the window is still offered as «Velg testplan».</summary>
    public static IReadOnlyList<(Guid Id, string Name)> ActivePlans(IEnumerable<ScenarioWorkItem> work) => ActivePlans(work.SelectMany(w => w.Coverage?.Memberships ?? []));

    private static IReadOnlyList<(Guid Id, string Name)> ActivePlans(IEnumerable<ScenarioPlanMembership> memberships) =>
        [.. memberships.Where(m => m.Active).DistinctBy(m => m.PlanId).OrderBy(m => m.PlanName, StringComparer.CurrentCultureIgnoreCase).Select(m => (m.PlanId, m.PlanName))];

    /// <summary>Type-group keys besides <see cref="ScenarioRequirementType"/>: a requirement without an acceptance scenario, and proposals that are
    /// not acceptance scenarios of the specification (contracts, code, flows). Neither is part of the scenario-type classification.</summary>
    public const string RequirementGroup = "Requirement", OtherGroup = "Other";

    public static bool IsRequirementOnly(DiscoveredScenario c) => c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal);

    /// <summary>An acceptance scenario of the specification (the population the type classification covers).</summary>
    public static bool IsAcceptanceScenario(DiscoveredScenario c) => c.CapabilityId == "specification" && c.CanonicalKey.StartsWith("scenario:", StringComparison.Ordinal);

    public static string TypeGroupLabel(string key) => key switch
    {
        RequirementGroup => "Krav uten akseptansescenario",
        OtherGroup => "Andre forslag (ikke akseptansescenarioer)",
        _ => Enum.TryParse<ScenarioRequirementType>(key, out var t) ? ScenarioTypeClassifier.GroupLabel(t) : key,
    };

    /// <summary>The scenario-type filter's options (exact type; a mixed scenario is only in «Blandede»).</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> TypeFilters =
    [
        (nameof(ScenarioRequirementType.Functional), "Funksjonelle"), (nameof(ScenarioRequirementType.NonFunctional), "Ikke-funksjonelle"),
        (nameof(ScenarioRequirementType.Mixed), "Blandede"), (nameof(ScenarioRequirementType.Unclassified), "Uavklarte"), (RequirementGroup, "Krav uten akseptansescenario"),
    ];

    /// <summary>Every acceptance scenario's type: the shared classifier, with the reviewers' decision (by source identity) when there is one.</summary>
    public static List<Item> WithScenarioTypes(IReadOnlyList<Item> items, IReadOnlyDictionary<string, ScenarioTypeDecision> decisions, IReadOnlyDictionary<string, string>? requirementTexts = null) =>
        [.. items.Select(i => i with
        {
            TypeResult = ScenarioTypeClassifier.IsClassifiable(i.Candidate) ? ScenarioTypeClassifier.Classify(i.Candidate, decisions.GetValueOrDefault(i.Candidate.SourceIdentity), requirementTexts) : null,
        })];

    /// <summary>Each scenario's story task status (by canonical story key); scenarios without a story or a computed status keep none.</summary>
    public static List<Item> WithStoryStatus(IReadOnlyList<Item> items, IReadOnlyDictionary<string, UserStoryTaskStatus> status) =>
        [.. items.Select(i => i with { StoryStatus = i.Candidate.Story is { } s && status.TryGetValue(s.Key, out var st) ? st : null })];

    /// <summary>
    /// A selection opened from a Testoversikt chart (2026-11-26): exactly these scenario identities (the ones saved cases carry), named by
    /// <paramref name="label"/>. Every scenario of the selection is shown — no work queue, no relevance filter hides one of them.
    /// </summary>
    public static Filter FromOverview(IEnumerable<string> identities, string label) => new(All: true, Identities: [.. identities.Distinct(StringComparer.Ordinal)], Selection: label);

    /// <summary>The priority filter value for scenarios whose user story declares no priority (never guessed).</summary>
    public const string NoPriority = "(none)";

    /// <summary>The declared priorities present (P1, P2 …, in order), plus <see cref="NoPriority"/> when some scenarios have none. Empty when no
    /// scenario declares one — then there is nothing to filter by.</summary>
    public static IReadOnlyList<string> Priorities(IReadOnlyList<Item> items)
    {
        var declared = items.Select(i => i.Candidate.Story?.Priority).OfType<string>().Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => int.TryParse(new string(p.Where(char.IsDigit).ToArray()), out var n) ? n : int.MaxValue).ThenBy(p => p, StringComparer.Ordinal).ToList();
        if (declared.Count > 0 && items.Any(i => string.IsNullOrEmpty(i.Candidate.Story?.Priority))) declared.Add(NoPriority);
        return declared;
    }

    /// <summary>Filters behind «Flere filtre» that are set (status, type, user story, requirement, priority).</summary>
    public static int AdvancedFilterCount(Filter f) =>
        new[] { f.Status, f.Type, f.Story, f.Requirement, f.Priority, f.Approach?.ToString(), f.Tech, f.ScenarioType, f.ImplementationStatus, f.TestLevel, f.PlanStatus, f.System }.Count(v => v is not null);

    /// <summary>Whether search or any filter narrows the view (the queue and «Vis teknisk innhold» are views, not filters).</summary>
    public static bool HasFilters(Filter f) => f.Query.Length > 0 || f.Area is not null || AdvancedFilterCount(f) > 0 || f.Identities is not null;

    /// <summary>«Nullstill filtre»: search and filters cleared; the work queue and the technical-content preference stay as chosen.</summary>
    public static Filter ResetFilters(Filter f) => new(Technical: f.Technical, All: f.All, Queue: f.Queue, OnlyTechnical: f.OnlyTechnical, ScreenSuggestions: f.ScreenSuggestions);

    /// <summary>How many screen suggestions the current filter would show if «Vis forslag fra skjermbilder» were on (0 when it is on).</summary>
    public static int HiddenScreenSuggestions(IReadOnlyList<Item> items, Filter f) =>
        f.ScreenSuggestions || f.Identities is not null ? 0 : Apply(items, f with { ScreenSuggestions = true }).Shown.Count(i => IsScreenSuggestion(i.Candidate));

    /// <summary>One short sentence per work queue (the rules are under «Hva betyr dette?»).</summary>
    public static string QueueHint(ScenarioWorkQueue? queue) => queue switch
    {
        ScenarioWorkQueue.Recommended => "Scenarioer med tydelig forventet resultat og uten forberedte testtilfeller.",
        ScenarioWorkQueue.NeedsClarification => "Scenarioer som må gjennomgås før testforberedelse.",
        ScenarioWorkQueue.Prepared => "Scenarioer med eksisterende testtilfeller.",
        ScenarioWorkQueue.SourceChanged => "Scenarioer som bør vurderes etter kildeendringer.",
        _ => "Viser alle scenarioer innenfor gjeldende filtre.",
    };

    /// <summary>Finn og forstå's default view: the work queue «Anbefalt å forberede» (technical content hidden).</summary>
    public static readonly Filter DefaultView = new(Queue: ScenarioWorkQueue.Recommended);

    /// <summary>The items the filter shows, and how many of the total the relevance filter alone hides (so "visible of total" is always honest).</summary>
    public static (List<Item> Shown, int HiddenTechnical) Apply(IReadOnlyList<Item> items, Filter f)
    {
        var words = f.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Match(Item i) =>
            (f.All || f.Technical || i.Relevance != Relevance.Technical)
            && (!f.OnlyTechnical || i.Relevance != Relevance.Manual)
            // A hand-over of exact identities (a drill-down) shows them whatever they are; otherwise screen suggestions only when asked for.
            && (f.ScreenSuggestions || f.Identities is not null || !IsScreenSuggestion(i.Candidate))
            && (f.Area is null || i.Area == f.Area)
            // PD-1: a flow the chosen system takes part in (as its guide or test pack names it); a scenario of no flow never matches.
            && (f.System is null || i.Candidate.ParticipatingSystems?.Contains(f.System, StringComparer.Ordinal) == true)
            && (f.Type is null || i.TypeLabel == f.Type)
            && (f.Status is null || i.Status.Key == f.Status)
            && (f.Story is null || (f.Story == ScenarioWorkspacePresentation.NoStory ? i.Candidate.Story is null
                : ScenarioWorkspacePresentation.AreaOfGroupKey(f.Story) is { } area ? i.Candidate.Story is null && ScenarioWorkspacePresentation.FunctionalAreaOf(i.Candidate) == area
                : i.Candidate.Story?.Key == f.Story))
            && (f.Identities is null || f.Identities.Contains(i.Candidate.SourceIdentity, StringComparer.Ordinal))
            && (f.ScenarioType is null || i.TypeKey == f.ScenarioType)
            && (f.TestLevel is null || i.Level.Level.ToString() == f.TestLevel)
            // «Ukjent» also covers a story whose status is not computed; a scenario without a story has no implementation status to filter on.
            && (f.ImplementationStatus is null || i.Candidate.Story is not null && (i.StoryStatus ?? UserStoryTaskStatus.Unknown).ToString() == f.ImplementationStatus)
            && (f.Requirement is null || i.Candidate.RequirementIds.Contains(f.Requirement, StringComparer.OrdinalIgnoreCase))
            && (f.Priority is null || (f.Priority == NoPriority ? string.IsNullOrEmpty(i.Candidate.Story?.Priority)
                : string.Equals(i.Candidate.Story?.Priority, f.Priority, StringComparison.OrdinalIgnoreCase)))
            && (f.Approach is not { } approach || i.Suitability.Has(approach))
            && (f.Tech is null || i.Tech is { } tech && TechnicalCoveragePresentation.Matches(tech, f.Tech))
            && MatchesPlanStatus(i, f.PlanStatus, f.Plan)
            && words.All(w => $"{i.Title} {i.Candidate.Title} {i.Candidate.Purpose} {i.Area} {string.Join(' ', i.Candidate.RequirementIds)}".Contains(w, StringComparison.CurrentCultureIgnoreCase));
        bool InQueue(Item i) => f.Queue is not { } q || i.In(q);
        var shown = items.Where(i => InQueue(i) && Match(i)).ToList();
        // The recommended queue is a work order: the server's rank (declared priority, then support, then the specification's order).
        if (f.Queue == ScenarioWorkQueue.Recommended) shown = [.. shown.OrderBy(i => i.Work?.Rank ?? int.MaxValue)];
        var hidden = f.All || f.Technical ? 0 : items.Count(i => i.Relevance == Relevance.Technical && InQueue(i) && Match(i with { Relevance = Relevance.Manual }));
        return (shown, hidden);
    }

    /// <summary>How the expected result is supported, in plain Norwegian (never "verified" unless a reviewer confirmed it).</summary>
    public static string ExpectedBasis(DiscoveredScenario c) => c.ExpectedBehaviour is null ? "Ikke oppgitt i kilden — mangler grunnlag for et testtilfelle."
        : c.Confidence switch
        {
            CandidateConfidence.ExplicitSpecification => $"Står i kilden ({c.ExpectedBasis ?? c.SourceCategory}). Bekreftes når testtilfellet godkjennes.",
            CandidateConfidence.ContractDerived => $"Dokumentert i API-kontrakten ({c.ExpectedBasis}).",
            CandidateConfidence.SourceDerived => "Foreslått fra kildekoden — implementasjonen er ikke en fasit; bekreft eller avklar.",
            CandidateConfidence.CandidateAssociation => "Fra en kilde som ikke er gjennomgått — må bekreftes.",
            _ => "Utilstrekkelig grunnlag for et testtilfelle.",
        };

    /// <summary>Why the scenario is suggested, in one sentence.</summary>
    public static string Why(Item i) => i.Owner.Basis;

    // ── V4 round 2 (2026-11-28): complete counts — ONE engine for the page and the server ─────────────────────────────────────────────────────
    // This file is compiled into the API too (BirkNext.Api.csproj links it), so the server counts the COMPLETE stored population with exactly the
    // page's filter (Apply), enrichment (Enrich) and counting (CountsOf) — never a second, subtly different filter engine.

    /// <summary>What the page applies to its scenarios besides the source: the reviewers' Manuell/Teknisk/Begge and scenario-type choices of the
    /// open specification, the requirement texts, the user stories' implementation status and the test-link decisions — as plain values.</summary>
    public sealed record Enrichment
    {
        public Dictionary<string, ScenarioTestKind> KindDecisions { get; init; } = [];
        /// <summary>V4 round 5: the same decisions per stable source identity (found first; see <see cref="WithTestKinds"/>).</summary>
        public Dictionary<string, ScenarioTestKind?> KindDecisionsByIdentity { get; init; } = [];
        public string? KindSpecificationPath { get; init; }
        /// <summary>2026-12-07: the people's Manuell/Teknisk/Begge choices of the WHOLE project per source identity (every specification's choices,
        /// and choices carried from earlier imports) — what Testoversikt and Teknisk testoversikt apply. Used for every scenario the open
        /// specification's own choices do not cover, so «Alle spesifikasjoner» counts the same as the boards. Empty = only the open specification's.</summary>
        public Dictionary<string, ScenarioTestKind> ProjectKindDecisions { get; init; } = [];
        public Dictionary<string, ScenarioTypeDecision> TypeDecisions { get; init; } = [];
        public Dictionary<string, string> RequirementTexts { get; init; } = [];
        public Dictionary<string, UserStoryTaskStatus> StoryStatus { get; init; } = [];
        public Dictionary<string, TechnicalCoveragePresentation.Decision> TechDecisions { get; init; } = [];
        public bool TestsRead { get; init; }
        /// <summary>2026-12-04: the project's classification settings (null = a host without them: the earlier suggestion, unchanged).</summary>
        public ScenarioClassificationSettings? Classification { get; init; }
    }

    /// <summary>The page's enrichment, in the page's order (the single definition the page and the server both run).</summary>
    public static List<Item> Enrich(IReadOnlyList<Item> items, Enrichment e)
    {
        var r = WithTestKinds(WithClassification(items, e.Classification), e.KindDecisions, e.KindSpecificationPath, e.KindDecisionsByIdentity, e.ProjectKindDecisions);
        // The page matches requirement texts case-insensitively; a dictionary that crossed JSON has lost its comparer.
        r = WithScenarioTypes(r, e.TypeDecisions, new Dictionary<string, string>(e.RequirementTexts, StringComparer.OrdinalIgnoreCase));
        r = WithStoryStatus(r, e.StoryStatus);
        return [.. r.Select(i => i with { Tech = TechnicalCoveragePresentation.StateOf(i.Candidate, e.TechDecisions, e.TestsRead) })];
    }

    /// <summary>One user story's figures (or «Uten brukerhistorie»): scenarios shown by the filter, with saved cases, and the Manuell/Teknisk/Begge
    /// split of all its scenarios.</summary>
    public sealed record StoryCount(int Shown, int WithCases, int Manual, int Technical, int Both);

    /// <summary>Every figure Finn og forstå shows over a population: the list (<see cref="Shown"/>, hidden technical), the queues, «Alle
    /// scenarioer», the Manuell/Teknisk/Alle switch and each user story's card.</summary>
    public sealed record Counts
    {
        public int Population { get; init; }
        public int Shown { get; init; }
        public int HiddenTechnical { get; init; }
        public Dictionary<ScenarioWorkQueue, int> Queues { get; init; } = [];
        public int QueueAll { get; init; }
        public int AllShown { get; init; }
        public int AllHiddenTechnical { get; init; }
        /// <summary>Screen suggestions the filter hides (<see cref="IsScreenSuggestion"/>); 0 when «Vis forslag fra skjermbilder» is on.</summary>
        public int HiddenScreenSuggestions { get; init; }
        public int ViewManual { get; init; }
        public int ViewTechnical { get; init; }
        public int ViewAll { get; init; }
        public Dictionary<string, StoryCount> Stories { get; init; } = [];
    }

    public static Counts CountsOf(IReadOnlyList<Item> items, Filter f)
    {
        var (shown, hidden) = Apply(items, f);
        var (queues, queueAll) = QueueCounts(items, f);
        var all = Apply(items, f with { Story = null, Queue = null });
        var kinds = items.GroupBy(i => i.Candidate.Story?.Key ?? ScenarioWorkspacePresentation.AreaGroupKey(ScenarioWorkspacePresentation.FunctionalAreaOf(i.Candidate)), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (Manual: g.Count(i => i.Relevance == Relevance.Manual), Technical: g.Count(i => i.Relevance == Relevance.Technical), Both: g.Count(i => i.Relevance == Relevance.Both)), StringComparer.Ordinal);
        var stories = ScenarioWorkspacePresentation.Stories(items, f).ToDictionary(e => e.Key, e =>
        {
            var k = kinds.GetValueOrDefault(e.Key);
            return new StoryCount(e.Shown, e.WithCases, k.Manual, k.Technical, k.Both);
        }, StringComparer.Ordinal);
        return new Counts
        {
            Population = items.Count, Shown = shown.Count, HiddenTechnical = hidden, Queues = queues, QueueAll = queueAll,
            AllShown = all.Shown.Count, AllHiddenTechnical = all.HiddenTechnical, HiddenScreenSuggestions = HiddenScreenSuggestions(items, f),
            ViewManual = items.Count(i => i.Relevance != Relevance.Technical), ViewTechnical = items.Count(i => i.Relevance != Relevance.Manual), ViewAll = items.Count,
            Stories = stories,
        };
    }

    /// <summary>A count request: the discovery the page shows, its filter and enrichment. <see cref="WithWork"/>: the page holds the work queues
    /// (otherwise queues and prepared cases are unknown on both sides).</summary>
    public sealed record CountRequest(string ProjectKey, Guid? SnapshotId, string? Scope, string DiscoveryId, Filter Filter, Enrichment Enrichment, bool WithWork);

    /// <summary>The server's answer: the figures over the COMPLETE stored population of exactly that discovery (<see cref="Counts.Population"/> =
    /// every stored candidate), and the filter they were computed for (the page uses them only for that filter).</summary>
    public sealed record CountResponse(string DiscoveryId, int Stored, Filter Filter, Counts Counts);

    // ── V4 round 8 (2026-11-29): the page's COMPLETE filter beyond the 2,000-scenario window — the same engine on the server ──────────────────────

    /// <summary>The page window the server sends at once (<c>TestScenarioDiscoveryEngine.MaxCandidates</c> is this value): when the population is
    /// larger, a page's discovery holds exactly these first, then any scenario it fetched by id.</summary>
    public const int WindowSize = 2000;

    /// <summary>
    /// One page of the scenarios BEYOND the window that the page's filter shows, with their total: the discovery the page shows, its complete
    /// filter (queue, status, Manuell/Teknisk view, scenario type, implementation status, approach, automatic tests, plan status, identities …)
    /// and enrichment, as for <see cref="CountRequest"/>. <see cref="Held"/>: scenarios beyond the window the page already holds (fetched by id or
    /// opened) — left out, so window + held + this answer never show a scenario twice.
    /// </summary>
    public sealed record QueryRequest(string ProjectKey, Guid? SnapshotId, string? Scope, string DiscoveryId, Filter Filter, Enrichment Enrichment, bool WithWork,
        int Skip, int Take, string[]? Held = null);

    /// <summary>A page of matches beyond the window (in the population's stable order, or the recommended rank) and the total over all of them.</summary>
    public sealed record QueryResponse(string DiscoveryId, int Stored, int Total, int Skip, List<DiscoveredScenario> Items)
    {
        public bool HasMore => Skip + Items.Count < Total;
    }

    /// <summary>The page's own <see cref="Apply"/> over <paramref name="items"/> (the population beyond the window), minus the held ones; then one
    /// page (1–200). Predicates before paging; the total never depends on the page size.</summary>
    public static (int Total, List<DiscoveredScenario> Page) QueryPage(IReadOnlyList<Item> items, Filter filter, IReadOnlySet<string> held, int skip, int take)
    {
        var shown = Apply(items, filter).Shown.Where(i => !held.Contains(i.Candidate.CandidateId)).ToList();
        take = Math.Clamp(take, 1, 200); skip = Math.Max(0, skip);
        return (shown.Count, [.. shown.Skip(skip).Take(take).Select(i => i.Candidate)]);
    }
}
