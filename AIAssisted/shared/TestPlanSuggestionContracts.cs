using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

// Test Plan Suggestions: turns existing scenario candidates (System Understanding "What to test") into reviewable Test Plan → Test Suite →
// Test Case DRAFTS, links Test Data by its immutable asset id, records human review, freezes the proposal in immutable snapshots and compares
// two deliveries. It is not a scenario engine (scenarios stay owned by the guide), not a snapshot platform for anything else, and never an Azure
// DevOps Test Plan: nothing here is written to Azure DevOps and no Test Case record is claimed to exist there.
// Architecture: docs/audits/birknext-test-plan-suggestions-architecture.md.

/// <summary>Where a scenario candidate comes from. Only <see cref="SystemGuide"/> produces Test Case drafts; executable definitions are
/// correlation targets (an existing automated or runnable test), never drafts.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScenarioSourceKind { SystemGuide, IntegrationJourney, CriticalE2EFlow,
    /// <summary>A candidate from project-scoped scenario discovery (<see cref="DiscoveredScenario"/>): Owner = project key, ScenarioId = candidate id.</summary>
    ProjectDiscovery,
    /// <summary>A test case a person created by hand (no discovered source). Owner = project key.</summary>
    Manual }

/// <summary>Generated → UnderReview → NeedsClarification | Accepted (for preparation/export) | Excluded; Superseded when the scenario left the
/// source. Accepted is a BirkNext review decision: never an Azure DevOps approval and never an execution.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestCaseReviewState { Generated, UnderReview, NeedsClarification, Accepted, Excluded, Superseded }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestCaseRisk { NotAssessed, Low, Medium, High }

/// <summary>What a test case verifies. Independent of <see cref="TestExecutionMethod"/>: a performance case is not "automated" by type.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestCaseType { NotClassified, Functional, Integration, EndToEnd, Performance, Security, ApiContract,
    /// <summary>2026-12-07: universell utforming (WCAG) and personvern cases have their own type and detail section (CaseTypeSections).</summary>
    Accessibility, Privacy }

/// <summary>How a test case is carried out. Independent of <see cref="TestCaseType"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestExecutionMethod { NotDecided, Manual, ToolAssisted, Automated }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PerformanceTestSubtype { NotSet, Load, Stress, Spike, Soak, Capacity, Baseline }

/// <summary>
/// A performance test case in a tester's words: every field is optional free text, so a manual tester can describe the business workload and
/// leave the technical parts for a performance tester. Nothing is generated or assumed (no default users, durations or thresholds), and
/// nothing here is executed. Execution and its evidence belong to Performance Test Review.
/// </summary>
public sealed record PerformanceCaseDetails
{
    public PerformanceTestSubtype Subtype { get; init; }
    public string? OperationUnderTest { get; init; }
    public string? Workload { get; init; }
    public string? Concurrency { get; init; }
    public string? ArrivalRate { get; init; }
    public string? RampUp { get; init; }
    public string? SteadyStateDuration { get; init; }
    public string? RampDown { get; init; }
    public string? TargetEnvironment { get; init; }
    public string? DataVolume { get; init; }
    public string? Measurements { get; init; }
    /// <summary>Explicit thresholds and conditions (e.g. "p95 under 800 ms at 50 users"); empty = not defined, review required.</summary>
    public string? AcceptanceCriteria { get; init; }
    public string? ThresholdSource { get; init; }
    public string? Monitoring { get; init; }
    public string? ResponsibleRole { get; init; }
    public string? Cleanup { get; init; }
    /// <summary>A reference to the Performance Test Review scenario that refines/executes this case (its owner keeps execution evidence).</summary>
    public string? PerformanceReviewReference { get; init; }
    [JsonIgnore] public bool IsEmpty => Subtype == PerformanceTestSubtype.NotSet && new[] { OperationUnderTest, Workload, Concurrency, ArrivalRate, RampUp, SteadyStateDuration,
        RampDown, TargetEnvironment, DataVolume, Measurements, AcceptanceCriteria, ThresholdSource, Monitoring, ResponsibleRole, Cleanup, PerformanceReviewReference }.All(string.IsNullOrWhiteSpace);
}

/// <summary>How an expected result is established: by a reviewed (published) guide revision, by an unreviewed curated draft, by a reviewer's
/// own clarification, or not at all. Implementation behaviour is never a basis.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExpectedResultBasis { ReviewedGuide, UnreviewedGuide, ReviewerClarified, Missing, NeedsClarification,
    /// <summary>Stated explicitly by the project's specification (an acceptance scenario's "Then" or a requirement statement); confirmed by accepting.</summary>
    Specification,
    /// <summary>Documented by an API contract (declared responses); confirmed by accepting.</summary>
    Contract,
    /// <summary>Proposed from source code (e.g. a static message). Implementation behaviour is not a basis: a reviewer must confirm or clarify it.</summary>
    SourceDerived }

/// <summary>Known (established), Missing, NotVerified (cannot be established here, e.g. environment availability), NeedsAssistance.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestabilityFact { Known, Missing, NotVerified, NeedsAssistance }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CorrelationState { Candidate, Confirmed, Rejected }

/// <summary>A stable pointer at one scenario in its owning source. For a guide: guide key, the revision it was read from and that scenario's own
/// content fingerprint (so a later change of the scenario is detectable without copying the guide).</summary>
public sealed record ScenarioReference
{
    public ScenarioSourceKind Kind { get; init; }
    /// <summary>Guide key, pack/journey id or flow id.</summary>
    public string Owner { get; init; } = "";
    public string ScenarioId { get; init; } = "";
    public int? Revision { get; init; }
    public string? Fingerprint { get; init; }
    [JsonIgnore] public string Key => $"{Kind}:{Owner}:{ScenarioId}";
}

/// <summary>A business rule (guide rule) the scenario is linked to by the guide itself.</summary>
public sealed record TestCaseRequirement(string RuleId, string Title, string? ExpectedBehavior);

/// <summary>A Test Data asset linked by its immutable asset id; the fingerprint/approval/validation are the values seen when linked (and are
/// re-read for a snapshot). Values are never copied.</summary>
public sealed record TestCaseDataLink
{
    public string AssetId { get; init; } = "";
    public string Alias { get; init; } = "";
    public string? Fingerprint { get; init; }
    public string? Approval { get; init; }
    public string? Validation { get; init; }
    public string? SchemaCheck { get; init; }
    /// <summary>False when the asset no longer exists in the catalog (kept, shown as unresolved).</summary>
    public bool Resolved { get; init; } = true;
}

/// <summary>The content generated from the source scenario. Read-only to people: a reviewer's changes live in <see cref="TestCaseEdits"/>.</summary>
public sealed record TestCaseContent
{
    public string Title { get; init; } = "";
    public string Purpose { get; init; } = "";
    public string? Preconditions { get; init; }
    public List<string> Steps { get; init; } = [];
    public string? ExpectedResult { get; init; }
    public ExpectedResultBasis ExpectedBasis { get; init; } = ExpectedResultBasis.Missing;
    public string? RequiredTestData { get; init; }
    public string? ObservationMethod { get; init; }
    public string? EnvironmentPrerequisites { get; init; }
    public List<string> FailureCases { get; init; } = [];
    public List<TestCaseRequirement> Requirements { get; init; } = [];
    /// <summary>Test names the guide mentions (text, not verified identities).</summary>
    public List<string> NamedExistingTests { get; init; } = [];
    public string? FollowUp { get; init; }
    /// <summary>The business-process stage the scenario's first step belongs to (the evidence used to propose its suite).</summary>
    public string? StageId { get; init; }

    // Project discovery (null/empty for System Understanding guide cases, which keep loading unchanged).
    /// <summary>The suite title proposed for <see cref="StageId"/> when it is a project area ("area:…") rather than a guide stage.</summary>
    public string? GroupTitle { get; init; }
    public ScenarioCandidateType? CandidateType { get; init; }
    public CandidateConfidence? Confidence { get; init; }
    /// <summary>The expected result of each step, parallel to <see cref="Steps"/>; null = not in the evidence (Needs clarification).</summary>
    public List<string?> StepExpected { get; init; } = [];
    /// <summary>Type-specific template fields (operation, trigger, producer …); a null value is not in the evidence and is never filled in.</summary>
    public List<CandidateTemplateField> Template { get; init; } = [];
    public List<CandidateEvidenceRef> Evidence { get; init; } = [];
    public List<CandidateTestAssociation> ExistingTests { get; init; } = [];
    public List<string> OpenQuestions { get; init; } = [];
    /// <summary>The specification's clarifications about this case's requirements or story, as they were when the case was prepared.</summary>
    public List<BirkNext.TestCoverage.CoverageClarification> Clarifications { get; init; } = [];
    /// <summary>Required when the evidence states inputs; otherwise Unknown — absence of a description never means "not required".</summary>
    public TestDataNeed TestDataNeed { get; init; }
    public string? Capability { get; init; }
    /// <summary>The user story the scenario was written under when the case was prepared (its key, number, priority, Independent Test …);
    /// null when none was identified. Evidence for preparing the case; requirements are never inherited from it.</summary>
    public BirkNext.TestCoverage.CoverageUserStory? Story { get; init; }
    public int? NumberInStory { get; init; }

    // 2026-11-23 source-driven planning. All nullable: omitted for older cases so their plan fingerprint is unchanged.
    /// <summary>The candidate's project-independent identity (capability + canonical key): finds the same scenario in a later import.</summary>
    public string? SourceIdentity { get; init; }
    /// <summary>The source snapshot the scenario was read from when prepared ("" = workspace documents).</summary>
    public string? SnapshotKey { get; init; }
    /// <summary>The fingerprint of the discovery basis the case was prepared from.</summary>
    public string? BasisFingerprint { get; init; }
    /// <summary>Expected-result conflicts between sources when prepared (the case is not Ready until a person resolves them).</summary>
    public List<ScenarioConflict>? Conflicts { get; init; }
}

/// <summary>What the current source basis says about a saved case, separate from the review state (never rewrites the case).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CaseSourceState
{
    /// <summary>The scenario is in the current basis unchanged.</summary>
    Current,
    /// <summary>The scenario changed in the current basis (expected result, steps, prerequisites …).</summary>
    Changed,
    /// <summary>A complete, successful comparison shows the scenario is no longer in the current source ("Utgått scenario").</summary>
    Removed,
    /// <summary>The scenario could not be compared: its source role is missing, unresolved or its analyzer failed ("Kilde mangler"). Never "removed".</summary>
    SourceUnavailable,
    /// <summary>Not compared (2026-11-25): the case's own specification was not read for the current source version — Finn og forstå reads the
    /// specification selected there, and another one is selected. Not an error and not a missing source: the case is shown as saved ("Ikke sammenlignet").</summary>
    NotCompared,
}

/// <summary>A reviewer's resolution of an expected-result conflict: which claim (or own wording) is the expected result, and why.</summary>
public sealed record ConflictResolution(string ExpectedResult, string? ChosenCandidateId, string Rationale, string ResolvedBy, DateTimeOffset ResolvedAt);

/// <summary>One change a person made to a case's human-owned fields (the fields named, never the old values).</summary>
public sealed record TestCaseEditEvent(string Editor, DateTimeOffset At, List<string> Fields);

/// <summary>Human-owned overrides. Null = take the generated value. Kept apart from the generated content so neither overwrites the other.</summary>
public sealed record TestCaseEdits
{
    public string? Title { get; init; }
    public string? Preconditions { get; init; }
    public List<string>? Steps { get; init; }
    public string? ExpectedResult { get; init; }
    public string? ObservationMethod { get; init; }
    public string? EnvironmentPrerequisites { get; init; }
    /// <summary>The reviewer's classification (null = not classified yet; never inferred from the scenario text).</summary>
    public TestCaseType? TestType { get; init; }
    public TestExecutionMethod? ExecutionMethod { get; init; }
    /// <summary>Manuell or Teknisk for THIS case, chosen by a person (2026-11-25). Null = «Ikke angitt» (older cases are never given a type they
    /// were not given). Separate from the scenario's recommended approach (<see cref="ScenarioTestKindDecision"/>), from how the case is executed
    /// (<see cref="ExecutionMethod"/>: Teknisk is not "automated"), and from review, readiness or results.</summary>
    public ScenarioTestKind? TestKind { get; init; }
    /// <summary>The case's test level chosen by the tester (2026-11-26; a manual case has no source to derive it from). Never changed by moving the case.</summary>
    public ScenarioTestLevel? TestLevel { get; init; }
    /// <summary>The case's scenario type chosen by the tester (functional / non-functional / mixed / unclassified).</summary>
    public ScenarioRequirementType? ScenarioType { get; init; }
    /// <summary>Only meaningful for <see cref="TestCaseType.Performance"/>; kept if the type changes so nothing a tester wrote is lost.</summary>
    public PerformanceCaseDetails? Performance { get; init; }
    /// <summary>The expected result per edited step, parallel to <see cref="Steps"/> (only meaningful when Steps is set).</summary>
    public List<string?>? StepExpected { get; init; }
    public string? Purpose { get; init; }
    public string? Roles { get; init; }
    public string? Dependencies { get; init; }
    public string? Priority { get; init; }
    /// <summary>The tester's decision whether the case needs Test Data (null = take the evidence; Unknown is never "not required").</summary>
    public TestDataNeed? TestDataNeed { get; init; }
    /// <summary>A prerequisite that blocks the case (e.g. "Payment sandbox not provisioned"); null when nothing is known to block it.</summary>
    public string? BlockedBy { get; init; }
    /// <summary>Template values a person supplied (key → value), shown apart from the evidence.</summary>
    public Dictionary<string, string>? TemplateValues { get; init; }
    /// <summary>2026-12-03: the tester's estimate for one execution of the case, in minutes (null = not estimated). Planning only; never a result.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? EstimateMinutes { get; init; }
    /// <summary>2026-12-03: the test data the case needs, in the tester's words (besides the catalog links and the need). Not translated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TestDataDescription { get; init; }
    /// <summary>2026-12-03: comments on the case (notes, known deviations, source verification), saved with the case. Not translated or exported.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Comments { get; init; }
    [JsonIgnore] public bool IsEmpty => EstimateMinutes is null && TestDataDescription is null && Comments is null && Title is null && Preconditions is null && Steps is null && ExpectedResult is null && ObservationMethod is null && EnvironmentPrerequisites is null
        && TestType is null && ExecutionMethod is null && TestKind is null && TestLevel is null && ScenarioType is null && (Performance is null || Performance.IsEmpty) && StepExpected is null && Purpose is null && Roles is null
        && Dependencies is null && Priority is null && TestDataNeed is null && BlockedBy is null && (TemplateValues is null || TemplateValues.Count == 0);
}

/// <summary>
/// One source acceptance scenario a hand-written case verifies (2026-12-03): where it is (specification, user story, acceptance scenario number),
/// its text as the current specification states it, and its identity there (null when the current specification no longer has it).
/// <paramref name="Strength"/>: «direct» (the case tests exactly this) or «partial» (part of it).
/// </summary>
public sealed record CaseSourceLink(string SpecificationPath, string StoryId, int Number, string Strength, string? Identity, string? StoryTitle, string? Title, string? Then)
{
    /// <summary>The definition reference this link was made from («path|US1|3»): how a link is recognised when the plans are read again.</summary>
    public string Ref { get; init; } = "";
    /// <summary>How the scenario was found: «exact» (by its text), «confirmed» (the identity a tester confirmed), «uncertain» (only by its number —
    /// the text did not match; not counted until a tester confirms), «missing» (the current specification does not have it).</summary>
    public string Match { get; init; } = "exact";
    /// <summary>Fingerprint of the scenario's title and expected result as the current specification states them.</summary>
    public string? Fingerprint { get; init; }
    /// <summary>The version the case was linked to or last confirmed against (fingerprint and text): a difference is a source change to review.</summary>
    public string? BaselineFingerprint { get; init; }
    public string? BaselineTitle { get; init; }
    public string? BaselineThen { get; init; }
    /// <summary>The scenario identity a tester confirmed (it is then found by that identity first).</summary>
    public string? ConfirmedIdentity { get; init; }
    public DateTimeOffset? ConfirmedAt { get; init; }
    public string? ConfirmedBy { get; init; }

    [JsonIgnore] public bool Found => Identity is not null;
    [JsonIgnore] public bool Uncertain => Match == "uncertain";
    /// <summary>The scenario changed in the source since the case was linked or last confirmed.</summary>
    [JsonIgnore] public bool Changed => Found && BaselineFingerprint is not null && Fingerprint != BaselineFingerprint;
    [JsonIgnore] public bool NeedsReview => Uncertain || Changed;
    /// <summary>Counted as covered by the case in Testoversikt: found, and not an unconfirmed guess.</summary>
    [JsonIgnore] public bool Counts => Found && !Uncertain;
}

/// <summary>What kind of source passage a <see cref="CaseDocumentLink"/> follows.</summary>
public static class CaseDocumentLinkKind
{
    public const string Requirement = "requirement", Criterion = "criterion", Section = "section";

    public static string Label(string kind) => kind switch { Requirement => "Krav", Criterion => "Suksesskriterium", _ => "Dokumentavsnitt" };
}

/// <summary>
/// One source passage a case rests on (2026-12-06), compared with the version the case was written against. <see cref="Ref"/> identifies it
/// («criterion|path|SC-010»). The current fields (<see cref="Text"/>, <see cref="Fingerprint"/>, <see cref="Found"/>, <see cref="Compared"/>)
/// are filled in when the plan is read; the baseline is what the definition or a tester's confirmation recorded.
/// </summary>
public sealed record CaseDocumentLink
{
    public string Ref { get; init; } = "";
    /// <summary><see cref="CaseDocumentLinkKind"/>.</summary>
    public string Kind { get; init; } = CaseDocumentLinkKind.Criterion;
    /// <summary>The document the passage is in (a spec.md, or another project document such as a DPIA review).</summary>
    public string Path { get; init; } = "";
    /// <summary>The passage's id: FR-001, SC-010, or a section's own id («DP-19») or heading.</summary>
    public string Id { get; init; } = "";
    /// <summary>«direct» (the case tests exactly this) or «partial».</summary>
    public string Strength { get; init; } = "direct";
    /// <summary>Where the link comes from: «definition» (a seeded/protected plan), «requirement-link» (the case's requirement links), «performance»
    /// (the threshold source of a performance case).</summary>
    public string Origin { get; init; } = "definition";
    /// <summary>The passage as the current source states it (filled in when read).</summary>
    public string? Text { get; init; }
    public string? Fingerprint { get; init; }
    /// <summary>True when the current source has the passage (filled in when read).</summary>
    public bool Found { get; init; }
    /// <summary>False when the passage could not be compared: the source has not been read for it (an import before 2026-12-06 — import the
    /// sources again — or a document BirkNext did not keep). Never reported as changed or missing.</summary>
    public bool Compared { get; init; }
    public string? BaselineFingerprint { get; init; }
    public string? BaselineText { get; init; }
    public DateTimeOffset? ConfirmedAt { get; init; }
    public string? ConfirmedBy { get; init; }

    /// <summary>The passage changed since the case was written against it or last confirmed.</summary>
    [JsonIgnore] public bool Changed => Compared && Found && BaselineFingerprint is not null && Fingerprint != BaselineFingerprint;
    /// <summary>The passage was there when the case was linked and the current source no longer has it.</summary>
    [JsonIgnore] public bool Gone => Compared && !Found && BaselineFingerprint is not null;
    [JsonIgnore] public bool NeedsReview => Changed || Gone;
    /// <summary>The fingerprint of a passage's text (case, quotes and spacing ignored).</summary>
    public static string FingerprintOf(string? text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Comparable(text))))[..16].ToLowerInvariant();
    public static string Comparable(string? text) => System.Text.RegularExpressions.Regex.Replace(
        new string((text ?? "").Where(ch => ch is not ('«' or '»' or '"' or '\'' or '`' or '“' or '”' or '*')).ToArray()), @"\s+", " ").Trim().ToLowerInvariant();
    public static string RefOf(string kind, string path, string id) => $"{kind}|{path.Replace('\\', '/').Trim('/').ToLowerInvariant()}|{id.Trim().ToUpperInvariant()}";
}

/// <summary>A tester confirms a linked source scenario as it now stands (a changed or uncertain link), at the revision they saw.</summary>
/// <summary>Confirms one source link; 2026-12-06: <c>Ref = "*"</c> decides every pending change of the case at once (the update flow), using
/// BirkNext's proposal when <paramref name="ApplyProposal"/> is set.</summary>
public sealed record ConfirmSourceLinkRequest(int BaseRevision, string CaseId, string Ref, bool ApplyProposal = false);

public sealed record TestCaseReviewEvent(TestCaseReviewState State, string Reviewer, string? Rationale, DateTimeOffset At);

/// <summary>A link to an executable definition (journey scenario or Critical E2E flow). Candidate links come only from explicit evidence
/// (the guide names the executable id); never from title similarity. A reviewer confirms or rejects.</summary>
public sealed record ScenarioCorrelation
{
    public ScenarioReference Target { get; init; } = new();
    public string Label { get; init; } = "";
    public CorrelationState State { get; init; }
    public string Basis { get; init; } = "";
    /// <summary>For a journey scenario: the pack's own runnable/verification capability text (what it says, not a result).</summary>
    public string? Capability { get; init; }
    /// <summary>Several executable definitions match the same explicit reference: none is chosen automatically.</summary>
    public bool Ambiguous { get; init; }
}

/// <summary>Manual testability: each question answered from evidence, never "ready" because a scenario is documented.</summary>
public sealed record TestCaseTestability
{
    public TestabilityFact InputMethod { get; init; }
    public TestabilityFact TestData { get; init; }
    public TestabilityFact ExpectedBehavior { get; init; }
    public TestabilityFact Observation { get; init; }
    public TestabilityFact Environment { get; init; } = TestabilityFact.NotVerified;
    public TestabilityFact Permissions { get; init; } = TestabilityFact.NotVerified;
    public bool NeedsTechnicalAssistance { get; init; }
    /// <summary>"Ready for manual execution" only when every fact is Known; otherwise the open items in plain words.</summary>
    public string Summary { get; init; } = "";
    public List<string> Blockers { get; init; } = [];
    [JsonIgnore] public bool Ready => Blockers.Count == 0;
    /// <summary>The case's readiness for test preparation (Test Data, clarification, prerequisites) in one state with its reason.</summary>
    public CaseReadiness Readiness { get; init; }
    public string? ReadinessReason { get; init; }
}

public sealed record TestCaseDraft
{
    public ScenarioReference Source { get; init; } = new();
    public string SuiteId { get; init; } = "";
    public TestCaseContent Generated { get; init; } = new();
    public TestCaseEdits Edits { get; init; } = new();
    public TestCaseReviewState Review { get; init; } = TestCaseReviewState.Generated;
    public List<TestCaseReviewEvent> ReviewHistory { get; init; } = [];
    public TestCaseRisk Risk { get; init; }
    public List<TestCaseDataLink> TestData { get; init; } = [];
    public List<ScenarioCorrelation> Correlations { get; init; } = [];
    /// <summary>Computed on the server from the generated content, edits, links and correlations (never trusted from a client).</summary>
    public TestCaseTestability Testability { get; init; } = new();
    /// <summary>Plain-language missing information (expected result, test data, observation method …).</summary>
    public List<string> Missing { get; init; } = [];
    /// <summary>The scenario changed in the source since this draft was generated (fingerprint differs): needs review.</summary>
    public bool SourceChanged { get; init; }
    /// <summary>A verified Azure DevOps Test Case id, only when verified by a reader; BirkNext writes none and never assumes one.</summary>
    public string? VerifiedAzureDevOpsTestCaseId { get; init; }
    /// <summary>Which human-owned fields changed, by whom and when (newest last).</summary>
    public List<TestCaseEditEvent> EditHistory { get; init; } = [];
    /// <summary>Requirements a tester linked to this case by hand (manually confirmed associations). Kept apart from the automatic links the
    /// case's own evidence carries (<see cref="TestCaseContent.Requirements"/>): removing a manual link never touches automatic evidence, and an
    /// automatic link is never turned into a manual one. Older plans have none.</summary>
    [JsonIgnore] public List<ManualRequirementLink> RequirementLinks { get => StoredRequirementLinks ?? []; init => StoredRequirementLinks = value is { Count: > 0 } ? value : null; }
    /// <summary>
    /// 2026-12-03: the source acceptance scenarios a hand-written case verifies (its «Kildegrunnlag»), resolved by BirkNext against the project's
    /// current specification — never typed by a client. A scenario found here counts as covered by the case in Testoversikt. Null for every other case.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CaseSourceLink>? SourceLinks { get; init; }
    /// <summary>
    /// 2026-12-06: the source passages the case rests on besides acceptance scenarios — requirement wording, success criteria (SC-…, where the
    /// performance and security targets are) and sections of other project documents (a DPIA finding) — each with the version the case was written
    /// against (its baseline). Stored: the baselines a definition or a tester's confirmation set. The current text and state are filled in by
    /// BirkNext each time the plan is read (<see cref="CaseDocumentLink.Compared"/>); a change is shown and blocks approval until a tester
    /// confirms it. Nothing in the case is rewritten.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CaseDocumentLink>? DocumentLinks { get; init; }
    /// <summary>2026-12-06: a seeded or protected plan's case: the fingerprint of BirkNext's definition the case was last aligned with, and a newer
    /// definition waiting for a person's decision (<see cref="SourceChangeProposals"/>). Null for every other case.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? DefinitionFingerprint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PermanentCaseUpdate? DefinitionUpdate { get; init; }
    /// <summary>Stored form of <see cref="RequirementLinks"/>: omitted when empty, so a plan without links keeps its content fingerprint.</summary>
    [JsonPropertyName("requirementLinks")] public List<ManualRequirementLink>? StoredRequirementLinks { get; init; }

    // ── Scenario-centric planning (2026-11-20). Every field below is omitted when empty, so older plans keep their content fingerprint. ──

    /// <summary>The scenario a hand-written case was written under (the discovered scenario's id in this plan). Discovered cases do not store it:
    /// their own scenario id is their scenario. Null on an older hand-written case = no scenario can be established (shown as unresolved, never
    /// assigned by guesswork).</summary>
    public string? ScenarioKey { get; init; }
    /// <summary>The scenario's title when the case was written under it (shown if the scenario's own case later leaves the plan).</summary>
    public string? ScenarioTitle { get; init; }
    /// <summary>The case this one was duplicated from (a new identity; nothing else is shared, no Azure DevOps id is copied).</summary>
    public string? DuplicatedFrom { get; init; }
    /// <summary>The test-design proposal (variant key) this case was added from (2026-11-24): the proposal is not offered again even after the
    /// case's title is edited. Null for other cases.</summary>
    public string? FromVariant { get; init; }
    /// <summary>Phase 2 / D3 (2026-11-30): the specialist-review finding this case was prepared from (explicitly, by a person), or null. Server-owned
    /// and kept on every save; null is omitted from the stored JSON, so plans without it keep their fingerprint.</summary>
    public TestCaseOrigin? Origin { get; init; }
    /// <summary>Translations of the case by language code ("nb" = Norwegian bokmål, …), machine-translated and/or written by a person. The
    /// original stays authoritative and unchanged.</summary>
    public Dictionary<string, TestCaseTranslation>? Translations { get; init; }
    /// <summary>Read-only compatibility: plans saved on 2026-11-20 before translations were kept per language stored the Norwegian text here.</summary>
    [JsonPropertyName("norwegian")] public TestCaseTranslation? LegacyNorwegian { get; init; }

    /// <summary>The case's text in <paramref name="language"/>, or null.</summary>
    public TestCaseTranslation? Translation(string? language) => language is null ? null
        : Translations is { } all && all.TryGetValue(language, out var t) ? t
        : language == ScenarioPlanning.Norwegian ? LegacyNorwegian : null;

    /// <summary>The languages the case has text in.</summary>
    [JsonIgnore] public IEnumerable<string> TranslatedLanguages =>
        (Translations?.Keys ?? Enumerable.Empty<string>()).Concat(LegacyNorwegian is not null && Translations?.ContainsKey(ScenarioPlanning.Norwegian) != true ? [ScenarioPlanning.Norwegian] : []);

    /// <summary>The case with its text in <paramref name="language"/> set (null removes it); the legacy Norwegian field is folded in.</summary>
    public TestCaseDraft WithTranslation(string language, TestCaseTranslation? translation)
    {
        var all = new Dictionary<string, TestCaseTranslation>(Translations ?? [], StringComparer.OrdinalIgnoreCase);
        if (LegacyNorwegian is { } legacy && !all.ContainsKey(ScenarioPlanning.Norwegian)) all[ScenarioPlanning.Norwegian] = legacy;
        if (translation is null) all.Remove(language); else all[language] = translation with { Language = language };
        return this with { Translations = all.Count == 0 ? null : all, LegacyNorwegian = null };
    }
    /// <summary>Requirement suggestions a tester rejected for this case (never proposed again for it; a rejection is not a decision on the requirement).</summary>
    public List<RejectedRequirementSuggestion>? RejectedSuggestions { get; init; }

    /// <summary>Read-time comparison with the current source basis (null = not compared; older plans). Never stored as a decision.</summary>
    public CaseSourceState? SourceState { get; init; }
    /// <summary>Why <see cref="SourceState"/> is what it is, in plain Norwegian (e.g. which source version no longer has the scenario).</summary>
    public string? SourceStateReason { get; init; }
    /// <summary>A reviewer's resolution of the case's expected-result conflict (null = unresolved or no conflict).</summary>
    public ConflictResolution? ConflictResolution { get; init; }
    /// <summary>True when the case carries a source conflict nobody resolved: never Ready, never approvable.</summary>
    [JsonIgnore] public bool HasUnresolvedConflict => Generated.Conflicts is { Count: > 0 } && ConflictResolution is null;

    /// <summary>The scenario this case belongs to: its own id for a discovered or guide case; the stored scenario for a case written under one;
    /// null for a hand-written case no scenario is established for.</summary>
    [JsonIgnore] public string? ParentScenario => Source.Kind == ScenarioSourceKind.Manual ? ScenarioKey : Source.ScenarioId;

    [JsonIgnore] public string EffectiveTitle => Edits.Title ?? Generated.Title;
    [JsonIgnore] public string EffectivePurpose => Edits.Purpose ?? Generated.Purpose;
    /// <summary>The expected result per effective step (null = Needs clarification).</summary>
    [JsonIgnore] public List<string?> EffectiveStepExpected
    {
        get
        {
            var steps = EffectiveSteps;
            var source = Edits.Steps is not null ? Edits.StepExpected ?? [] : Generated.StepExpected;
            return [.. steps.Select((_, i) => i < source.Count && !string.IsNullOrWhiteSpace(source[i]) ? source[i] : null)];
        }
    }
    [JsonIgnore] public TestDataNeed EffectiveTestDataNeed => Edits.TestDataNeed is { } n && n != TestDataNeed.Unknown ? n : Generated.TestDataNeed;
    [JsonIgnore] public string? EffectiveExpected => Edits.ExpectedResult ?? Generated.ExpectedResult;
    [JsonIgnore] public string? EffectivePreconditions => Edits.Preconditions ?? Generated.Preconditions;
    [JsonIgnore] public List<string> EffectiveSteps => Edits.Steps ?? Generated.Steps;
    [JsonIgnore] public string? EffectiveObservation => Edits.ObservationMethod ?? Generated.ObservationMethod;

    /// <summary>How the tester sees the result is known: a stated observation, or (2026-12-08, «Slik ser du resultatet» removed from the editor)
    /// steps that each say what the tester sees.</summary>
    [JsonIgnore] public bool VerificationKnown => !string.IsNullOrWhiteSpace(EffectiveObservation)
        || EffectiveSteps.Count > 0 && EffectiveStepExpected.Take(EffectiveSteps.Count).Count(e => !string.IsNullOrWhiteSpace(e)) == EffectiveSteps.Count;
    [JsonIgnore] public string? EffectiveEnvironment => Edits.EnvironmentPrerequisites ?? Generated.EnvironmentPrerequisites;
    /// <summary>The reviewer's classification, else the type the discovery evidence states (never inferred from text); NotClassified otherwise.</summary>
    [JsonIgnore] public TestCaseType EffectiveType => Edits.TestType ?? ScenarioCandidateTypes.ToTestCaseType(Generated.CandidateType);
    [JsonIgnore] public TestExecutionMethod EffectiveExecutionMethod => Edits.ExecutionMethod ?? TestExecutionMethod.NotDecided;
}

/// <summary>A suite of the proposal. Origin "stage" = proposed from the guide's business-process stage; "reviewer" = created by a person.</summary>
public sealed record TestSuiteDraft(string Id, string Name, string Origin, string? StageId)
{
    /// <summary>The parent suite (2026-11-26, hierarchical plans); null = a top-level suite. A plan saved before has only top-level suites.</summary>
    public string? ParentId { get; init; }
    /// <summary>Position among its siblings (ascending); suites with the same order keep their stored order.</summary>
    public int Order { get; init; }
    /// <summary>The test level this suite stands for, when it was created for one (organisational metadata; never rewrites a case's own level).</summary>
    public ScenarioTestLevel? TestLevel { get; init; }
}

/// <summary>The guide revision and the source snapshots a proposal is based on (identity only).</summary>
public sealed record TestPlanSourceBasis
{
    public string GuideKey { get; init; } = "";
    public int GuideRevision { get; init; }
    public string GuideFingerprint { get; init; } = "";
    /// <summary>"Published", "Draft only — not reviewed" … as the guide reports it.</summary>
    public string GuideReviewState { get; init; } = "";
    public List<TestPlanSourceRole> Roles { get; init; } = [];
    /// <summary>The Source Analysis baseline context fingerprint at that moment (changes when a baseline or the used snapshot changes).</summary>
    public string? SourceContextFingerprint { get; init; }
}

/// <summary>One guide source role and the snapshot analysis uses for it. <see cref="State"/> is the baseline state code
/// (e.g. BASELINE_NOT_SELECTED): alternative versions are never combined.</summary>
public sealed record TestPlanSourceRole(string Role, string Label, Guid? SnapshotId, string? Fingerprint, string State);

public sealed record TestPlanDraft
{
    public Guid Id { get; init; }
    /// <summary>The browser draft id this plan was created from (<see cref="CreateProjectTestPlanRequest.CreationRequestId"/>); null for older plans.</summary>
    public string? CreationRequestId { get; init; }
    /// <summary>The owner key stored with the draft: a System Understanding guide key for historical guide plans, or "project:{projectKey}" for a
    /// project plan (see <see cref="ProjectKey"/>).</summary>
    public string GuideKey { get; init; } = "";
    /// <summary>The project this plan belongs to (null for historical guide plans, which keep loading unchanged).</summary>
    public string? ProjectKey { get; init; }
    public string? ProjectName { get; init; }
    /// <summary>The source snapshot and discovery result the plan was prepared from (project plans).</summary>
    public string? SnapshotKey { get; init; }
    public string? DiscoveryId { get; init; }
    /// <summary>The Project Test Setup test areas the selection was made in (ids only; empty = entire project).</summary>
    public List<string> ScopeIds { get; init; } = [];
    public string PlanName { get; init; } = "";
    public string? DeliveryLabel { get; init; }
    public int Revision { get; init; }
    public TestPlanSourceBasis Basis { get; init; } = new();
    public List<TestSuiteDraft> Suites { get; init; } = [];
    public List<TestCaseDraft> Cases { get; init; } = [];
    /// <summary>Scenario-only plan items (2026-11-26): a scenario planned in a suite without a test case yet. Null/empty on older plans. A case
    /// prepared later for the same scenario attaches to it by <see cref="PlannedScenario.ScenarioId"/> (no second item); the scenario id is the
    /// plan's occurrence key for the scenario.</summary>
    public List<PlannedScenario>? PlannedScenarios { get; init; }
    public string RuleVersion { get; init; } = "";
    public string CreatedBy { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
    public string UpdatedBy { get; init; } = "";
    public DateTimeOffset UpdatedAt { get; init; }
    /// <summary>Requirements a tester confirmed for a user story as a whole (an association with the story; never inherited by its scenarios or
    /// cases and never counted as coverage). Omitted when empty.</summary>
    public List<StoryRequirementLink>? StoryRequirementLinks { get; init; }
    /// <summary>Requirement suggestions a tester rejected for a user story (not proposed again for it). Omitted when empty.</summary>
    public List<StoryRequirementRejection>? StoryRejectedSuggestions { get; init; }
    /// <summary>User story text translated per language (omitted when empty).</summary>
    public List<StoryTranslation>? StoryTranslations { get; init; }
    /// <summary>Rejected and deferred test-design proposals (omitted when empty).</summary>
    public List<TestDesignDecision>? DesignDecisions { get; init; }
    /// <summary>2026-12-02: plan-local scenario wording (<see cref="PlanScenarioEdit"/>): this plan only; the source and other plans are unchanged.</summary>
    public List<PlanScenarioEdit>? ScenarioEdits { get; init; }
    /// <summary>Requirement wording translated for display (omitted when empty).</summary>
    public List<RequirementTextTranslation>? RequirementTranslations { get; init; }
    /// <summary>The application the plan belongs to (logical identity of its application source), shared by later imports of the same application:
    /// a plan follows the application, not one import. Null for plans before 2026-11-23 (their project key is then the application).</summary>
    public string? ApplicationKey { get; init; }
    /// <summary>The source basis of the discovery the plan was last prepared or updated from (null for older plans).</summary>
    public DiscoverySourceBasis? DiscoveryBasis { get; init; }
    /// <summary>2026-12-02: what the plan is for — null for an ordinary test plan; <see cref="DeveloperTestReviewPurpose"/> for a developer-test review
    /// plan, which holds review groups and decisions, never test cases, and is stored under its own owner key so no execution list sees it.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Purpose { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public BirkNext.TestEvidence.DevReviewPlanContent? DeveloperReview { get; init; }
    public const string DeveloperTestReviewPurpose = "developer-test-review";
    /// <summary>2026-12-03: what the plan covers and what must be in place before it is executed, in the tester's words (null = none written).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? Description { get; init; }
    /// <summary>
    /// 2026-12-03: a permanent plan — authored in BirkNext's own repository (<c>PermanentTestPlans</c>) and created once per application. It is never
    /// archived, deleted or removed by a reset; its content stays editable like any plan. Null for every ordinary plan. Server-owned (never from a client).
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? PermanentKey { get; init; }
    /// <summary>2026-12-04: a SEEDED plan — created once per application from a definition in BirkNext's repository, then an ordinary plan (may be
    /// changed, archived, deleted or shared). Null for every other plan. Server-owned.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? SeedKey { get; init; }
    /// <summary>The stable case ids of the permanent definition already added to this plan (a case a tester removed is never added again).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public List<string>? PermanentCases { get; init; }
    /// <summary>The definition cases whose requirement links were added (once; a link a tester removes is never added again).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public List<string>? PermanentLinked { get; init; }
    /// <summary>2026-12-04: what the save of a protected plan wrote to the shared folder (System Settings → Test Planning → Protected test plans).
    /// Set only on the plan a save returns; never stored with the plan.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public ProtectedPlanShareStatus? SharedExport { get; init; }
    /// <summary>2026-12-04: the owner shares this plan (every save writes it to the shared folder). Null for an unshared plan.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public PlanSharing? Published { get; init; }
    /// <summary>2026-12-04: this plan is a shared copy of another tester's plan: read-only here (executed, archived, copied), updated from the folder.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public SharedPlanOrigin? SharedFrom { get; init; }
    /// <summary>
    /// 2026-12-04: who the plan is for — «Manuell» (Manual Testing's Testplaner), «Teknisk» (Technical Testing's Testplaner) or both. Null = never
    /// tagged, read as Manual. A person changes it on the plan's card; a seeded plan may declare it.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public ScenarioTestKind? Kind { get; init; }
    /// <summary>
    /// 2026-12-09 (user: «mark testplans as automatisert (⋯ menus)», «we should have automatisert and verktøy … so that it's not bound only to AQR …
    /// for Renovate we can choose automated and Dependency Review as tool»): whether the plan is run automatically, and with which tools. Null =
    /// never set (not automated). A person sets it in the plan's ⋯ menu; a seeded plan may declare it.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public TestPlanAutomation? Automation { get; init; }
    /// <summary>2026-12-09: only on the answer to adding scenarios — what went to the other workspace's twin plan instead (never stored).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string? WorkspaceNotice { get; init; }
}

/// <summary>A testplan's «Automatisert» and «Verktøy» (the tools its automatic run uses, by their «Verktøy» names).</summary>
public sealed record TestPlanAutomation(bool Automated, List<string> Tools)
{
    /// <summary>The plan runs automatically: marked and with at least one tool.</summary>
    public static bool On(TestPlanAutomation? a) => a is { Automated: true };
    public static IReadOnlyList<string> ToolsOf(TestPlanAutomation? a) => On(a) ? a!.Tools : [];
}

/// <summary>Sets a plan's automation at the revision the tester saw.</summary>
public sealed record TestPlanAutomationRequest(int BaseRevision, bool Automated, List<string> Tools);

/// <summary>Sets a plan's tag (<see cref="TestPlanDraft.Kind"/>) at the revision the tester saw.</summary>
public sealed record TestPlanKindRequest(int BaseRevision, ScenarioTestKind Kind);

/// <summary>Which workspace lists a plan, by its tag (2026-12-04).</summary>
public static class TestPlanKinds
{
    public static ScenarioTestKind Of(ScenarioTestKind? kind) => kind ?? ScenarioTestKind.Manual;
    /// <summary>2026-12-06 (user: «Manual Testing > testplans only show Manual ones»): Manuell testing lists only plans tagged Manuell (and untagged ones);
    /// «Manuell og teknisk» is listed in Teknisk testing.</summary>
    public static bool InManualTesting(ScenarioTestKind? kind) => Of(kind) is ScenarioTestKind.Manual;
    public static bool InTechnicalTesting(ScenarioTestKind? kind) => Of(kind) is ScenarioTestKind.Technical or ScenarioTestKind.Both;
    /// <summary>
    /// 2026-12-06: the tag a plan's cases suggest — every known case tag (own or inherited) Manuell → Manuell, all Teknisk → Teknisk, both present →
    /// Manuell og teknisk; null when no case has a known tag. Only a suggestion: a person decides, and a plan is never retagged by it.
    /// </summary>
    public static ScenarioTestKind? SuggestFrom(IEnumerable<ScenarioTestKind?> caseKinds)
    {
        var known = caseKinds.Where(k => k is ScenarioTestKind.Manual or ScenarioTestKind.Technical).Select(k => k!.Value).Distinct().ToList();
        return known.Count switch { 0 => null, 1 => known[0], _ => ScenarioTestKind.Both };
    }
    /// <summary>The twin of a plan in the other workspace (2026-12-07; shared 2026-12-09 so the page's «Flytt til …» and the server's routing of
    /// wrongly placed scenarios find the same plan): to Teknisk testing «Manuell» reads «Teknisk»; back, «Teknisk» reads «Manuell». A name without
    /// the word is kept.</summary>
    public static string TwinName(string planName, bool toTechnical)
    {
        var name = planName.Trim();
        return toTechnical
            ? System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(name, @"\bManuell\b", "Teknisk"), @"\bmanuell\b", "teknisk")
            : System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(name, @"\bTeknisk\b", "Manuell"), @"\bteknisk\b", "manuell");
    }

    /// <summary>The tag as Manual Testing and Technical Testing show it (Norwegian, as both workspaces are).</summary>
    public static string Label(ScenarioTestKind? kind) => Of(kind) switch
    {
        ScenarioTestKind.Technical => "Teknisk",
        ScenarioTestKind.Both => "Manuell og teknisk",
        _ => "Manuell",
    };
}

/// <summary>Source status of a project plan against the application's current basis, in the manual tester's words.</summary>
public sealed record PlanSourceStatus
{
    /// <summary>"Klar" (current), "Ny kildeversjon" (a newer import exists or the basis changed), "Må gjennomgås" (cases changed/removed/conflicting),
    /// "Kilde mangler" (a source could not be resolved), "Ikke sammenlignet" (no current discovery yet).</summary>
    public string State { get; init; } = "";
    public string Message { get; init; } = "";
    public string? PlanBasisFingerprint { get; init; }
    public string? CurrentBasisFingerprint { get; init; }
    public int Changed { get; init; }
    public int Removed { get; init; }
    public int Unavailable { get; init; }
    public int Conflicts { get; init; }
    public int NewScenarios { get; init; }
    public List<DiscoverySourceMember> NewerSources { get; init; } = [];
}

/// <summary>What kind of difference a newer source basis makes to a saved case (impact separate from wording).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CaseImpactKind { ExpectedResultChanged, ScenarioRemoved, PrerequisiteChanged, RequirementChanged, EvidenceChanged, ConflictIntroduced, WordingOnly, SourceUnavailable, NewScenario }

public sealed record CaseImpact
{
    public string CaseId { get; init; } = "";
    public string Title { get; init; } = "";
    public List<CaseImpactKind> Kinds { get; init; } = [];
    /// <summary>Before → after for the fields that changed (plain text, never raw evidence).</summary>
    public List<CaseImpactChange> Changes { get; init; } = [];
    /// <summary>True when the case was approved or has execution history: the impact needs a person's review.</summary>
    public bool ReviewedBefore { get; init; }
    public string Summary { get; init; } = "";
}

public sealed record CaseImpactChange(string Field, string? Before, string? After);

/// <summary>A reviewable comparison of a plan against the current discovery of its application. Read-only: nothing is rewritten.</summary>
public sealed record PlanImpactAnalysis
{
    public Guid DraftId { get; init; }
    public int PlanRevision { get; init; }
    public DiscoverySourceBasis? PlanBasis { get; init; }
    public DiscoverySourceBasis? CurrentBasis { get; init; }
    public string? CurrentDiscoveryId { get; init; }
    public List<CaseImpact> Cases { get; init; } = [];
    /// <summary>Scenarios of the current basis not in the plan (candidate id, title).</summary>
    public List<CaseImpact> NewScenarios { get; init; } = [];
    public string Summary { get; init; } = "";
}

/// <summary>A reviewer resolves a case's expected-result conflict (chosen claim or own wording, with a rationale).</summary>
public sealed record ResolveConflictRequest(int BaseRevision, string CaseId, string ExpectedResult, string? ChosenCandidateId, string Rationale);

/// <summary>A requirement confirmed for a user story (<see cref="StoryKey"/> = specification file + story number). Who, when and the catalog check
/// are in <see cref="Link"/> as for a case link.</summary>
public sealed record StoryRequirementLink(string StoryKey, ManualRequirementLink Link);

public sealed record StoryRequirementRejection(string StoryKey, RejectedRequirementSuggestion Rejection);

/// <summary>A reviewer's decision on a test-design proposal of a scenario (2026-11-24): rejected or deferred. Accepting adds a case (the existing
/// add-from-variant path), so it is not stored here. Bound to the proposal key, which is derived from the source text: when the source changes,
/// the key no longer matches and the proposal comes back for reconsideration.</summary>
public sealed record TestDesignDecision
{
    public string ScenarioKey { get; init; } = "";
    public string ProposalKey { get; init; } = "";
    public string ProposalTitle { get; init; } = "";
    /// <summary>"Rejected" or "Deferred".</summary>
    public string Decision { get; init; } = "";
    public string? Reason { get; init; }
    public string By { get; init; } = "";
    public DateTimeOffset At { get; init; }
}

public static class TestDesignDecisions
{
    public const string Rejected = "Rejected", Deferred = "Deferred";
}

public sealed record TestPlanDraftSummary(Guid Id, string GuideKey, string PlanName, string? DeliveryLabel, int Revision, int Cases, int Accepted, int NeedsClarification,
    int MissingExpected, int MissingTestData, int Blocked, string UpdatedBy, DateTimeOffset UpdatedAt)
{
    /// <summary>Active (normal work) or Archived (read-only, listed apart; restorable). Deleted plans are never listed.</summary>
    public TestPlanLifecycle Lifecycle { get; init; } = TestPlanLifecycle.Active;
    /// <summary>When and by whom the plan was last archived, restored or deleted (null = never).</summary>
    public DateTimeOffset? LifecycleChangedAt { get; init; }
    public string? LifecycleChangedBy { get; init; }
    /// <summary>Distinct scenarios the plan's cases belong to (hand-written cases without a scenario are not counted).</summary>
    public int Scenarios { get; init; }
    /// <summary>The application the plan follows (logical identity), or null for older plans.</summary>
    public string? ApplicationKey { get; init; }
    public string? ProjectName { get; init; }
    /// <summary>2026-12-03: a permanent plan (<see cref="TestPlanDraft.PermanentKey"/>): it cannot be archived or deleted.</summary>
    public bool Permanent { get; init; }
    /// <summary>2026-12-04: a seeded plan (<see cref="TestPlanDraft.SeedKey"/>): created by BirkNext, otherwise ordinary.</summary>
    public bool Seeded { get; init; }
    /// <summary>2026-12-09: the seed definition the plan came from (links from source checks to its cases); null = not seeded.</summary>
    public string? SeedKey { get; init; }
    /// <summary>2026-12-09: <see cref="TestPlanDraft.Automation"/>.</summary>
    public TestPlanAutomation? Automation { get; init; }
    /// <summary>2026-12-04: the plan is a shared copy of this tester's plan (read-only here), or null.</summary>
    public string? SharedBy { get; init; }
    /// <summary>2026-12-04: this tester shares the plan (others can import it).</summary>
    public bool Published { get; init; }
    /// <summary>The plan's tag (<see cref="TestPlanDraft.Kind"/>); Manual when never tagged.</summary>
    public ScenarioTestKind Kind { get; init; } = ScenarioTestKind.Manual;
    /// <summary>2026-12-07: the plan's status derived from its cases (null from an older server).</summary>
    public TestPlanReadiness? Readiness { get; init; }
    /// <summary>2026-12-10 (Testplaner filter «Gjennomføring»): active cases whose execution method is Automated (null from an older server).</summary>
    public int? AutomatedCases { get; init; }
    /// <summary>2026-12-10: at least one active case names checks of Run API Quality Review (Testplaner badge «Sjekkes av API review»).</summary>
    public bool ApiReviewChecked { get; init; }
    /// <summary>2026-12-11: at least one active case names checks of Pipeline Review (Testplaner badge «Sjekkes av Pipeline Review»).</summary>
    public bool PipelineReviewChecked { get; init; }
    /// <summary>2026-12-11: at least one active case names runs of Integration Quality Review → Skolenærvær (Testplaner badge «Sjekkes av Integration review»).</summary>
    public bool IntegrationReviewChecked { get; init; }
}

/// <summary>
/// A plan's lifecycle (2026-11-23). Archive is the normal way to put a plan away: it is read-only and listed apart until restored. Delete is
/// logical: the plan disappears from every list and cannot be opened, while its content, revisions and frozen snapshots are kept for audit
/// (snapshots are immutable and reference the plan). Only an archived plan can be deleted, after the tester confirms its name.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestPlanLifecycle { Active, Archived, Deleted }

/// <summary>Archive or restore a plan at the revision the tester saw (a changed plan is refused with 409).</summary>
public sealed record TestPlanLifecycleRequest(int BaseRevision, string? Reason = null);

/// <summary>Delete an archived plan: the revision the tester saw and the plan's name typed as confirmation.</summary>
public sealed record DeleteTestPlanRequest(int BaseRevision, string ConfirmName);

/// <summary>A scenario candidate as discovered (one per guide scenario), with its draft preview and filters' facts.</summary>
public sealed record ScenarioCandidate
{
    public ScenarioReference Source { get; init; } = new();
    public string Title { get; init; } = "";
    public string Objective { get; init; } = "";
    /// <summary>The guide's own scenario state label (Suggested, Needs clarification …): guidance, not coverage.</summary>
    public string GuideState { get; init; } = "";
    public string? StageId { get; init; }
    public string? StageTitle { get; init; }
    public List<TestCaseRequirement> Requirements { get; init; } = [];
    public bool HasExpected { get; init; }
    public bool HasTestData { get; init; }
    public bool HasObservation { get; init; }
    public List<ScenarioCorrelation> Correlations { get; init; } = [];
}

/// <summary>An executable definition offered for an explicit link (journey scenario or Critical E2E flow).</summary>
public sealed record ExecutableScenarioOption(ScenarioReference Reference, string Label, string Detail);

/// <summary>A Test Data asset that can be linked (labels and identity only, never values).</summary>
public sealed record TestDataOption(string AssetId, string Alias, string? Label, string Kind, string Approval, string Validation, string? Fingerprint, string? Schema, string? SchemaCheck, string? Environment);

/// <summary>Everything the page needs in one call (no call per card).</summary>
public sealed record TestPlanWorkspace
{
    /// <summary>The project the workspace was read for (project plans); null for the guide-only view.</summary>
    public string? ProjectKey { get; init; }
    public List<TestPlanGuideOption> Guides { get; init; } = [];
    public string? GuideKey { get; init; }
    public TestPlanSourceBasis? Basis { get; init; }
    public List<ScenarioCandidate> Candidates { get; init; } = [];
    public List<TestPlanStage> Stages { get; init; } = [];
    public List<TestPlanDraftSummary> Drafts { get; init; } = [];
    /// <summary>Archived plans of the project / application (read-only until restored). Never part of <see cref="Drafts"/>.</summary>
    public List<TestPlanDraftSummary> ArchivedDrafts { get; init; } = [];
    public List<TestPlanSnapshotSummary> Snapshots { get; init; } = [];
    public List<ExecutableScenarioOption> Executables { get; init; } = [];
    public List<TestDataOption> TestData { get; init; } = [];
    public bool CanWrite { get; init; }
    public string RuleVersion { get; init; } = "";
    /// <summary>Guide source changes since the guide revision (the existing change awareness): candidates for regression review.</summary>
    public List<string> SourceChanges { get; init; } = [];
    /// <summary>The application's current source basis (project workspaces; null when unknown).</summary>
    public DiscoverySourceBasis? CurrentBasis { get; init; }
    /// <summary>Per plan: its source status against the current basis (draft id → status).</summary>
    public Dictionary<Guid, PlanSourceStatus>? PlanStatus { get; init; }
}

public sealed record TestPlanGuideOption(string GuideKey, string Title, string ReviewState);
public sealed record TestPlanStage(string Id, string Title);

public sealed record CreateTestPlanDraftRequest(string GuideKey, string PlanName, string? DeliveryLabel, List<string> ScenarioIds);

/// <summary>A draft save: only human-owned parts are taken from the client; generated content is rebuilt on the server from the recorded
/// guide revision.</summary>
public sealed record SaveTestPlanDraftRequest
{
    public int BaseRevision { get; init; }
    public string PlanName { get; init; } = "";
    public string? DeliveryLabel { get; init; }
    public List<string> ScenarioIds { get; init; } = [];
    public List<TestSuiteDraft> Suites { get; init; } = [];
    public List<TestCaseHumanPart> Cases { get; init; } = [];
    /// <summary>The project's current specification requirements, needed only when a save adds a manual requirement link.</summary>
    public ProjectRequirementCatalog? RequirementCatalog { get; init; }
    /// <summary>Story-level requirement links after this save (null = unchanged). New links are checked like case links; the server records who and when.</summary>
    public List<StoryRequirementLink>? StoryRequirementLinks { get; init; }
    /// <summary>Story-level rejected suggestions after this save (null = unchanged).</summary>
    public List<StoryRequirementRejection>? StoryRejectedSuggestions { get; init; }
    /// <summary>User story translations after this save (null = unchanged); a changed text is marked written by a person.</summary>
    public List<StoryTranslation>? StoryTranslations { get; init; }
    /// <summary>Test-design decisions after this save (null = unchanged); the server records who and when for new ones.</summary>
    public List<TestDesignDecision>? DesignDecisions { get; init; }
    /// <summary>2026-12-02: the plan's scenario edits after this save (null = unchanged); the server keeps only scenarios the plan holds and records who and when.</summary>
    public List<PlanScenarioEdit>? ScenarioEdits { get; init; }
    /// <summary>2026-12-03: the plan description after this save (null = unchanged; empty = removed).</summary>
    public string? Description { get; init; }
}

public sealed record TestCaseHumanPart
{
    public string ScenarioId { get; init; } = "";
    public string SuiteId { get; init; } = "";
    public TestCaseEdits Edits { get; init; } = new();
    public TestCaseRisk Risk { get; init; }
    public List<string> TestDataAssetIds { get; init; } = [];
    /// <summary>Correlation decisions by target key (Confirmed/Rejected); candidates come from the server.</summary>
    public Dictionary<string, CorrelationState> Correlations { get; init; } = [];
    /// <summary>Explicit manual links to executable definitions (target keys).</summary>
    public List<string> ManualLinks { get; init; } = [];
    /// <summary>The case's manually linked requirements after this save (id + specification file). Null = unchanged (an older client). A link the
    /// case does not hold yet must name a requirement of <see cref="SaveTestPlanDraftRequest.RequirementCatalog"/>.</summary>
    public List<ManualRequirementLink>? RequirementLinks { get; init; }
    /// <summary>Translated text after this save, by language (null = unchanged; a language left out is unchanged; an entry with no text removes
    /// that language). The server records who changed it and marks it written by a person.</summary>
    public Dictionary<string, TestCaseTranslation>? Translations { get; init; }
    /// <summary>Suggestions rejected for this case after this save (null = unchanged). The server records who and when for a new rejection.</summary>
    public List<RejectedRequirementSuggestion>? RejectedSuggestions { get; init; }
}

/// <summary>A requirement a tester linked to a saved case (manually confirmed). Identity: requirement id + specification file. Title, who and when
/// are recorded by the server at link time; a manual link is an explicit association, never an execution or a pass.</summary>
public sealed record ManualRequirementLink
{
    public string RequirementId { get; init; } = "";
    public string SpecificationPath { get; init; } = "";
    /// <summary>The requirement text when it was linked (shown if the requirement later leaves the specification).</summary>
    public string Title { get; init; } = "";
    public string LinkedBy { get; init; } = "";
    public DateTimeOffset LinkedAt { get; init; }
    /// <summary>What the server checked the link against when it was made: <see cref="ManualRequirementLinkBasis.BrowserSpecification"/> = the
    /// requirement list the browser parsed from the project's specification and sent with the save. The server does not hold the specification, so
    /// this is a consistency check, not an independent verification. Null for links recorded before the basis was kept.</summary>
    public string? CheckedAgainst { get; init; }
    /// <summary>SHA-256 of that requirement list (requirement id and specification file, sorted), so the list a link was checked against can be
    /// compared with a later one.</summary>
    public string? CatalogFingerprint { get; init; }
    /// <summary>Server-checked links: the server catalog revision and the requirement's wording hash when it was linked (null otherwise).</summary>
    public int? CatalogRevision { get; init; }
    public string? RequirementTextSha256 { get; init; }
    /// <summary>"Scenario" = the requirement applies to the business scenario as a whole (an association, never counted as this case's coverage);
    /// null = the case itself is designed to test it (counted as test design).</summary>
    public string? Scope { get; init; }
    /// <summary>When the tester confirmed a BirkNext suggestion: its evidence strength and why it was suggested (what the tester saw). Null = linked
    /// from the search.</summary>
    public RequirementSuggestionLevel? SuggestionLevel { get; init; }
    public string? SuggestionReason { get; init; }
}

public static class RequirementLinkScope
{
    public const string Scenario = "Scenario";
}

public static class ManualRequirementLinkBasis
{
    public const string BrowserSpecification = BirkNext.Specifications.RequirementLinkProvenance.BrowserSpecification;
    /// <summary>Checked against the server-held catalog captured from the imported specification at Project Import.</summary>
    public const string ServerSpecification = BirkNext.Specifications.RequirementLinkProvenance.ServerSpecification;
}

/// <summary>One requirement of the project's selected specification (parsed by the existing specification parser in the browser).</summary>
public sealed record ProjectRequirementOption(string RequirementId, string Title, string SpecificationPath);

/// <summary>The current project's specification requirements a save may link to. A new manual link must name one of them; the catalog must be
/// the plan's own project (another project's catalog is refused).</summary>
public sealed record ProjectRequirementCatalog
{
    public string ProjectKey { get; init; } = "";
    public List<ProjectRequirementOption> Requirements { get; init; } = [];
}

public sealed record ReviewTestCaseRequest(int BaseRevision, string ScenarioId, TestCaseReviewState State, string? Rationale);

public sealed record SaveTestPlanSnapshotRequest(int ExpectedRevision, string? DeliveryLabel, string? Note);

public sealed record TestPlanSnapshotSummary(Guid Id, Guid DraftId, string GuideKey, int Sequence, string PlanName, string? DeliveryLabel, int DraftRevision, string ContentFingerprint,
    string RuleVersion, int GuideRevision, int Cases, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

/// <summary>A frozen proposal. Stored once; the database refuses any change to it.</summary>
public sealed record TestPlanSnapshot
{
    public TestPlanSnapshotSummary Summary { get; init; } = null!;
    public TestPlanDraft Plan { get; init; } = new();
}

public sealed record SaveTestPlanSnapshotResult(TestPlanSnapshotSummary Snapshot, bool Unchanged, string Message);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CaseChangeKind { Added, Removed, Changed, Unchanged }

/// <summary>What changed in a case. <see cref="Category"/>: ExpectedResult, Requirements, TestData, Preconditions, Steps, Risk, Testability,
/// Review, Suite, Title, Observation, SourceScenario.</summary>
public sealed record CaseFieldChange(string Category, string? Before, string? After);

public sealed record CaseComparison
{
    public string ScenarioId { get; init; } = "";
    public string Title { get; init; } = "";
    public CaseChangeKind Kind { get; init; }
    public List<CaseFieldChange> Changes { get; init; } = [];
    /// <summary>"Potential business-rule change": the expected result changed and both sides are established by a reviewed basis. Otherwise a
    /// change is only "needs review" — a text diff is never declared a behaviour change by itself.</summary>
    public bool PotentialBehaviourChange { get; init; }
    public string Assessment { get; init; } = "";
}

/// <summary>The kind of difference between two snapshots' contexts, kept apart: source, guide (scenario/requirement), review, test data and the
/// suggestion rules. A rule-version change alone is never an application behaviour change.</summary>
public sealed record ContextDifference(string Category, string Before, string After, string Meaning);

public sealed record RegressionRecommendation(string Kind, string ScenarioId, string Title, string Reason);

public sealed record DeliveryComparison
{
    public TestPlanSnapshotSummary From { get; init; } = null!;
    public TestPlanSnapshotSummary To { get; init; } = null!;
    /// <summary>False when the two snapshots belong to different guides (systems): nothing is compared case by case.</summary>
    public bool Comparable { get; init; }
    public string? IncomparableReason { get; init; }
    public List<ContextDifference> Context { get; init; } = [];
    public List<CaseComparison> Cases { get; init; } = [];
    public List<RegressionRecommendation> Recommendations { get; init; } = [];
    [JsonIgnore] public int Added => Cases.Count(c => c.Kind == CaseChangeKind.Added);
    [JsonIgnore] public int Removed => Cases.Count(c => c.Kind == CaseChangeKind.Removed);
    [JsonIgnore] public int Changed => Cases.Count(c => c.Kind == CaseChangeKind.Changed);
    [JsonIgnore] public int Unchanged => Cases.Count(c => c.Kind == CaseChangeKind.Unchanged);
}

/// <summary>The structured export (BirkNext's own JSON document plus the same content as copyable text). Not an Azure DevOps import format.</summary>
public sealed record TestPlanExport(string Format, string FileName, string Json, string Text, List<string> Unresolved, string Boundary);

// ── MT-7: reviewed requirement coverage ─────────────────────────────────────────────────────────────────────
// Which specification requirements a tester has reviewed scenario coverage for. Read from the shared canonical relationship registry (scenario →
// requirement VERIFIES relations proposed from what a System Understanding guide states, decided in Relationship Review) and from Test Plan
// Suggestions reviews. Never test execution: a reviewed scenario says what a tester prepared, not that anything ran or passed.

/// <summary>How far a scenario → requirement association is established.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AssociationTrust
{
    /// <summary>A published (reviewed) guide names the requirement for the scenario.</summary>
    ExplicitSourceReference,
    /// <summary>A person confirmed the association in Relationship Review, on the current evidence.</summary>
    ReviewedCanonicalAssociation,
    /// <summary>Proposed (a guide draft names it, a named test verifies it, several feature packs define the id) or the evidence changed since a decision.</summary>
    SuggestedAssociation,
    /// <summary>A person rejected it; never counted.</summary>
    Rejected,
}

/// <summary>A requirement's reviewed-scenario coverage state. Distinct facts, never one readiness colour.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RequirementCoverageState
{
    /// <summary>A verified association to a scenario a tester accepted for preparation, in its current revision.</summary>
    ReviewedScenarioCoverage,
    /// <summary>A verified association, but no tester accepted the current scenario revision yet.</summary>
    AssociationVerifiedScenarioNotReviewed,
    /// <summary>Only suggested associations (or decisions made on older evidence): Relationship Review decides.</summary>
    NeedsRelationshipReview,
    /// <summary>No scenario in the interpreted guides states or suggests coverage (not "never tested": only no documented scenario).</summary>
    NoDocumentedScenarioCoverage,
}

/// <summary>One scenario → requirement association with its trust, the decision behind it and the tester review of the scenario.</summary>
public sealed record RequirementScenarioAssociation
{
    public string RelationKey { get; init; } = "";
    public string GuideKey { get; init; } = "";
    public string ScenarioId { get; init; } = "";
    public string ScenarioTitle { get; init; } = "";
    public string RequirementKey { get; init; } = "";
    public string RequirementId { get; init; } = "";
    public AssociationTrust Trust { get; init; }
    public string RuleId { get; init; } = "";
    public string Resolution { get; init; } = "";
    public string ReviewState { get; init; } = "";
    public string Explanation { get; init; } = "";
    public string? Reviewer { get; init; }
    public DateTimeOffset? DecidedAt { get; init; }
    /// <summary>"Approved", "Approved for an earlier scenario revision", "Not reviewed", "No draft".</summary>
    public string ScenarioReview { get; init; } = "";
    public bool ScenarioReviewCurrent { get; init; }
    public Guid? DraftId { get; init; }
    public string? ScenarioReviewedBy { get; init; }
    public DateTimeOffset? ScenarioReviewedAt { get; init; }
    /// <summary>The guide's scenario changed after the interpretation that proposed this association: re-run Analyze relationships.</summary>
    public bool InterpretationOutdated { get; init; }
    [JsonIgnore] public bool Verified => Trust is AssociationTrust.ExplicitSourceReference or AssociationTrust.ReviewedCanonicalAssociation;
}

public sealed record RequirementCoverageRow
{
    public string RequirementKey { get; init; } = "";
    public string RequirementId { get; init; } = "";
    public string? Module { get; init; }
    public string? Feature { get; init; }
    public string Title { get; init; } = "";
    public RequirementCoverageState State { get; init; }
    public string Reason { get; init; } = "";
    public List<RequirementScenarioAssociation> Associations { get; init; } = [];
}

/// <summary>Reviewed requirement coverage for one project scope. <see cref="Known"/> is false (and every count is meaningless) when no
/// interpretation of the scope includes both specification requirements and System Understanding scenarios.</summary>
public sealed record RequirementCoverageView
{
    public string Scope { get; init; } = "";
    public bool Known { get; init; }
    public string? UnknownReason { get; init; }
    public Guid? InterpretationId { get; init; }
    public DateTimeOffset? InterpretedAt { get; init; }
    public int Requirements { get; init; }
    public int Reviewed { get; init; }
    public int VerifiedNotReviewed { get; init; }
    public int NeedsReview { get; init; }
    public int NoScenario { get; init; }
    public List<RequirementCoverageRow> Rows { get; init; } = [];
    /// <summary>Every association by scenario (for Test Plan Suggestions), including rejected ones as history.</summary>
    public List<RequirementScenarioAssociation> Associations { get; init; } = [];
    /// <summary>Guide scenarios in the interpretation with no association at all (scenario without a requirement).</summary>
    public List<string> ScenariosWithoutRequirement { get; init; } = [];
    public string Boundary { get; init; } = RequirementCoverageBoundary;

    public const string RequirementCoverageBoundary = "Reviewed scenario coverage means a tester reviewed a scenario that a verified association links to the requirement. It is not test execution, not a passed test and not an Azure DevOps Test Case.";
}

// ── Prepared test cases in Test Coverage and Requirements Traceability ─────────────────────────────────────────
// Saved project test cases (prepared from discovery or written by hand) as test-design evidence. One identity per saved case
// (draft id + case id); a requirement link only from the case's own evidence (the specification file and id it was prepared from), never
// from similarity; a prepared or approved case is never an executed or passed test. Read-only: plans stay owned by Test Plan Suggestions.

/// <summary>Where a saved case stands in Test Plan Suggestions. Approved = accepted for preparation (a BirkNext review decision).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PreparedCaseStage { Prepared, NeedsClarification, Approved, Excluded, Superseded }

/// <summary>What the requirement link of a case rests on.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PreparedCaseLinkBasis
{
    /// <summary>The case was prepared from this requirement or from an acceptance scenario of the same specification that names it.</summary>
    SpecificationEvidence,
    /// <summary>An Integration Journey declares the requirement id, without naming a specification file.</summary>
    JourneyReference,
    /// <summary>A System Understanding guide business rule: not a specification requirement (MT-7) and never requirement coverage.</summary>
    GuideBusinessRule,
    /// <summary>A tester linked the case to the requirement by hand in Test Plan Suggestions (manually confirmed association).</summary>
    ManualConfirmation,
}

/// <summary>Whether a requirement link holds against the reviewed specification now.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PreparedLinkValidity
{
    /// <summary>The requirement is in the reviewed specification.</summary>
    Current,
    /// <summary>The link names the reviewed specification file, but the requirement is no longer in it (removed or renamed): kept, never counted.</summary>
    RequirementNotFound,
    /// <summary>The link names another specification file than the one reviewed.</summary>
    OtherSpecification,
    /// <summary>No specification is being reviewed, so the link cannot be checked.</summary>
    NotChecked,
    /// <summary>Not a specification requirement (a guide business rule or a journey's declared id).</summary>
    NotARequirement,
}

/// <summary>One requirement a case names, and whether it counts as test-design coverage of the reviewed specification (with the reason).</summary>
/// <remarks>Title, Validity, LinkedBy and LinkedAt are empty on results stored before manual linking.</remarks>
public sealed record PreparedCaseRequirementLink(string RequirementId, string? SpecificationPath, PreparedCaseLinkBasis Basis, bool Counted, string Explanation,
    string? Title = null, PreparedLinkValidity? Validity = null, string? LinkedBy = null, DateTimeOffset? LinkedAt = null)
{
    [JsonIgnore] public bool Manual => Basis == PreparedCaseLinkBasis.ManualConfirmation;
}

public sealed record PreparedCaseTrace
{
    /// <summary>The single identity of the saved case: "{draft id:N}/{case id}".</summary>
    public string CaseKey { get; init; } = "";
    public Guid DraftId { get; init; }
    public string CaseId { get; init; } = "";
    public string PlanName { get; init; } = "";
    public int PlanRevision { get; init; }
    public string Title { get; init; } = "";
    public ScenarioSourceKind SourceKind { get; init; }
    /// <summary>The discovery capability the case was prepared from (specification, ui-source …); null for a manual case.</summary>
    public string? Capability { get; init; }
    public PreparedCaseStage Stage { get; init; }
    public string StageLabel { get; init; } = "";
    /// <summary>"Not executed", or the latest completed manual run's outcome in words (Manual Testing → Execute &amp; document).</summary>
    public string Execution { get; init; } = PreparedCaseTraceView.NotExecuted;
    /// <summary>The case's latest completed manual run (null = never completed); an abandoned run never counts.</summary>
    public ManualRunSummary? LatestRun { get; init; }
    /// <summary>False when the latest run executed an earlier revision of the case (its content changed since).</summary>
    public bool LatestRunCurrent { get; init; }
    /// <summary>A manual run of this case is in progress.</summary>
    public bool RunInProgress { get; init; }
    /// <summary>The latest completed run actually exercised the case (Passed or Failed); Blocked and Not run do not.</summary>
    [JsonIgnore] public bool Executed => LatestRun is { } r && ManualRunRules.Executed(r.State, r.Outcome);
    [JsonIgnore] public bool Passed => LatestRun is { Outcome: ManualRunOutcome.Passed } && Executed;
    public List<PreparedCaseRequirementLink> Requirements { get; init; } = [];
    /// <summary>2026-12-06: the tag a person chose for THIS case (Manuell or Teknisk); null = none (it may inherit its scenario's — computed by the
    /// reader, never stored here). Read by the requirement coverage rule (<see cref="RequirementTagCoverage"/>).</summary>
    public ScenarioTestKind? TestKind { get; init; }
    /// <summary>The specification acceptance scenario the case was prepared from (the same id Test Coverage lists as a QA test), if any.</summary>
    public string? SpecificationScenarioId { get; init; }
    /// <summary>UI automation flows the case comes from or a reviewer confirmed (their runs are the flow's, never this case's).</summary>
    public List<string> CriticalE2EFlowIds { get; init; } = [];
    /// <summary>Drill-down to the case in Test Plan Suggestions.</summary>
    public string Href { get; init; } = "";
    [JsonIgnore] public bool Counted => Requirements.Any(r => r.Counted);
}

/// <summary>One requirement of the reviewed specification with the saved cases that cover it by evidence (counted once, however many cases).</summary>
public sealed record PreparedRequirementTrace
{
    public string RequirementId { get; init; } = "";
    public string? SpecificationPath { get; init; }
    public int ApprovedCases { get; init; }
    public int PreparedCases { get; init; }
    /// <summary>"Approved test case" or "Prepared, not approved yet".</summary>
    public string State { get; init; } = "";
    public List<string> CaseKeys { get; init; } = [];
    /// <summary>The requirement text from the reviewed specification (null when the view was not given it).</summary>
    public string? Title { get; init; }
    /// <summary>Cases linked by their own evidence (automatically identified) and by a tester (manually confirmed); a case with both counts in each.</summary>
    public int AutomaticCases { get; init; }
    public int ManualCases { get; init; }
    /// <summary>"Not executed", or how many of the covering cases were executed in a completed manual run and with which outcome.</summary>
    public string Execution { get; init; } = PreparedCaseTraceView.NotExecuted;
    /// <summary>Covering cases whose latest completed manual run executed them (Passed or Failed), and how many of those passed / failed.</summary>
    public int ExecutedCases { get; init; }
    public int PassedCases { get; init; }
    public int FailedCases { get; init; }
}

/// <summary>A requirement of the reviewed specification no active saved case covers (no test design yet).</summary>
public sealed record PreparedRequirementGap(string RequirementId, string? Title);

/// <summary>
/// A requirement a tester confirmed for a whole user story (Plan &amp; prepare → story card → Requirements). An association with the story, shown
/// apart: never inherited by the story's scenarios or cases and never counted as test design or coverage.
/// </summary>
public sealed record PreparedStoryAssociation(string StoryKey, string? StoryId, string? StoryTitle, string RequirementId, string? SpecificationPath, string? Title,
    string LinkedBy, DateTimeOffset LinkedAt, PreparedLinkValidity? Validity, string PlanName, string Href);

public sealed record PreparedCaseTraceView
{
    public string ProjectKey { get; init; } = "";
    /// <summary>The specification file(s) links are counted against; empty = no specification was given, so no link is counted.</summary>
    public List<string> SpecificationPaths { get; init; } = [];
    public int Plans { get; init; }
    public int Cases { get; init; }
    /// <summary>Cases with at least one counted requirement link.</summary>
    public int LinkedCases { get; init; }
    /// <summary>Cases with no counted link (visible, never counted as requirement coverage).</summary>
    public int UnlinkedCases { get; init; }
    public int RequirementsWithApprovedCase { get; init; }
    public int RequirementsWithPreparedCaseOnly { get; init; }
    public List<PreparedCaseTrace> CaseList { get; init; } = [];
    public List<PreparedRequirementTrace> Requirements { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
    /// <summary>How many requirements the reviewed specification has; null when the view was not given the specification's requirements.</summary>
    public int? SpecificationRequirements { get; init; }
    /// <summary>Requirements of the reviewed specification with no counted case (empty when <see cref="SpecificationRequirements"/> is null).</summary>
    public List<PreparedRequirementGap> WithoutTestDesign { get; init; } = [];
    /// <summary>Requirements confirmed for a user story as a whole: shown, never counted (see <see cref="PreparedStoryAssociation"/>).</summary>
    public List<PreparedStoryAssociation> StoryAssociations { get; init; } = [];
    /// <summary>Manual links whose requirement is no longer in the reviewed specification (kept with the case, not counted).</summary>
    public int StaleManualLinks { get; init; }
    /// <summary>Cases executed in a completed manual run (latest run Passed or Failed), and how many passed. Test design never adds to these.</summary>
    public int ExecutedCases { get; init; }
    public int PassedCases { get; init; }
    /// <summary>Requirements with at least one executed covering case, and with at least one passed covering case.</summary>
    public int RequirementsExecuted { get; init; }
    public int RequirementsPassed { get; init; }
    public string Boundary { get; init; } = TraceBoundary;
    /// <summary>Integration testing of the requirements: confirmed requirement ↔ journey links, the suites prepared for those journeys and each
    /// suite's recorded outcome. Kept apart from the manual counts above (never added to them, so nothing is counted twice).</summary>
    public List<RequirementIntegrationTrace> Integration { get; init; } = [];

    public const string NotExecuted = "Not executed";
    public const string TraceBoundary = "Prepared and approved test cases are test design, not test execution. Execution is only what a tester recorded in a completed manual run (Manual Testing → Execute & document). A requirement counts only when the case's own evidence names it in the reviewed specification or a tester linked the case to it.";
}

/// <summary>A requirement a person linked to a declared integration journey, with the suites prepared for that journey.</summary>
public sealed record RequirementIntegrationTrace(string RequirementId, string SpecificationPath, string RequirementTitle, string JourneyId, string JourneyName,
    int LinkedAtJourneyRevision, int CurrentJourneyRevision, List<IntegrationSuiteTrace> Suites);

/// <summary>One suite prepared for the journey: its revision and the outcome its recorded runs give (never inferred from preparation).</summary>
public sealed record IntegrationSuiteTrace(Guid SuiteId, string Name, int Revision, string Outcome, bool Executed, string Href);

/// <summary>The specification a requirements view reads, for counting case links against it (Requirements Traceability).</summary>
public sealed record PreparedCaseTraceRequest(List<string> SpecificationPaths, List<string>? RequirementIds, Dictionary<string, string>? RequirementTitles = null);

// ── Plan version history (append-only revisions of a draft) ───────────────────────────────────────────────────────────

/// <summary>One saved revision of a test plan: who saved it, when, why, and how many cases it held. <see cref="Current"/> marks the draft's revision.</summary>
public sealed record TestPlanRevisionSummary(int Revision, string Reason, string SavedBy, DateTimeOffset SavedAt, string PlanName, int Cases, bool Current);

/// <summary>Restores an earlier revision as a new revision (never rewriting history). <see cref="BaseRevision"/> is the draft revision the tester saw.</summary>
public sealed record RestoreTestPlanRevisionRequest(int BaseRevision, int Revision);

/// <summary>A scenario planned in a suite of a plan without requiring a test case (2026-11-26). Not a case: no steps, approval, readiness or
/// execution of its own; never exported to Azure DevOps as a test case. The scenario's own text is kept as it was when it was planned.</summary>
public sealed record PlannedScenario
{
    /// <summary>The discovered scenario's id (the plan's occurrence key; the same id a case prepared from it carries as its scenario).</summary>
    public string ScenarioId { get; init; } = "";
    public string? SourceIdentity { get; init; }
    public string Title { get; init; } = "";
    public string? ExpectedBehaviour { get; init; }
    public string? StoryKey { get; init; }
    public string? StoryId { get; init; }
    public int? NumberInStory { get; init; }
    public string? SpecificationPath { get; init; }
    public string? SnapshotKey { get; init; }
    public string SuiteId { get; init; } = "";
    public int Order { get; init; }
    public string AddedBy { get; init; } = "";
    public DateTimeOffset AddedAt { get; init; }
}

/// <summary>
/// Phase 2 / D3 (docs/birknext-phase2-cross-module-decisions-2026-11-30.md): the finding of a specialist review a test case was prepared from — which
/// review, which stored run, the finding's stable key there, and what it said when the case was prepared. A reference, never a result: the case starts
/// «not run» like any other, and the finding keeps its own state in its review.
/// </summary>
public sealed record TestCaseOrigin
{
    public const string ApiQualityReview = "api-quality-review";
    public const string FrontendQualityReview = "frontend-quality-review";
    public const string IntegrationReview = "integration-review";
    /// <summary>2026-12-02: a reviewed group of a developer-test review plan (RunId = the review plan, FindingKey = the group id).</summary>
    public const string DeveloperTestReview = "developer-test-review";
    /// <summary>2026-12-14: a suggested technical case of a Story closure check (RunId = the work item id, FindingKey = the proposal key).</summary>
    public const string StoryClosure = "story-closure";
    public static readonly IReadOnlyList<string> Reviews = [ApiQualityReview, FrontendQualityReview, IntegrationReview, DeveloperTestReview, StoryClosure];

    public string Review { get; init; } = "";
    /// <summary>The stored run the finding was read from (AQR / FQR stored run id, IQR run id).</summary>
    public string RunId { get; init; } = "";
    /// <summary>The finding's stable key in its review (AQR TechnicalFindingRules.Key, FQR logical issue id, IQR finding key).</summary>
    public string FindingKey { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Severity { get; init; }
    public string? EnvironmentId { get; init; }
    public DateTimeOffset PreparedAt { get; init; }
    public string? PreparedBy { get; init; }

    /// <summary>One case per finding and plan: the same finding prepared again returns the existing case.</summary>
    public string Key => $"{Review}|{FindingKey}";

    public static string ReviewLabel(string review) => review switch
    {
        ApiQualityReview => "API Quality Review",
        FrontendQualityReview => "Frontend Quality Review",
        IntegrationReview => "Integration Review",
        DeveloperTestReview => "Utviklertestgjennomgang",
        StoryClosure => "Lukkesjekk",
        _ => review,
    };
}

/// <summary>A case prepared from a finding, where it is (for the review's link back to its case).</summary>
public sealed record FindingOriginLink(string OriginKey, Guid DraftId, string PlanName, string CaseId, string CaseTitle);

/// <summary>2026-12-04: where a seeded plan of this project's application is: Active, Archived, Deleted (a tester deleted it; «Hent på nytt fra
/// BirkNext» brings a fresh copy back) or Missing (not created yet; it is created the next time the project is opened).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum SeededPlanLifecycle { Active, Archived, Deleted, Missing }

/// <summary>One seeded plan definition that matches the project, and the state of its plan.</summary>
public sealed record SeededPlanState(string Key, string PlanName, string? DeliveryLabel, int Cases, SeededPlanLifecycle State);

// ── Source update flow (2026-12-06) ──────────────────────────────────────────────────────────────────────────────────────────────────────────
// One engine for every testplan, seeded and protected ones included: Detect (a scenario, requirement, success criterion, document section or the
// plan definition changed) → Propose (the case's numbers the source changed, or the definition's new text) → Decide (a person uses the proposal or
// keeps the text) → the new version becomes the case's baseline. Nothing is applied automatically; the flow exists only while a change is pending.

/// <summary>A newer version of a seeded or protected plan's case in BirkNext's definition, waiting for a person to use it or keep the plan's text.</summary>
public sealed record PermanentCaseUpdate
{
    public string Fingerprint { get; init; } = "";
    public string Title { get; init; } = "";
    public string Purpose { get; init; } = "";
    public string? Preconditions { get; init; }
    public List<string> Steps { get; init; } = [];
    public List<string?> StepExpected { get; init; } = [];
    public string? ExpectedResult { get; init; }
    public PerformanceCaseDetails? Performance { get; init; }
    public DateTimeOffset DetectedAt { get; init; }
}

/// <summary>One change the source made that the case rests on.</summary>
public sealed record SourceChangeItem(string Ref, string Kind, string Label, string Id, string? Before, string? After, bool Gone);

/// <summary>A number the source changed («5» → «3»), paired by position in the changed passage.</summary>
public sealed record SourceChangeNumber(string Before, string After);

/// <summary>A proposed new text for one field of the case.</summary>
public sealed record SourceChangeProposal(string Field, string Label, string Before, string After);

/// <summary>The pending changes of one case, and what BirkNext proposes.</summary>
public sealed record SourceChangeReview(List<SourceChangeItem> Changes, List<SourceChangeNumber> Numbers, List<SourceChangeProposal> Proposals, bool Unpaired,
    PermanentCaseUpdate? Definition)
{
    public bool Pending => Changes.Count > 0 || Definition is not null;
    public bool CanApply => Proposals.Count > 0;
}

public static class SourceChangeProposals
{
    /// <summary>The «all pending changes of the case» reference for <see cref="ConfirmSourceLinkRequest"/>.</summary>
    public const string AllRef = "*";

    // A number: «10 000» (thousands with a space or no-break space), «2,5», «500». Not a part of an id («SC-010»), a label («p95») or a word.
    private static readonly System.Text.RegularExpressions.Regex Number = new(
        @"(?<![\w.,\-])(?:\d{1,3}(?:[  ]\d{3})+|\d+(?:[.,]\d+)?)(?![\w\-]|[.,]\d)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static string Normal(string n) => n.Replace(" ", "").Replace(" ", "").Replace(',', '.');

    /// <summary>The numbers a passage changed, paired by position; null when the passage gained or lost numbers (no safe pairing).</summary>
    public static List<SourceChangeNumber>? NumberChanges(string? before, string? after)
    {
        var a = Number.Matches(before ?? "").Select(m => m.Value).ToList();
        var b = Number.Matches(after ?? "").Select(m => m.Value).ToList();
        if (a.Count != b.Count) return null;
        return [.. a.Zip(b).Where(p => Normal(p.First) != Normal(p.Second)).Select(p => new SourceChangeNumber(p.First, p.Second))
            .DistinctBy(p => Normal(p.Before))];
    }

    private static string Replace(string text, IReadOnlyList<SourceChangeNumber> numbers) =>
        numbers.Count == 0 ? text : Number.Replace(text, m => numbers.FirstOrDefault(n => Normal(n.Before) == Normal(m.Value))?.After ?? m.Value);

    /// <summary>The changes pending on a case: changed or uncertain scenarios, and changed or removed passages.</summary>
    public static List<SourceChangeItem> Changes(TestCaseDraft c) =>
    [
        .. (c.SourceLinks ?? []).Where(l => l.NeedsReview).Select(l => new SourceChangeItem(l.Ref, "scenario", "Akseptansescenario", $"{l.StoryId} AC {l.Number}",
            Join(l.BaselineTitle, l.BaselineThen), Join(l.Title, l.Then), !l.Found)),
        .. (c.DocumentLinks ?? []).Where(l => l.NeedsReview).Select(l => new SourceChangeItem(l.Ref, l.Kind, CaseDocumentLinkKind.Label(l.Kind), l.Id,
            l.BaselineText, l.Text, l.Gone)),
    ];

    private static string? Join(string? title, string? then) => string.Join(" — ", new[] { title, then }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } s ? s : null;

    /// <summary>The case's pending changes and the proposal: a newer definition's text, else its numbers the source changed, field by field.</summary>
    public static SourceChangeReview Review(TestCaseDraft c)
    {
        var changes = Changes(c);
        var numbers = new List<SourceChangeNumber>();
        var unpaired = false;
        foreach (var ch in changes.Where(x => !x.Gone && x.Before is not null && x.After is not null))
        {
            if (NumberChanges(ch.Before, ch.After) is { } pairs) numbers.AddRange(pairs);
            else unpaired = true;
        }
        // Two passages that move one number to different values cannot both be applied: such a number is left to the person.
        var conflicting = numbers.GroupBy(n => Normal(n.Before)).Where(g => g.Select(x => Normal(x.After)).Distinct().Count() > 1).Select(g => g.Key).ToHashSet();
        numbers = [.. numbers.Where(n => !conflicting.Contains(Normal(n.Before))).DistinctBy(n => Normal(n.Before))];
        if (conflicting.Count > 0) unpaired = true;
        var proposals = new List<SourceChangeProposal>();
        if (c.DefinitionUpdate is { } d)
        {
            void Def(string field, string label, string? now, string? next)
            {
                if (!string.Equals((now ?? "").Trim(), (next ?? "").Trim(), StringComparison.Ordinal)) proposals.Add(new(field, label, now ?? "", next ?? ""));
            }
            Def("title", "Tittel", c.EffectiveTitle, d.Title);
            Def("purpose", "Formål", c.EffectivePurpose, d.Purpose);
            Def("preconditions", "Forutsetninger", c.EffectivePreconditions, d.Preconditions);
            var steps = c.EffectiveSteps; var expected = c.EffectiveStepExpected;
            for (var i = 0; i < Math.Max(steps.Count, d.Steps.Count); i++)
            {
                Def($"step:{i}", $"Steg {i + 1}", steps.ElementAtOrDefault(i), d.Steps.ElementAtOrDefault(i));
                Def($"expected:{i}", $"Forventet resultat, steg {i + 1}", expected.ElementAtOrDefault(i), d.StepExpected.ElementAtOrDefault(i));
            }
            Def("perf:acceptance", "Akseptkriterier (ytelse)", c.Edits.Performance?.AcceptanceCriteria, d.Performance?.AcceptanceCriteria);
            Def("perf:workload", "Last (ytelse)", c.Edits.Performance?.Workload, d.Performance?.Workload);
        }
        else if (numbers.Count > 0)
        {
            void Field(string field, string label, string? text)
            {
                if (string.IsNullOrEmpty(text)) return;
                var after = Replace(text, numbers);
                if (!string.Equals(after, text, StringComparison.Ordinal)) proposals.Add(new(field, label, text, after));
            }
            Field("title", "Tittel", c.EffectiveTitle);
            Field("purpose", "Formål", c.EffectivePurpose);
            Field("preconditions", "Forutsetninger", c.EffectivePreconditions);
            var steps = c.EffectiveSteps; var expected = c.EffectiveStepExpected;
            for (var i = 0; i < steps.Count; i++)
            {
                Field($"step:{i}", $"Steg {i + 1}", steps[i]);
                Field($"expected:{i}", $"Forventet resultat, steg {i + 1}", expected.ElementAtOrDefault(i));
            }
            if (steps.Count == 0) Field("expected", "Forventet resultat", c.EffectiveExpected);
            if (c.Edits.Performance is { } p)
            {
                Field("perf:acceptance", "Akseptkriterier (ytelse)", p.AcceptanceCriteria);
                Field("perf:workload", "Last (ytelse)", p.Workload);
                Field("perf:concurrency", "Samtidighet (ytelse)", p.Concurrency);
                Field("perf:rate", "Ankomstrate (ytelse)", p.ArrivalRate);
                Field("perf:volume", "Datamengde (ytelse)", p.DataVolume);
            }
        }
        return new(changes, numbers, proposals, unpaired, c.DefinitionUpdate);
    }

    /// <summary>The case's edits with the proposal applied (a newer definition's text, or the changed numbers). Only text fields change.</summary>
    public static TestCaseEdits Apply(TestCaseDraft c, SourceChangeReview review)
    {
        if (review.Definition is { } d)
            return c.Edits with
            {
                Title = d.Title, Purpose = d.Purpose, Preconditions = d.Preconditions, Steps = [.. d.Steps], StepExpected = [.. d.StepExpected],
                ExpectedResult = d.ExpectedResult, Performance = d.Performance ?? c.Edits.Performance,
            };
        if (review.Numbers.Count == 0) return c.Edits;
        var n = review.Numbers;
        string? R(string? s) => s is null ? null : Replace(s, n);
        var steps = c.EffectiveSteps.Select(s => Replace(s, n)).ToList();
        var expected = c.EffectiveStepExpected.Select(R).ToList();
        var stepsChanged = !steps.SequenceEqual(c.EffectiveSteps) || !expected.SequenceEqual(c.EffectiveStepExpected);
        return c.Edits with
        {
            Title = R(c.EffectiveTitle) is { } t && t != c.EffectiveTitle ? t : c.Edits.Title,
            Purpose = R(c.EffectivePurpose) is { } p && p != c.EffectivePurpose ? p : c.Edits.Purpose,
            Preconditions = R(c.EffectivePreconditions) is { } pre && pre != c.EffectivePreconditions ? pre : c.Edits.Preconditions,
            ExpectedResult = R(c.EffectiveExpected) is { } e && e != c.EffectiveExpected ? e : c.Edits.ExpectedResult,
            Steps = stepsChanged ? steps : c.Edits.Steps,
            StepExpected = stepsChanged ? expected : c.Edits.StepExpected,
            Performance = c.Edits.Performance is { } perf ? perf with
            {
                AcceptanceCriteria = R(perf.AcceptanceCriteria), Workload = R(perf.Workload), Concurrency = R(perf.Concurrency), ArrivalRate = R(perf.ArrivalRate),
                DataVolume = R(perf.DataVolume),
            } : null,
        };
    }
}

/// <summary>2026-12-09 «Tilbakestill til BirkNext-standard»: the plan after the reset and what it did — BirkNext's cases given their original
/// content again, removed BirkNext cases added back, and the testers' own cases kept as they are.</summary>
public sealed record TestPlanResetToDefaultResult(TestPlanDraft Plan, int Reset, int Restored, int Kept);
