using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.SourceControl;

namespace BirkNext.Api.Services.SourceControl.GitHub;

/// <summary>One reference found in GitHub text: an issue (#12) or an Azure DevOps work item (AB#1234), why, and how sure.</summary>
public sealed record GitHubReference(bool WorkItem, int Number, GitHubLinkReason Reason, GitHubLinkConfidence Confidence);

/// <summary>
/// Reads references the way GitHub and Azure Boards write them. «Fixes #12» (close/closes/closed/fix/fixes/fixed/resolve/resolves/resolved) is a
/// closing keyword: in a pull request GitHub itself records the link, so it is Confirmed there. A bare «#12» or a full issue URL of the same
/// repository is a reference (Likely). «AB#1234» names an Azure DevOps work item (Likely: BirkNext does not read the Azure Boards app's link).
/// A branch such as «feature/123-login», «issue-123» or «AB1234-fix» is Likely. «AB#12» is never read as GitHub issue #12, and an OpenSpec key
/// (os:/osc:) is never read as either — those are BirkNext identities, not GitHub ones.
/// </summary>
public static partial class GitHubReferences
{
    [GeneratedRegex(@"\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\s*:?\s+(?:(?<repo>[A-Za-z0-9][\w.-]*/[\w.-]+))?#(?<n>\d{1,7})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Closing();
    [GeneratedRegex(@"(?<![\w/#&])(?:(?<repo>[A-Za-z0-9][\w.-]*/[\w.-]+))?#(?<n>\d{1,7})\b")] private static partial Regex Bare();
    [GeneratedRegex(@"\bAB#(?<n>\d{1,9})\b", RegexOptions.IgnoreCase)] private static partial Regex AzureBoards();
    [GeneratedRegex(@"https://github\.com/(?<repo>[A-Za-z0-9][\w.-]*/[\w.-]+)/(?<kind>issues|pull)/(?<n>\d{1,7})\b", RegexOptions.IgnoreCase)] private static partial Regex Url();
    [GeneratedRegex(@"(?:^|/)(?:issues?|gh|bug|fix|feature)[-_/]?(?<n>\d{1,7})(?=$|[-_/])|(?:^|/)(?<n>\d{1,7})[-_]", RegexOptions.IgnoreCase)] private static partial Regex BranchIssue();
    [GeneratedRegex(@"(?:^|/|[-_])ab[-_#]?(?<n>\d{1,9})(?=$|[-_/])", RegexOptions.IgnoreCase)] private static partial Regex BranchWorkItem();

    private static bool SameRepository(Group repo, string? repository) =>
        !repo.Success || repository is null || string.Equals(repo.Value, repository, StringComparison.OrdinalIgnoreCase);

    /// <summary>References in a title, body or commit message. <paramref name="inPullRequest"/>: closing keywords are Confirmed links there.</summary>
    /// <param name="repository">«owner/repo»: references to another repository are ignored.</param>
    public static List<GitHubReference> InText(string? text, string? repository, bool inPullRequest)
    {
        var found = new List<GitHubReference>();
        if (string.IsNullOrWhiteSpace(text)) return found;
        foreach (Match m in AzureBoards().Matches(text)) found.Add(new(true, int.Parse(m.Groups["n"].Value), GitHubLinkReason.AzureBoardsReference, GitHubLinkConfidence.Likely));
        var closing = new HashSet<int>();
        foreach (Match m in Closing().Matches(text))
        {
            if (!SameRepository(m.Groups["repo"], repository)) continue;
            var n = int.Parse(m.Groups["n"].Value);
            closing.Add(n);
            found.Add(new(false, n, GitHubLinkReason.ClosingKeyword, inPullRequest ? GitHubLinkConfidence.Confirmed : GitHubLinkConfidence.Likely));
        }
        foreach (Match m in Bare().Matches(text))
        {
            // «AB#12» is excluded by the look-behind (B is a word character); a closing keyword's number is already counted.
            if (!SameRepository(m.Groups["repo"], repository)) continue;
            var n = int.Parse(m.Groups["n"].Value);
            if (!closing.Contains(n)) found.Add(new(false, n, GitHubLinkReason.IssueReference, GitHubLinkConfidence.Likely));
        }
        foreach (Match m in Url().Matches(text))
            if (SameRepository(m.Groups["repo"], repository))
                found.Add(new(false, int.Parse(m.Groups["n"].Value), m.Groups["kind"].Value.Equals("pull", StringComparison.OrdinalIgnoreCase) ? GitHubLinkReason.PullRequestLink : GitHubLinkReason.IssueReference,
                    GitHubLinkConfidence.Likely));
        return Strongest(found);
    }

    /// <summary>References in a branch name (Likely only).</summary>
    public static List<GitHubReference> InBranch(string? branch)
    {
        var found = new List<GitHubReference>();
        if (string.IsNullOrWhiteSpace(branch)) return found;
        var workItems = BranchWorkItem().Matches(branch).Select(m => int.Parse(m.Groups["n"].Value)).ToHashSet();
        found.AddRange(workItems.Select(n => new GitHubReference(true, n, GitHubLinkReason.AzureBoardsReference, GitHubLinkConfidence.Likely)));
        foreach (Match m in BranchIssue().Matches(branch))
        {
            var n = int.Parse(m.Groups["n"].Value);
            if (!workItems.Contains(n)) found.Add(new(false, n, GitHubLinkReason.BranchName, GitHubLinkConfidence.Likely));
        }
        return Strongest(found);
    }

    /// <summary>One reference per target: the strongest (Confirmed over Likely; a closing keyword over a mention).</summary>
    public static List<GitHubReference> Strongest(IEnumerable<GitHubReference> references) =>
        [.. references.GroupBy(r => (r.WorkItem, r.Number)).Select(g => g.OrderBy(r => r.Confidence).ThenBy(r => r.Reason).First())];

    /// <summary>What a person typed: «#12, AB#1234, 15» → issues 12 and 15, work item 1234. Anything else (os:/osc: keys, words) is returned as not understood.</summary>
    public static (List<int> Issues, List<int> WorkItems, List<string> NotUnderstood) Requested(string? input)
    {
        var (issues, items, unknown) = (new List<int>(), new List<int>(), new List<string>());
        foreach (var raw in (input ?? "").Split([',', ';', ' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim();
            if (token.StartsWith("AB#", StringComparison.OrdinalIgnoreCase) && int.TryParse(token[3..], out var w) && w > 0) items.Add(w);
            else if (int.TryParse(token.TrimStart('#'), out var i) && i > 0) issues.Add(i);
            else unknown.Add(token);
        }
        return ([.. issues.Distinct()], [.. items.Distinct()], unknown);
    }
}

/// <summary>The GitHub facts the linker needs, already read (so the linking is tested without HTTP).</summary>
public sealed record GitHubCommitFact(string Sha, string Message, string? Author, DateTimeOffset? Date);
public sealed record GitHubPullRequestFact(int Number, string Title, string? Body, string State, bool Merged, string HeadBranch, string BaseBranch, string? Url,
    string? MergeCommitSha, IReadOnlyList<string> CommitShas);
public sealed record GitHubIssueFact(int Number, string Title, string State, string? Url, bool IsPullRequest);

/// <summary>
/// Links commits ↔ pull requests ↔ issues and AB# work items. A commit is linked through a pull request when the pull request contains it (its
/// commits or its merge commit), «reference only» when only its message names an issue or work item, otherwise Unlinked — never hidden. An item
/// with no pull request and no commit is Missing. Confidence never exceeds the evidence.
/// </summary>
public static class GitHubTraceabilityLinker
{
    public static GitHubTraceabilityReport Link(string owner, string repository, string branch, IReadOnlyList<GitHubCommitFact> commits,
        IReadOnlyList<GitHubPullRequestFact> pullRequests, IReadOnlyDictionary<int, GitHubIssueFact?> issues, IReadOnlyList<int> requestedIssues,
        IReadOnlyList<int> requestedWorkItems, bool truncated, IReadOnlyList<string>? notUnderstood = null)
    {
        var repo = $"{owner}/{repository}";
        var prRefs = pullRequests.ToDictionary(p => p.Number, p => GitHubReferences.Strongest(
            GitHubReferences.InText($"{p.Title}\n{p.Body}", repo, inPullRequest: true).Concat(GitHubReferences.InBranch(p.HeadBranch))));
        var prOfCommit = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pullRequests)
            foreach (var sha in p.CommitShas.Append(p.MergeCommitSha).OfType<string>())
                (prOfCommit.TryGetValue(sha, out var list) ? list : prOfCommit[sha] = []).Add(p.Number);

        var tracedCommits = commits.Select(c =>
        {
            var refs = GitHubReferences.InText(c.Message, repo, inPullRequest: false);
            var prs = prOfCommit.TryGetValue(c.Sha, out var l) ? l.Distinct().Order().ToList() : [];
            var link = prs.Count > 0 ? GitHubCommitLink.PullRequest : refs.Count > 0 ? GitHubCommitLink.ReferenceOnly : GitHubCommitLink.Unlinked;
            return (Commit: new GitHubTracedCommit(c.Sha, c.Message.Split('\n')[0], c.Author, c.Date, link, prs,
                [.. refs.Where(r => !r.WorkItem && r.Reason != GitHubLinkReason.PullRequestLink).Select(r => r.Number).Distinct().Order()],
                [.. refs.Where(r => r.WorkItem).Select(r => r.Number).Distinct().Order()]), Refs: refs);
        }).ToList();

        // What to trace: what was asked for, else everything the pull requests and commits name.
        var targets = requestedIssues.Select(n => (WorkItem: false, Number: n)).Concat(requestedWorkItems.Select(n => (WorkItem: true, Number: n))).ToList();
        if (targets.Count == 0)
            targets = [.. prRefs.Values.SelectMany(r => r).Concat(tracedCommits.SelectMany(c => c.Refs))
                .Where(r => r.Reason != GitHubLinkReason.PullRequestLink).Select(r => (r.WorkItem, r.Number)).Distinct()
                .Where(t => t.WorkItem || !issues.TryGetValue(t.Number, out var i) || i is not { IsPullRequest: true })
                .OrderBy(t => t.WorkItem).ThenBy(t => t.Number)];

        var gaps = new List<string>();
        var items = new List<GitHubTracedItem>();
        foreach (var (workItem, number) in targets)
        {
            var linked = pullRequests.Select(p => (Pr: p, Ref: prRefs[p.Number].FirstOrDefault(r => r.WorkItem == workItem && r.Number == number && r.Reason != GitHubLinkReason.PullRequestLink)))
                .Where(x => x.Ref is not null)
                .Select(x => new GitHubTracedPullRequest(x.Pr.Number, x.Pr.Title, x.Pr.State, x.Pr.Merged, x.Pr.HeadBranch, x.Pr.BaseBranch, x.Pr.Url, x.Ref!.Reason, x.Ref.Confidence,
                    [.. x.Pr.CommitShas]))
                .OrderBy(p => p.Confidence).ThenByDescending(p => p.Number).ToList();
            var direct = tracedCommits.Where(c => c.Refs.Any(r => r.WorkItem == workItem && r.Number == number && r.Reason != GitHubLinkReason.PullRequestLink)).Select(c => c.Commit.Sha);
            var commitShas = direct.Concat(linked.SelectMany(p => p.CommitShas)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var confidence = linked.Count > 0 ? linked.Min(p => p.Confidence) : commitShas.Count > 0 ? GitHubLinkConfidence.Likely : GitHubLinkConfidence.Missing;
            var label = workItem ? $"AB#{number}" : $"#{number}";
            GitHubIssueFact? issue = null;
            if (!workItem && issues.TryGetValue(number, out issue) && issue is null) gaps.Add($"{label} was not found in {repo}.");
            if (issue is { IsPullRequest: true }) gaps.Add($"{label} is a pull request, not an issue.");
            if (confidence == GitHubLinkConfidence.Missing) gaps.Add($"{label} has no pull request or commit on {branch}.");
            items.Add(new(workItem ? "AzureBoards" : "Issue", number, issue?.Title, issue?.State, issue?.Url, confidence, linked, commitShas));
        }

        var unlinked = tracedCommits.Count(c => c.Commit.Link == GitHubCommitLink.Unlinked);
        if (unlinked > 0) gaps.Add($"{unlinked} of {tracedCommits.Count} commit(s) on {branch} are not linked to a pull request, issue or work item.");
        foreach (var p in pullRequests.Where(p => p.Merged && prRefs[p.Number].All(r => r.Reason == GitHubLinkReason.PullRequestLink)))
            gaps.Add($"Pull request #{p.Number} was merged without naming an issue or work item.");
        if (notUnderstood is { Count: > 0 }) gaps.Add($"Not understood (use #12 for an issue, AB#1234 for an Azure DevOps work item): {string.Join(", ", notUnderstood)}.");

        return new GitHubTraceabilityReport
        {
            Owner = owner, Repository = repository, Branch = branch, Items = items, Commits = [.. tracedCommits.Select(c => c.Commit)], Gaps = gaps, Truncated = truncated,
        };
    }
}

/// <summary>Reads the GitHub facts for Change Traceability (bounded, read-only) and links them.</summary>
public sealed class GitHubTraceabilityService(GitHubApiClient client, GitHubSourceControlConnections connections, ILogger<GitHubTraceabilityService> logger)
{
    public const int MaxPullRequests = 60;
    public const int MaxPullRequestCommitReads = 30;

    public async Task<GitHubTraceabilityReport> FetchAsync(GitHubTraceabilityRequest request, CancellationToken ct)
    {
        var (owner, repository, branch, reason) = connections.Target(request.Repository, request.Branch);
        if (reason is not null || owner is null || repository is null) return new GitHubTraceabilityReport { Error = reason ?? GitHubSourceControlConnections.NoRepository };
        var (requestedIssues, requestedWorkItems, unknown) = GitHubReferences.Requested(request.References);
        try
        {
            var (commitNodes, commitsTruncated) = await client.CommitsAsync(owner, repository, branch, request.MaxCommits, ct);
            var commits = commitNodes.Select(c => new GitHubCommitFact(c["sha"]?.ToString() ?? "", c["commit"]?["message"]?.ToString() ?? "",
                c["commit"]?["author"]?["name"]?.ToString(), DateTimeOffset.TryParse(c["commit"]?["author"]?["date"]?.ToString(), out var d) ? d : null))
                .Where(c => c.Sha.Length > 0).ToList();
            var (prNodes, prsTruncated) = await client.PullRequestsAsync(owner, repository, MaxPullRequests, ct);
            var prs = new List<GitHubPullRequestFact>();
            var reads = 0;
            foreach (var p in prNodes)
            {
                var number = p["number"]?.GetValue<int>() ?? 0;
                if (number <= 0) continue;
                var shas = reads++ < MaxPullRequestCommitReads
                    ? (await client.PullRequestCommitsAsync(owner, repository, number, ct)).Select(c => c["sha"]?.ToString()).OfType<string>().ToList()
                    : [];
                prs.Add(new(number, p["title"]?.ToString() ?? "", p["body"]?.ToString(), p["state"]?.ToString() ?? "", p["merged_at"] is JsonValue,
                    p["head"]?["ref"]?.ToString() ?? "", p["base"]?["ref"]?.ToString() ?? "", p["html_url"]?.ToString(), p["merge_commit_sha"]?.ToString(), shas));
            }
            var issues = new Dictionary<int, GitHubIssueFact?>();
            var toRead = requestedIssues.Count > 0 ? requestedIssues
                : prs.SelectMany(p => GitHubReferences.InText($"{p.Title}\n{p.Body}", $"{owner}/{repository}", true)).Where(r => !r.WorkItem && r.Reason != GitHubLinkReason.PullRequestLink)
                    .Select(r => r.Number).Distinct().Take(20).ToList();
            foreach (var n in toRead)
            {
                var node = await client.IssueAsync(owner, repository, n, ct);
                issues[n] = node is null ? null : new(n, node["title"]?.ToString() ?? "", node["state"]?.ToString() ?? "", node["html_url"]?.ToString(), node["pull_request"] is not null);
            }
            logger.LogInformation("GitHub Change Traceability read {Commits} commit(s) and {PullRequests} pull request(s) of {Owner}/{Repository}@{Branch}.",
                commits.Count, prs.Count, owner, repository, branch);
            return GitHubTraceabilityLinker.Link(owner, repository, branch, commits, prs, issues, requestedIssues, requestedWorkItems,
                commitsTruncated || prsTruncated || prNodes.Count > MaxPullRequestCommitReads, unknown);
        }
        catch (GitHubException ex)
        {
            return new GitHubTraceabilityReport { Owner = owner, Repository = repository, Branch = branch, Error = ex.Message };
        }
    }
}
