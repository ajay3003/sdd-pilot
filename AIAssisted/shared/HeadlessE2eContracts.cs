using System.Text.Json.Serialization;

namespace BirkNext.HeadlessE2E;

// ── Headless E2E (2026-12-14, design: docs/birknext-headless-e2e-design-2026-12-14.md) ────────────────────────────────────────
// What the backend sends the Headless E2E pages. No password, token or credential is ever part of these contracts: the push uses the
// machine's own git and Git Credential Manager, and the test account's password lives only in the M2lbE2eTests variable group.

public static class HeadlessE2eNames
{
    public const string DefaultRepositoryUrl = "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests";
    public const string DefaultRepositoryName = "M2lbE2eTests";
    public const string DefaultTargetBranch = "main";
    public const string DefaultVariableGroup = "M2lbE2eTests";
    public const string PasswordVariable = "E2E_TEST_PASSWORD";
    public const string BranchPrefix = "birknext/headless-e2e/";
    public const string TrxArtifact = "headless-e2e-trx";

    /// <summary>The prefilled «create pull request» page of an Azure DevOps repository, or null when the address is not Azure DevOps.</summary>
    public static string? PullRequestCreateUrl(string repositoryUrl, string branch, string targetBranch)
    {
        if (!Uri.TryCreate(repositoryUrl?.Trim().TrimEnd('/'), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        var path = uri.AbsolutePath.TrimEnd('/');
        var azure = uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".visualstudio.com", StringComparison.OrdinalIgnoreCase);
        if (!azure || !path.Contains("/_git/", StringComparison.Ordinal)) return null;
        return $"{uri.Scheme}://{uri.Host}{path}/pullrequestcreate?sourceRef={branch}&targetRef={targetBranch}";
    }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eStatus { Bestatt, Feilet, Blokkert, IkkeKjort, IkkeDekket,
    /// <summary>Integration flows: a stage with no API BirkNext can read («Ikke observerbar», Ikke vurdert) — never green, never red.</summary>
    IkkeObserverbar,
    /// <summary>Integration flows: a stage after the one that stopped the chain («Ikke nådd»).</summary>
    IkkeNadd,
    /// <summary>Integration flows: the stage is not implemented in the system yet («Ikke implementert») — never green, never a failure, outside the verdict.</summary>
    IkkeImplementert }

public static class HeadlessE2eIntegrationNames
{
    public const string Category = "Integrasjon";
    public const string ChildReference = "{oppsett:integrasjonsbarn}";
    public const string ReporterReference = "{oppsett:innsender}";
    public const string ChildVariable = "E2E_INTEGRATION_CHILD_PID";
    /// <summary>The variables the nightly step maps from the variable group (names only; secret ones are marked secret in the group).</summary>
    public static readonly IReadOnlyList<(string Name, bool Secret)> Variables =
    [
        ("IDPORTEN_TEST_CLIENT_ID", false), ("IDPORTEN_TEST_CLIENT_SECRET", true), ("IDPORTEN_TEST_REDIRECT_URI", false), ("IDPORTEN_TEST_SCOPES", false),
        ("IDPORTEN_TEST_REPORTER_PID", true), ("IDPORTEN_TEST_ACR", false), (ChildVariable, true),
    ];
}

/// <summary>How far a prerequisite is established. Only <see cref="Verified"/> and <see cref="Found"/> are green; a user's word is not a verification.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2ePrerequisiteState { Missing, NotConfirmed, UserConfirmed, Found, Verified }

/// <param name="Title">2026-12-15 («too much text»): at most about six words; names and paths go in <see cref="Codes"/>, the explanation in Detail.</param>
/// <param name="Codes">Technical names the fix needs (variables, groups, files), shown as copyable code on Oversikt.</param>
public sealed record HeadlessE2ePrerequisite(string Key, string Title, HeadlessE2ePrerequisiteState State, string StateText, string Detail, string? FixText = null, string? FixHref = null,
    IReadOnlyList<string>? Codes = null);

/// <summary>A Target Environment chosen on «Oppsett» (from this browser's list; production is never sent).</summary>
public sealed record HeadlessE2eTargetInput(string Id, string Name, string Type, string FrontendUrl, string ApiBaseUrl);

public sealed record HeadlessE2eSettingsView
{
    public string RepositoryUrl { get; init; } = HeadlessE2eNames.DefaultRepositoryUrl;
    public string RepositoryName { get; init; } = HeadlessE2eNames.DefaultRepositoryName;
    public string TargetBranch { get; init; } = HeadlessE2eNames.DefaultTargetBranch;
    public string VariableGroup { get; init; } = HeadlessE2eNames.DefaultVariableGroup;
    /// <summary>The test account (an address, never a password). Empty = the unattended login's test identity is used.</summary>
    public string TestAccount { get; init; } = "";
    public string? TestAccountFromUnattendedLogin { get; init; }
    public HeadlessE2eTargetInput? Target { get; init; }
    /// <summary>Always true for flows from saved calls: they only read. Integration flows are shipped by BirkNext and approved one by one.</summary>
    public bool ReadOnlyLocked { get; init; } = true;
    /// <summary>Integration flows: the synthetic child (alias only, never its identifier) and whether the user marked it for integration flows.</summary>
    public string IntegrationChild { get; init; } = "";
    public bool IntegrationChildMarked { get; init; }
    /// <summary>Integration flows: the synthetic ID-porten TEST reporter (alias only).</summary>
    public string IntegrationReporter { get; init; } = "";
    public IReadOnlyList<HeadlessE2eIdentityOption> IntegrationChildOptions { get; init; } = [];
    public IReadOnlyList<HeadlessE2eIdentityOption> IntegrationReporterOptions { get; init; } = [];
    /// <summary>Altinn apps approved for this BirkNext (backend AltinnTesting:ApprovedApps); an integration flow is generated only for these.</summary>
    public IReadOnlyList<string> ApprovedAltinnApps { get; init; } = [];
    /// <summary>The integration child's barnRegistreringId in M2LB QA (the report read needs it). A synthetic Test-Norge child's id, not a QA child's.</summary>
    public string IntegrationChildRegistrering { get; init; } = "";
    /// <summary>Where the integration child and the reporter come from («Test Data › Altinn › syntetiske barn (AltinnTestDataProvider)»).</summary>
    public string IntegrationDataset { get; init; } = "";
    /// <summary>The named identities: the test account first (primary), then the others with their own password variable.</summary>
    public IReadOnlyList<HeadlessE2eIdentityView> Identities { get; init; } = [];
    public bool RoleConfirmedByUser { get; init; }
    public string WorkingFolder { get; init; } = "";
    public string? GitVersion { get; init; }
    public bool CredentialManagerFound { get; init; }
    /// <summary>2026-12-15: a Git Sources link with the role «Test automation» names the repository and target branch (System Settings › Git
    /// Sources). False = none is linked: Oversikt offers «Link the test automation repository» and nothing is generated or sent.</summary>
    public bool RepositoryLinked { get; init; } = true;
}

/// <summary>Null integration values keep what is saved.</summary>
public sealed record HeadlessE2eSettingsUpdate(string RepositoryUrl, string TargetBranch, string VariableGroup, string? TestAccount, HeadlessE2eTargetInput? Target, bool RoleConfirmedByUser,
    string? IntegrationChild = null, bool? IntegrationChildMarked = null, string? IntegrationReporter = null,
    string? IntegrationChildRegistrering = null, IReadOnlyList<HeadlessE2eIdentityInput>? Identities = null);

/// <summary>A named identity besides the test account: its name (testbruker-begrenset) and sign-in account. Never a password.</summary>
public sealed record HeadlessE2eIdentityInput(string Name, string Account);

/// <summary>A named identity as Oppsett shows it: «mangler» until it is set up, «bekreftet» once a run has signed in as it.</summary>
public sealed record HeadlessE2eIdentityView(string Name, string Account, string PasswordVariable, bool Primary, HeadlessE2ePrerequisiteState State, string StateText, string Detail);

/// <summary>A synthetic Altinn identity BirkNext knows (Test Data › Altinn): alias and label, never the identifier.</summary>
public sealed record HeadlessE2eIdentityOption(string Alias, string Label);

/// <summary>One stage of an integration flow as «Testflyter» shows it.</summary>
public sealed record HeadlessE2eStageView(int Number, string Name, string Kind, string System, string Identity, bool Observable, string Expectation)
{
    public bool ChangesData { get; init; }
    /// <summary>«10 min»; null for a stage that does not wait.</summary>
    public string? WaitLimit { get; init; }
    /// <summary>The limit is BirkNext's default, not measured («antatt»).</summary>
    public bool WaitAssumed { get; init; }
    public string? WaitSource { get; init; }
    public string? Follows { get; init; }
    public string? NotObservableReason { get; init; }
    /// <summary>False for a stage that is not implemented yet («Ikke implementert»).</summary>
    public bool Implemented { get; init; } = true;
    /// <summary>The testplan case the stage covers («SN-API-02 steg 1»), or null.</summary>
    public string? Covers { get; init; }
    /// <summary>A stage without its own read that a later stage confirms indirectly (its number), or null.</summary>
    public int? ConfirmedBy { get; init; }
}

public sealed record HeadlessE2eInputView(string Key, string Description, string Reference, string? Value, string? Problem);
public sealed record HeadlessE2eStepView(int Number, string Name, string ApiArea, string Kind, string Method, string Path, string? OperationName, string? Document,
    string? Variables, IReadOnlyList<string> Captures, IReadOnlyList<string> Checks, string Origin)
{
    /// <summary>Phase 2: the step's stable key (kept while steps move or are removed).</summary>
    public string Key { get; init; } = "";
    /// <summary>Phase 2: every check BirkNext proposed or the flow ships, on or off. <see cref="Checks"/> lists only the ones that are on.</summary>
    public IReadOnlyList<HeadlessE2eCheckView> CheckItems { get; init; } = [];
    /// <summary>The saved real call the step was made from («SearchBarn», 14.12.2026), or null.</summary>
    public string? SourceCall { get; init; }
    /// <summary>What the step expects instead of an ordinary success («Forventer nektet (403 eller 404)»), or null.</summary>
    public string? Expect { get; init; }
    /// <summary>«Denied», «NotFoundOrEmpty», «HiddenOrDenied» or null.</summary>
    public string? ExpectKind { get; init; }
    public int? ExpectStatus { get; init; }
    /// <summary>The named identity the step signs in as; null = the test account.</summary>
    public string? Identity { get; init; }
    /// <summary>2026-12-14 (Testflyt): the case the step refers to («US51990-01»), its testplan, and the inputs the flow feeds from earlier steps.</summary>
    public BirkNext.HeadlessE2E.TestflowCoverView? Case { get; init; }
    public IReadOnlyList<string> Bindings { get; init; } = [];
}

/// <summary>One check of a step: its text, whether it is on, and why BirkNext proposed it.</summary>
public sealed record HeadlessE2eCheckView(int Index, string Text, string Kind, bool Enabled, string Reason);

/// <summary>A value carried from one step's answer to later steps: where it comes from (step + JSON path) and where it is used.</summary>
public sealed record HeadlessE2eVariableView(string Name, int FromStep, string FromStepName, string Path, IReadOnlyList<string> UsedIn);

/// <summary>Phase 2: «Utkast» (proposed or edited, not generated), «Godkjent» (generated) and «Utdatert» (a source call's operation changed).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eFlowState { Utkast, Godkjent, Utdatert }
public sealed record HeadlessE2eNotCoveredView(int Number, string Name, string Reason);

public sealed record HeadlessE2eFlowView(string FlowId, string Name, string Description, string RequiredRole, string Classification, string ApprovedBy,
    IReadOnlyList<HeadlessE2eInputView> Inputs, IReadOnlyList<HeadlessE2eStepView> Steps, IReadOnlyList<HeadlessE2eNotCoveredView> NotCovered, IReadOnlyList<string> Problems)
{
    /// <summary>Phase 2: «SavedCalls», «SourceCode» or «Manual»; <see cref="SourceText"/> says it in Norwegian.</summary>
    public string Source { get; init; } = "SourceCode";
    public string SourceText { get; init; } = "Kildekode";
    public HeadlessE2eFlowState State { get; init; } = HeadlessE2eFlowState.Utkast;
    /// <summary>Why the flow has its state («Godkjent av Ajay 14.12.2026», «Steg 2 «GetBarn»: operasjonen er endret …»).</summary>
    public string StateReason { get; init; } = "";
    /// <summary>Shipped by BirkNext (the seeding rule: editable and deletable, a delete stays deleted).</summary>
    public bool Seeded { get; init; }
    public DateTimeOffset? ApprovedAt { get; init; }
    /// <summary>Why «Godkjenn testflyt» cannot be used now, or null when it can.</summary>
    public string? ApproveBlockedReason { get; init; }
    public IReadOnlyList<HeadlessE2eVariableView> Variables { get; init; } = [];
    /// <summary>Plain notes from the proposal (calls saved without values, parameters taken out …).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>The flow's result in the newest imported run that has it; null = never run.</summary>
    public HeadlessE2eStatus? LastResult { get; init; }
    public string? LastResultCause { get; init; }
    public DateTimeOffset? LastResultAt { get; init; }
    /// <summary>Integration flow (category «Integrasjon»): stages instead of steps, runs nightly only, changes data in TT02/QA.</summary>
    public bool IsIntegration { get; init; }
    public IReadOnlyList<HeadlessE2eStageView> Stages { get; init; } = [];
    /// <summary>«Endrer data i TT02/QA: …»; null for a flow that only reads.</summary>
    public string? ChangesDataText { get; init; }
    /// <summary>How the run is followed through the chain (or why it cannot carry a run reference).</summary>
    public string? RunReference { get; init; }
    /// <summary>«2 av 7 stadier kan observeres».</summary>
    public string? Coverage { get; init; }
    /// <summary>2026-12-14 (Testflyt): the Technical Testing cases the steps refer to («Dekker: US51990-01, SN-API-07 …»).</summary>
    public IReadOnlyList<BirkNext.HeadlessE2E.TestflowCoverView> Covers { get; init; } = [];
    /// <summary>2026-12-14 (Testflyt): a protected («felles») flow from BirkNext — read-only; «Lag kopi» to change it.</summary>
    public bool Protected { get; init; }
    /// <summary>2026-12-14 (Testflyt): the flow is «Utdatert» because a case it refers to changed, moved, was removed or deleted:
    /// «Oppdater fra testtilfellet» (not «Oppdater fra nyeste kall»).</summary>
    public bool OutdatedByCase { get; init; }
    /// <summary>2026-12-14 (Testflyt): the shipped flow differs from BirkNext's version: «Tilbakestill til BirkNext-versjonen» is offered.</summary>
    public bool CanReset { get; init; }
}

/// <summary>A saved real call (AQR › Real calls) offered for a new flow. <see cref="Refusal"/> says why it cannot be a step (it changes data …).</summary>
public sealed record HeadlessE2eSavedCallView(string Id, string Name, string Group, string SubGroup, string Method, string Path, string? OperationName, string OperationType,
    int StatusCode, DateTimeOffset SavedAt, bool ValuesShown, string? Refusal);

/// <summary>The saved calls of the QA environment chosen on «Oppsett»; <see cref="Problem"/> when none can be read (no environment chosen).</summary>
public sealed record HeadlessE2eSavedCallsView(string? EnvironmentName, string? Problem, IReadOnlyList<HeadlessE2eSavedCallView> Calls);

public sealed record HeadlessE2eProposeRequest(string Name, IReadOnlyList<string> CallIds);
public sealed record HeadlessE2eRefusedCallView(string CallId, string Name, string Reason);
public sealed record HeadlessE2eProposeResult(bool Created, string Message, HeadlessE2eFlowView? Flow, IReadOnlyList<HeadlessE2eRefusedCallView> Refused, IReadOnlyList<string> Notes);

/// <summary>An edit of a flow: the steps to keep in their new order (a step left out is removed) with each check on or off, and the Test Data each input reads.</summary>
public sealed record HeadlessE2eFlowEdit(string Name, string Description, string RequiredRole, IReadOnlyList<HeadlessE2eStepEdit> Steps, IReadOnlyList<HeadlessE2eInputBinding> Inputs);
public sealed record HeadlessE2eStepEdit(string Key, string Name, IReadOnlyList<bool> Checks, string? Expect = null, int? ExpectStatus = null, string? Identity = null,
    IReadOnlyList<HeadlessE2eNewCheck>? AddChecks = null);
/// <summary>A check the tester adds to a step: its kind (Present, NotEmpty, IsArray, CountEquals, EqualsValue, AbsentOrMasked, Readable), path and expected value.</summary>
public sealed record HeadlessE2eNewCheck(string Kind, string? Path, string? Expected, string? Label);
public sealed record HeadlessE2eInputBinding(string Key, string Reference);
/// <summary><see cref="ConfirmCreatesData"/>: the approver ticked «Denne testflyten oppretter data» (required for an integration flow).</summary>
public sealed record HeadlessE2eApproveRequest(string ApprovedBy, bool ConfirmCreatesData = false);
public sealed record HeadlessE2eFlowActionResult(bool Ok, string Message, HeadlessE2eFlowView? Flow, IReadOnlyList<string> Problems);

/// <summary>A Test Data value an input can read: «{testdata:alias/row/field}», a label and the (synthetic QA) value.</summary>
public sealed record HeadlessE2eTestDataOption(string Reference, string Label, string Value);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eFileChangeKind { Added, Changed, Removed, Unchanged }

public sealed record HeadlessE2eFileDiff(string Path, HeadlessE2eFileChangeKind Kind, bool InLibrary, string Diff, bool Truncated);
public sealed record HeadlessE2eFlowChangeView(string FlowId, string Name, string Change)
{
    /// <summary>An integration flow: runs nightly only and changes data in TT02/QA.</summary>
    public bool IsIntegration { get; init; }
}
public sealed record HeadlessE2eDriftView(string Path, string Text, bool InLibrary);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2ePrepareState { Ready, NothingToSend, Refused, Failed }

public sealed record HeadlessE2ePrepareResult
{
    public string? PreviewId { get; init; }
    public HeadlessE2ePrepareState State { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<string> Refusals { get; init; } = [];
    public IReadOnlyList<HeadlessE2eDriftView> Drift { get; init; } = [];
    public IReadOnlyList<HeadlessE2eFlowChangeView> Flows { get; init; } = [];
    public IReadOnlyList<HeadlessE2eFileDiff> Files { get; init; } = [];
    public string? Branch { get; init; }
    public bool UpdatesOpenBranch { get; init; }
    public string PullRequestTitle { get; init; } = "";
    public string PullRequestDescription { get; init; } = "";
    public DateTimeOffset? PreparedAt { get; init; }
    /// <summary>Phase 2: flows that are not generated and why («Barn og tjenester: Utkast – godkjenn testflyten først»).</summary>
    public IReadOnlyList<string> NotGenerated { get; init; } = [];
    public string? FixText { get; init; }
    public string? FixHref { get; init; }
}

public sealed record HeadlessE2eSendRequest(string PreviewId, string ApprovedBy, bool ConfirmOverwrite);

// ── Proof of concept, scope 1–7 (2026-12-14) ──────────────────────────────────────────────────────────────────────────────────

/// <summary>One operation in the imported source (Source Analysis) a flow can be made from. <see cref="Refusal"/>: why it cannot (it changes data).</summary>
public sealed record HeadlessE2eSourceOperationView(string Id, string Title, string Source, string ApiArea, string Kind, string? Refusal, IReadOnlyList<string> Arguments, string Origin);
/// <summary>A frontend page and the operations it calls, in order.</summary>
public sealed record HeadlessE2eSourcePageView(string Name, string File, IReadOnlyList<string> OperationIds, int Reads, int Refused);
/// <summary>The imported source's operations; <see cref="Problem"/> says what to do when there are none (import M2LB under Prosjektkilder).</summary>
public sealed record HeadlessE2eSourceView(string? Problem, string? SnapshotText, IReadOnlyList<HeadlessE2eSourceOperationView> Operations, IReadOnlyList<HeadlessE2eSourcePageView> Pages);
/// <summary>A flow from code: a page's chain (<see cref="PageName"/>) or chosen operations; <see cref="Manual"/> = made by hand («Manuell»).</summary>
public sealed record HeadlessE2eCodeProposeRequest(string Name, string? PageName, IReadOnlyList<string>? OperationIds, bool Manual = false, bool AddNegative = false);

/// <summary>«Oppdater fra nyeste kall»: per step the old and the new call, so the tester sees what changed before the flow goes back to Utkast.</summary>
public sealed record HeadlessE2eRefreshStepDiff(string Key, string Name, string OldText, string NewText, bool Changed);
public sealed record HeadlessE2eRefreshPreview(bool CanRefresh, string Message, IReadOnlyList<HeadlessE2eRefreshStepDiff> Steps);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eCheckState { Ok, Problem, Unknown }
/// <summary>One line of «Sjekk oppsettet» or the check before «Godkjenn og send»: what was checked, the result and where to fix it.</summary>
public sealed record HeadlessE2eCheckItem(string Key, string Title, HeadlessE2eCheckState State, string Text, string? FixText = null, string? FixHref = null);
/// <summary>The check before «Godkjenn og send», bound to one preview: sending is refused until it passed for exactly that preview.</summary>
public sealed record HeadlessE2eSendCheck(string PreviewId, bool Passed, IReadOnlyList<HeadlessE2eCheckItem> Items, DateTimeOffset CheckedAt);
public sealed record HeadlessE2eSetupCheck(IReadOnlyList<HeadlessE2eCheckItem> Items, DateTimeOffset CheckedAt);

/// <summary>The one next action on Oversikt (step <see cref="Number"/> of <see cref="Of"/>: setup → flow → approve → send → pipeline → results).</summary>
public sealed record HeadlessE2eNextStep(string Key, string Title, string Text, string ActionText, string Href, int Number, int Of)
{
    /// <summary>A link in Azure DevOps for this step (create the pipeline, the variable group), or null.</summary>
    public string? ExternalHref { get; init; }
    public string? ExternalText { get; init; }
}

/// <summary>One event in a flow's history: made, approved, sent (branch, pull request), a result imported.</summary>
public sealed record HeadlessE2eHistoryEvent(string FlowId, DateTimeOffset At, string Kind, string Text, string? Href = null);
public sealed record HeadlessE2eFlowSummary(string FlowId, string Name, HeadlessE2eFlowState State, HeadlessE2eStatus? LastResult, IReadOnlyList<HeadlessE2eHistoryEvent> History);
/// <summary>Flows per source on Oversikt: «Lagrede kall», «Forslag fra kode», «Manuell», «Levert med BirkNext».</summary>
public sealed record HeadlessE2eSourceGroup(string Source, string SourceText, IReadOnlyList<HeadlessE2eFlowSummary> Flows);
/// <summary>Links into the Azure DevOps project of the repository URL (variable groups, pipelines, repository settings).</summary>
public sealed record HeadlessE2eAzureLinks(string? VariableGroups, string? Pipelines, string? RepositorySettings, string? Repository, string? NewPipeline);

public sealed record HeadlessE2eSendResult
{
    public bool Sent { get; init; }
    public string Message { get; init; } = "";
    public string? Branch { get; init; }
    public string? Commit { get; init; }
    public string? PullRequestCreateUrl { get; init; }
    public string PullRequestTitle { get; init; } = "";
    public string PullRequestDescription { get; init; } = "";
    public DateTimeOffset? SentAt { get; init; }
    /// <summary>What the tester does about a refusal, and where (Azure DevOps, Oppsett).</summary>
    public string? FixText { get; init; }
    public string? FixHref { get; init; }
}

public sealed record HeadlessE2eImportRequest(string FileName, string ContentBase64);

public sealed record HeadlessE2eStepResultView(int Number, string Name, HeadlessE2eStatus Status, string Detail)
{
    /// <summary>Integration stages: the reference followed («inst-1a2b3c4d») and the time the stage used («12 s»), when the run wrote them.</summary>
    public string? Reference { get; init; }
    public string? Elapsed { get; init; }
}
public sealed record HeadlessE2eFlowResultView(string FlowId, string Name, HeadlessE2eStatus Status, string? Cause, string Message, IReadOnlyList<HeadlessE2eStepResultView> Steps)
{
    public bool IsIntegration { get; init; }
    /// <summary>Integration flows: «2 av 7 stadier observert» — the rest are «Ikke observerbar» and not part of Bestått.</summary>
    public string? Coverage { get; init; }
    /// <summary>What the tester does about a block, and where (the variable group in Azure DevOps, Oppsett).</summary>
    public string? FixText { get; init; }
    public string? FixHref { get; init; }
}

public sealed record HeadlessE2eRunView
{
    public string Id { get; init; } = "";
    public DateTimeOffset ImportedAt { get; init; }
    public string FileName { get; init; } = "";
    public DateTimeOffset? RunStartedAt { get; init; }
    public IReadOnlyList<HeadlessE2eFlowResultView> Flows { get; init; } = [];
    /// <summary>Results in the file that belong to no known flow (other tests); counted, never shown as a flow.</summary>
    public int OtherResults { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record HeadlessE2eImportResult(bool Imported, string Message, HeadlessE2eRunView? Run);

public sealed record HeadlessE2eLastSend(string Branch, string? Commit, DateTimeOffset SentAt, string ApprovedBy, string? PullRequestCreateUrl, string PullRequestTitle, string PullRequestDescription);

public sealed record HeadlessE2eOverview
{
    public IReadOnlyList<HeadlessE2ePrerequisite> Prerequisites { get; init; } = [];
    public IReadOnlyList<HeadlessE2eFlowResultView> Flows { get; init; } = [];
    public HeadlessE2eRunView? LatestRun { get; init; }
    public HeadlessE2eLastSend? LastSend { get; init; }
    public bool PreviewWaiting { get; init; }
    public IReadOnlyList<string> GenerationProblems { get; init; } = [];
    public string BirkNextVersion { get; init; } = "";
    public HeadlessE2eNextStep? NextStep { get; init; }
    public IReadOnlyList<HeadlessE2eSourceGroup> SourceGroups { get; init; } = [];
    public HeadlessE2eAzureLinks Links { get; init; } = new(null, null, null, null, null);
    /// <summary>The user said the pipeline exists in Azure DevOps («Pipelinen er opprettet»), or a result was imported.</summary>
    public bool PipelineCreated { get; init; }
}
