using BirkNext.GitSources;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.GitSources;

/// <summary>
/// 2026-12-15 (user-approved: Headless E2E reuses Git Sources): the one Git Sources link with the role «Test automation: BirkNext writes branches
/// here» (<see cref="GitTestAutomation"/>) — the repository Headless E2E generates tests into, and its target branch. Setting it records the link
/// only: nothing is cloned or fetched here (Headless E2E keeps its own working clone and pushes with the person's Git and Git Credential Manager).
/// An https/SSH URL without credentials, or (for local tests) a rooted folder; a URL with a password or token is refused.
/// </summary>
public sealed class GitTestAutomationLinks(GitSourceSettingsStore store, TimeProvider? clock = null)
{
    public GitSourceLink? Current() => store.Read().Settings.Links.FirstOrDefault(GitTestAutomation.Has);

    /// <summary>Creates or replaces the test automation link. Returns the link, or the reason it was refused (plain English, no secret).</summary>
    public (GitSourceLink? Link, string? Problem) Set(GitTestAutomationRequest request)
    {
        var input = (request.RepositoryUrl ?? "").Trim();
        var branch = GitSourcePolicy.BranchName((request.TargetBranch ?? "").Trim());
        if (!GitUrlPolicy.IsBranchName(branch) || branch.StartsWith(BirkNext.HeadlessE2E.HeadlessE2eNames.BranchPrefix, StringComparison.Ordinal))
            return (null, "Enter a valid target branch (for example main). It cannot be one of BirkNext's own birknext/headless-e2e/… branches.");
        GitSourceLink link;
        if (LocalFolder(input) is { } folder)
            link = new() { Kind = "Local", LocalPath = folder, Repository = GitUrlPolicy.NameOf(folder), RepositoryId = GitUrlPolicy.RepositoryId(folder) };
        else
        {
            var (url, problem) = GitUrlPolicy.Normalize(input);
            if (url is null) return (null, problem);
            link = new() { Kind = "Remote", RemoteUrl = url, Repository = GitUrlPolicy.NameOf(url), RepositoryId = GitUrlPolicy.RepositoryId(url), WebUrl = url.StartsWith("https://", StringComparison.Ordinal) ? url : null };
        }
        link = link with
        {
            Id = link.RepositoryId, Branch = branch, SelectedBranches = [branch], Roles = [GitTestAutomation.Role],
            EnvironmentId = GitTestAutomation.EnvironmentId, BirkNextProject = GitTestAutomation.ProjectName, LinkedAt = (clock ?? TimeProvider.System).GetUtcNow(),
        };
        store.Update(s => s with { Links = [.. s.Links.Where(l => !GitTestAutomation.Has(l) && !(l.Id == link.Id && l.EnvironmentId == link.EnvironmentId)), link] });
        return (link, null);
    }

    /// <summary>A rooted folder (a plain path or a file:// URL), or null for anything else.</summary>
    private static string? LocalFolder(string input)
    {
        if (input.Length == 0) return null;
        if (Uri.TryCreate(input, UriKind.Absolute, out var uri)) return uri.IsFile && Path.IsPathRooted(uri.LocalPath) ? uri.LocalPath : null;
        return Path.IsPathRooted(input) && !input.StartsWith("\\\\", StringComparison.Ordinal) ? input : null;
    }
}
