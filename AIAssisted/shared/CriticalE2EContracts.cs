using System.Text.Json.Serialization;

namespace BirkNext.CriticalE2E;

/// <summary>
/// How a critical flow reaches the system under test.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EExecutionMode
{
    /// <summary>
    /// Attended browser automation. The user signs in and completes MFA in their normal Edge session; from there the
    /// Browser Companion executes the business flow automatically and asserts the visible result. The login is manual —
    /// the flow is not.
    /// </summary>
    CompanionBrowser,
    /// <summary>Retired 2026-12-04: UI Test Automation runs browser flows only (API end-to-end checks belong in Integration Testing). Kept so a
    /// definition stored before reads as unsupported (<see cref="CriticalE2EFlowDefinition.ConfigurationProblem"/>) instead of failing to load.</summary>
    AutomatedIntegration,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EAuthenticationRequirement
{
    None,
    /// <summary>Reuses an API context BirkNext already holds (Target Environment authentication). Never re-entered here.</summary>
    ExistingApiContext,
    /// <summary>A human must complete sign-in and MFA in the paired browser before the flow can run.</summary>
    ManualBrowserLogin,
}

/// <summary>
/// The outcome of a flow, a step or a single browser command. The distinction that matters most is Failed vs Blocked:
/// Failed means the flow ran and the business result was wrong, Blocked means it never got the chance to be wrong.
/// Reporting a missing prerequisite as a failure is how a release gate loses its meaning.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EStatus
{
    NotRun,
    Running,
    /// <summary>The flow's final business assertion succeeded. Executing every step is not enough.</summary>
    Passed,
    /// <summary>The flow executed and the expected business result was wrong or missing.</summary>
    Failed,
    /// <summary>A prerequisite was unavailable: pairing, page, session, configuration, integration, transport or environment.</summary>
    Blocked,
    Cancelled,
    /// <summary>
    /// Every action executed but nothing concrete proved the business outcome (a legacy assertion marker, or a provider-verified
    /// outcome with no provider). Never Passed. Appended so stored values keep their meaning.
    /// </summary>
    Inconclusive,
}

// ── Browser automation vocabulary ──────────────────────────────────────────────

/// <summary>
/// Every browser action BirkNext may ask the companion to perform. This is a closed set on purpose: it is a vocabulary,
/// not a scripting language, and nothing in a command is ever executable.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CompanionActionKind
{
    Navigate,
    Click,
    Fill,
    Select,
    WaitForVisible,
    WaitForText,
    WaitForRoute,
    AssertVisible,
    AssertHidden,
    AssertText,
    AssertValue,
    AssertRoute,
    ReadValue,
    /// <summary>
    /// Authoring only, never a flow step: the tester clicks one element on the live page and the companion returns a
    /// <see cref="CompanionElementDescriptor"/>. Nothing on the page is activated.
    /// </summary>
    PickElement,
    /// <summary>
    /// Authoring only, never a flow step: the companion resolves a bounded list of selectors on the live page with the same resolver replay
    /// uses and reports per selector how many elements match and the first match's role, accessible name, visibility and enabled state.
    /// Nothing on the page is activated and no value, text content or HTML is returned.
    /// </summary>
    VerifySelectors,
    /// <summary>
    /// 2026-12-13 (sign-in per API, several tabs): never a flow step. The extension itself opens <c>Value</c> (a path) on the command's approved
    /// origin in a NEW tab of the paired browser; no existing tab is touched. Used when BirkNext cannot tell which open tab the tester signed in with.
    /// </summary>
    OpenTab,
}

/// <summary>Named companion capabilities. A BirkNext feature that needs one is offered only when the paired extension reports it.</summary>
public static class CompanionCapabilities
{
    /// <summary>The extension can enter element-pick mode and return a <see cref="CompanionElementDescriptor"/>.</summary>
    public const string ElementPick = "element-pick";
    /// <summary>The extension can resolve a bounded list of selectors and report <see cref="CompanionSelectorCheck"/>s.</summary>
    public const string SelectorVerify = "selector-verify";
    /// <summary>2026-12-13: the extension can open a path of an approved origin in a new tab (<see cref="CompanionActionKind.OpenTab"/>).</summary>
    public const string OpenTab = "open-tab";
    /// <summary>At most this many selectors per <see cref="CompanionActionKind.VerifySelectors"/> command.</summary>
    public const int MaxSelectorsPerVerify = 16;
}

/// <summary>
/// How a step names the element it acts on, in the order a flow author should prefer. A test id is stable across copy
/// changes and across the Norwegian/English switch; text is not.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CompanionSelectorKind
{
    TestId,
    Role,
    Label,
    Text,
    Css,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CompanionTextMatch
{
    Equals,
    Contains,
}

/// <summary>A described element. Never a code fragment, and never an index into a node list.</summary>
public sealed record CompanionSelector
{
    public CompanionSelectorKind Kind { get; init; } = CompanionSelectorKind.TestId;
    /// <summary>The test id, label, text or CSS, depending on <see cref="Kind"/>. Unused for <see cref="CompanionSelectorKind.Role"/>.</summary>
    public string Value { get; init; } = "";
    /// <summary>ARIA role, for <see cref="CompanionSelectorKind.Role"/>.</summary>
    public string? Role { get; init; }
    /// <summary>Accessible name, for <see cref="CompanionSelectorKind.Role"/>.</summary>
    public string? Name { get; init; }

    public string Describe() => Kind switch
    {
        CompanionSelectorKind.Role => $"role={Role}{(string.IsNullOrWhiteSpace(Name) ? "" : $" name=\"{Name}\"")}",
        _ => $"{Kind.ToString().ToLowerInvariant()}=\"{Value}\"",
    };
}

/// <summary>One way to address a picked element, with how many elements it matches on the live page right now.</summary>
public sealed record CompanionSelectorCandidate
{
    public CompanionSelector Selector { get; init; } = new();
    /// <summary>Elements the companion's own resolver matched with this selector at pick time.</summary>
    public int MatchCount { get; init; }
    /// <summary>The selector resolves to exactly the picked element — the only kind a step may be saved with.</summary>
    public bool Unique { get; init; }
}

/// <summary>
/// Extension → BirkNext, from element-pick mode: the identity of ONE element the tester clicked on the live page. It
/// carries what a deterministic step needs and nothing else — no HTML, no field value, no page text beyond a short
/// accessible name. Selector candidates are ranked TestId → Role+name → Label → Text → Css and validated against the
/// live page by the same resolver replay uses.
/// </summary>
public sealed record CompanionElementDescriptor
{
    public string PageOrigin { get; init; } = "";
    /// <summary>Normalized path the element was picked on (no query or fragment).</summary>
    public string PageRoute { get; init; } = "";
    public string TagName { get; init; } = "";
    public string? Role { get; init; }
    public string? AccessibleName { get; init; }
    public string? Label { get; init; }
    public string? TestId { get; init; }
    public string? InputType { get; init; }
    /// <summary>For links: the target's origin and path only.</summary>
    public string? Href { get; init; }
    public bool Visible { get; init; }
    public bool Enabled { get; init; }
    public List<CompanionSelectorCandidate> Candidates { get; init; } = [];
    /// <summary>The strongest unique candidate, or null when nothing identifies the element uniquely.</summary>
    public CompanionSelector? Recommended { get; init; }
}

/// <summary>
/// What a flow is for. A critical flow is a business journey that can count toward release coverage; a diagnostic flow
/// (smoke checks, selector experiments) is useful to run but never creates or satisfies a release obligation.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EFlowKind
{
    Critical,
    Diagnostic,
}

/// <summary>
/// What kind of test a flow is — independent of <see cref="CriticalE2EFlowKind"/> (criticality). Only a Critical flow whose test type is
/// <see cref="BusinessE2E"/> (or <see cref="IntegrationApi"/> in an integration dimension) can count as Business E2E coverage; UI Smoke never
/// does and UI Functional counts only as functional coverage. <see cref="Unknown"/> is every flow stored before the classification existed
/// ("Legacy / not classified"): it is never reclassified automatically, only by a person in the flow editor.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2ETestType
{
    Unknown,
    UiSmoke,
    UiFunctional,
    BusinessE2E,
    IntegrationApi,
    Other,
}

/// <summary>
/// Whether a flow counts toward Business E2E release coverage under the gate policy that evaluated it, and if not, why. Shown per flow
/// beside the release gate; never a run result. The first value is the safe default: no passed-run credit.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EGateEligibilityKind
{
    /// <summary>Would count, but there is no passed execution evidence on the named build (not run, failed, blocked, no build).</summary>
    NotExecuted,
    /// <summary>Critical Business E2E (or any critical flow under the legacy policy), release-ready, passed on the named build.</summary>
    Counts,
    /// <summary>UI functional: functional coverage only, never Business E2E.</summary>
    FunctionalOnly,
    /// <summary>Integration/API: integration coverage only, never Business E2E.</summary>
    IntegrationOnly,
    /// <summary>UI smoke, Other, or a diagnostic flow: never counts toward Business E2E.</summary>
    Never,
    /// <summary>Stored before test types existed (Unknown): a person must classify it in the editor before it can count. Never PASS.</summary>
    LegacyReview,
    /// <summary>Business E2E, but the definition is not release-ready (module, outcome, boundary, selector, Test Data …).</summary>
    NotReady,
}

/// <summary>One flow's eligibility under one gate policy, with its provenance (the policy version that decided it).</summary>
public sealed record CriticalE2EGateEligibility
{
    /// <summary>The gate policy that evaluated this flow (<see cref="CriticalE2EGatePolicy.Legacy"/> or <see cref="CriticalE2EGatePolicy.Current"/>).</summary>
    public string PolicyVersion { get; init; } = CriticalE2EGatePolicy.Legacy;
    public CriticalE2EGateEligibilityKind Eligibility { get; init; } = CriticalE2EGateEligibilityKind.NotExecuted;
    /// <summary>"UI smoke — never counts toward Business E2E", "Legacy classification requires review — …".</summary>
    public string Reason { get; init; } = "";
    /// <summary>
    /// Definition-level: can this flow carry Business E2E coverage at all (independent of any run)? Under the legacy policy every critical
    /// flow could; under policy 2 only a Critical Business E2E flow can. Default true so payloads without it read as before.
    /// </summary>
    public bool CountsTowardBusinessE2E { get; init; } = true;
}

/// <summary>Why a pick ended the way it did. Each is its own outcome; none of them is a test result.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EPickOutcome
{
    /// <summary>An element was picked. It may still have no unique selector — see <see cref="CompanionElementDescriptor.Recommended"/>.</summary>
    Picked,
    Cancelled,
    TimedOut,
    /// <summary>A prerequisite is missing: connection, page, environment.</summary>
    Blocked,
    /// <summary>The paired extension build cannot pick elements.</summary>
    Unsupported,
    Failed,
}

/// <summary>UI → backend: ask the paired companion to let the tester pick one element on the live page.</summary>
public sealed record CriticalE2EElementPickRequest
{
    public string ProfileId { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public string? EnvironmentType { get; init; }
    /// <summary>How long the tester has to click. Bounded by the command limits.</summary>
    public int TimeoutMs { get; init; } = 45_000;
}

/// <summary>
/// Backend → UI. Passed with an element, Cancelled when the tester pressed Esc, Blocked for every missing
/// prerequisite or timeout — with the exact reason. Never Failed: picking tests nothing.
/// </summary>
public sealed record CriticalE2EElementPickResult
{
    public CriticalE2EStatus Status { get; init; } = CriticalE2EStatus.Blocked;
    public CriticalE2EPickOutcome Outcome { get; init; } = CriticalE2EPickOutcome.Blocked;
    public string Message { get; init; } = "";
    public CompanionElementDescriptor? Element { get; init; }
}

/// <summary>
/// One command's life. The states exist so a heartbeat retry can never turn into a second click: a command leaves
/// Pending exactly once, and every later request for it is answered with the state it already has.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CompanionCommandState
{
    /// <summary>Queued by BirkNext, not yet handed to the extension.</summary>
    Pending,
    /// <summary>Handed to the extension worker. It will never be handed out again.</summary>
    Claimed,
    /// <summary>The content script reported that it started.</summary>
    Running,
    Passed,
    Failed,
    Blocked,
    /// <summary>The deadline passed before the extension claimed or completed it. A stale click is never executed.</summary>
    Expired,
    Cancelled,
}

/// <summary>
/// BirkNext → extension. Carries an action NAME and a described element. There is deliberately no field that could hold
/// JavaScript, a URL to fetch, or anything else the page would execute.
/// </summary>
public sealed record CompanionAutomationCommand
{
    public string CommandId { get; init; } = "";
    public string RunId { get; init; } = "";
    public string FlowId { get; init; } = "";
    public string StepId { get; init; } = "";
    /// <summary>The Target Environment this command belongs to. Must equal the paired session's profile.</summary>
    public string ProfileId { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    /// <summary>Canonical origin the page must still be on when the command executes.</summary>
    public string TargetOrigin { get; init; } = "";
    /// <summary>
    /// The live page this command is bound to. Set by the backend when the command is queued; a run never retargets
    /// itself to a different page, because "whichever page is open now" is not a test.
    /// </summary>
    public string? PageId { get; init; }
    /// <summary>The content script instance that was live when the command was queued. A reload replaces it, and a command bound to the old one is stale.</summary>
    public string? ContentScriptInstanceId { get; init; }
    public CompanionActionKind Action { get; init; }
    public CompanionSelector? Selector { get; init; }
    /// <summary>Input for Fill/Select, or the route for Navigate. Never code.</summary>
    public string? Value { get; init; }
    /// <summary>Expected text, value or route for a wait or an assertion.</summary>
    public string? Expected { get; init; }
    public CompanionTextMatch Match { get; init; } = CompanionTextMatch.Equals;
    public int TimeoutMs { get; init; } = 8000;
    /// <summary>Only for <see cref="CompanionActionKind.VerifySelectors"/>: the selectors to resolve (bounded).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CompanionSelector>? Selectors { get; init; }
}

/// <summary>Extension → BirkNext. Observations and an outcome; no page text beyond a short accessible name, no payloads.</summary>
public sealed record CompanionAutomationResult
{
    public string CommandId { get; init; } = "";
    public string StepId { get; init; } = "";
    public CriticalE2EStatus Status { get; init; } = CriticalE2EStatus.NotRun;
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public double DurationMs { get; init; }
    /// <summary>Normalized path the page was on when the command finished.</summary>
    public string? ObservedRoute { get; init; }
    /// <summary>For ReadValue and AssertValue: the observed control value, sanitized and length-capped.</summary>
    public string? ObservedValue { get; init; }
    /// <summary>Null when the command performed an action rather than an assertion.</summary>
    public bool? AssertionResult { get; init; }
    /// <summary>Page identity whose Browser Companion evidence covers this step, when one is available.</summary>
    public string? EvidenceReference { get; init; }
    public string? SafeSummary { get; init; }
    public string? SanitizedError { get; init; }
    /// <summary>Only for <see cref="CompanionActionKind.PickElement"/>: the element the tester picked.</summary>
    public CompanionElementDescriptor? Element { get; init; }
    /// <summary>Only for <see cref="CompanionActionKind.VerifySelectors"/>: one check per requested selector, in request order.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CompanionSelectorCheck>? SelectorChecks { get; init; }
}

/// <summary>Extension → backend envelope for a command outcome, carrying the same session proof as a heartbeat.</summary>
public sealed record CompanionAutomationResultEnvelope
{
    public string SessionId { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public string ExtensionVersion { get; init; } = "";
    public CompanionAutomationResult Result { get; init; } = new();
}

/// <summary>Why a command could not be queued. A queue refusal is a Blocked step, never a Failed one.</summary>
public sealed record CompanionCommandDispatchResult
{
    public bool Accepted { get; init; }
    public string CommandId { get; init; } = "";
    public CompanionCommandState State { get; init; } = CompanionCommandState.Pending;
    public string Message { get; init; } = "";
}

// ── Flow definition ────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EIntegrationKind
{
    Http,
    GraphQl,
    EventHub,
    /// <summary>Poll a REST or GraphQL endpoint until the expectation holds. This is where an integration flow earns its PASS.</summary>
    Poll,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EComparison
{
    Equals,
    Contains,
    Exists,
    NotExists,
}

/// <summary>
/// What an integration step observes.
///
/// Deliberately not a JSON path. BirkNext reaches authenticated APIs through the authenticated review gateway, and that
/// gateway does not hand response bodies back — by design, because a body from a target environment is the one thing
/// most likely to carry personal data. Rather than widen that boundary for a test runner, a flow asserts over what the
/// gateway does expose, and the way to assert on business state is to write a query that returns data only when the
/// state holds: a GraphQL query filtered by the run correlation id answers "did it propagate?" with
/// <see cref="CriticalE2EObservable.GraphQlHasData"/> and nothing leaves the environment.
/// </summary>
public sealed record CriticalE2EExpectation
{
    public CriticalE2EObservable Observable { get; init; } = CriticalE2EObservable.StatusCode;
    public CriticalE2EComparison Comparison { get; init; } = CriticalE2EComparison.Equals;
    public string ExpectedValue { get; init; } = "200";

    public string Describe() => $"{Observable} {Comparison} {ExpectedValue}";
}

/// <summary>The facts an authenticated execution exposes to a flow. No body, no headers beyond the safe allow-list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EObservable
{
    StatusCode,
    /// <summary>True when the GraphQL response carried a data payload — the workhorse for "has it arrived downstream?".</summary>
    GraphQlHasData,
    GraphQlErrorCount,
}

public sealed record CriticalE2EStepDefinition
{
    public string StepId { get; init; } = "";
    public string Description { get; init; } = "";

    // Browser steps
    public CompanionActionKind? BrowserAction { get; init; }
    public CompanionSelector? Selector { get; init; }
    /// <summary>Fill/Select input, or the route for Navigate. Supports ${RunId}, ${CorrelationId}, ${Timestamp}, ${RandomGuid}.</summary>
    public string? Value { get; init; }
    public string? Expected { get; init; }
    public CompanionTextMatch Match { get; init; } = CompanionTextMatch.Equals;

    // Integration steps
    public CriticalE2EIntegrationKind? IntegrationAction { get; init; }
    /// <summary>Which configured integration / API target this step uses. BirkNext never re-enters a URL here.</summary>
    public string? IntegrationId { get; init; }
    public string? Method { get; init; }
    /// <summary>Request path, GraphQL operation name, or Event Hub name — resolved against the configured integration.</summary>
    public string? PathOrOperation { get; init; }
    public string? Body { get; init; }
    public CriticalE2EExpectation? Expect { get; init; }

    public int TimeoutMs { get; init; } = 10_000;
    public int? PollIntervalMs { get; init; }

    /// <summary>
    /// The business assertion this flow exists to make. A flow with no final assertion can never pass, because "all the
    /// clicks executed" is not a statement about the system under test.
    /// </summary>
    public bool IsFinalAssertion { get; init; }

    // Page context (browser steps). Captured page, execution page and expected destination are separate facts: knowing where an
    // element was picked never implies where the click leads.
    /// <summary>Normalized route template the element was picked on (provenance).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CapturedOnRoute { get; init; }
    /// <summary>Route template the bound live page must match before the action runs. Mismatch = Blocked "Page mismatch".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ExecutionRoute { get; init; }
    /// <summary>Route template the page must reach after the action. Mismatch = Failed. Never inferred from the captured page.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ExpectedDestination { get; init; }
    /// <summary>A person reviewed this step's fragile selector and accepted it (no better unique selector existed).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SelectorReviewed { get; init; }

    public bool IsBrowserStep => BrowserAction.HasValue;
    public bool IsIntegrationStep => IntegrationAction.HasValue;
}

public sealed record CriticalE2EFlowDefinition
{
    public string Id { get; init; } = "";
    /// <summary>The delivery module this flow covers. Data-driven, so a new module needs no code change.</summary>
    public string Module { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Critical (default, counts toward release coverage) or Diagnostic (never does).</summary>
    public CriticalE2EFlowKind Kind { get; init; } = CriticalE2EFlowKind.Critical;
    /// <summary>
    /// The kind of test (UI smoke, UI functional, Business E2E …), independent of <see cref="Kind"/>. Absent in records stored before it
    /// existed, which therefore load as <see cref="CriticalE2ETestType.Unknown"/>. Not written while Unknown, so a legacy definition's
    /// material content (and its fingerprint, which earlier runs are tied to) is unchanged until a person classifies it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public CriticalE2ETestType TestType { get; init; } = CriticalE2ETestType.Unknown;
    public CriticalE2EExecutionMode Mode { get; init; }
    public string ProfileId { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public bool Enabled { get; init; } = true;
    /// <summary>Counts toward the delivery requirement and can block a release.</summary>
    public bool RequiredForRelease { get; init; }
    /// <summary>
    /// Plain statement of where automation starts and stops, e.g. "Event Hub → M2LB; BiRK → Debezium is not automated".
    /// Shown with every result, because a green flow that silently skips half the chain is worse than no flow.
    /// </summary>
    public string AutomationBoundary { get; init; } = "";
    public CriticalE2EAuthenticationRequirement AuthenticationRequirement { get; init; }
    public int TimeoutMs { get; init; } = 120_000;
    public int PollingIntervalMs { get; init; } = 1_000;
    /// <summary>Persisted execution sequence: array position is the order, independent of StepId. Never sort by ID.</summary>
    public List<CriticalE2EStepDefinition> Steps { get; init; } = [];
    /// <summary>How the flow obtains and disposes of test data. Synthetic only.</summary>
    public string TestDataPolicy { get; init; } = "";
    public List<string> Tags { get; init; } = [];
    public int Version { get; init; } = 1;

    /// <summary>The concrete business outcome the flow proves (preferred over a final-marked assertion step).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CriticalE2EFinalOutcome? FinalOutcome { get; init; }
    /// <summary>Structured automation boundary. <see cref="AutomationBoundary"/> stays as the legacy/explanatory text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CriticalE2EAutomationBoundary? Boundary { get; init; }
    /// <summary>Central Test Data assets this flow uses (aliases only; values stay in Test Data). <see cref="TestDataPolicy"/> is a legacy note.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? TestDataAliases { get; init; }
    /// <summary>Stable TestDataAssetIds, position-aligned with <see cref="TestDataAliases"/> (null entry = legacy alias-only reference).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string?>? TestDataAssetIds { get; init; }
    /// <summary>Placeholders (${data:variable}) in step values, routes or the outcome mapped to central Test Data aliases.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CriticalE2EDataMapping>? DataMappings { get; init; }
    /// <summary>Provenance only — never execution truth.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CriticalE2EFlowSource? Source { get; init; }
    /// <summary>Optional requirement / use-case id this flow verifies (a reference, the requirement text stays with its owner).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RequirementRef { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateTimeOffset? UpdatedAt { get; init; }

    public bool HasFinalAssertion => Steps.Any(s => s.IsFinalAssertion) || FinalOutcome is not null;

    /// <summary>Why an API (integration) flow stored before 2026-12-04 no longer runs here.</summary>
    public const string UnsupportedApiFlow = "API flows are not supported: UI Test Automation runs browser flows only. Check API end-to-end behaviour in Integration Testing.";

    /// <summary>
    /// Why this flow cannot run, or null when it can. Lives on the definition rather than in either the backend or the
    /// editor, because the two answering differently is how a flow gets saved that can never pass.
    /// </summary>
    public string? ConfigurationProblem()
    {
        if (string.IsNullOrWhiteSpace(Module)) return "No module is assigned.";
        if (string.IsNullOrWhiteSpace(Name)) return "The flow has no name.";
        if (Steps.Count == 0) return "The flow has no steps.";
        // Without this, a flow can only ever report that its clicks executed — which is not a statement about M2LB.
        if (!HasFinalAssertion) return "The flow has no final business assertion.";
        if (FinalOutcome is { } outcome && outcome.Kind is not CriticalE2EOutcomeKind.UrlEquals and not CriticalE2EOutcomeKind.UrlContains
                and not CriticalE2EOutcomeKind.ProviderVerified and not CriticalE2EOutcomeKind.SuccessMessageVisible
                && string.IsNullOrWhiteSpace(outcome.Selector?.Value) && string.IsNullOrWhiteSpace(outcome.Selector?.Role))
            return "The final outcome has no element to check.";
        if (FinalOutcome is { Kind: not CriticalE2EOutcomeKind.ElementVisible and not CriticalE2EOutcomeKind.ElementHidden and not CriticalE2EOutcomeKind.ProviderVerified } expected
                && string.IsNullOrWhiteSpace(expected.Expected))
            return "The final outcome has no expected value.";
        // 2026-12-04: UI Test Automation is browser-only.
        if (Mode != CriticalE2EExecutionMode.CompanionBrowser || Steps.Any(s => s.IsIntegrationStep))
            return UnsupportedApiFlow;
        if (string.IsNullOrWhiteSpace(ProfileId)) return "No Target Environment is selected.";
        if (Steps.Any(s => !s.IsBrowserStep && !s.IsIntegrationStep)) return "A step has no action.";
        if (Steps.Any(s => s.BrowserAction == CompanionActionKind.PickElement))
            return "Pick element is an authoring action, not a flow step.";
        if (Steps.Any(s => s.BrowserAction == CompanionActionKind.VerifySelectors))
            return "Selector verification is an authoring action, not a flow step.";
        if (Steps.Any(s => s.BrowserAction == CompanionActionKind.OpenTab))
            return "Opening a new tab is a sign-in helper, not a flow step.";
        if (Steps.Any(s => s.IsBrowserStep && s.BrowserAction != CompanionActionKind.Navigate
                && s.BrowserAction != CompanionActionKind.AssertRoute && s.BrowserAction != CompanionActionKind.WaitForRoute
                && string.IsNullOrWhiteSpace(s.Selector?.Value) && string.IsNullOrWhiteSpace(s.Selector?.Role)))
            return "A browser step has no element to act on.";
        return null;
    }
}

// ── Results ────────────────────────────────────────────────────────────────────

public sealed record CriticalE2EStepResult
{
    public string StepId { get; init; } = "";
    public string Description { get; init; } = "";
    public CriticalE2EStatus Status { get; init; } = CriticalE2EStatus.NotRun;
    public bool IsFinalAssertion { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset CompletedAt { get; init; }
    public double DurationMs { get; init; }
    public string? SafeSummary { get; init; }
    public string? SanitizedError { get; init; }
    public string? ObservedRoute { get; init; }
    public string? ObservedValue { get; init; }
    public string? EvidenceReference { get; init; }
    /// <summary>
    /// How current the referenced browser evidence is relative to this run. A step that cites evidence captured before
    /// the run started is citing something that cannot be its own outcome, and the result says so rather than letting
    /// yesterday stand in for today.
    /// </summary>
    public BrowserCompanion.BrowserEvidenceFreshness? EvidenceFreshness { get; init; }
    /// <summary>"Action" (executed), "Assertion" (proved something) or "Outcome" (the flow's final business outcome).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Kind { get; init; }
}

public sealed record CriticalE2ERunResult
{
    public string RunId { get; init; } = "";
    public string FlowId { get; init; } = "";
    public string FlowName { get; init; } = "";
    public string Module { get; init; } = "";
    public CriticalE2EExecutionMode Mode { get; init; }
    public string ProfileId { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public double DurationMs { get; init; }
    public CriticalE2EStatus Status { get; init; } = CriticalE2EStatus.NotRun;
    public string CorrelationId { get; init; } = "";
    public List<CriticalE2EStepResult> StepResults { get; init; } = [];
    /// <summary>One sentence, already sanitized. Never a stack trace, a payload or a token.</summary>
    public string? FailureReason { get; init; }
    public string AutomationBoundary { get; init; } = "";
    public bool RequiredForRelease { get; init; }
    public string? BuildId { get; init; }
    public string? ReleaseId { get; init; }
    public string? CommitSha { get; init; }
    public List<string> EvidenceReferences { get; init; } = [];
    public Dictionary<string, string> SafeDiagnosticMetadata { get; init; } = new();
    /// <summary>
    /// When the run was archived: hidden from the default history view, kept intact as evidence. Archive state is the only
    /// thing that ever changes on a recorded run — its status, steps, timestamps and build stay exactly as recorded, and
    /// release evidence and coverage read archived runs like any other. Null = active.
    /// </summary>
    public DateTimeOffset? ArchivedAt { get; init; }
    public string? ArchiveReason { get; init; }

    /// <summary>The definition version this run executed. Older runs stay tied to the version they ran.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int FlowVersion { get; init; }
    /// <summary>SHA-256 of the executed definition's material content (the same content that decides a new version); the exact definition is kept
    /// in the flow's version history. Null for runs recorded before fingerprints existed.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? FlowFingerprint { get; init; }
    /// <summary>The run can count toward a release: critical, release-ready definition, build bound. Otherwise a diagnostic result.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ReleaseEvidence { get; init; }
    /// <summary>Why the run is not release evidence (e.g. "Diagnostic result · does not count as release evidence").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? ReleaseEvidenceNote { get; init; }
    /// <summary>True only when the flow's own boundary includes downstream and its steps verified it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool DownstreamVerified { get; init; }
    /// <summary>"Not verified by this flow" / "Verified by this flow" — shown beside the browser result.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? DownstreamOutcome { get; init; }
    /// <summary>The final outcome the run evaluated, as text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? OutcomeText { get; init; }
    /// <summary>"Manual" or "Delivery evidence": where the build identity came from.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? BuildSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public CriticalE2EAutomationBoundary? Boundary { get; init; }
    /// <summary>Central Test Data aliases used (references only, never values).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? TestDataAliases { get; init; }
    /// <summary>The stable TestDataAssetIds the run actually used. Null in runs recorded before stable ids: their identity is "not recorded" and is
    /// never inferred from today's asset with the same alias.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? TestDataAssetIds { get; init; }
    /// <summary>The release gate policy in force when the run was recorded (<see cref="CriticalE2EGatePolicy.Current"/>). Null = recorded before
    /// gate policies were versioned: a build whose evidence is only such runs keeps being evaluated by <see cref="CriticalE2EGatePolicy.Legacy"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? GatePolicyVersion { get; init; }
    /// <summary>The Companion page the run was bound to (identity only).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? CompanionPageId { get; init; }

    public int PassedSteps => StepResults.Count(s => s.Status == CriticalE2EStatus.Passed);
    public int TotalSteps => StepResults.Count;
    [JsonIgnore] public bool Archived => ArchivedAt is not null;
}

/// <summary>Which runs "Archive old runs" selects. The latest run and the current release-evidence run are never selected.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EArchiveSelection { AllExceptLatest, NotOnCurrentBuild, Selected }

/// <summary>What archive and clear would touch for one flow — shown before either action, computed by the backend.</summary>
public sealed record CriticalE2EHistoryPreview
{
    public string FlowId { get; init; } = "";
    public string FlowName { get; init; } = "";
    public string Module { get; init; } = "";
    public CriticalE2EFlowKind Kind { get; init; }
    public int ActiveRuns { get; init; }
    public int ArchivedRuns { get; init; }
    /// <summary>Runs recorded against a build.</summary>
    public int BuildLinkedRuns { get; init; }
    /// <summary>Build-linked runs of a release-required critical flow: release evidence for their build. Clear never removes them.</summary>
    public int ReleaseEvidenceRuns { get; init; }
    /// <summary>Of <see cref="ReleaseEvidenceRuns"/>, those not archived: what blocks a clear that leaves archived runs alone.</summary>
    public int ActiveReleaseEvidenceRuns { get; init; }
    public string? LatestRunId { get; init; }
    /// <summary>The run the release verdict currently uses for the named build, if any.</summary>
    public string? CurrentEvidenceRunId { get; init; }
    public int ArchiveCandidates { get; init; }
    /// <summary>Null when no build is named (the build-aware option is then unavailable).</summary>
    public int? ArchiveCandidatesNotOnCurrentBuild { get; init; }
    public bool ClearBlocked { get; init; }
    public string? ClearBlockedReason { get; init; }
}

public sealed record CriticalE2EHistoryPreviewRequest
{
    public CriticalE2EOverviewRequest Context { get; init; } = new();
    public string FlowId { get; init; } = "";
}

public sealed record CriticalE2EArchiveRequest
{
    public CriticalE2EOverviewRequest Context { get; init; } = new();
    public string FlowId { get; init; } = "";
    public CriticalE2EArchiveSelection Selection { get; init; }
    /// <summary>For <see cref="CriticalE2EArchiveSelection.Selected"/>: the runs to archive (they must belong to the flow).</summary>
    public List<string> RunIds { get; init; } = [];
}

public sealed record CriticalE2ERestoreRequest
{
    public CriticalE2EOverviewRequest Context { get; init; } = new();
    public List<string> RunIds { get; init; } = [];
}

public sealed record CriticalE2EClearRequest
{
    public CriticalE2EOverviewRequest Context { get; init; } = new();
    public string FlowId { get; init; } = "";
    public bool IncludeArchived { get; init; } = true;
    /// <summary>Must equal <see cref="CriticalE2EHistoryPolicy.ClearConfirmation"/>; anything else changes nothing.</summary>
    public string Confirmation { get; init; } = "";
}

/// <summary>Outcome of a history action, with the refreshed overview. History actions never run a flow or touch the companion.</summary>
public sealed record CriticalE2EHistoryActionResult
{
    public int Changed { get; init; }
    public bool Blocked { get; init; }
    public string Message { get; init; } = "";
    public List<string> Skipped { get; init; } = [];
    public CriticalE2EOverview Overview { get; init; } = new();
}

public static class CriticalE2EHistoryPolicy
{
    public const string ClearConfirmation = "CLEAR";
}

/// <summary>Correlation ids are generated centrally so every flow and every log line spells them the same way.</summary>
public static class CriticalE2ECorrelation
{
    public const string Prefix = "M2LB-E2E";
    /// <summary>Also the required prefix for synthetic test data, so a stray record is recognisable at a glance.</summary>
    public const string TestDataPrefix = "M2LB-E2E-";

    public static string New(DateTimeOffset now) => $"{Prefix}-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
}

/// <summary>
/// Environments a critical flow may be executed against. Production is absent, and that is the point: browser
/// automation against production is out of scope for V1 and the gate is enforced in the backend, the extension worker
/// and the content script rather than by hiding a button.
/// </summary>
public static class CriticalE2EEnvironmentPolicy
{
    private static readonly string[] Automatable = ["Local", "Development", "QA", "Test", "RC"];

    public static bool AllowsAutomation(string? environmentType) =>
        environmentType is not null && Automatable.Contains(environmentType.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>An unknown environment is treated as production. Guessing in the permissive direction is how a probe ends up clicking in production.</summary>
    public static string BlockedReason(string? environmentType) =>
        string.IsNullOrWhiteSpace(environmentType)
            ? "Environment type is unknown, so automation is not permitted."
            : $"Automation is not permitted against a {environmentType} environment.";
}

// ── Coverage and release aggregation ───────────────────────────────────────────

public sealed record CriticalE2EModuleCoverage
{
    public string Module { get; init; } = "";
    public List<CriticalE2EFlowSummary> Flows { get; init; } = [];
    /// <summary>A registered delivery module. Manual labels are listed separately and never count.</summary>
    public bool Registered { get; init; } = true;
    /// <summary>Covered only by a required, enabled, critical flow whose definition is release-ready and that can carry Business E2E coverage
    /// under the gate policy that evaluated it (policy 2: test type Business E2E; legacy policy: any critical flow).</summary>
    public bool Covered => Registered && Flows.Any(f => f.RequiredForRelease && f.Enabled && f.Kind == CriticalE2EFlowKind.Critical && f.Readiness.ReleaseReady
        && f.Gate.CountsTowardBusinessE2E);
    /// <summary>"M01 · required flow ready · no build selected" style text.</summary>
    public string Status { get; init; } = "";
}

public sealed record CriticalE2EFlowSummary
{
    public string FlowId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Module { get; init; } = "";
    public CriticalE2EFlowKind Kind { get; init; } = CriticalE2EFlowKind.Critical;
    /// <summary>The definition's test type; <see cref="CriticalE2ETestType.Unknown"/> = legacy / not classified.</summary>
    public CriticalE2ETestType TestType { get; init; } = CriticalE2ETestType.Unknown;
    public CriticalE2EExecutionMode Mode { get; init; }
    public int StepCount { get; init; }
    public bool Enabled { get; init; }
    public bool RequiredForRelease { get; init; }
    public bool Configured { get; init; }
    /// <summary>Why the flow is not configured, when it is not. Empty otherwise.</summary>
    public string? ConfigurationProblem { get; init; }
    public CriticalE2EStatus LastStatus { get; init; } = CriticalE2EStatus.NotRun;
    public DateTimeOffset? LastRunAt { get; init; }
    public string? LastBuildId { get; init; }
    /// <summary>The run reported in <see cref="LastStatus"/> (its release evidence when <see cref="LastResultMatchesRelease"/>). Null when never run.</summary>
    public string? LastRunId { get; init; }
    /// <summary>
    /// True only when a build is named and the most recent result belongs to it. With no build named nothing matches a
    /// release: the latest result is still reported (LastStatus), it just is not release evidence.
    /// </summary>
    public bool LastResultMatchesRelease { get; init; }
    public int Version { get; init; } = 1;
    public int ActionSteps { get; init; }
    public int Assertions { get; init; }
    public string Outcome { get; init; } = "";
    /// <summary>"Explicit" or "Not explicit" (shown as text, never only colour).</summary>
    public string BoundaryStatus { get; init; } = "Not explicit";
    public string? BoundaryText { get; init; }
    public CriticalE2EFlowReadiness Readiness { get; init; } = new();
    public CriticalE2EFlowSource? Source { get; init; }
    /// <summary>The last run's own label (Diagnostic pass, Browser journey passed · downstream not verified …).</summary>
    public string? LastResultLabel { get; init; }
    /// <summary>The last run executed an older definition version: "Review required" before it is read as current.</summary>
    public bool LastRunStale { get; init; }
    /// <summary>Whether (and why) this flow counts toward Business E2E under the gate policy that evaluated it, with that policy's version.</summary>
    public CriticalE2EGateEligibility Gate { get; init; } = new();
}

/// <summary>The release verdict. Incomplete and Blocked are different answers and must not be merged into "not ready".</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EReleaseDisposition
{
    /// <summary>Every required flow passed against this build.</summary>
    Ready,
    /// <summary>A required flow has not run against this build yet. Nothing is known to be wrong.</summary>
    Incomplete,
    /// <summary>A required flow failed, or a prerequisite prevented one from running.</summary>
    Blocked,
    /// <summary>No required flows are configured, so the gate says nothing at all.</summary>
    NotConfigured,
    /// <summary>
    /// Required flows are configured, but no build is named, so release evidence is not evaluated. Runs without a build
    /// still execute and keep their results; they are execution history, not release evidence. Never Ready, never Failed.
    /// Appended so existing values keep their meaning.
    /// </summary>
    NotEvaluated,
    /// <summary>
    /// Gate policy 2 only: a required critical flow was stored before test types existed and must be classified by a person before it can
    /// count toward Business E2E. Nothing failed, nothing passed by default. Never Ready. Appended so existing values keep their meaning.
    /// </summary>
    ReviewRequired,
}

public sealed record CriticalE2EReleaseStatus
{
    public string? BuildId { get; init; }
    public string? ReleaseId { get; init; }
    public string EnvironmentId { get; init; } = "";
    public CriticalE2EReleaseDisposition Disposition { get; init; } = CriticalE2EReleaseDisposition.NotConfigured;
    /// <summary>Modules with at least one enabled, required flow — the delivery requirement's definition coverage.</summary>
    public int ModulesCovered { get; init; }
    public int ModulesTotal { get; init; }
    public int RequiredFlowsPassed { get; init; }
    public int RequiredFlowsTotal { get; init; }
    public int RequiredFlowsPending { get; init; }
    public int RequiredFlowsFailed { get; init; }
    public int RequiredFlowsBlocked { get; init; }
    public string Summary { get; init; } = "";
    /// <summary>Required flows whose definition is not release-ready (they block the gate).</summary>
    public int RequiredFlowsNotReady { get; init; }
    /// <summary>"Manual" or "Delivery evidence".</summary>
    public string? BuildSource { get; init; }
    /// <summary>The gate policy that produced this verdict (provenance). A build whose evidence was recorded before versioned policies is
    /// evaluated by <see cref="CriticalE2EGatePolicy.Legacy"/>, so its verdict is unchanged; anything else by <see cref="CriticalE2EGatePolicy.Current"/>.</summary>
    public string PolicyVersion { get; init; } = CriticalE2EGatePolicy.Legacy;
    /// <summary>Policy 2: required critical flows that need a person to classify their test type ("Legacy classification requires review").</summary>
    public int RequiredFlowsLegacyReview { get; init; }
    /// <summary>Required flows that count toward Business E2E on this build (passed, release-ready, Critical, Business E2E under policy 2).</summary>
    public int BusinessE2EFlowsCounted { get; init; }
    /// <summary>The required flows this verdict evaluated (enabled, required for release, Critical), whatever their test type.</summary>
    public List<string> RequiredFlowIds { get; init; } = [];
    /// <summary>The required flows that block this verdict and why (a failed required flow of any test type, one that cannot run, one not release-ready).
    /// Empty when no build is named: nothing is evaluated then.</summary>
    public List<CriticalE2EBlockingFlow> BlockingFlows { get; init; } = [];
}

/// <summary>A required flow that is a mandatory release blocker on the evaluated build, with the reason.</summary>
public sealed record CriticalE2EBlockingFlow(string FlowId, string Reason);

// ── Page contracts (BirkNext UI ⇄ backend) ─────────────────────────────────────

/// <summary>
/// Whether a transport can run something right now. Deliberately separate from whether a flow passed: a ready engine
/// with no flows says nothing about quality, and a blocked engine says nothing about the application.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CriticalE2EEngineState
{
    Ready,
    /// <summary>The companion is not paired, not connected, or not on an approved page. The user can fix this; nothing is broken.</summary>
    RequiresBrowserSession,
    /// <summary>Nothing has been configured for this transport yet.</summary>
    NotConfigured,
    /// <summary>Configured, but this environment cannot be automated — production, or an unknown environment type.</summary>
    Unavailable,
}

public sealed record CriticalE2EEngineStatus
{
    public CriticalE2EEngineState State { get; init; } = CriticalE2EEngineState.NotConfigured;
    public string Message { get; init; } = "";
    /// <summary>What the user should do next, when there is something to do. Empty when the engine is ready.</summary>
    public string? Action { get; init; }
    public bool Ready => State == CriticalE2EEngineState.Ready;
}

/// <summary>UI → backend. Everything the backend needs that lives in the frontend's environment configuration.</summary>
public sealed record CriticalE2EOverviewRequest
{
    public string ProfileId { get; init; } = "";
    public string EnvironmentId { get; init; } = "";
    public string EnvironmentName { get; init; } = "";
    public string? EnvironmentType { get; init; }
    public string? BuildId { get; init; }
    public string? ReleaseId { get; init; }
    public string? CommitSha { get; init; }
    /// <summary>"Manual" (typed) or "Delivery evidence" (chosen from a detected build). Typed values are never pipeline verified.</summary>
    public string? BuildSource { get; init; }
    /// <summary>
    /// Module suggestions from the frontend's project evidence (proposals only). Release coverage is computed from the backend's
    /// registered modules — a module named here or typed on a flow never becomes authoritative by being named.
    /// </summary>
    public List<string> Modules { get; init; } = [];
    /// <summary>How BirkNext reaches authenticated APIs for this environment. Never a credential.</summary>
    public string? AuthenticationMethod { get; init; }
    public string? ContextFingerprint { get; init; }
}

/// <summary>
/// The paired browser as attended execution sees it right now, read from the Companion's live session. Nothing here comes
/// from stored evidence, and nothing here is a result.
/// </summary>
public sealed record CriticalE2EAttendedReadiness
{
    /// <summary>Ready to run attended browser steps, or why not (Unavailable for production, RequiresBrowserSession otherwise).</summary>
    public CriticalE2EEngineStatus Status { get; init; } = new();
    public bool CompanionConnected { get; init; }
    public int OpenApprovedPages { get; init; }
    /// <summary>The one live approved page, when exactly one is open.</summary>
    public string? CurrentOrigin { get; init; }
    public string? CurrentRoute { get; init; }
    public bool ElementPickSupported { get; init; }
}

public sealed record CriticalE2EOverview
{
    public string EnvironmentId { get; init; } = "";
    public string EnvironmentName { get; init; } = "";
    public CriticalE2EReleaseStatus Release { get; init; } = new();
    public List<CriticalE2EModuleCoverage> Modules { get; init; } = [];
    public List<CriticalE2EFlowSummary> Flows { get; init; } = [];
    public CriticalE2EEngineStatus BrowserEngine { get; init; } = new();
    /// <summary>
    /// Whether "Select from browser" can be used right now. Independent of whether any browser flow exists yet, because
    /// picking elements is how the first one gets written.
    /// </summary>
    public CriticalE2EEngineStatus ElementPick { get; init; } = new();
    public CriticalE2EAttendedReadiness Attended { get; init; } = new();
    /// <summary>The most recent active runs and the most recent archived runs, newest first. Archived ones are hidden by default.</summary>
    public List<CriticalE2ERunResult> History { get; init; } = [];
    /// <summary>Archived runs stored for the environment, including any beyond the ones sent in <see cref="History"/>.</summary>
    public int ArchivedRunCount { get; init; }
    /// <summary>Registered delivery modules (authoritative) and where they came from.</summary>
    public List<CriticalE2ERegisteredModule> RegisteredModules { get; init; } = [];
    /// <summary>Module names known to other evidence (projects, pipelines) that could be registered — proposals only.</summary>
    public List<CriticalE2EModuleSuggestion> ModuleSuggestions { get; init; } = [];
    /// <summary>Flow module labels that are not registered modules ("Unresolved module · manual label").</summary>
    public List<string> UnresolvedModules { get; init; } = [];
}

/// <summary>A delivery module registered for release coverage. Registration is explicit; typing a label on a flow never registers one.</summary>
public sealed record CriticalE2ERegisteredModule
{
    public string Name { get; init; } = "";
    /// <summary>"Module administration", "Project module", "Delivery evidence".</summary>
    public string Source { get; init; } = "Module administration";
    public DateTimeOffset RegisteredAt { get; init; }
}

public sealed record CriticalE2EModuleSuggestion(string Name, string Source);

public sealed record CriticalE2EModuleRequest
{
    public CriticalE2EOverviewRequest Context { get; init; } = new();
    public string Name { get; init; } = "";
    public string Source { get; init; } = "Module administration";
}

public sealed record CriticalE2ERunFlowRequest
{
    public CriticalE2EOverviewRequest Context { get; init; } = new();
    /// <summary>Run one flow. Empty runs every enabled flow of <see cref="Mode"/>.</summary>
    public string? FlowId { get; init; }
    public CriticalE2EExecutionMode? Mode { get; init; }
}

public sealed record CriticalE2ERunBatchResult
{
    public List<CriticalE2ERunResult> Runs { get; init; } = [];
    public CriticalE2EOverview Overview { get; init; } = new();
    public string Message { get; init; } = "";
}

/// <summary>
/// One immutable version of a flow definition, appended when a save creates a new version (or, once, for the version current when history
/// started: <see cref="Backfilled"/>). A run names <c>FlowVersion</c> and <c>FlowFingerprint</c>; this record is the definition it executed.
/// </summary>
public sealed record CriticalE2EFlowVersionRecord
{
    public string FlowId { get; init; } = "";
    public int Version { get; init; }
    public string Fingerprint { get; init; } = "";
    public DateTimeOffset RecordedAt { get; init; }
    /// <summary>True when the version existed before version history was kept (earlier versions of that flow are not available).</summary>
    public bool Backfilled { get; init; }
    public CriticalE2EFlowDefinition Definition { get; init; } = new();
}
