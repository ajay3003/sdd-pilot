using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Configuration;
using BirkNext.Api.Services.DeliveryReporting.AzureDevOps;
using BirkNext.StoryClosure;
using Microsoft.Extensions.Options;

namespace BirkNext.Api.Services.StoryClosure;

/// <summary>The Azure DevOps connection the check reads through, and why there is none.</summary>
public sealed record ClosureAdoConnection(bool Connected, string Source, string? Project, string Origin, string? Reason = null);

/// <summary>The work item and its linked pull requests (with changed files).</summary>
public sealed record ClosureAdoStory(ClosureWorkItem? WorkItem, List<ClosurePullRequest> PullRequests, string? Error);

/// <summary>A pipeline the change is expected to start (Pipeline Review over the imported source).</summary>
public sealed record ExpectedPipeline(string Name, string? File, string Basis, List<string> Environments, bool HasVulnerabilityScan);

/// <summary>
/// Read-only Azure DevOps access for the Story closure check: the work item (with acceptance criteria), its linked pull requests (description,
/// reviewers, merge commit, changed files), build runs after the merge, and whether a commit contains the merge. Nothing is ever written.
/// </summary>
public interface IStoryClosureAdoSource
{
    Task<ClosureAdoConnection> ConnectionAsync(string? project, CancellationToken ct);
    Task<ClosureAdoStory> ReadStoryAsync(int workItemId, CancellationToken ct);
    /// <summary>The newest run after the merge of each expected pipeline, plus pipelines that ran on the merge commit. The limit says what is not
    /// known (a file no definition uses, definitions not readable).</summary>
    Task<(List<ClosurePipelineRun> Runs, string? Limit)> ReadRunsAsync(IReadOnlyList<ClosurePullRequest> merged, IReadOnlyList<ExpectedPipeline> expected, CancellationToken ct);
    Task<(bool? Contains, string? Detail)> ContainsMergeAsync(string? repositoryId, string? commit, string? mergeCommit, CancellationToken ct);
}

/// <summary>
/// The Azure DevOps implementation. The connection is Change Traceability's (AzureDevOps settings: organization, project, PAT) when configured;
/// otherwise the System Settings Azure DevOps connection (the one Test Plans uses, PAT encrypted at rest) with the project from the request or the
/// Test Plans destination. GET requests only; the PAT stays in the Authorization header and is never logged.
/// </summary>
public sealed partial class AzureDevOpsStoryClosureSource(IHttpClientFactory factory, IOptions<AzureDevOpsOptions> options, IServiceProvider services,
    ILogger<AzureDevOpsStoryClosureSource> logger) : IStoryClosureAdoSource
{
    public const string ClientName = "story-closure-ado";
    private const string Api = "api-version=7.1";
    private HttpClient? _client;
    private Uri? _root;
    private string _project = "";

    public async Task<ClosureAdoConnection> ConnectionAsync(string? project, CancellationToken ct)
    {
        await Task.CompletedTask;
        var o = options.Value;
        if (o.IsConfigured && Uri.TryCreate(o.OrganizationUrl.TrimEnd('/') + "/", UriKind.Absolute, out var root))
        {
            _client = factory.CreateClient(ClientName);
            _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($":{o.Pat}")));
            _client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            _root = root;
            _project = Clean(project) ?? o.Project;
            return new(true, "AzureDevOps", _project, "Change Traceability's Azure DevOps settings");
        }
        if (services.GetService(typeof(AzureDevOpsConnectionStore)) is AzureDevOpsConnectionStore store
            && services.GetService(typeof(AzureDevOpsGitClient)) is AzureDevOpsGitClient git
            && store.List().Where(c => c.CredentialConfigured).ToList() is { Count: > 0 } stored)
        {
            var destination = (services.GetService(typeof(AzureDevOpsTestPlanSettingsStore)) as AzureDevOpsTestPlanSettingsStore)?.SystemDefault()?.Destination;
            var connection = stored.FirstOrDefault(c => c.Id == destination?.ConnectionId) ?? stored[0];
            _project = Clean(project) ?? (destination?.ConnectionId == connection.Id ? destination.Project : null) ?? "";
            if (_project.Length == 0)
                return new(false, "AzureDevOps", null, $"System Settings connection «{connection.DisplayName}»", "Enter the Azure DevOps project of the work item.");
            try
            {
                var (client, _) = git.Client(connection.Id);
                _client = client;
                _root = client.BaseAddress;
                return new(true, "AzureDevOps", _project, $"System Settings connection «{connection.DisplayName}»");
            }
            catch (AzureDevOpsException e) { return new(false, "AzureDevOps", _project, connection.DisplayName, e.Message); }
        }
        return new(false, "NotConfigured", null, "", "Azure DevOps not connected");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ── Work item → pull requests → changed files ─────────────────────────────────────────────────────────────────────────────────────

    public async Task<ClosureAdoStory> ReadStoryAsync(int workItemId, CancellationToken ct)
    {
        var (status, wi) = await GetAsync($"{P}/_apis/wit/workitems/{workItemId}?$expand=relations&{Api}", ct);
        if (wi is null) return new(null, [], Why(status, $"work item {workItemId}"));
        ClosureWorkItem item;
        var prIds = new List<int>();
        using (wi)
        {
            var root = wi.RootElement;
            var f = root.TryGetProperty("fields", out var fields) ? fields : default;
            item = new ClosureWorkItem(workItemId, Str(f, "System.Title"), Web(root) ?? Url($"{P}/_workitems/edit/{workItemId}"), Str(f, "System.State"), Str(f, "System.WorkItemType"),
                Str(f, "Microsoft.VSTS.Common.AcceptanceCriteria") is { Length: > 0 } ac ? ac : null);
            if (root.TryGetProperty("relations", out var relations) && relations.ValueKind == JsonValueKind.Array)
                foreach (var rel in relations.EnumerateArray())
                    if (PrLink().Match(Str(rel, "url")) is { Success: true } m && int.TryParse(m.Groups["id"].Value, out var id) && !prIds.Contains(id)) prIds.Add(id);
        }
        var prs = new List<ClosurePullRequest>();
        foreach (var id in prIds.Take(20)) prs.Add(await ReadPullRequestAsync(id, ct));
        return new(item, prs, null);
    }

    private async Task<ClosurePullRequest> ReadPullRequestAsync(int id, CancellationToken ct)
    {
        var (status, doc) = await GetAsync($"{P}/_apis/git/pullrequests/{id}?{Api}", ct);
        if (doc is null) return new ClosurePullRequest { Id = id.ToString(CultureInfo.InvariantCulture), Status = StoryClosureRules.NotReadableStatus, Description = Why(status, $"pull request {id}") };
        string repo, status2, description, target, title;
        DateTimeOffset? closed;
        string? merge, web;
        List<string> approvedBy;
        using (doc)
        {
            var r = doc.RootElement;
            repo = r.TryGetProperty("repository", out var rp) ? Str(rp, "id") : "";
            status2 = Str(r, "status");
            title = Str(r, "title");
            description = Str(r, "description");
            target = Str(r, "targetRefName").Replace("refs/heads/", "", StringComparison.Ordinal);
            closed = r.TryGetProperty("closedDate", out var cd) && cd.ValueKind == JsonValueKind.String && cd.TryGetDateTimeOffset(out var c) ? c : null;
            merge = r.TryGetProperty("lastMergeCommit", out var lm) ? Str(lm, "commitId") : null;
            web = repo.Length > 0 ? Url($"{P}/_git/{repo}/pullrequest/{id}") : null;
            approvedBy = r.TryGetProperty("reviewers", out var reviewers) && reviewers.ValueKind == JsonValueKind.Array
                ? [.. reviewers.EnumerateArray().Where(v => v.TryGetProperty("vote", out var vote) && vote.TryGetInt32(out var n) && n >= 5).Select(v => Str(v, "displayName")).Where(n => n.Length > 0)]
                : [];
        }
        var (changed, deleted) = repo.Length > 0 ? await ChangesAsync(repo, id, ct) : ([], []);
        var merged = string.Equals(status2, "completed", StringComparison.OrdinalIgnoreCase);
        return new ClosurePullRequest
        {
            Id = id.ToString(CultureInfo.InvariantCulture), Title = title, Url = web, Status = status2, Merged = merged, ApprovedBy = approvedBy, MergedAt = merged ? closed : null,
            MergeCommit = merged ? merge : null, TargetBranch = target, Description = description.Length > 0 ? description : null, Claims = StoryClosureRules.ParseClaims(description),
            ChangedFiles = changed, DeletedFiles = deleted, RepositoryId = repo.Length > 0 ? repo : null,
        };
    }

    private async Task<(List<string> Changed, List<string> Deleted)> ChangesAsync(string repo, int pr, CancellationToken ct)
    {
        var (_, iterations) = await GetAsync($"{P}/_apis/git/repositories/{Uri.EscapeDataString(repo)}/pullrequests/{pr}/iterations?{Api}", ct);
        if (iterations is null) return ([], []);
        int last;
        using (iterations)
        {
            var values = iterations.RootElement.TryGetProperty("value", out var v) ? v.EnumerateArray().ToList() : [];
            if (values.Count == 0) return ([], []);
            last = values[^1].TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var n) ? n : values.Count;
        }
        var (_, changes) = await GetAsync($"{P}/_apis/git/repositories/{Uri.EscapeDataString(repo)}/pullrequests/{pr}/iterations/{last}/changes?$top=2000&{Api}", ct);
        if (changes is null) return ([], []);
        var changed = new List<string>();
        var deleted = new List<string>();
        using (changes)
            if (changes.RootElement.TryGetProperty("changeEntries", out var entries) && entries.ValueKind == JsonValueKind.Array)
                foreach (var e in entries.EnumerateArray())
                {
                    if (!e.TryGetProperty("item", out var it) || Str(it, "path") is not { Length: > 0 } path) continue;
                    if (it.TryGetProperty("isFolder", out var folder) && folder.ValueKind == JsonValueKind.True) continue;
                    if (Str(it, "gitObjectType") == "tree") continue;
                    var type = e.TryGetProperty("changeType", out var t) ? t.ToString() : "";
                    (type.Contains("delete", StringComparison.OrdinalIgnoreCase) || type == "16" ? deleted : changed).Add(StoryClosureRules.Normalize(path));
                }
        return (changed, deleted);
    }

    // ── Builds after the merge ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<(List<ClosurePipelineRun> Runs, string? Limit)> ReadRunsAsync(IReadOnlyList<ClosurePullRequest> merged, IReadOnlyList<ExpectedPipeline> expected, CancellationToken ct)
    {
        var since = merged.Select(p => p.MergedAt).Where(d => d is not null).Min();
        var branch = merged.Select(p => p.TargetBranch).FirstOrDefault(b => b.Length > 0) ?? "main";
        var mergeCommits = merged.Select(p => p.MergeCommit).OfType<string>().Where(c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var runs = new List<ClosurePipelineRun>();
        if (since is not { } from)
            return ([.. expected.Select(x => Run(x, PipelineRunState.NotReadable, "the merge time is not known"))], "The merge time of the pull request is not known.");
        var minTime = Uri.EscapeDataString(from.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
        var (defStatus, defs) = await GetAsync($"{P}/_apis/build/definitions?includeAllProperties=true&{Api}", ct);
        var definitions = new List<(string Id, string Name, string? Yaml)>();
        if (defs is not null)
            using (defs)
                if (defs.RootElement.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array)
                    foreach (var d in v.EnumerateArray())
                        definitions.Add((d.TryGetProperty("id", out var id) ? id.ToString() : "", Str(d, "name"),
                            d.TryGetProperty("process", out var pr) ? Str(pr, "yamlFilename") is { Length: > 0 } y ? StoryClosureRules.Normalize(y) : null : null));
        string? limit = defs is null ? $"The pipeline definitions could not be read ({Why(defStatus, "build definitions")})." : null;
        var unmapped = new List<string>();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var x in expected)
        {
            if (defs is null) { runs.Add(Run(x, PipelineRunState.NotReadable, Why(defStatus, "build definitions"))); continue; }
            var def = definitions.FirstOrDefault(d => x.File is { Length: > 0 } file && d.Yaml is { Length: > 0 } yaml
                    && (yaml.Equals(StoryClosureRules.Normalize(file), StringComparison.OrdinalIgnoreCase) || StoryClosureRules.Normalize(file).EndsWith("/" + yaml, StringComparison.OrdinalIgnoreCase)
                        || yaml.EndsWith("/" + StoryClosureRules.Normalize(file), StringComparison.OrdinalIgnoreCase)))
                is { Id.Length: > 0 } byFile ? byFile : definitions.FirstOrDefault(d => d.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase));
            if (def.Id is not { Length: > 0 })
            {
                unmapped.Add(x.File ?? x.Name);
                runs.Add(Run(x, PipelineRunState.NotReadable, $"no Azure DevOps pipeline uses {x.File ?? x.Name}"));
                continue;
            }
            covered.Add(def.Id);
            var (status, builds) = await GetAsync($"{P}/_apis/build/builds?definitions={def.Id}&branchName={Uri.EscapeDataString("refs/heads/" + branch)}&minTime={minTime}&queryOrder=queueTimeDescending&$top=5&{Api}", ct);
            if (builds is null) { runs.Add(Run(x, PipelineRunState.NotReadable, Why(status, "builds"), def)); continue; }
            using (builds)
            {
                var newest = builds.RootElement.TryGetProperty("value", out var bv) && bv.ValueKind == JsonValueKind.Array ? bv.EnumerateArray().FirstOrDefault() : default;
                runs.Add(newest.ValueKind == JsonValueKind.Object ? FromBuild(x with { Name = def.Name }, newest, def.Id) : Run(x with { Name = def.Name }, PipelineRunState.NotRunSinceMerge, null, def));
            }
        }
        // Pipelines that ran on the merge commit but were not expected (no Pipeline Review, or a path filter BirkNext did not resolve).
        if (mergeCommits.Count > 0)
        {
            var (_, all) = await GetAsync($"{P}/_apis/build/builds?branchName={Uri.EscapeDataString("refs/heads/" + branch)}&minTime={minTime}&queryOrder=queueTimeDescending&$top=100&{Api}", ct);
            if (all is not null)
                using (all)
                    if (all.RootElement.TryGetProperty("value", out var av) && av.ValueKind == JsonValueKind.Array)
                        foreach (var b in av.EnumerateArray().Where(b => mergeCommits.Contains(Str(b, "sourceVersion"))))
                        {
                            var defId = b.TryGetProperty("definition", out var d) && d.TryGetProperty("id", out var did) ? did.ToString() : "";
                            if (defId.Length == 0 || !covered.Add(defId)) continue;
                            var name = d.ValueKind == JsonValueKind.Object ? Str(d, "name") : defId;
                            runs.Add(FromBuild(new ExpectedPipeline(name, null, "Ran on the merge commit", [], false), b, defId));
                        }
        }
        if (unmapped.Count > 0) limit = (limit is null ? "" : limit + " ") + $"No Azure DevOps pipeline definition uses {string.Join(", ", unmapped)}.";
        return (runs, limit);
    }

    private static ClosurePipelineRun Run(ExpectedPipeline x, PipelineRunState state, string? detail, (string Id, string Name, string? Yaml)? def = null) => new()
    {
        Pipeline = def?.Name is { Length: > 0 } n ? n : x.Name, File = x.File, DefinitionId = def?.Id, State = state, Basis = x.Basis, Detail = detail,
        Environments = x.Environments, HasVulnerabilityScan = x.HasVulnerabilityScan,
    };

    /// <summary>One Azure DevOps build → the run state. Not completed → InProgress; an unknown result is «not readable», never green.</summary>
    public static ClosurePipelineRun FromBuild(ExpectedPipeline x, JsonElement b, string definitionId) => new()
    {
        Pipeline = x.Name, File = x.File, DefinitionId = definitionId, Basis = x.Basis, Environments = x.Environments, HasVulnerabilityScan = x.HasVulnerabilityScan,
        State = RunState(Str(b, "status"), Str(b, "result")), BuildNumber = Str(b, "buildNumber") is { Length: > 0 } bn ? bn : null,
        Url = b.TryGetProperty("_links", out var l) && l.TryGetProperty("web", out var w) ? Str(w, "href") : null,
        FinishedAt = b.TryGetProperty("finishTime", out var f) && f.ValueKind == JsonValueKind.String && f.TryGetDateTimeOffset(out var at) ? at : null,
        Detail = RunState(Str(b, "status"), Str(b, "result")) == PipelineRunState.NotReadable ? $"Azure DevOps reported status «{Str(b, "status")}», result «{Str(b, "result")}»" : null,
    };

    public static PipelineRunState RunState(string? status, string? result)
    {
        if (!string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
            return status is { Length: > 0 } s && (s.Equals("inProgress", StringComparison.OrdinalIgnoreCase) || s.Equals("notStarted", StringComparison.OrdinalIgnoreCase)
                || s.Equals("postponed", StringComparison.OrdinalIgnoreCase) || s.Equals("cancelling", StringComparison.OrdinalIgnoreCase))
                ? PipelineRunState.InProgress : PipelineRunState.NotReadable;
        return result?.ToLowerInvariant() switch
        {
            "succeeded" => PipelineRunState.Succeeded,
            "partiallysucceeded" => PipelineRunState.PartiallySucceeded,
            "failed" => PipelineRunState.Failed,
            "canceled" => PipelineRunState.Canceled,
            _ => PipelineRunState.NotReadable,
        };
    }

    // ── Does the imported commit contain the merge? ─────────────────────────────────────────────────────────────────────────────────────

    public async Task<(bool? Contains, string? Detail)> ContainsMergeAsync(string? repositoryId, string? commit, string? mergeCommit, CancellationToken ct)
    {
        if (repositoryId is not { Length: > 0 } || mergeCommit is not { Length: > 0 }) return (null, "the merge commit is not known");
        if (commit is not { Length: >= 7 } c || !Hex().IsMatch(c)) return (null, "the imported source has no commit id (an uploaded archive)");
        if (c.Equals(mergeCommit, StringComparison.OrdinalIgnoreCase)) return (true, null);
        var (status, doc) = await GetAsync($"{P}/_apis/git/repositories/{Uri.EscapeDataString(repositoryId)}/commits/{c}/mergebases?otherCommitId={mergeCommit}&api-version=7.1-preview.1", ct);
        if (doc is null) return (null, $"Azure DevOps could not compare the commits ({Why(status, "merge base")})");
        using (doc)
        {
            var bases = doc.RootElement.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => Str(x, "commitId")).ToList() : [];
            return (bases.Any(x => x.Equals(mergeCommit, StringComparison.OrdinalIgnoreCase)), null);
        }
    }

    // ── HTTP ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private string P => Uri.EscapeDataString(_project);

    private string Url(string relative) => _root is null ? relative : new Uri(_root, relative).ToString();

    private async Task<(HttpStatusCode? Status, JsonDocument? Body)> GetAsync(string relative, CancellationToken ct)
    {
        if (_client is null || _root is null) return (null, null);
        try
        {
            using var response = await _client.GetAsync(new Uri(_root, relative), ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is "text/html")
            {
                logger.LogInformation("Story closure: Azure DevOps answered {Status}.", (int)response.StatusCode);
                return (response.IsSuccessStatusCode ? HttpStatusCode.Unauthorized : response.StatusCode, null);
            }
            return (response.StatusCode, await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogInformation("Story closure: Azure DevOps not reachable ({Error}).", e.GetType().Name);
            return (null, null);
        }
    }

    private static string Why(HttpStatusCode? status, string what) => status switch
    {
        HttpStatusCode.NotFound => $"{what} was not found",
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => $"Azure DevOps refused access to {what}: check that the token may read Work Items, Code and Build",
        null => $"Azure DevOps could not be reached for {what}",
        _ => $"Azure DevOps answered {(int)status} for {what}",
    };

    private static string Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind is JsonValueKind.Number ? v.ToString() : "" : "";

    private static string? Web(JsonElement root) =>
        root.TryGetProperty("_links", out var l) && l.TryGetProperty("html", out var h) && Str(h, "href") is { Length: > 0 } href ? href : null;

    /// <summary>vstfs:///Git/PullRequestId/{project}%2F{repo}%2F{id} and …/pullrequest/{id} links.</summary>
    [GeneratedRegex(@"(?i)(PullRequestId/(?:[^/]*%2F)*|pullrequests?/)(?<id>\d+)$")] private static partial Regex PrLink();
    [GeneratedRegex("^[0-9a-fA-F]+$")] private static partial Regex Hex();
}
