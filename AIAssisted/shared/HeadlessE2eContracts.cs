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
public enum HeadlessE2eStatus { Bestatt, Feilet, Blokkert, IkkeKjort, IkkeDekket }

/// <summary>How far a prerequisite is established. Only <see cref="Verified"/> and <see cref="Found"/> are green; a user's word is not a verification.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2ePrerequisiteState { Missing, NotConfirmed, UserConfirmed, Found, Verified }

public sealed record HeadlessE2ePrerequisite(string Key, string Title, HeadlessE2ePrerequisiteState State, string StateText, string Detail, string? FixText = null, string? FixHref = null);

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
    /// <summary>Always true in the proof of concept: only flows that read are generated.</summary>
    public bool ReadOnlyLocked { get; init; } = true;
    public bool RoleConfirmedByUser { get; init; }
    public string WorkingFolder { get; init; } = "";
    public string? GitVersion { get; init; }
    public bool CredentialManagerFound { get; init; }
}

public sealed record HeadlessE2eSettingsUpdate(string RepositoryUrl, string TargetBranch, string VariableGroup, string? TestAccount, HeadlessE2eTargetInput? Target, bool RoleConfirmedByUser);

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
    /// <summary>Why «Godkjenn flyt» cannot be used now, or null when it can.</summary>
    public string? ApproveBlockedReason { get; init; }
    public IReadOnlyList<HeadlessE2eVariableView> Variables { get; init; } = [];
    /// <summary>Plain notes from the proposal (calls saved without values, parameters taken out …).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>The flow's result in the newest imported run that has it; null = never run.</summary>
    public HeadlessE2eStatus? LastResult { get; init; }
    public string? LastResultCause { get; init; }
    public DateTimeOffset? LastResultAt { get; init; }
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
public sealed record HeadlessE2eStepEdit(string Key, string Name, IReadOnlyList<bool> Checks);
public sealed record HeadlessE2eInputBinding(string Key, string Reference);
public sealed record HeadlessE2eApproveRequest(string ApprovedBy);
public sealed record HeadlessE2eFlowActionResult(bool Ok, string Message, HeadlessE2eFlowView? Flow, IReadOnlyList<string> Problems);

/// <summary>A Test Data value an input can read: «{testdata:alias/row/field}», a label and the (synthetic QA) value.</summary>
public sealed record HeadlessE2eTestDataOption(string Reference, string Label, string Value);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum HeadlessE2eFileChangeKind { Added, Changed, Removed, Unchanged }

public sealed record HeadlessE2eFileDiff(string Path, HeadlessE2eFileChangeKind Kind, bool InLibrary, string Diff, bool Truncated);
public sealed record HeadlessE2eFlowChangeView(string FlowId, string Name, string Change);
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
    /// <summary>Phase 2: flows that are not generated and why («Barn og tjenester: Utkast – godkjenn flyten først»).</summary>
    public IReadOnlyList<string> NotGenerated { get; init; } = [];
}

public sealed record HeadlessE2eSendRequest(string PreviewId, string ApprovedBy, bool ConfirmOverwrite);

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
}

public sealed record HeadlessE2eImportRequest(string FileName, string ContentBase64);

public sealed record HeadlessE2eStepResultView(int Number, string Name, HeadlessE2eStatus Status, string Detail);
public sealed record HeadlessE2eFlowResultView(string FlowId, string Name, HeadlessE2eStatus Status, string? Cause, string Message, IReadOnlyList<HeadlessE2eStepResultView> Steps);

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
}
