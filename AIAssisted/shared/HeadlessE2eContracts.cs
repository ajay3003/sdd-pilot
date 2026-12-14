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
    string? Variables, IReadOnlyList<string> Captures, IReadOnlyList<string> Checks, string Origin);
public sealed record HeadlessE2eNotCoveredView(int Number, string Name, string Reason);

public sealed record HeadlessE2eFlowView(string FlowId, string Name, string Description, string RequiredRole, string Classification, string ApprovedBy,
    IReadOnlyList<HeadlessE2eInputView> Inputs, IReadOnlyList<HeadlessE2eStepView> Steps, IReadOnlyList<HeadlessE2eNotCoveredView> NotCovered, IReadOnlyList<string> Problems);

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
