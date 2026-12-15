using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.SourceControl;

namespace BirkNext.Api.Services.SourceControl.GitHub;

/// <summary>A safe GitHub failure: what happened and what to do — never the request headers or the token.</summary>
public sealed class GitHubException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// Read-only GitHub REST client (2026-12-15): the signed-in account, owners, repositories, branches, commit resolution, the tree archive of ONE
/// commit, pull requests, issues and Actions runs. GET only — there is no write method. The token (Git Credential Manager or the stored PAT) is
/// put in the Authorization header here only. Pages are followed through the «Link: rel="next"» header, bounded. A rate limit (403/429 with
/// x-ratelimit-remaining: 0, or Retry-After) is reported with the reset time; 401/403/404 say plainly what is wrong. No retries.
/// </summary>
public sealed partial class GitHubApiClient(IHttpClientFactory clients, GitHubTokenSource tokens, Func<Uri>? baseUri = null, TimeProvider? clock = null)
{
    public const string ClientName = "github-read-only";
    public const string ApiVersion = "2022-11-28";
    public const int PageSize = 100;
    public const int MaxPages = 10;
    /// <summary>A repository archive larger than this is refused (the Azure DevOps and ZIP import limits apply alike).</summary>
    public const long MaxArchiveBytes = 100L * 1024 * 1024;
    public static readonly Uri ServiceBase = new("https://api.github.com/");

    /// <summary>
    /// Development-only seam for a local fake GitHub API (stand-in runs): SourceControl:GitHub:DevelopmentBaseUrl, honoured only in Development or
    /// while Local Tester Mode is active, and only for a loopback URL. Otherwise https://api.github.com/ is used.
    /// </summary>
    public static Func<Uri>? DevelopmentBaseUri(IHostEnvironment environment, IConfiguration configuration, Func<bool>? localTesterModeActive = null)
    {
        if (!Uri.TryCreate(configuration["SourceControl:GitHub:DevelopmentBaseUrl"], UriKind.Absolute, out var root) || !root.IsLoopback) return null;
        var withSlash = new Uri(root.ToString().TrimEnd('/') + "/");
        if (environment.IsDevelopment()) return () => withSlash;
        if (localTesterModeActive is null) return null;
        return () => localTesterModeActive() ? withSlash : ServiceBase;
    }

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    private async Task<HttpClient> ClientAsync(CancellationToken ct) => (await ClientWithSourceAsync(ct)).Client;

    private async Task<(HttpClient Client, GitHubCredentialSource Source)> ClientWithSourceAsync(CancellationToken ct)
    {
        var (token, source, problem) = await tokens.GetAsync(ct);
        if (token is null) throw new GitHubException(problem ?? GitHubSourceControlConnections.NoConnection);
        var client = clients.CreateClient(ClientName);
        client.BaseAddress = baseUri?.Invoke() ?? ServiceBase;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BirkNext", "1.0"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", ApiVersion);
        return (client, source);
    }

    private static string Esc(string value) => Uri.EscapeDataString(value);

    private async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string what, CancellationToken ct)
    {
        HttpResponseMessage response;
        try { response = await client.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException) { throw new GitHubException("Unable to reach GitHub. Check the network and retry."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new GitHubException("GitHub did not answer in time. Retry later."); }
        if (response.IsSuccessStatusCode) return response;
        var failure = Refusal(response, what, Now);
        response.Dispose();
        throw failure;
    }

    /// <summary>The safe message for a refused request. A 403 with no remaining rate limit is a rate limit, not «access denied».</summary>
    internal static GitHubException Refusal(HttpResponseMessage response, string what, DateTimeOffset now)
    {
        var status = response.StatusCode;
        var remaining = Header(response, "x-ratelimit-remaining");
        if (status is HttpStatusCode.TooManyRequests || (status is HttpStatusCode.Forbidden && (remaining == "0" || response.Headers.RetryAfter is not null)))
        {
            var reset = long.TryParse(Header(response, "x-ratelimit-reset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch)
                ? DateTimeOffset.FromUnixTimeSeconds(epoch) : response.Headers.RetryAfter?.Delta is { } delta ? now + delta : (DateTimeOffset?)null;
            return new GitHubException(reset is { } at
                ? $"GitHub's rate limit is reached. Retry after {at.ToUniversalTime():HH:mm} UTC ({Math.Max(1, (int)Math.Ceiling((at - now).TotalMinutes))} min)."
                : "GitHub's rate limit is reached. Wait a moment and retry.", HttpStatusCode.TooManyRequests);
        }
        return status switch
        {
            HttpStatusCode.Unauthorized => new GitHubException("GitHub did not accept the credential (401). Sign in again with Git Credential Manager, or enter a new token.", status),
            HttpStatusCode.Forbidden => new GitHubException($"Signed in, but GitHub denies access to {what} (403). The token needs read access to it (Contents, Metadata, Pull requests, Issues, Actions: read), and an organization may need to approve it.", status),
            HttpStatusCode.NotFound => new GitHubException($"{char.ToUpperInvariant(what[0])}{what[1..]} was not found, or the credential cannot see it (404; GitHub answers 404 for private repositories it hides).", status),
            _ => new GitHubException($"GitHub refused the request for {what} (HTTP {(int)status}).", status),
        };
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private async Task<(JsonNode? Body, string? Next)> JsonAsync(HttpClient client, string path, string what, CancellationToken ct)
    {
        using var response = await SendAsync(client, path, what, ct);
        var next = NextLink(Header(response, "Link") ?? string.Join(",", response.Headers.TryGetValues("Link", out var v) ? v : []));
        try { return (JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)), next); }
        catch (System.Text.Json.JsonException) { throw new GitHubException($"GitHub returned an unreadable answer for {what}."); }
    }

    [GeneratedRegex("<([^>]+)>\\s*;\\s*rel=\"next\"")] private static partial Regex NextPattern();

    /// <summary>The «rel="next"» address of a Link header, or null on the last page.</summary>
    public static string? NextLink(string? link) => link is null ? null : NextPattern().Match(link) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Every page of a list (bounded by <paramref name="maxItems"/> and <see cref="MaxPages"/>); Truncated when more existed.</summary>
    private async Task<(List<JsonNode> Items, bool Truncated)> PagesAsync(HttpClient client, string path, string what, CancellationToken ct, int maxItems = PageSize * MaxPages,
        Func<JsonNode?, JsonArray?>? select = null)
    {
        var items = new List<JsonNode>();
        string? next = path + (path.Contains('?') ? "&" : "?") + $"per_page={Math.Min(PageSize, maxItems)}";
        var origin = client.BaseAddress!;
        for (var page = 0; page < MaxPages && next is not null; page++)
        {
            // A «next» address must stay on the same host (never follow a link elsewhere with the token).
            if (Uri.TryCreate(next, UriKind.Absolute, out var absolute))
            {
                if (!string.Equals(absolute.Authority, origin.Authority, StringComparison.OrdinalIgnoreCase)) break;
                next = absolute.PathAndQuery.TrimStart('/');
                if (origin.AbsolutePath.Length > 1 && next.StartsWith(origin.AbsolutePath.TrimStart('/'), StringComparison.Ordinal)) next = next[origin.AbsolutePath.TrimStart('/').Length..];
            }
            var (body, link) = await JsonAsync(client, next, what, ct);
            items.AddRange((select?.Invoke(body) ?? body as JsonArray ?? []).OfType<JsonNode>());
            if (items.Count >= maxItems) return (items.Take(maxItems).ToList(), link is not null || items.Count > maxItems);
            next = link;
        }
        return (items, next is not null);
    }

    // ── Account, owners, repositories, branches ──────────────────────────────────────────────────────────────────

    /// <summary>Explicit validation: who the credential signs in as (GET /user). Opening a page never contacts GitHub.</summary>
    public async Task<GitHubValidationResult> ValidateAsync(CancellationToken ct)
    {
        var source = tokens.ConfiguredSource;
        try
        {
            var (client, used) = await ClientWithSourceAsync(ct);
            using var _ = client;
            source = used;
            var (body, _) = await JsonAsync(client, "user", "the signed-in account", ct);
            var login = body?["login"]?.ToString();
            return new(true, "Connected", $"Connected to GitHub as {login ?? "an unnamed account"} (read-only).", source, login);
        }
        catch (GitHubException ex)
        {
            return new(false, ex.Status switch { HttpStatusCode.Unauthorized => "AuthenticationFailed", HttpStatusCode.Forbidden => "AccessDenied", HttpStatusCode.TooManyRequests => "RateLimited", _ => "Failed" },
                ex.Message, source);
        }
    }

    public async Task<GitHubList<GitHubOwnerItem>> OwnersAsync(CancellationToken ct)
    {
        using var client = await ClientAsync(ct);
        var (me, _) = await JsonAsync(client, "user", "the signed-in account", ct);
        var (orgs, truncated) = await PagesAsync(client, "user/orgs", "the organizations", ct);
        var items = new List<GitHubOwnerItem>();
        if (me?["login"]?.ToString() is { Length: > 0 } login) items.Add(new(login, "User"));
        items.AddRange(orgs.Select(o => o["login"]?.ToString()).OfType<string>().Select(o => new GitHubOwnerItem(o, "Organization")).OrderBy(o => o.Login, StringComparer.OrdinalIgnoreCase));
        return new(items, null, truncated);
    }

    public async Task<GitHubList<GitHubRepositoryItem>> RepositoriesAsync(string owner, CancellationToken ct)
    {
        if (!GitHubConnectionStore.ValidOwner(owner)) throw new GitHubException("Choose a GitHub owner first.");
        using var client = await ClientAsync(ct);
        (List<JsonNode> Items, bool Truncated) page;
        try { page = await PagesAsync(client, $"orgs/{Esc(owner)}/repos?type=all&sort=full_name", $"organization {owner}", ct); }
        catch (GitHubException ex) when (ex.Status is HttpStatusCode.NotFound)
        {
            // Not an organization: a user's repositories. For the signed-in user that includes their private ones.
            var (me, _) = await JsonAsync(client, "user", "the signed-in account", ct);
            page = string.Equals(me?["login"]?.ToString(), owner, StringComparison.OrdinalIgnoreCase)
                ? await PagesAsync(client, "user/repos?affiliation=owner&sort=full_name", $"the repositories of {owner}", ct)
                : await PagesAsync(client, $"users/{Esc(owner)}/repos?sort=full_name", $"user {owner}", ct);
        }
        var items = page.Items.Select(r => new GitHubRepositoryItem(r["owner"]?["login"]?.ToString() ?? owner, r["name"]?.ToString() ?? "", r["default_branch"]?.ToString(),
            r["private"]?.GetValue<bool>() == true)).Where(r => r.Name.Length > 0).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new(items, null, page.Truncated);
    }

    public async Task<GitHubList<GitHubBranchItem>> BranchesAsync(string owner, string repository, CancellationToken ct)
    {
        Check(owner, repository);
        using var client = await ClientAsync(ct);
        var (items, truncated) = await PagesAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/branches", $"repository {owner}/{repository}", ct);
        var branches = items.Select(b => new GitHubBranchItem(b["name"]?.ToString() ?? "", b["commit"]?["sha"]?.ToString() ?? "")).Where(b => b.Name.Length > 0)
            .OrderBy(b => b.Name is "main" or "master" ? 0 : b.Name == "develop" ? 1 : 2).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new(branches, null, truncated);
    }

    private static void Check(string owner, string repository)
    {
        if (!GitHubConnectionStore.ValidOwner(owner) || !GitHubConnectionStore.ValidRepository(repository)) throw new GitHubException("Choose a GitHub owner and repository.");
    }

    // ── Commits and the archive of one commit ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// The latest commit on the branch at or before <paramref name="at"/> (GET commits?sha=branch&amp;until=at&amp;per_page=1, newest first). Never a later
    /// commit; the returned sha is immutable, so the archive downloaded for it is exactly that tree even if the branch moves on.
    /// </summary>
    public async Task<BirkNext.DeliveryReporting.DeliveryAzureDevOpsSource?> ResolveAsync(string owner, string repository, string branch, DateTimeOffset at, CancellationToken ct)
    {
        Check(owner, repository);
        if (!GitHubConnectionStore.ValidBranch(branch)) throw new GitHubException("Choose a branch.");
        using var client = await ClientAsync(ct);
        var (body, _) = await JsonAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/commits?sha={Esc(branch)}&until={Esc(at.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))}&per_page=1",
            $"branch {branch}", ct);
        var commit = (body as JsonArray)?.FirstOrDefault();
        if (commit?["sha"]?.ToString() is not { Length: 40 } sha) return null;
        var when = DateTimeOffset.TryParse(commit["commit"]?["committer"]?["date"]?.ToString() ?? commit["commit"]?["author"]?["date"]?.ToString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var d) ? d : at;
        if (when > at) return null; // defensive: never a later commit
        var message = commit["commit"]?["message"]?.ToString()?.Split('\n')[0];
        return new(owner, owner, repository, branch, sha, when)
        {
            Provider = BirkNext.DeliveryReporting.DeliveryAzureDevOpsSource.GitHubProvider,
            CommitAuthor = commit["commit"]?["author"]?["name"]?.ToString(), CommitMessage = message is null ? null : message.Length > 200 ? message[..200] : message,
        };
    }

    /// <summary>The tree of ONE commit as a ZIP (GET repos/{owner}/{repo}/zipball/{sha}; a branch name is refused), bounded by <see cref="MaxArchiveBytes"/>.</summary>
    public async Task<byte[]> ArchiveAsync(string owner, string repository, string commitSha, CancellationToken ct)
    {
        Check(owner, repository);
        if (!ShaPattern().IsMatch(commitSha)) throw new GitHubException("Resolve the commit first: only a full commit id is downloaded (a branch can move).");
        using var client = await ClientAsync(ct);
        using var response = await SendAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/zipball/{commitSha}", $"commit {commitSha[..7]}", ct);
        if (response.Content.Headers.ContentLength > MaxArchiveBytes) throw new GitHubException("The repository archive is larger than the import limit.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = await stream.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxArchiveBytes) throw new GitHubException("The repository archive is larger than the import limit.");
        }
        return buffer.ToArray();
    }

    [GeneratedRegex("^[0-9a-f]{40}$")] private static partial Regex ShaPattern();

    // ── Pull requests, issues, commits (Change Traceability) ────────────────────────────────────────────────────

    /// <summary>The newest commits on a branch (bounded).</summary>
    public async Task<(List<JsonNode> Commits, bool Truncated)> CommitsAsync(string owner, string repository, string branch, int max, CancellationToken ct)
    {
        Check(owner, repository);
        using var client = await ClientAsync(ct);
        return await PagesAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/commits?sha={Esc(branch)}", $"branch {branch}", ct, Math.Clamp(max, 1, 300));
    }

    /// <summary>Pull requests into or from the repository, newest first (state=all, bounded).</summary>
    public async Task<(List<JsonNode> PullRequests, bool Truncated)> PullRequestsAsync(string owner, string repository, int max, CancellationToken ct)
    {
        Check(owner, repository);
        using var client = await ClientAsync(ct);
        return await PagesAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/pulls?state=all&sort=updated&direction=desc", $"the pull requests of {owner}/{repository}", ct, Math.Clamp(max, 1, 300));
    }

    public async Task<List<JsonNode>> PullRequestCommitsAsync(string owner, string repository, int number, CancellationToken ct)
    {
        using var client = await ClientAsync(ct);
        return (await PagesAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/pulls/{number}/commits", $"pull request #{number}", ct, 250)).Items;
    }

    /// <summary>One issue, or null when it does not exist (404). A pull request number answers as an issue too; «pull_request» tells them apart.</summary>
    public async Task<JsonNode?> IssueAsync(string owner, string repository, int number, CancellationToken ct)
    {
        using var client = await ClientAsync(ct);
        try { return (await JsonAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/issues/{number}", $"issue #{number}", ct)).Body; }
        catch (GitHubException ex) when (ex.Status is HttpStatusCode.NotFound) { return null; }
    }

    // ── Actions runs ────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<(List<JsonNode> Runs, bool Truncated)> WorkflowRunsAsync(string owner, string repository, string? branch, int max, CancellationToken ct)
    {
        Check(owner, repository);
        using var client = await ClientAsync(ct);
        var query = branch is { Length: > 0 } b && GitHubConnectionStore.ValidBranch(b) ? $"?branch={Esc(b)}" : "";
        return await PagesAsync(client, $"repos/{Esc(owner)}/{Esc(repository)}/actions/runs{query}", $"the Actions runs of {owner}/{repository}", ct, Math.Clamp(max, 1, 300),
            body => body?["workflow_runs"] as JsonArray);
    }
}
