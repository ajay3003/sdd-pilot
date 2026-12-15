using System.Globalization;
using System.Text.Json.Nodes;
using BirkNext.Api.Services.DeliveryReporting;
using BirkNext.DeliveryReporting;
using BirkNext.SourceControl;

namespace BirkNext.Api.Services.SourceControl.GitHub;

/// <summary>
/// GitHub Actions run history for Pipeline Review (2026-12-15, read-only): the runs per workflow and branch with the result, duration and commit.
/// Next to the workflow-file analysis, never instead of it: a run says what happened on GitHub, the YAML says what is defined. A run that has
/// not finished has no conclusion and is never shown as passed.
/// </summary>
public static class GitHubActionsRuns
{
    public static GitHubWorkflowRunItem? Map(JsonNode? run)
    {
        if (run?["id"]?.GetValue<long>() is not { } id) return null;
        static DateTimeOffset? Time(JsonNode? node) =>
            DateTimeOffset.TryParse(node?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        var started = Time(run["run_started_at"]) ?? Time(run["created_at"]);
        var updated = Time(run["updated_at"]);
        var status = run["status"]?.ToString() ?? "unknown";
        // Duration only for a finished run (an in-progress run's «updated_at» is not its end).
        int? duration = status == "completed" && started is { } s && updated is { } u && u >= s ? (int)(u - s).TotalSeconds : null;
        return new(id, run["name"]?.ToString() ?? run["display_title"]?.ToString() ?? "Workflow", run["path"]?.ToString(), run["head_branch"]?.ToString() ?? "",
            run["event"]?.ToString() ?? "", status, status == "completed" ? run["conclusion"]?.ToString() : null, run["head_sha"]?.ToString() ?? "",
            started, updated, duration, run["html_url"]?.ToString(), run["run_number"]?.GetValue<int>() ?? 0);
    }

    public static List<GitHubWorkflowRunItem> MapAll(IEnumerable<JsonNode> runs) =>
        [.. runs.Select(Map).OfType<GitHubWorkflowRunItem>().OrderBy(r => r.Workflow, StringComparer.OrdinalIgnoreCase).ThenByDescending(r => r.StartedAt)];
}

public sealed class GitHubActionsRunsService(GitHubApiClient client, GitHubSourceControlConnections connections)
{
    public const int DefaultMax = 50;

    public async Task<GitHubActionsRunsResult> RunsAsync(string? repository, string? branch, int max, CancellationToken ct)
    {
        var (owner, repo, defaultBranch, reason) = connections.Target(repository, null);
        if (reason is not null || owner is null || repo is null) return new(owner ?? "", repo ?? "", branch, [], reason ?? GitHubSourceControlConnections.NoRepository);
        var filter = string.IsNullOrWhiteSpace(branch) ? null : branch.Trim();
        try
        {
            var (runs, truncated) = await client.WorkflowRunsAsync(owner, repo, filter, max <= 0 ? DefaultMax : max, ct);
            return new(owner, repo, filter, GitHubActionsRuns.MapAll(runs), null, truncated);
        }
        catch (GitHubException ex) { return new(owner, repo, filter ?? defaultBranch, [], ex.Message); }
    }
}

/// <summary>
/// Delivery Reporting → Import from GitHub (2026-12-15): the same provider-neutral import model as Azure DevOps — resolve the commit first (never
/// today's head relabelled), download THAT commit's tree, and hand the bytes to the same ZIP preview pipeline (same parser, staging and duplicate
/// rule on commit identity). The provenance record is the shared commit source with Provider «GitHub».
/// </summary>
public sealed class DeliveryGitHubImportService(GitHubApiClient github, DeliveryReportingImportService imports, TimeProvider clock, ILogger<DeliveryGitHubImportService> logger)
{
    public async Task<AzureDevOpsResolveResult> ResolveAsync(GitHubResolveRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (request.RequestedAt is { } requested && requested > now.AddMinutes(1))
            return new(null, null, "The selected time is in the future. Choose a past time, or Current/latest for the branch head now.");
        if (string.IsNullOrWhiteSpace(request.Owner) || string.IsNullOrWhiteSpace(request.Repository) || string.IsNullOrWhiteSpace(request.Branch))
            return new(null, null, "Choose an owner, repository and branch.");
        try
        {
            var at = request.RequestedAt ?? now;
            var commit = await github.ResolveAsync(request.Owner, request.Repository, request.Branch, at, ct);
            if (commit is null) return new(null, null, "No commit found on this branch before the selected date/time.");
            commit = commit with { RequestedAt = request.RequestedAt ?? at };
            var gap = at - commit.CommitAt;
            var note = gap > TimeSpan.FromDays(1)
                ? $"The latest commit before the selected time is from {commit.CommitAt.ToUniversalTime():d MMM yyyy HH:mm} UTC ({(int)gap.TotalDays} day(s) earlier). No later commit existed, so this tree is the repository state at the requested time."
                : null;
            logger.LogInformation("GitHub commit resolved for Delivery Reporting: {Owner}/{Repository}@{Branch} → {Commit}", request.Owner, request.Repository, request.Branch, commit.ShortCommit);
            return new(commit, note, null);
        }
        catch (GitHubException ex) { return new(null, null, ex.Message); }
    }

    public async Task<(DeliveryImportPreview? Preview, string? Note, string? Error)> PreviewAsync(GitHubResolveRequest request, CancellationToken ct)
    {
        var resolved = await ResolveAsync(request, ct);
        if (resolved.Commit is not { } commit) return (null, null, resolved.Error);
        byte[] bytes;
        try { bytes = await github.ArchiveAsync(request.Owner, request.Repository, commit.CommitId, ct); }
        catch (GitHubException ex) { return (null, null, ex.Message); }
        var outcome = await imports.PreviewAsync(request.ProjectId, $"{request.Repository}@{commit.ShortCommit}.zip", bytes, ct, commit);
        return outcome.Failure is { } failure ? (null, null, failure.Message) : (outcome.Preview, resolved.Note, null);
    }
}
