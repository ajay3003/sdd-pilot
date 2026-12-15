using BirkNext.SourceControl;

namespace BirkNext.Api.Services.SourceControl.GitHub;

/// <summary>
/// The GitHub side of the shared source-control connection (2026-12-15): the owner, default repository and branch the GitHub features read, and
/// whether this project's code lives on GitHub. Reads local files only; never contacts GitHub and never asks Git Credential Manager for a token
/// (that happens only when a feature calls GitHub). «Not configured» is never a pass.
/// </summary>
public sealed class GitHubSourceControlConnections(GitHubConnectionStore store, ISourceControlConnections shared)
{
    public const string NoConnection = "Not configured: add the GitHub owner in System Settings › Source control & work items › GitHub › Connection.";
    public const string NoRepository = "Not configured: choose the default GitHub repository in System Settings › Source control & work items › GitHub › Connection, or name one.";

    public GitHubConnectionView? Connection => store.Get();

    /// <summary>True when the project's code is on GitHub (chosen in settings and a connection is saved).</summary>
    public bool IsCodeProvider => shared.CodeProvider == SourceControlProvider.GitHub;

    /// <summary>The owner, repository and branch to read: the request's values first, then the connection's defaults; or why there are none.</summary>
    public (string? Owner, string? Repository, string Branch, string? Reason) Target(string? repository = null, string? branch = null)
    {
        if (store.Get() is not { } c) return (null, null, "main", NoConnection);
        var (owner, repo) = (c.Owner, (string?)null);
        if (!string.IsNullOrWhiteSpace(repository))
        {
            // «repo» or «owner/repo» (another owner than the connection's is allowed when the credential can read it).
            var parts = repository.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && GitHubConnectionStore.ValidOwner(parts[0])) (owner, repo) = (parts[0], parts[1]);
            else repo = parts.LastOrDefault();
        }
        repo ??= c.DefaultRepository;
        if (repo is null || !GitHubConnectionStore.ValidRepository(repo)) return (owner, null, c.DefaultBranch, NoRepository);
        var b = string.IsNullOrWhiteSpace(branch) ? c.DefaultBranch : branch.Trim();
        return GitHubConnectionStore.ValidBranch(b) ? (owner, repo, b, null) : (owner, repo, "main", "Enter a branch name such as main or release/1.0.");
    }
}
