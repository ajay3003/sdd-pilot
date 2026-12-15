using System.Text.Json.Serialization;

namespace BirkNext.SourceControl;

// 2026-12-15 (user: «System Settings > Azure DevOps (Change Traceability) — this also looks duplicate and OLD?? Maybe remove and change the feature
// to use the new.»): one source-control/work-item connection for every feature. Provider-neutral so a GitHub adapter can be added next; Azure DevOps
// is the first (and today the only) provider. Names only: a credential never crosses this contract.

/// <summary>The kind of source-control/work-item system a connection reaches. 2026-12-15: GitHub is the second provider (read-only).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SourceControlProvider { AzureDevOps, GitHub }

/// <summary>
/// System Settings › Azure DevOps › Connection › «Work items and code»: what Change Traceability, Pipeline Review, Dependency Review and Story
/// closure read through the shared connection. Every value is optional: an empty connection means the Test Plans default connection (else the
/// first one), an empty project means the Test Plans default destination's project, an empty branch means «main». Names only — never a token.
/// </summary>
public sealed record SourceControlDefaults
{
    public Guid? ConnectionId { get; init; }
    public string? Project { get; init; }
    public string? Repository { get; init; }
    public string? Branch { get; init; }
    /// <summary>Where this project's code lives (2026-12-15): null or AzureDevOps = Azure DevOps; GitHub = Change Traceability, Delivery Reporting
    /// and Pipeline Review read GitHub. Work items and Test Plans stay in Azure DevOps either way.</summary>
    public SourceControlProvider? CodeProvider { get; init; }
}

/// <summary>
/// What the shared connection resolves to now. <see cref="Configured"/> is true only when a connection with a readable token and a project are
/// known; otherwise <see cref="Reason"/> says what is missing («Not configured: …»). Never green without both.
/// </summary>
public sealed record SourceControlStatus
{
    public bool Configured { get; init; }
    public SourceControlProvider Provider { get; init; } = SourceControlProvider.AzureDevOps;
    public Guid? ConnectionId { get; init; }
    public string? ConnectionName { get; init; }
    public string? Organization { get; init; }
    public string? Project { get; init; }
    /// <summary>Where the project comes from: «Work items and code» or «Test Plans default destination».</summary>
    public string? ProjectOrigin { get; init; }
    public string? Repository { get; init; }
    public string Branch { get; init; } = "main";
    public string? Reason { get; init; }
    public SourceControlDefaults Defaults { get; init; } = new();
    /// <summary>The connections that can be chosen (names only).</summary>
    public List<SourceControlConnectionChoice> Connections { get; init; } = [];
    /// <summary>Where this project's code lives (<see cref="SourceControlDefaults.CodeProvider"/>; Azure DevOps when not chosen).</summary>
    public SourceControlProvider CodeProvider { get; init; } = SourceControlProvider.AzureDevOps;
    /// <summary>The GitHub connection (names only), null when none is saved.</summary>
    public GitHubConnectionView? GitHub { get; init; }
}

// ── GitHub (2026-12-15): read-only, the second provider ──────────────────────────────────────────────────────────────────
// BirkNext never writes to GitHub. The token comes from Git Credential Manager («git credential fill» for https://github.com, never stored) or,
// as a fallback, a fine-grained personal access token stored encrypted on the BirkNext server and never returned. Read-only scopes only:
// Contents, Metadata, Pull requests, Issues and Actions (read).

/// <summary>Where the GitHub token comes from.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitHubCredentialSource { GitCredentialManager, PersonalAccessToken }

/// <summary>The saved GitHub connection: names only plus whether a PAT is stored. Never a token.</summary>
public sealed record GitHubConnectionView(string Owner, string? DefaultRepository, string DefaultBranch, GitHubCredentialSource CredentialSource,
    bool PatStored, string? LastValidationStatus, DateTimeOffset? LastValidatedAt, string? SignedInAs);

/// <summary>Create or update the GitHub connection. <see cref="Pat"/> empty keeps the stored token; it is ignored for Git Credential Manager.</summary>
public sealed record GitHubConnectionRequest(string Owner, string? DefaultRepository, string? DefaultBranch, GitHubCredentialSource CredentialSource, string? Pat);

public sealed record GitHubValidationResult(bool Success, string Status, string Message, GitHubCredentialSource CredentialSource, string? SignedInAs = null);

/// <summary>A user or organization that owns repositories.</summary>
public sealed record GitHubOwnerItem(string Login, string Kind);

public sealed record GitHubRepositoryItem(string Owner, string Name, string? DefaultBranch, bool Private);

public sealed record GitHubBranchItem(string Name, string CommitSha);

public sealed record GitHubList<T>(List<T> Items, string? Error, bool Truncated = false);

/// <summary>Resolve (and preview) the repository state at <see cref="RequestedAt"/> on a branch. Null = the branch head now.</summary>
public sealed record GitHubResolveRequest(string Owner, string Repository, string Branch, DateTimeOffset? RequestedAt)
{
    public Guid? ProjectId { get; init; }
}

/// <summary>One GitHub Actions workflow run: the result, how long it took and the commit it ran on (read-only run history).</summary>
public sealed record GitHubWorkflowRunItem(long Id, string Workflow, string? WorkflowPath, string Branch, string Event, string Status, string? Conclusion,
    string CommitSha, DateTimeOffset? StartedAt, DateTimeOffset? UpdatedAt, int? DurationSeconds, string? Url, int RunNumber)
{
    public string ShortCommit => CommitSha.Length > 7 ? CommitSha[..7] : CommitSha;
}

public sealed record GitHubActionsRunsResult(string Owner, string Repository, string? Branch, List<GitHubWorkflowRunItem> Runs, string? Error, bool Truncated = false);

/// <summary>How sure a GitHub link is. Confirmed: GitHub itself records it (a closing keyword such as «Fixes #12», which GitHub links and
/// closes on merge). Likely: a reference in text (#12, AB#1234, a branch name). Missing: nothing found. Never greener than the evidence.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitHubLinkConfidence { Confirmed, Likely, Missing }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitHubLinkReason { ClosingKeyword, IssueReference, AzureBoardsReference, BranchName, PullRequestLink }

/// <summary>How a commit on the branch is linked: through a pull request, only by a reference in its message, or not at all.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitHubCommitLink { PullRequest, ReferenceOnly, Unlinked }

/// <summary>Change Traceability with GitHub: the repository and branch (empty = the connection's defaults) and what to trace — GitHub issue
/// numbers (#12) and Azure DevOps work items (AB#1234). Empty references = every recent commit on the branch with what it links to.</summary>
public sealed record GitHubTraceabilityRequest(string? Repository, string? Branch, string? References, int MaxCommits = 50);

public sealed record GitHubTracedPullRequest(int Number, string Title, string State, bool Merged, string HeadBranch, string BaseBranch, string? Url,
    GitHubLinkReason Reason, GitHubLinkConfidence Confidence, List<string> CommitShas);

/// <summary>A traced GitHub issue (Kind «Issue») or Azure DevOps work item named as AB#id in GitHub (Kind «AzureBoards»).</summary>
public sealed record GitHubTracedItem(string Kind, int Number, string? Title, string? State, string? Url, GitHubLinkConfidence Confidence,
    List<GitHubTracedPullRequest> PullRequests, List<string> CommitShas);

public sealed record GitHubTracedCommit(string Sha, string Message, string? Author, DateTimeOffset? Date, GitHubCommitLink Link, List<int> PullRequests,
    List<int> Issues, List<int> WorkItems)
{
    public string ShortSha => Sha.Length > 7 ? Sha[..7] : Sha;
}

public sealed record GitHubTraceabilityReport
{
    public string Owner { get; init; } = "";
    public string Repository { get; init; } = "";
    public string Branch { get; init; } = "";
    public List<GitHubTracedItem> Items { get; init; } = [];
    public List<GitHubTracedCommit> Commits { get; init; } = [];
    public List<string> Gaps { get; init; } = [];
    public bool Truncated { get; init; }
    public string? Error { get; init; }
}

/// <summary>A stored connection as a choice (no credential; only whether one is stored).</summary>
public sealed record SourceControlConnectionChoice(Guid Id, SourceControlProvider Provider, string DisplayName, string Organization, bool CredentialConfigured);
