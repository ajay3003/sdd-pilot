using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

// ── Manual test execution (Manual Testing → Execute & document) ──────────────────────────────────────────────────
// A manual run executes ONE saved test case (plan id + case id) as it stood when the run started: the steps, expected results and the case's
// content fingerprint are pinned in the run, so a later edit of the case never rewrites a past result. Outcomes are recorded by a person only
// (never generated). Evidence is a link, a note naming where it is kept, or a file attached to the run (size- and type-limited, stored with the run's
// project). A defect is a local observation, optionally referencing an existing external work item; nothing is written to Azure DevOps. After a
// run is completed its steps, outcome and original evidence are final; a defect's status can still be followed up (with an audit history) and
// further evidence can be attached, marked as added after completion.

/// <summary>Where a run stands in its own lifecycle (separate from the case's preparation state and from the run's outcome).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManualRunState { InProgress, Completed, Abandoned }

/// <summary>A tester's decision for one step. A step without a decision has a null outcome ("not decided yet").</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManualStepOutcome { Pass, Fail, Blocked, NotRun }

/// <summary>The run's overall outcome, rolled up from the step decisions when the run is completed (<see cref="ManualRunRules.Rollup"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManualRunOutcome { NotDecided, Passed, Failed, Blocked, NotRun }

/// <summary>One step as pinned at the start of the run, with the tester's decision and observation.</summary>
public sealed record ManualRunStep
{
    public int Number { get; init; }
    public string Action { get; init; } = "";
    public string? Expected { get; init; }
    public ManualStepOutcome? Outcome { get; init; }
    public string? Actual { get; init; }
    public DateTimeOffset? RecordedAt { get; init; }
}

/// <summary>How a piece of evidence is referenced. Never an uploaded file.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManualEvidenceKind
{
    /// <summary>An http(s) link to where the evidence is kept (a screenshot in a team share, a log in a tool).</summary>
    Link,
    /// <summary>A plain description of where the evidence is kept (file name, folder, ticket) — not a link, not an upload.</summary>
    Note,
    /// <summary>A file attached to the run (screenshot, PDF, log): <see cref="ManualRunEvidence.Reference"/> is the attachment id.</summary>
    Attachment,
}

/// <summary>An attached evidence file as stored (metadata only). <paramref name="ScanStatus"/> is "not-scanned" unless a malware scanner ran.</summary>
public sealed record ManualRunAttachmentInfo(Guid Id, string FileName, string OriginalFileName, string ContentType, long Size, string Sha256, string AddedBy, DateTimeOffset AddedAt,
    string ScanStatus, DateTimeOffset? WithdrawnAt, string? WithdrawnBy, string? WithdrawReason);

public sealed record WithdrawAttachmentRequest(string Reason);

/// <summary>2026-12-03: what a plan attachment belongs to — a test case (reference screenshot) or a scenario occurrence in Testgjennomføring.</summary>
public static class PlanAttachmentKinds
{
    public const string Case = "case", Execution = "execution";
}

/// <summary>A file on a test plan (metadata only). <paramref name="TargetKey"/> is the case id or the occurrence key.</summary>
public sealed record PlanAttachmentInfo(Guid Id, string Kind, string TargetKey, string? Label, string FileName, string ContentType, long Size, string Sha256, string AddedBy,
    DateTimeOffset AddedAt, string ScanStatus, DateTimeOffset? WithdrawnAt, string? WithdrawnBy, string? WithdrawReason)
{
    public bool IsImage => ContentType.StartsWith("image/", StringComparison.Ordinal);
}

public sealed record ManualRunEvidence
{
    /// <summary>Assigned by the server when the reference is saved; empty for a new one.</summary>
    public string Id { get; init; } = "";
    /// <summary>The step it belongs to; null = the whole run.</summary>
    public int? Step { get; init; }
    public ManualEvidenceKind Kind { get; init; }
    public string Label { get; init; } = "";
    public string Reference { get; init; } = "";
    public string AddedBy { get; init; } = "";
    public DateTimeOffset AddedAt { get; init; }
    /// <summary>For an attachment: the original file name, its type and size in bytes.</summary>
    public string? FileName { get; init; }
    public string? ContentType { get; init; }
    public long? Size { get; init; }
    /// <summary>Attached after the run was completed (follow-up evidence); the run's original evidence is never replaced.</summary>
    public bool AddedAfterCompletion { get; init; }
}

/// <summary>Open → Ready for retest (fixed, waiting for a retest) → Closed; a closed or ready defect can be reopened. Changes after completion are
/// recorded in <see cref="ManualRunDefect.History"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ManualDefectStatus { Open, Closed, ReadyForRetest }

/// <summary>One change of a defect's status after it was recorded: who, when, from what to what, why, and (optionally) the retest run that
/// verified it.</summary>
public sealed record ManualDefectEvent(DateTimeOffset At, string By, ManualDefectStatus From, ManualDefectStatus To, string? Note, Guid? RetestRunId = null,
    string? ExternalReference = null);

/// <summary>A defect observed during the run, recorded in BirkNext (a local observation). <see cref="ExternalReference"/> optionally names an
/// existing work item (an Azure DevOps id or an https link) the tester registered elsewhere; BirkNext never creates or changes it.</summary>
public sealed record ManualRunDefect
{
    public string Id { get; init; } = "";
    public int? Step { get; init; }
    public string Title { get; init; } = "";
    public string? Description { get; init; }
    public string? Reproduction { get; init; }
    public string? Expected { get; init; }
    public string? Actual { get; init; }
    /// <summary>Free choice from <see cref="ManualRunRules.Severities"/>; null = not assessed.</summary>
    public string? Severity { get; init; }
    public ManualDefectStatus Status { get; init; }
    public string? ExternalReference { get; init; }
    public string RecordedBy { get; init; } = "";
    public DateTimeOffset RecordedAt { get; init; }
    /// <summary>Status changes after the defect was recorded (follow-up), oldest first; omitted when there are none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ManualDefectEvent>? History { get; init; }
}

public sealed record ManualTestRun
{
    public Guid Id { get; init; }
    public string ProjectKey { get; init; } = "";
    public Guid DraftId { get; init; }
    public string CaseId { get; init; } = "";
    /// <summary>The saved case's identity: "{draft id:N}/{case id}" (the same key Test Coverage and Requirements Traceability use).</summary>
    public string CaseKey { get; init; } = "";
    public string PlanName { get; init; } = "";
    /// <summary>The plan revision and the case content fingerprint the run executed (pinned at start).</summary>
    public int PlanRevision { get; init; }
    public string CaseFingerprint { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Preconditions { get; init; }
    public string? ExpectedResult { get; init; }
    /// <summary>The requirements the case was linked to (automatic and manual) when the run started.</summary>
    public List<string> RequirementIds { get; init; } = [];
    /// <summary>Test Data the case named when the run started (alias and asset id; never values).</summary>
    public List<string> TestData { get; init; } = [];
    /// <summary>Where the test was run, as the tester names it (free text, e.g. "QA", "Test environment 2"); null = not stated.</summary>
    public string? Environment { get; init; }
    /// <summary>V4 round 9: the test environment the run was started in (its server-side binding was checked at start). Null for runs started
    /// before environments were validated — those may still be completed (existing history is preserved).</summary>
    public string? ExecutionEnvironmentId { get; init; }
    /// <summary>V4 round 9: the exact source version (import id) the environment ran when the run was started.</summary>
    public string? ExecutionImportId { get; init; }
    public string Tester { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public ManualRunState State { get; init; }
    public ManualRunOutcome Outcome { get; init; }
    public string? AbandonReason { get; init; }
    public string? Notes { get; init; }
    public List<ManualRunStep> Steps { get; init; } = [];
    public List<ManualRunEvidence> Evidence { get; init; } = [];
    public List<ManualRunDefect> Defects { get; init; } = [];
    public int Revision { get; init; }
    public string UpdatedBy { get; init; } = "";
    public DateTimeOffset UpdatedAt { get; init; }
    /// <summary>Where the executed case came from, pinned at start (specification → scenario → case → run). Null on runs started before it was
    /// recorded; those still carry <see cref="RequirementIds"/> and <see cref="CaseFingerprint"/>.</summary>
    public ManualRunOrigin? Origin { get; init; }
    /// <summary>The earlier failed or blocked completed run of the same case this run retests (set at start when there is one); null otherwise.</summary>
    public Guid? RetestOf { get; init; }
}

/// <summary>The origin of the executed case at run start: its source (discovered scenario or written by hand), the scenario's fingerprint, the
/// specification file and scenario it was prepared from, and where each requirement id came from.</summary>
public sealed record ManualRunOrigin
{
    public ScenarioSourceKind SourceKind { get; init; }
    /// <summary>The discovered scenario's content fingerprint when the case was prepared (null for a case written by hand).</summary>
    public string? ScenarioFingerprint { get; init; }
    /// <summary>The specification file the case was prepared from (from its own evidence), when known.</summary>
    public string? SpecificationFile { get; init; }
    /// <summary>The acceptance scenario of that specification, when the case was prepared from one.</summary>
    public string? SpecificationScenarioId { get; init; }
    public List<ManualRunRequirementSource> Requirements { get; init; } = [];
}

/// <summary>A requirement the run's case named, with its specification file and basis: "Specification evidence" (prepared from the file) or
/// "Manual link" (a tester's confirmed link).</summary>
public sealed record ManualRunRequirementSource(string RequirementId, string? SpecificationFile, string Basis, string? LinkedBy = null);

/// <summary>A run in a history list.</summary>
public sealed record ManualRunSummary(Guid Id, Guid DraftId, string CaseId, string CaseKey, string Title, int PlanRevision, string CaseFingerprint, ManualRunState State,
    ManualRunOutcome Outcome, string Tester, string? Environment, DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, int Steps, int Passed, int Failed, int Blocked,
    int NotRun, int Undecided, int Defects, int OpenDefects, int Evidence, Guid? RetestOf = null);

/// <param name="EnvironmentId">V4 round 9: the test environment the run is executed in. For a plan of an imported source version the server
/// requires it and checks its server-side binding (same application, same import); otherwise the run is refused and nothing is created.</param>
public sealed record StartManualRunRequest(string ProjectKey, Guid DraftId, string CaseId, string? Environment, string? EnvironmentId = null);

/// <summary>One page of a project's runs, newest first, with the exact number of matching runs (so a list never hides that it is partial).</summary>
public sealed record ManualRunPage(List<ManualRunSummary> Runs, int Total, int Skip, int Take);

/// <summary>Saves progress of an in-progress run: step decisions and observations, notes, evidence references and defects (full lists; an item
/// without an id is new). Refused for a completed or abandoned run, and from an older run revision (409).</summary>
public sealed record SaveManualRunRequest
{
    public int BaseRevision { get; init; }
    public List<ManualStepInput> Steps { get; init; } = [];
    public string? Notes { get; init; }
    public string? Environment { get; init; }
    public List<ManualRunEvidence> Evidence { get; init; } = [];
    public List<ManualRunDefect> Defects { get; init; } = [];
}

public sealed record ManualStepInput(int Number, ManualStepOutcome? Outcome, string? Actual);

public sealed record CompleteManualRunRequest(int BaseRevision);

/// <summary>Follows up one defect of a run — also after the run is completed: a new status with an optional note, an updated external work item
/// reference, and the retest run that verified a fix. Only the defect changes; the run's steps, outcome and evidence stay as recorded.</summary>
public sealed record UpdateManualDefectRequest(int BaseRevision, ManualDefectStatus Status, string? Note, string? ExternalReference, Guid? RetestRunId);

/// <summary>A defect with the run it was found in (the project's defect list across runs).</summary>
public sealed record ManualDefectListItem(Guid RunId, string RunTitle, string CaseKey, ManualRunState RunState, ManualRunOutcome RunOutcome, DateTimeOffset RunStartedAt,
    string Tester, ManualRunDefect Defect);
public sealed record AbandonManualRunRequest(int BaseRevision, string Reason);

/// <summary>The rules every consumer (runner, history, Test Coverage, Requirements Traceability) shares.</summary>
/// <summary>Whether testers can execute manual tests in BirkNext (2026-11-25). Optional: off unless the setting is true; Azure DevOps Test Plans
/// stays the default place to execute.</summary>
public sealed record ManualExecutionAvailability(bool Enabled);

public static class ManualExecutionSettings
{
    public const string Key = "ManualExecution:BirkNextEnabled";
    public const string OffMessage = "Testgjennomføring i BirkNext er ikke slått på. Testene gjennomføres i Azure DevOps Test Plans (Systeminnstillinger: " + Key + ").";

    /// <summary>The setting's value: only an explicit true turns it on.</summary>
    public static bool Enabled(string? value) => bool.TryParse(value, out var on) && on;
}

public static class ManualRunRules
{
    public static readonly IReadOnlyList<string> Severities = ["Critical", "High", "Medium", "Low"];

    private static readonly System.Text.Json.JsonSerializerOptions FingerprintJson = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The identity of a case's executable content — title, preconditions, steps and expected results as the tester sees them — pinned on a
    /// run at start. One definition for the backend (pinning) and the web app (is the last run of this case's current content?).</summary>
    public static string CaseFingerprint(TestCaseDraft c) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
        System.Text.Json.JsonSerializer.Serialize(new { c.EffectiveTitle, c.EffectivePreconditions, Steps = c.EffectiveSteps, Expected = c.EffectiveStepExpected, c.EffectiveExpected }, FingerprintJson)))).ToLowerInvariant();

    /// <summary>
    /// Overall outcome from the step decisions: any Fail → Failed; else any Blocked → Blocked; else any NotRun → NotRun (the case was not fully
    /// executed); else every step Pass → Passed. Any undecided step → NotDecided (a run cannot be completed then).
    /// </summary>
    public static ManualRunOutcome Rollup(IReadOnlyCollection<ManualRunStep> steps) =>
        steps.Count == 0 || steps.Any(s => s.Outcome is null) ? ManualRunOutcome.NotDecided
        : steps.Any(s => s.Outcome == ManualStepOutcome.Fail) ? ManualRunOutcome.Failed
        : steps.Any(s => s.Outcome == ManualStepOutcome.Blocked) ? ManualRunOutcome.Blocked
        : steps.Any(s => s.Outcome == ManualStepOutcome.NotRun) ? ManualRunOutcome.NotRun
        : ManualRunOutcome.Passed;

    /// <summary>A completed run that actually exercised the case: Passed or Failed. Blocked and Not run are not executions of the case.</summary>
    public static bool Executed(ManualRunState state, ManualRunOutcome outcome) => state == ManualRunState.Completed && outcome is ManualRunOutcome.Passed or ManualRunOutcome.Failed;

    public static string OutcomeLabel(ManualRunOutcome outcome) => outcome switch
    {
        ManualRunOutcome.Passed => "Passed", ManualRunOutcome.Failed => "Failed", ManualRunOutcome.Blocked => "Blocked", ManualRunOutcome.NotRun => "Not run",
        _ => "Not decided",
    };

    public static string StepLabel(ManualStepOutcome? outcome) => outcome switch
    {
        ManualStepOutcome.Pass => "Pass", ManualStepOutcome.Fail => "Fail", ManualStepOutcome.Blocked => "Blocked", ManualStepOutcome.NotRun => "Not run", _ => "Not decided",
    };

    public static ManualRunSummary Summary(ManualTestRun r) => new(r.Id, r.DraftId, r.CaseId, r.CaseKey, r.Title, r.PlanRevision, r.CaseFingerprint, r.State, r.Outcome, r.Tester,
        r.Environment, r.StartedAt, r.CompletedAt, r.Steps.Count, r.Steps.Count(s => s.Outcome == ManualStepOutcome.Pass), r.Steps.Count(s => s.Outcome == ManualStepOutcome.Fail),
        r.Steps.Count(s => s.Outcome == ManualStepOutcome.Blocked), r.Steps.Count(s => s.Outcome == ManualStepOutcome.NotRun), r.Steps.Count(s => s.Outcome is null),
        r.Defects.Count, r.Defects.Count(d => d.Status != ManualDefectStatus.Closed), r.Evidence.Count, r.RetestOf);
}

// ── Sprint-based scenario execution (2026-11-26) ──────────────────────────────────────────────────────────────────────────────────────────
// Execution happens in Testplaner, per scenario OCCURRENCE in one plan (plan id + the scenario's key in that plan); never per case or step, and
// never one global result on a scenario. Test cases are optional instructions. Each recorded result is a stored event (history kept); the current
// status is the latest event; viewing writes nothing. Duplicating a plan copies its suites and scenarios with new ids and NO results.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScenarioExecutionStatus { NotRun, Passed, Failed, Blocked }

/// <param name="CaseId">Technical Testing V2 (2026-11-28): the case this result is for; null = the scenario occurrence as a whole (every case of it).
/// The occurrence's status stays its latest event of either kind (plan summaries unchanged); a case's status is its latest event for itself or for
/// the whole occurrence.</param>
/// <param name="Environment">The environment the test ran in (a name, never a credential).</param>
/// <param name="PlanRevision">The plan revision (and with it the case revision) the result was recorded against.</param>
/// <param name="Expected">The expected result as the tester saw it.</param>
/// <param name="Actual">The actual result.</param>
/// <param name="Evidence">References to evidence (log ids, correlation ids, file names) — never tokens or secrets.</param>
/// <param name="Round">2026-12-07: the plan's test round the result belongs to (<see cref="TestRound"/>); null = round 1 (results from before rounds).</param>
/// <param name="Origin">2026-12-12 (final hardening): who recorded the result — <see cref="ScenarioResultOrigin.Manual"/> (a tester registered it
/// by hand) or <see cref="ScenarioResultOrigin.Tool"/> (a tool's write-back). Null = a result stored before this field existed (legacy).</param>
/// <param name="EnvironmentId">2026-12-12 (final hardening): the active testmiljø's id when the result was recorded (manual results).</param>
/// <param name="EnvironmentName">2026-12-12 (final hardening): the name of the testmiljø bound to the project when the result was recorded.</param>
/// <param name="BoundToProject">2026-12-12 (final hardening): true when the server checked that the testmiljø is bound to the plan's source
/// version; null when nothing was checked (no imported version, or a tool).</param>
/// <param name="Basis">2026-12-12 (final hardening): what a tool judged (e.g. a source archive) when that is NOT a testmiljø — never put in
/// <paramref name="Environment"/>.</param>
public sealed record ScenarioExecutionEvent(Guid Id, ScenarioExecutionStatus Status, string? Comment, string? DefectReference, string By, DateTimeOffset At,
    string? CaseId = null, string? Environment = null, int? PlanRevision = null, string? Expected = null, string? Actual = null, List<string>? Evidence = null,
    int? Round = null, string? Origin = null, string? EnvironmentId = null, string? EnvironmentName = null, bool? BoundToProject = null, string? Basis = null)
{
    [JsonIgnore] public int RoundNumber => Round ?? 1;
}

/// <summary>2026-12-12 (final hardening): the values of <see cref="ScenarioExecutionEvent.Origin"/> (strings, so they travel the same with and
/// without a string-enum converter).</summary>
public static class ScenarioResultOrigin
{
    public const string Manual = "Manual";
    public const string Tool = "Tool";
    /// <summary>2026-12-14 (Testflyt): a result a generated Headless E2E test gave the case through a testflyt step, imported from a TRX file —
    /// shown «fra testflyt» with the testflyt and the run (<see cref="ScenarioExecutionEvent.Basis"/>). Never replaces a manual result: both stay
    /// in the history, newest first.</summary>
    public const string Testflow = "Testflow";
}

/// <summary>
/// 2026-12-07 (open item: «there is no test run object»): a test round («testrunde») of one plan — one pass through its cases. Round 1 is implicit
/// (every plan has it); «Start ny testrunde» starts the next: every case is «Ikke kjørt» again in it, and earlier rounds keep their results (read-only,
/// in the history and the report). Stored as a marker row next to the results; a round is never deleted.
/// </summary>
public sealed record TestRound(int Number, string Name, string StartedBy, DateTimeOffset StartedAt);

/// <summary>2026-12-08: a case removed from the plan after it was run: its title, the reason it was removed and its latest result in the round.</summary>
public sealed record RemovedCaseRun(string CaseId, string Title, string? Scenario, string? Reason, ScenarioExecutionEvent Latest);

/// <summary>A round with its scenario counts (rolled up from the cases), for the round list and the report.</summary>
public sealed record TestRoundSummary(int Number, string Name, string? StartedBy, DateTimeOffset? StartedAt, int Scenarios, int NotRun, int Passed, int Failed, int Blocked);

/// <summary>Starts the plan's next round. <see cref="ExpectedRound"/> is the round the tester saw as current (another tester may have started one).</summary>
public sealed record StartTestRoundRequest(int ExpectedRound, string? Name = null);

/// <summary>One scenario of a plan to execute: its key in the plan (scenario:{id} or case:{id} for a hand-written case without a scenario), what to
/// test, the optional cases, and its own execution status and history in THIS plan.</summary>
public sealed record ScenarioOccurrence
{
    public string Key { get; init; } = "";
    public string? ScenarioId { get; init; }
    public string Title { get; init; } = "";
    public string? StoryId { get; init; }
    public int? NumberInStory { get; init; }
    public string? ExpectedBehaviour { get; init; }
    public string? SuiteId { get; init; }
    public string? SuitePath { get; init; }
    public List<string> CaseIds { get; init; } = [];
    /// <summary>Planned without a prepared case (the scenario's source text is the instruction).</summary>
    public bool ScenarioOnly { get; init; }
    public ScenarioExecutionStatus Status { get; init; }
    /// <summary>The scenario's preparation («Klargjør AC», 2026-11-26) — advisory, never an execution result and never a gate. Null when the scenario
    /// is not in the project's current discovery (e.g. a hand-written case).</summary>
    public PreparationStatus? Preparation { get; init; }
    public ScenarioExecutionEvent? Latest { get; init; }
    public List<ScenarioExecutionEvent> History { get; init; } = [];
    /// <summary>2026-12-07 (user: «See testcases»): the scenario's test cases as the tester runs them (Norwegian when translated), each with its own
    /// result. The scenario's <see cref="Status"/> is rolled up from them (<see cref="ScenarioExecutionRollup"/>).</summary>
    public List<CaseRun> Cases { get; init; } = [];
}

/// <summary>2026-12-07: one test case to run inside a scenario of a plan: what the tester reads, and its own latest result.</summary>
public sealed record CaseRun
{
    public string CaseId { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Purpose { get; init; }
    public string? Preconditions { get; init; }
    public string? TestData { get; init; }
    public List<CaseRunStep> Steps { get; init; } = [];
    public string? ExpectedResult { get; init; }
    public bool Technical { get; init; }
    public ScenarioExecutionStatus Status { get; init; }
    public ScenarioExecutionEvent? Latest { get; init; }
}

public sealed record CaseRunStep(string Action, string? Expected);

/// <summary>
/// 2026-12-07: how case results make a scenario's result. A case's result is its latest event for itself or for the whole scenario. The scenario is
/// Feilet when any case failed, else Blokkert when any is blocked, else Bestått when every case passed, else Ikke kjørt (not finished). A scenario
/// without cases (or with only whole-scenario results) keeps its latest event.
/// </summary>
public static class ScenarioExecutionRollup
{
    public static ScenarioExecutionEvent? LatestForCase(IEnumerable<ScenarioExecutionEvent> newestFirst, string caseId) =>
        newestFirst.FirstOrDefault(e => e.CaseId is null || string.Equals(e.CaseId, caseId, StringComparison.Ordinal));

    public static ScenarioExecutionStatus Status(IReadOnlyList<ScenarioExecutionEvent> newestFirst, IReadOnlyCollection<string> caseIds)
    {
        if (caseIds.Count == 0 || newestFirst.All(e => e.CaseId is null)) return newestFirst.FirstOrDefault()?.Status ?? ScenarioExecutionStatus.NotRun;
        var statuses = caseIds.Select(id => LatestForCase(newestFirst, id)?.Status ?? ScenarioExecutionStatus.NotRun).ToList();
        return statuses.Contains(ScenarioExecutionStatus.Failed) ? ScenarioExecutionStatus.Failed
            : statuses.Contains(ScenarioExecutionStatus.Blocked) ? ScenarioExecutionStatus.Blocked
            : statuses.All(s => s == ScenarioExecutionStatus.Passed) ? ScenarioExecutionStatus.Passed
            : ScenarioExecutionStatus.NotRun;
    }
}

public sealed record PlanExecutionView
{
    public Guid PlanId { get; init; }
    public string PlanName { get; init; } = "";
    public string? SprintLabel { get; init; }
    public bool Archived { get; init; }
    /// <summary>The plan revision this view was built from (2026-11-26): a structure change (move/remove) is checked against it.</summary>
    public int Revision { get; init; }
    /// <summary>The plan's suites in tree order with their paths (target of «Flytt til testgruppe»).</summary>
    public List<PlanSuiteChoice> Suites { get; init; } = [];
    public List<ScenarioOccurrence> Occurrences { get; init; } = [];
    /// <summary>2026-12-07: the round shown (its results and history) and the plan's current round; an earlier round is read-only.</summary>
    public int Round { get; init; } = 1;
    public int CurrentRound { get; init; } = 1;
    public List<TestRoundSummary> Rounds { get; init; } = [];
    /// <summary>2026-12-08: cases removed from the plan (status «Fjernet») that have a result in this round. They are not run or counted any more,
    /// but their results are not hidden: Testgjennomføring and the Testrapport list them as «Fjernet etter kjøring».</summary>
    public List<RemovedCaseRun> RemovedAfterRun { get; init; } = [];
    [JsonIgnore] public bool EarlierRound => Round != CurrentRound;
    public int Total => Occurrences.Count;
    public int NotRun => Occurrences.Count(o => o.Status == ScenarioExecutionStatus.NotRun);
    public int Passed => Occurrences.Count(o => o.Status == ScenarioExecutionStatus.Passed);
    public int Failed => Occurrences.Count(o => o.Status == ScenarioExecutionStatus.Failed);
    public int Blocked => Occurrences.Count(o => o.Status == ScenarioExecutionStatus.Blocked);
}

/// <summary>Record one scenario result in a plan. <see cref="ExpectedLatestEventId"/> is the latest event the tester saw (null = none): a newer
/// result recorded meanwhile is a conflict (409), never overwritten silently.</summary>
public sealed record RecordScenarioResultRequest(string OccurrenceKey, ScenarioExecutionStatus Status, string? Comment, string? DefectReference, Guid? ExpectedLatestEventId,
    string? CaseId = null, string? Environment = null, string? Expected = null, string? Actual = null, List<string>? Evidence = null, string? EnvironmentId = null,
    string? RunBy = null);

public sealed record DuplicatePlanRequest(string PlanName, string? SprintLabel = null, string? CreationRequestId = null);

public sealed record DuplicatePlanPreview(Guid SourcePlanId, string SourcePlanName, int Suites, int Scenarios, int Cases, int ScenarioOnly, int ApprovedCases);

/// <summary>
/// V4 round 9: a test environment's authoritative server-side binding — the application and the exact source version (import + snapshot) it runs.
/// The application and snapshot are derived on the server from the import. Execution writes are validated against it.
/// </summary>
public sealed record TestEnvironmentBinding(string EnvironmentId, string EnvironmentName, string ApplicationKey, string ImportId, Guid SnapshotId,
    DateTimeOffset BoundAt, string BoundBy, int Revision);

/// <summary>Binds an environment to the source version a person states it runs (an explicit configuration change): only the import is named; the
/// server derives application and snapshot. <paramref name="ExpectedRevision"/>: the binding revision the person saw (0 = none yet); a binding
/// changed meanwhile is refused (409), never silently overwritten.</summary>
public sealed record BindTestEnvironmentRequest(string EnvironmentName, string ImportId, int? ExpectedRevision = null);
