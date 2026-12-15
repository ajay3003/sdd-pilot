using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BirkNext.GitSources;

// ── Git Sources (Azure DevOps over Microsoft Entra ID, delegated) ──────────────────────────────────────────────────────────
// Git-native source acquisition that converges on the existing Project Import pipeline: a branch is resolved to a commit SHA, the commit is
// downloaded as an archive and previewed / committed exactly like a chosen ZIP, with the revision as provenance. Read-only against the remote.
// No password, PAT or token is ever stored here: tokens stay in the backend's memory (MSAL), these records carry none.

/// <summary>The exact revision an import came from. The commit SHA is the identity; the branch is only how it was chosen.</summary>
public sealed record GitSourceRevision(
    string Provider, string Organization, string Project, string RepositoryId, string Repository, string Branch, string CommitSha, DateTimeOffset? CommittedAt,
    DateTimeOffset RetrievedAt, string? RepositoryUrl = null)
{
    public string ShortSha => CommitSha.Length > 8 ? CommitSha[..8] : CommitSha;

    /// <summary>The BirkNext project (Target Environment profile id) the import was staged for: its history is recorded on that project's link only.
    /// Null on provenance written before 2026-11-19.</summary>
    public string? EnvironmentId { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitConnectionState { NotConfigured, NotConnected, SigningIn, AwaitingDeviceCode, Connected, ReconnectRequired, AccessDenied, Failed }

/// <summary>One configuration or connection prerequisite, with what an administrator does about it (never a secret).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitCheckState { Ok, Missing, Invalid, Failed, NotChecked, Info }

public sealed record GitConfigurationCheck(string Key, string Label, GitCheckState State, string Detail, string? AdminAction = null);

public sealed record GitDeviceCode(string UserCode, string VerificationUrl, DateTimeOffset ExpiresOn);

public sealed record GitConnectionStatus
{
    public GitConnectionState State { get; init; }
    public string? Account { get; init; }
    public string Message { get; init; } = "";
    public IReadOnlyList<string> Requirements { get; init; } = [];
    public string? OrganizationUrl { get; init; }
    public GitTestResult? LastTest { get; init; }
    public bool SignInAvailable { get; init; }
    public IReadOnlyList<GitTrackedBranch> TrackedBranches { get; init; } = [];
    /// <summary>Prerequisites in order (app registration, client id, tenant, redirect, sign-in method, delegated permission, Azure DevOps access).</summary>
    public IReadOnlyList<GitConfigurationCheck> Diagnostics { get; init; } = [];
    public bool DeviceCodeAllowed { get; init; }
    public GitDeviceCode? DeviceCode { get; init; }
    public IReadOnlyList<string> Organizations { get; init; } = [];
    /// <summary>The last test ran with another client id, tenant or organization than the current ones: it no longer proves access.</summary>
    public bool LastTestStale { get; init; }
    /// <summary>The Git installation BirkNext uses (Git-only source management, 2026-11-19).</summary>
    public GitInstallationView? Installation { get; init; }
}

public sealed record GitTrackedBranch(string RepositoryId, string Repository, string Project, string Branch);

/// <summary>Safe settings only (no secret): the organization and the branches the person tracks.</summary>
public sealed record GitSourceSettings
{
    /// <summary>The manually entered organization (advanced; discovery is the normal path).</summary>
    public string? OrganizationUrl { get; init; }
    public List<GitTrackedBranch> TrackedBranches { get; init; } = [];
    /// <summary>Organizations the person selected (canonical URLs), discovered or entered.</summary>
    public List<string> Organizations { get; init; } = [];
    /// <summary>Repositories linked to BirkNext projects (stable Azure DevOps ids; never a name as identity).</summary>
    public List<GitSourceLink> Links { get; init; } = [];
}

public sealed record GitOrganization(string Id, string Name, string Url, bool Discovered);

public sealed record GitProject(string Id, string Name, string? State);

public sealed record GitProjectPage(IReadOnlyList<GitProject> Items, string? Next);

public sealed record GitCommitInfo(string CommitSha, DateTimeOffset? CommittedAt, string? Author, string? Message);

/// <summary>One import of a linked repository: the exact revision and the snapshot it produced (immutable history).</summary>
public sealed record GitLinkImport(string CommitSha, string Branch, Guid? SnapshotId, string? ImportId, DateTimeOffset ImportedAt);

/// <summary>The last explicit update check: the remote revision of the linked branch at that time (never imported by the check).</summary>
public sealed record GitUpdateCheck(string? RemoteCommit, DateTimeOffset? RemoteCommittedAt, DateTimeOffset CheckedAt, bool UpdateAvailable, string? Problem = null,
    GitFailureKind? Failure = null);

/// <summary>The outcome of "Check for updates" for one linked repository and branch (read-only: a check never imports, creates a snapshot,
/// moves a pointer or changes an association). Revisions are compared by commit, never by timestamp.</summary>
public enum GitUpdateState { NotChecked, UpToDate, UpdateAvailable, NotImported, UnableToCompare, BranchUnavailable, AuthenticationRequired, CheckFailed }

public static class GitUpdateStates
{
    public static GitUpdateState Of(GitSourceLink link) => link.LastCheck switch
    {
        null => GitUpdateState.NotChecked,
        { Failure: GitFailureKind.BranchNotFound or GitFailureKind.RevisionNotFound } => GitUpdateState.BranchUnavailable,
        { Failure: GitFailureKind.SignInRequired or GitFailureKind.AccessDenied } => GitUpdateState.AuthenticationRequired,
        { Failure: not null } or { Problem: not null } => GitUpdateState.CheckFailed,
        { RemoteCommit: null } => GitUpdateState.UnableToCompare,
        _ when link.LastImport is null => GitUpdateState.NotImported,
        { UpdateAvailable: true } => GitUpdateState.UpdateAvailable,
        _ => GitUpdateState.UpToDate,
    };

    public static string Label(GitUpdateState state) => state switch
    {
        GitUpdateState.NotChecked => "Not checked",
        GitUpdateState.UpToDate => "Up to date",
        GitUpdateState.UpdateAvailable => "Update available",
        GitUpdateState.NotImported => "Not imported",
        GitUpdateState.UnableToCompare => "Unable to compare",
        GitUpdateState.BranchUnavailable => "Branch unavailable",
        GitUpdateState.AuthenticationRequired => "Authentication required",
        _ => "Check failed",
    };

    /// <summary>The commit an import should take: the one the last successful check reported (pinned, so a branch that moved since is never
    /// imported silently), else the pinned commit, else null (the branch head at import time).</summary>
    public static string? CommitToImport(GitSourceLink link) =>
        link.PinnedCommit ?? (link.LastCheck is { RemoteCommit: { Length: 40 } checkedCommit, Failure: null, Problem: null } ? checkedCommit : null);
}

/// <summary>
/// A repository linked to a BirkNext project. Identity = organization + Azure DevOps repository id (a rename keeps the link). Roles are the
/// person's explicit decision (several allowed, e.g. Infrastructure + Contracts); the branch stays as chosen even when the remote default branch
/// changes; a pinned commit is imported instead of the branch head.
/// </summary>
public sealed record GitSourceLink
{
    public string Id { get; init; } = "";
    public string OrganizationUrl { get; init; } = "";
    public string Organization { get; init; } = "";
    public string? ProjectId { get; init; }
    public string Project { get; init; } = "";
    public string RepositoryId { get; init; } = "";
    /// <summary>Display name as last seen (not identity).</summary>
    public string Repository { get; init; } = "";
    public string? WebUrl { get; init; }
    public string Branch { get; init; } = "";
    /// <summary>The branches people may choose for this repository (System Settings → Git Sources). Empty = every branch. Pages that offer a branch
    /// of this repository show only these (and the current <see cref="Branch"/>); see <see cref="GitBranchSelection"/>.</summary>
    public List<string> SelectedBranches { get; init; } = [];
    public string? PinnedCommit { get; init; }
    public List<string> Roles { get; init; } = [];
    /// <summary>The BirkNext project: the Target Environment profile id it is evidence for, and the project's name as shown.</summary>
    public string EnvironmentId { get; init; } = "";
    public string? BirkNextProject { get; init; }
    public DateTimeOffset LinkedAt { get; init; }
    public List<GitLinkImport> Imports { get; init; } = [];
    public GitUpdateCheck? LastCheck { get; init; }
    /// <summary>Earlier (ZIP) snapshots a person confirmed as this repository's evidence; their provenance stays ZIP.</summary>
    public List<Guid> AssociatedSnapshots { get; init; } = [];
    /// <summary>Candidate snapshots a person decided to keep separate.</summary>
    public List<Guid> KeptSeparate { get; init; } = [];

    /// <summary>Git-native origin (2026-11-19): "Local" (a working repository on this computer), "Remote" (a Git URL cloned into BirkNext-owned
    /// storage), or null for a link created through the retired Azure DevOps sign-in (read as Remote with <see cref="WebUrl"/> as its URL).</summary>
    public string? Kind { get; init; }
    /// <summary>The canonical clone URL without any credential (Remote).</summary>
    public string? RemoteUrl { get; init; }
    /// <summary>The working repository's root folder (Local). BirkNext never checks out, resets, cleans or changes it.</summary>
    public string? LocalPath { get; init; }
    public DateTimeOffset? LastFetchedAt { get; init; }
    public string? LastFetchProblem { get; init; }
    public GitFailureKind? LastFetchFailure { get; init; }
    /// <summary>The remote's default branch as Git reported it (not chosen by BirkNext).</summary>
    public string? DefaultBranch { get; init; }

    public string EffectiveKind => Kind ?? "Remote";
    public string? EffectiveRemoteUrl => RemoteUrl ?? (Kind is null ? WebUrl : null);

    public static string IdentityOf(string organizationUrl, string repositoryId) => $"{GitSourcePolicy.OrganizationName(organizationUrl).ToLowerInvariant()}|{repositoryId.ToLowerInvariant()}";
    public GitLinkImport? LastImport => Imports.Count == 0 ? null : Imports[^1];
}

/// <summary>
/// 2026-12-15 (user-approved: Headless E2E reuses Git Sources): the role of the repository Headless E2E writes generated tests to (M2lbE2eTests).
/// One link has it; its <see cref="GitSourceLink.Branch"/> is the pull request's target branch. BirkNext pushes only birknext/headless-e2e/…
/// branches to it, with the person's own Git and Git Credential Manager (never a PAT), and never writes to the target branch. The link is not
/// project evidence: it belongs to the pseudo project <see cref="EnvironmentId"/>, is never imported and is not offered as a package role.
/// </summary>
public static class GitTestAutomation
{
    public const string Role = "TestAutomation";
    public const string RoleLabel = "Test automation: BirkNext writes branches here";
    public const string EnvironmentId = "test-automation";
    public const string ProjectName = "Headless E2E (test automation)";
    /// <summary>System Settings › Git Sources with the test automation form open (the one action when no repository is linked).</summary>
    public const string LinkHref = "/admin/system-settings?section=git-sources&role=test-automation#gss-test-automation";

    public static bool Has(GitSourceLink link) => link.Roles.Contains(Role, StringComparer.Ordinal);

    /// <summary>The address Headless E2E clones and pushes to: the remote URL, or the folder of a local test repository.</summary>
    public static string RepositoryOf(GitSourceLink link) => link.EffectiveKind == "Local" ? link.LocalPath ?? "" : link.EffectiveRemoteUrl ?? "";
}

/// <summary>The test automation repository as Git Sources shows and changes it (address + target branch; no credential).</summary>
public sealed record GitTestAutomationRequest(string RepositoryUrl, string TargetBranch);

/// <summary>How strongly an earlier imported snapshot appears to be this repository. Names alone are never evidence.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitSourceMatchStrength { SameContent, SameCommit, PossibleSameStructure }

public sealed record GitSourceMatch(Guid SnapshotId, string ArchiveFileName, DateTimeOffset AnalyzedAt, GitSourceMatchStrength Strength, IReadOnlyList<string> Evidence,
    string? Decision);

public sealed record GitAssociationRequest(Guid SnapshotId, bool Associate);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitTestStepState { Verified, Failed, Skipped }

public sealed record GitTestStep(string Name, GitTestStepState State, string Message, long DurationMs);

/// <summary>An explicit, user-triggered connectivity test. It never imports, never creates a snapshot and never writes to the remote.</summary>
public sealed record GitTestResult(bool Ready, string Summary, IReadOnlyList<GitTestStep> Steps, DateTimeOffset TestedAt, string? Organization, int? RepositoryCount)
{
    /// <summary>The sign-in client, tenant and organization the test ran with (no secret): a later change makes the result stale.</summary>
    public string? ConfigurationKey { get; init; }
}

public sealed record GitRepository(string Id, string Name, string Project, string? DefaultBranch, string? WebUrl, bool IsDisabled)
{
    public string? ProjectId { get; init; }
}

public sealed record GitBranch(string Name, string CommitSha, DateTimeOffset? CommittedAt, string? Author, string? Message, bool IsDefault);

/// <summary>
/// Which branches of a repository a page offers: those chosen in System Settings → Git Sources (a remote can have hundreds), always with the link's
/// current branch so a saved choice is never hidden. No selection = every branch.
/// </summary>
public static class GitBranchSelection
{
    public static bool Restricted(GitSourceLink link) => link.SelectedBranches.Count > 0;

    /// <summary>Branch names listed first, in this order: the main line, then the development line (2026-11-23).</summary>
    private static readonly string[] Leading = ["main", "master", "dev", "develop", "development"];

    /// <summary>Where a branch name sorts: main, master, dev, develop, development (exact names, any case), then the rest.</summary>
    public static int Rank(string name)
    {
        var i = Array.FindIndex(Leading, l => string.Equals(l, name, StringComparison.OrdinalIgnoreCase));
        return i < 0 ? Leading.Length : i;
    }

    /// <summary>Every branch list's order: main/master first, then dev/develop/development, then all other branches alphabetically.</summary>
    public static IReadOnlyList<GitBranch> Ordered(IEnumerable<GitBranch> branches) =>
        [.. branches.OrderBy(b => Rank(b.Name)).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ThenBy(b => b.Name, StringComparer.Ordinal)];

    public static IReadOnlyList<string> Ordered(IEnumerable<string> names) =>
        [.. names.OrderBy(Rank).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ThenBy(n => n, StringComparer.Ordinal)];

    public static IReadOnlyList<GitBranch> Visible(GitSourceLink link, IReadOnlyList<GitBranch> all)
    {
        if (!Restricted(link)) return Ordered(all);
        var chosen = link.SelectedBranches.ToHashSet(StringComparer.Ordinal);
        return Ordered(all.Where(b => chosen.Contains(b.Name) || b.Name == link.Branch));
    }
}

public sealed record GitImportRequest(string RepositoryId, string Branch)
{
    /// <summary>The organization (canonical URL); null = the manually configured one.</summary>
    public string? OrganizationUrl { get; init; }
    /// <summary>A specific revision instead of the branch head (full SHA, validated against the repository).</summary>
    public string? Commit { get; init; }
    /// <summary>The BirkNext project the repository is linked to. Required when the repository is linked to more than one project; an import never
    /// takes another project's link.</summary>
    public string? EnvironmentId { get; init; }
    /// <summary>The link's roles (PackageEvidenceRole names), carried to the imported package's record so Project Evidence sees them. Not used by
    /// the backend.</summary>
    public List<string> Roles { get; init; } = [];
}

/// <summary>The archive of one commit, staged through the same Project Import preview as a chosen ZIP (commit it with the usual import commit).</summary>
public sealed record GitImportResult(GitSourceRevision Revision, BirkNext.ProjectImport.ProjectImportPreview? Preview, string? Failure);

/// <summary>A diagnostic provider failure: never collapsed into "connection failed".</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GitFailureKind { SignInRequired, AccessDenied, OrganizationNotFound, RepositoryNotFound, BranchNotFound, Unreachable, TooLarge, Unexpected, RevisionNotFound, Throttled,
    GitMissing, TimedOut, Cancelled, AuthenticationCancelled, HostKeyNotTrusted, UntrustedRepository, UnsupportedUrl, NotARepository }

public static partial class GitSourcePolicy
{
    public const string Provider = "AzureDevOps";
    public const long MaxArchiveBytes = 512L * 1024 * 1024;

    /// <summary>The organization URL in canonical form (https://dev.azure.com/{org} or https://{org}.visualstudio.com), or null when it is not one.</summary>
    public static string? NormalizeOrganizationUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.Query)) return null;
        var segments = u.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (u.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase))
            return segments.Length == 1 && OrgRe().IsMatch(segments[0]) ? $"https://dev.azure.com/{segments[0]}" : null;
        var m = LegacyHostRe().Match(u.Host);
        return m.Success && segments.Length == 0 ? $"https://{m.Groups[1].Value.ToLowerInvariant()}.visualstudio.com" : null;
    }

    public static string OrganizationName(string organizationUrl) =>
        organizationUrl.Contains("dev.azure.com", StringComparison.OrdinalIgnoreCase) ? organizationUrl.TrimEnd('/').Split('/')[^1] : new Uri(organizationUrl).Host.Split('.')[0];

    /// <summary>"refs/heads/feature/x" → "feature/x"; any other text unchanged.</summary>
    public static string BranchName(string reference) => reference.StartsWith("refs/heads/", StringComparison.Ordinal) ? reference["refs/heads/".Length..] : reference;

    /// <summary>Latest commit first; branches without a commit date last, then by name.</summary>
    public static IReadOnlyList<GitBranch> LatestFirst(IEnumerable<GitBranch> branches) =>
        [.. branches.OrderBy(b => b.CommittedAt is null).ThenByDescending(b => b.CommittedAt).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The archive name of a revision (readable; the identity is the SHA in the provenance, never this name).</summary>
    public static string ArchiveFileName(GitSourceRevision r) =>
        $"{Safe(r.Repository)}@{Safe(r.Branch)}-{r.ShortSha}.zip";

    public static bool IsCommitSha(string? sha) => sha is not null && ShaRe().IsMatch(sha);

    public static string Describe(GitFailureKind kind) => kind switch
    {
        GitFailureKind.SignInRequired => "Git needs you to sign in. Complete the Git Credential Manager sign-in window when it appears (or run git fetch in a terminal once), then try again.",
        GitFailureKind.AccessDenied => "The remote refused access for the account Git used (permission or organization membership).",
        GitFailureKind.GitMissing => "Git was not found. Install Git for Windows (https://git-scm.com/download/win) and restart BirkNext.",
        GitFailureKind.TimedOut => "Git did not finish in time (a sign-in window may still be waiting, or the network is slow). Try again.",
        GitFailureKind.Cancelled => "The Git operation was cancelled.",
        GitFailureKind.AuthenticationCancelled => "The sign-in was cancelled. Start the operation again and complete the sign-in.",
        GitFailureKind.HostKeyNotTrusted => "The SSH host key is not trusted on this computer. Connect once with ssh in a terminal to verify and accept it; BirkNext never accepts host keys for you.",
        GitFailureKind.UntrustedRepository => "Git refused the folder because it is owned by another user (safe.directory). Add it with git config --global --add safe.directory <path> if you trust it.",
        GitFailureKind.UnsupportedUrl => "Only https:// and SSH Git URLs without embedded passwords or tokens are supported.",
        GitFailureKind.NotARepository => "The folder is not a Git repository.",
        GitFailureKind.OrganizationNotFound => "The organization was not found.",
        GitFailureKind.RepositoryNotFound => "The repository was not found or is not visible to the account Git used.",
        GitFailureKind.BranchNotFound => "The branch was not found (it may have been deleted or renamed).",
        GitFailureKind.Unreachable => "The Git remote could not be reached (network, proxy or host name).",
        GitFailureKind.TooLarge => "The repository archive is larger than BirkNext imports.",
        GitFailureKind.RevisionNotFound => "The chosen commit does not exist in this repository (a full 40-character SHA is required).",
        GitFailureKind.Throttled => "The remote is rate-limiting requests; wait a moment and try again.",
        _ => "Git reported an unexpected error.",
    };

    private static string Safe(string text) => InvalidRe().Replace(text, "-").Trim('-');

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,49}$")]
    private static partial Regex OrgRe();

    [GeneratedRegex(@"^([A-Za-z0-9][A-Za-z0-9-]{0,49})\.visualstudio\.com$", RegexOptions.IgnoreCase)]
    private static partial Regex LegacyHostRe();

    [GeneratedRegex(@"^[0-9a-f]{40}$")]
    private static partial Regex ShaRe();

    [GeneratedRegex(@"[^A-Za-z0-9._-]+")]
    private static partial Regex InvalidRe();
}

// ── Git-only source management (2026-11-19) ────────────────────────────────────────────────────────────────────────────────
// Git for Windows and its configured credential helper (Git Credential Manager) handle connectivity and authentication; BirkNext stores no
// credential, reads none and never pushes. Repositories come from local clones (one folder or a bounded folder scan) or a Git URL.

/// <summary>What BirkNext found about the local Git installation (names only: never a credential).</summary>
public sealed record GitInstallationView(bool Found, string? Path, string? Version, IReadOnlyList<string> CredentialHelpers, string? Problem)
{
    public bool UsesCredentialManager => CredentialHelpers.Any(h => h.Contains("manager", StringComparison.OrdinalIgnoreCase));
}

/// <summary>A Git repository found on this computer (folder scan or a chosen folder). Remote URLs are shown without any credential.</summary>
public sealed record GitLocalRepository(string Name, string Path, string? Branch, bool Detached, string? HeadCommit, DateTimeOffset? HeadCommittedAt, bool Dirty,
    IReadOnlyList<string> Remotes, bool IsWorktree, string? Problem = null);

public sealed record GitScanRequest(string Folder, int MaxDepth = 3);

public sealed record GitScanResult(IReadOnlyList<GitLocalRepository> Repositories, int FoldersVisited, bool Truncated, string? Problem);

/// <summary>Add a repository: exactly one of <see cref="LocalPath"/> or <see cref="RemoteUrl"/>; the BirkNext project it is evidence for.</summary>
public sealed record GitAddRepositoryRequest(string? LocalPath, string? RemoteUrl, string EnvironmentId, string? BirkNextProject, string? Branch = null, List<string>? Roles = null);

public static partial class GitUrlPolicy
{
    /// <summary>
    /// A clone URL BirkNext accepts, in canonical form without credentials, or the reason it is refused. https:// and SSH (ssh://… or user@host:path)
    /// only; no file://, local paths, ext::/transport helpers, options ("-…"), whitespace or control characters; a password or token in the URL is
    /// refused, and an https user name is dropped (it can itself be a token; Git Credential Manager supplies the account).
    /// </summary>
    public static (string? Url, string? Problem) Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return (null, "Enter a Git URL.");
        var url = input.Trim();
        if (url.StartsWith('-') || url.Any(char.IsControl) || url.Any(char.IsWhiteSpace)) return (null, "The URL contains characters Git URLs do not.");
        if (url.Contains("::", StringComparison.Ordinal)) return (null, "Transport helpers (…::) are not allowed.");
        var scp = ScpRe().Match(url);
        if (scp.Success) return ($"{scp.Groups["user"].Value}@{scp.Groups["host"].Value}:{scp.Groups["path"].Value}", null);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return (null, "Not a Git URL (use https://… or an SSH URL).");
        if (u.IsFile || u.Scheme == "file") return (null, "Local paths and file:// URLs are added as local repositories, not as Git URLs.");
        if (u.Scheme is not ("https" or "ssh")) return (null, $"The {u.Scheme} scheme is not supported (use https or ssh).");
        if (u.Host.StartsWith('-') || u.UserInfo.StartsWith('-')) return (null, "The URL contains characters Git URLs do not.");
        if (!string.IsNullOrEmpty(u.UserInfo) && u.UserInfo.Contains(':')) return (null, "The URL contains a password or token. Remove it: Git Credential Manager signs in for you.");
        if (!string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment)) return (null, "A Git URL has no query or fragment.");
        if (u.AbsolutePath.Trim('/').Length == 0) return (null, "The URL names no repository.");
        var user = u.Scheme == "ssh" && !string.IsNullOrEmpty(u.UserInfo) ? u.UserInfo + "@" : "";
        return ($"{u.Scheme}://{user}{u.Host}{(u.IsDefaultPort ? "" : ":" + u.Port)}{u.AbsolutePath.TrimEnd('/')}", null);
    }

    /// <summary>A URL as shown (the remotes of a person's repository): any https credential part removed, never displayed.</summary>
    public static string Redact(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.UserInfo) && u.Scheme != "ssh"
        ? url.Replace(u.UserInfo + "@", "", StringComparison.Ordinal) : url;

    /// <summary>A stable repository id from the canonical URL or the local root (not a name): "git-" + 16 hex.</summary>
    public static string RepositoryId(string canonical) =>
        "git-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(canonical.ToLowerInvariant()))).ToLowerInvariant()[..16];

    /// <summary>The repository's readable name: the last path segment without ".git".</summary>
    public static string NameOf(string urlOrPath)
    {
        var last = urlOrPath.Replace('\\', '/').TrimEnd('/').Split('/', ':').Last();
        return last.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? last[..^4] : last;
    }

    /// <summary>A branch name Git itself would accept as refs/heads/{name} (also checked with git check-ref-format before use).</summary>
    public static bool IsBranchName(string? name) => name is { Length: > 0 and <= 250 } n && BranchRe().IsMatch(n) && !n.Contains("..", StringComparison.Ordinal)
        && !n.StartsWith('-') && !n.EndsWith(".lock", StringComparison.Ordinal) && !n.EndsWith('/') && !n.Contains("//", StringComparison.Ordinal);

    // No part may start with "-": ssh would read "-oProxyCommand=…" as an option (CVE-2017-1000117 class).
    [GeneratedRegex(@"^(?<user>[A-Za-z0-9_][A-Za-z0-9._-]*)@(?<host>[A-Za-z0-9][A-Za-z0-9.-]*):(?<path>[A-Za-z0-9._~][A-Za-z0-9._~/-]*)$")]
    private static partial Regex ScpRe();

    [GeneratedRegex(@"^[A-Za-z0-9._/-]+$")]
    private static partial Regex BranchRe();
}
