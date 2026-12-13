using System.Text.Json.Serialization;
using BirkNext.TestPlanning;

namespace BirkNext.CriticalE2E;

// ── UI Test Automation: test plan → automation links (2026-12-04) ─────────────────────────────────────────────────────────────────────────
// Manual Testing owns scenarios, test cases and test plans. UI Test Automation (formerly UI Test Automation) owns browser flows and runs.
// A person picks, in UI Test Automation, which scenarios and/or test cases of a test plan to automate: a SCENARIO, a TEST CASE, or a scenario AND
// individual test cases under it — each is its own link. A link is stored on the automation side only (automation-links.json): saved test plans
// are never changed. Its status is DERIVED, never claimed:
//   Planned     — chosen for automation, no flow linked yet.
//   InProgress  — a flow is linked, but no passing run of its current version is recorded (and nobody confirmed it).
//   Automated   — the linked, enabled flow has passed on its current version, or a person confirmed it while a flow is linked.
//   NeedsCheck  — the scenario/case changed or left the plan after it was linked, the flow was removed or disabled, or its latest run failed.
// Manual Testing reads the same status (one source of truth; nothing is copied into the plan).

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutomationTargetKind { Scenario, TestCase }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutomationLinkState { Planned, InProgress, Automated, NeedsCheck }

/// <summary>Whether a scenario or test case is suited to browser automation, from what the plan recorded (never from a title).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutomationCandidacy
{
    /// <summary>Recorded as automated/tool-assisted, as an end-to-end or UI test, or found in the UI source.</summary>
    Candidate,
    /// <summary>Nothing says either way: can be automated if it runs in the browser.</summary>
    Possible,
    /// <summary>A person chose manual execution for the case.</summary>
    ManualOnly,
    /// <summary>API, contract, performance or security work: belongs in Technical Testing, not in browser automation.</summary>
    NotUi,
}

/// <summary>One scenario or test case of a test plan chosen for automation in one environment.</summary>
public sealed record AutomationLink
{
    public string Id { get; init; } = "";
    public Guid PlanId { get; init; }
    public string PlanName { get; init; } = "";
    public string? ProjectKey { get; init; }
    public AutomationTargetKind Target { get; init; }
    /// <summary>Scenario id (the plan's occurrence key) or test case id (<c>TestCaseDraft.Source.ScenarioId</c>).</summary>
    public string TargetId { get; init; } = "";
    /// <summary>For a test case: the scenario it belongs to (null when the case has none).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ScenarioId { get; init; }
    public string Title { get; init; } = "";
    /// <summary>The target's content fingerprint when it was linked: a later difference reads as NeedsCheck.</summary>
    public string Fingerprint { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FlowId { get; init; }
    public DateTimeOffset LinkedAt { get; init; }
    public string LinkedBy { get; init; } = "";
    /// <summary>A person confirmed "automated" while a flow was linked (kept only while that flow stays linked).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? ConfirmedAt { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ConfirmedBy { get; init; }

    [JsonIgnore] public string Key => KeyOf(PlanId, Target, TargetId, EnvironmentId);
    public static string KeyOf(Guid planId, AutomationTargetKind target, string targetId, string environmentId) => $"{planId:N}|{target}|{targetId}|{environmentId}";
}

/// <summary>A link with its derived state and the flow facts the state rests on.</summary>
public sealed record AutomationLinkStatus
{
    public AutomationLink Link { get; init; } = new();
    public AutomationLinkState State { get; init; }
    public string Reason { get; init; } = "";
    public string? FlowName { get; init; }
    public int? FlowVersion { get; init; }
    public CriticalE2EStatus? LastRunStatus { get; init; }
    public DateTimeOffset? LastRunAt { get; init; }
}

/// <summary>A test plan in the UI Test Automation dropdown.</summary>
/// <param name="Lifecycle">Archived and deleted plans are listed only while automation links point to them (so the links can be seen and cleaned up).</param>
public sealed record AutomationPlanOption(Guid PlanId, string PlanName, string? ProjectKey, string? ProjectName, int Scenarios, int Cases, int Linked, DateTimeOffset UpdatedAt,
    TestPlanLifecycle Lifecycle = TestPlanLifecycle.Active);

/// <summary>One selectable row: a scenario or a test case.</summary>
public sealed record AutomationPlanItem
{
    public AutomationTargetKind Kind { get; init; }
    public string Id { get; init; } = "";
    public string? ScenarioId { get; init; }
    public string Title { get; init; } = "";
    /// <summary>Type and method as the plan recorded them (e.g. "End-to-end · Automated").</summary>
    public string? Detail { get; init; }
    public AutomationCandidacy Candidacy { get; init; }
    public string CandidacyReason { get; init; } = "";
    public string Fingerprint { get; init; } = "";
    public AutomationLinkStatus? Status { get; init; }
}

/// <summary>A scenario of the plan with the test cases under it. <see cref="Scenario"/> is null for the group of cases without a scenario.</summary>
public sealed record AutomationPlanScenario
{
    public string? ScenarioId { get; init; }
    public string Title { get; init; } = "";
    public AutomationPlanItem? Scenario { get; init; }
    public List<AutomationPlanItem> Cases { get; init; } = [];
}

public sealed record AutomationPlanView
{
    public Guid PlanId { get; init; }
    public string PlanName { get; init; } = "";
    public string? ProjectKey { get; init; }
    public int Revision { get; init; }
    /// <summary>Archived: links keep working and come back with a restore. Deleted: every link reads NeedsCheck; flows stay.</summary>
    public TestPlanLifecycle Lifecycle { get; init; } = TestPlanLifecycle.Active;
    public string EnvironmentId { get; init; } = "";
    public List<AutomationPlanScenario> Scenarios { get; init; } = [];
    /// <summary>Links whose scenario or case is no longer in the plan (shown, never dropped silently).</summary>
    public List<AutomationLinkStatus> Orphaned { get; init; } = [];
}

public sealed record AutomationTargetRef(AutomationTargetKind Kind, string Id);
public sealed record AutomationLinkRequest(Guid PlanId, string EnvironmentId, List<AutomationTargetRef> Targets);
/// <summary>Links an existing flow to the link (null FlowId unlinks it; a confirmation goes with the flow).</summary>
public sealed record AutomationFlowLinkRequest(string LinkId, string? FlowId);
/// <summary>Creates a disabled draft flow for the link, named after its scenario/case, and links it.</summary>
public sealed record AutomationCreateFlowRequest(string LinkId, string ProfileId, string? Module);
public sealed record AutomationConfirmRequest(string LinkId, bool Confirmed);

/// <summary>What Manual Testing shows for a scenario or test case of a plan (read from UI Test Automation, one per environment).</summary>
public sealed record PlanAutomationStatus(AutomationTargetKind Kind, string TargetId, AutomationLinkState State, string Reason, string EnvironmentId, string? FlowName, int? FlowVersion);

/// <summary>The status rule and labels. Pure: the inputs are the link, its flow, the flow's runs and the target as the plan holds it now.</summary>
public static class AutomationLinkRules
{
    /// <param name="currentFingerprint">The target's fingerprint in the plan now; null when the target is no longer in the plan.</param>
    /// <param name="plan">The plan's lifecycle; null when the plan no longer exists at all.</param>
    public static (AutomationLinkState State, string Reason) Evaluate(AutomationLink link, CriticalE2EFlowDefinition? flow, IReadOnlyList<CriticalE2ERunResult> runs, string? currentFingerprint,
        TestPlanLifecycle? plan = TestPlanLifecycle.Active)
    {
        var noun = link.Target == AutomationTargetKind.Scenario ? "scenario" : "test case";
        if (plan is null or TestPlanLifecycle.Deleted)
            return (AutomationLinkState.NeedsCheck, "The test plan was deleted. The flow stays in UI Test Automation: unlink the item, or delete the flow if it is no longer needed.");
        if (currentFingerprint is null) return (AutomationLinkState.NeedsCheck, $"The {noun} is no longer in the test plan.");
        if (!string.IsNullOrEmpty(link.Fingerprint) && !string.Equals(link.Fingerprint, currentFingerprint, StringComparison.Ordinal))
            return (AutomationLinkState.NeedsCheck, $"The {noun} changed in the test plan after it was chosen for automation: check that the flow still matches it.");
        if (link.FlowId is null) return (AutomationLinkState.Planned, "Chosen for automation; no flow is linked yet.");
        if (flow is null) return (AutomationLinkState.NeedsCheck, "The linked flow was removed.");
        if (!flow.Enabled) return (AutomationLinkState.NeedsCheck, "The linked flow is disabled.");
        var current = runs.Where(r => r.FlowId == flow.Id && (r.FlowVersion == 0 || r.FlowVersion == flow.Version)).OrderByDescending(r => r.StartedAt).ToList();
        var latest = current.FirstOrDefault();
        if (latest is { Status: CriticalE2EStatus.Failed }) return (AutomationLinkState.NeedsCheck, "The latest run of the linked flow failed.");
        if (current.Any(r => r.Status == CriticalE2EStatus.Passed)) return (AutomationLinkState.Automated, $"The linked flow passed on version {flow.Version}.");
        // 2026-12-13 (status honesty): a confirmation never outranks a flow that cannot run.
        if (link.ConfirmedAt is not null && flow.ConfigurationProblem() is { } blocked)
            return (AutomationLinkState.NeedsCheck, $"Confirmed as automated by {link.ConfirmedBy ?? "a person"}, but the flow cannot run: {blocked}");
        if (link.ConfirmedAt is not null) return (AutomationLinkState.Automated, $"Confirmed as automated by {link.ConfirmedBy ?? "a person"}; no passing run is recorded yet.");
        return (AutomationLinkState.InProgress, flow.ConfigurationProblem() is { } problem
            ? $"A flow is linked but cannot run yet: {problem}"
            : "A flow is linked; no passing run of its current version is recorded yet.");
    }

    public static string Label(AutomationLinkState state) => state switch
    {
        AutomationLinkState.Planned => "Planned",
        AutomationLinkState.InProgress => "In progress",
        AutomationLinkState.Automated => "Automated",
        _ => "Needs check",
    };

    /// <summary>Manual Testing's words (its UI is Norwegian).</summary>
    public static string NorwegianLabel(AutomationLinkState state) => state switch
    {
        AutomationLinkState.Planned => "Planlagt automatisert",
        AutomationLinkState.InProgress => "Automatisering pågår",
        AutomationLinkState.Automated => "Automatisert",
        _ => "Automatisering må sjekkes",
    };

    /// <summary>2026-12-13 (status honesty): the tone of a link as UI Test Automation shows it. «Automated» is green only when the latest run
    /// passed; when it rests on a person's confirmation alone (no passing run recorded), it is info, not green.</summary>
    public static string Tone(AutomationLinkStatus status) =>
        status.State == AutomationLinkState.Automated && status.LastRunStatus != CriticalE2EStatus.Passed ? "info" : Tone(status.State);

    public static string Tone(AutomationLinkState state) => state switch
    {
        AutomationLinkState.Automated => "ok",
        AutomationLinkState.NeedsCheck => "warn",
        AutomationLinkState.InProgress => "info",
        _ => "muted",
    };

    /// <summary>Whether a test case suits browser automation, from its recorded method, type and capability.</summary>
    public static (AutomationCandidacy Candidacy, string Reason) CaseCandidacy(TestCaseDraft c)
    {
        var method = c.EffectiveExecutionMethod;
        // 2026-12-10: Integrasjon / Ende til ende are a Testnivå; an older case may still hold them as its type.
        var type = CaseTypeSections.SectionOf(c.EffectiveType, c.Edits.TestLevel);
        if (method == TestExecutionMethod.Manual) return (AutomationCandidacy.ManualOnly, "Manual execution was chosen for this test case.");
        if (type is TestCaseType.ApiContract or TestCaseType.Performance or TestCaseType.Security || c.Generated.Capability == "api-contract")
            return (AutomationCandidacy.NotUi, "API, contract, performance or security work: Technical Testing.");
        if (method is TestExecutionMethod.Automated or TestExecutionMethod.ToolAssisted) return (AutomationCandidacy.Candidate, "Marked for automated or tool-assisted execution in the test plan.");
        if (c.Edits.TestKind is ScenarioTestKind.Technical) return (AutomationCandidacy.Candidate, "Marked Teknisk in the test plan.");
        if (c.Edits.TestKind is ScenarioTestKind.Both) return (AutomationCandidacy.Candidate, "Marked Begge in the test plan: a manual and an automated variant.");
        if (c.Generated.Capability == "ui-source") return (AutomationCandidacy.Candidate, "Found in the UI source: it has a page to drive.");
        if (type == TestCaseType.EndToEnd || c.Generated.CandidateType is ScenarioCandidateType.BusinessE2E or ScenarioCandidateType.UiFunctional or ScenarioCandidateType.UiSmoke)
            return (AutomationCandidacy.Candidate, "An end-to-end or UI test.");
        if (type == TestCaseType.Integration) return (AutomationCandidacy.Possible, "An integration test: automate it here only if it is checked in the browser.");
        return (AutomationCandidacy.Possible, "Can be automated if it is checked in the browser.");
    }

    /// <summary>A scenario's candidacy: the best of its cases; a scenario without cases is Possible.</summary>
    public static (AutomationCandidacy Candidacy, string Reason) ScenarioCandidacy(IReadOnlyList<TestCaseDraft> cases)
    {
        if (cases.Count == 0) return (AutomationCandidacy.Possible, "No test case yet: can be automated if it is checked in the browser.");
        var best = cases.Select(CaseCandidacy).OrderBy(x => x.Candidacy).First();
        return best;
    }

    public static string CandidacyLabel(AutomationCandidacy candidacy) => candidacy switch
    {
        AutomationCandidacy.Candidate => "Suited",
        AutomationCandidacy.Possible => "Possible",
        AutomationCandidacy.ManualOnly => "Manual",
        _ => "Not UI",
    };

    public static string Fingerprint(params string?[] parts) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\u001f", parts.Select(p => p ?? ""))))).ToLowerInvariant()[..32];
}
