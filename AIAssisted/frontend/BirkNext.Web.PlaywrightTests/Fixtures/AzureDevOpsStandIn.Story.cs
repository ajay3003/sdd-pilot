namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// The stand-in's read-only endpoints for Change Traceability › Story closure check (2026-12-14): one synthetic user story with linked pull
/// requests (description, reviewers, merge commit, changed files), pipeline definitions and builds after the merge, and merge bases. Set
/// <see cref="Story"/> to answer; nothing here is ever written. Synthetic data only.
/// </summary>
public sealed partial class AzureDevOpsStandIn
{
    /// <summary>A synthetic story; null = the stand-in answers 404 for story endpoints (the check then says «not readable»).</summary>
    public StandInStory? Story;

    /// <summary>Every story request (path + query), to prove the check only reads.</summary>
    public readonly List<string> StoryReads = [];

    public sealed record StandInPullRequest(int Id, string Title, string Status, string Description, DateTimeOffset? ClosedAt, string? MergeCommit, string[] Approvers,
        string[] Changed, string[] Deleted, string TargetBranch = "main", string Repository = "repo-m2lb");

    public sealed record StandInDefinition(int Id, string Name, string YamlFile);

    public sealed record StandInBuild(int Id, int Definition, string Status, string? Result, string BuildNumber, DateTimeOffset? FinishedAt, string SourceVersion, string Branch = "main");

    public sealed record StandInStory(int Id, string Title, string State, string? AcceptanceCriteria, List<StandInPullRequest> PullRequests,
        List<StandInDefinition> Definitions, List<StandInBuild> Builds);

    private (object Body, int Status)? HandleStory(string path, string query)
    {
        var parts = path.Trim('/').Split('/');
        // verifyorg/M2LB/_apis/…  (project-level; the test plan endpoints are matched by Handle)
        if (parts.Length < 5 || parts[0] != Organization || parts[1] != "M2LB" || parts[2] != "_apis") return null;
        var area = parts[3];
        if (area is not ("wit" or "git" or "build")) return null;
        if (area == "wit" && !(parts.Length == 6 && parts[4] == "workitems" && int.TryParse(parts[5], out _))) return null;
        if (area == "git" && parts[4] is not ("pullrequests" or "repositories")) return null;
        lock (StoryReads) StoryReads.Add(path + query);
        if (Story is not { } s) return (new { message = "not found" }, 404);
        var q = System.Web.HttpUtility.ParseQueryString(query);

        if (area == "wit")
        {
            if (int.Parse(parts[5]) != s.Id) return (new { message = "not found" }, 404);
            var fields = new Dictionary<string, object> { ["System.Title"] = s.Title, ["System.State"] = s.State, ["System.WorkItemType"] = "User Story" };
            if (s.AcceptanceCriteria is { } ac) fields["Microsoft.VSTS.Common.AcceptanceCriteria"] = ac;
            return (new
            {
                id = s.Id, fields,
                relations = s.PullRequests.Select(p => new { rel = "ArtifactLink", url = $"vstfs:///Git/PullRequestId/p1%2F{p.Repository}%2F{p.Id}", attributes = new { name = "Pull Request" } }),
                _links = new { html = new { href = $"http://127.0.0.1/{Organization}/M2LB/_workitems/edit/{s.Id}" } },
            }, 200);
        }
        if (area == "git" && parts[4] == "pullrequests" && parts.Length == 6)
        {
            var pr = s.PullRequests.FirstOrDefault(p => p.Id.ToString() == parts[5]);
            if (pr is null) return (new { message = "not found" }, 404);
            return (new
            {
                pullRequestId = pr.Id, title = pr.Title, status = pr.Status, description = pr.Description, targetRefName = "refs/heads/" + pr.TargetBranch,
                closedDate = pr.ClosedAt, lastMergeCommit = pr.MergeCommit is null ? null : new { commitId = pr.MergeCommit }, repository = new { id = pr.Repository },
                reviewers = pr.Approvers.Select(a => new { displayName = a, vote = 10 }),
            }, 200);
        }
        if (area == "git" && parts[4] == "repositories" && parts.Length >= 9 && parts[6] == "pullrequests" && parts[8] == "iterations")
        {
            var pr = s.PullRequests.FirstOrDefault(p => p.Id.ToString() == parts[7]);
            if (pr is null) return (new { message = "not found" }, 404);
            if (parts.Length == 9) return (new { value = new[] { new { id = 1 } } }, 200);
            if (parts.Length == 11 && parts[10] == "changes")
                return (new
                {
                    changeEntries = pr.Changed.Select(f => new { changeType = "edit", item = new { path = "/" + f, gitObjectType = "blob" } })
                        .Concat(pr.Deleted.Select(f => new { changeType = "delete", item = new { path = "/" + f, gitObjectType = "blob" } })),
                }, 200);
        }
        if (area == "git" && parts[4] == "repositories" && parts.Length == 9 && parts[6] == "commits" && parts[8] == "mergebases")
            return (new { value = Array.Empty<object>() }, 200);
        if (area == "build" && parts[4] == "definitions")
            return (new { value = s.Definitions.Select(d => new { id = d.Id, name = d.Name, process = new { yamlFilename = "/" + d.YamlFile, type = 2 } }) }, 200);
        if (area == "build" && parts[4] == "builds")
        {
            var builds = s.Builds.AsEnumerable();
            if (q["definitions"] is { Length: > 0 } defs) builds = builds.Where(b => defs.Split(',').Contains(b.Definition.ToString()));
            if (q["branchName"] is { Length: > 0 } branch) builds = builds.Where(b => "refs/heads/" + b.Branch == branch);
            if (q["minTime"] is { Length: > 0 } min && DateTimeOffset.TryParse(min, out var from)) builds = builds.Where(b => b.FinishedAt is null || b.FinishedAt >= from);
            return (new
            {
                value = builds.OrderByDescending(b => b.FinishedAt ?? DateTimeOffset.MaxValue).Select(b => new
                {
                    id = b.Id, status = b.Status, result = b.Result, buildNumber = b.BuildNumber, finishTime = b.FinishedAt, sourceVersion = b.SourceVersion,
                    definition = new { id = b.Definition, name = s.Definitions.FirstOrDefault(d => d.Id == b.Definition)?.Name ?? "" },
                    _links = new { web = new { href = $"http://127.0.0.1/{Organization}/M2LB/_build/results?buildId={b.Id}" } },
                }),
            }, 200);
        }
        return (new { message = "not found" }, 404);
    }
}
