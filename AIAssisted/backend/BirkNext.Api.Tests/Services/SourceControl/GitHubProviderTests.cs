using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.Api.Services.DeliveryReporting.AzureDevOps;
using BirkNext.Api.Services.SourceControl;
using BirkNext.Api.Services.SourceControl.GitHub;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.DeliveryReporting;
using BirkNext.SourceControl;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BirkNext.Api.Tests.Services.SourceControl;

/// <summary>
/// 2026-12-15: GitHub, the second source-control provider, against a loopback stand-in of the GitHub REST API (a fake token; no test reaches
/// github.com). Paging through Link headers, rate limits (403/429 with x-ratelimit-remaining: 0) and 401/403/404 shown plainly, the commit resolved
/// at or before the requested time and only that immutable commit downloaded, read-only (GET only), and the token never in a message.
/// </summary>
public sealed class GitHubApiClientTests : IAsyncLifetime
{
    private const string FakeToken = "github_pat_stand_in_0000000000000000000000";
    private static readonly DateTimeOffset Mon0700 = new(2026, 12, 14, 7, 0, 0, TimeSpan.Zero);
    private static readonly string ShaA = new('a', 40), ShaB = new('b', 40), ShaC = new('c', 40);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-github-tests", Guid.NewGuid().ToString("N"));
    private readonly List<(string Method, string Path, string? Authorization)> _requests = [];
    private LoopbackHttpTestServer _server = null!;
    private GitHubConnectionStore _store = null!;
    private Func<HttpListenerContext, Task>? _override;

    private sealed class Clients : IHttpClientFactory { public HttpClient CreateClient(string name) => new(); }
    private sealed class Fill(string? token, string? problem = null) : IGitCredentialFill
    {
        public int Calls { get; private set; }
        public Task<(string? Token, string? Problem)> FillAsync(CancellationToken ct) { Calls++; return Task.FromResult((token, problem)); }
    }
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }

    public ValueTask InitializeAsync()
    {
        _server = new LoopbackHttpTestServer(Handle);
        _server.Start();
        _store = new GitHubConnectionStore(_dir);
        _store.Save(new("octo-org", "shop", "main", GitHubCredentialSource.PersonalAccessToken, FakeToken)).Connection.Should().NotBeNull();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _server.StopAsync();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private GitHubApiClient Client(IGitCredentialFill? fill = null) =>
        new(new Clients(), new GitHubTokenSource(_store, fill ?? new Fill(null, "not used")), () => new Uri(_server.Url("/")), new Clock(Mon0700.AddDays(1)));

    private static async Task Send(HttpListenerContext c, int status, object? body, Dictionary<string, string>? headers = null, string type = "application/json", byte[]? bytes = null)
    {
        c.Response.StatusCode = status;
        c.Response.ContentType = type;
        foreach (var (k, v) in headers ?? []) c.Response.Headers[k] = v;
        var payload = bytes ?? JsonSerializer.SerializeToUtf8Bytes(body ?? new { });
        c.Response.ContentLength64 = payload.Length;
        await c.Response.OutputStream.WriteAsync(payload);
        c.Response.Close();
    }

    private async Task Handle(HttpListenerContext c)
    {
        lock (_requests) _requests.Add((c.Request.HttpMethod, c.Request.Url!.PathAndQuery, c.Request.Headers["Authorization"]));
        if (_override is { } o) { await o(c); return; }
        if (c.Request.Headers["Authorization"] != "Bearer " + FakeToken) { await Send(c, 401, new { message = "Bad credentials" }); return; }
        var path = c.Request.Url!.AbsolutePath;
        var query = System.Web.HttpUtility.ParseQueryString(c.Request.Url.Query);
        switch (path)
        {
            case "/user": await Send(c, 200, new { login = "tester" }); break;
            case "/user/orgs": await Send(c, 200, new[] { new { login = "octo-org" } }); break;
            case "/orgs/octo-org/repos": await Send(c, 200, new[] { new { name = "shop", @private = true, default_branch = "main", owner = new { login = "octo-org" } } }); break;
            case "/repos/octo-org/shop/branches" when query["page"] is null:
                await Send(c, 200, new[] { new { name = "release/1.0", commit = new { sha = ShaA } }, new { name = "develop", commit = new { sha = ShaB } } },
                    new() { ["Link"] = $"<{_server.Url("/repos/octo-org/shop/branches?per_page=100&page=2")}>; rel=\"next\", <{_server.Url("/repos/octo-org/shop/branches?per_page=100&page=2")}>; rel=\"last\"" });
                break;
            case "/repos/octo-org/shop/branches":
                await Send(c, 200, new[] { new { name = "main", commit = new { sha = ShaC } } });
                break;
            case "/repos/octo-org/shop/commits":
            {
                var until = DateTimeOffset.Parse(query["until"]!);
                var commits = new[] { (ShaA, Mon0700), (ShaB, Mon0700.AddHours(2)), (ShaC, Mon0700.AddDays(1)) }
                    .Where(x => x.Item2 <= until).OrderByDescending(x => x.Item2).Take(1)
                    .Select(x => new { sha = x.Item1, commit = new { message = "Fixes #12\n\nbody", author = new { name = "Dev", date = x.Item2 }, committer = new { date = x.Item2 } } });
                await Send(c, 200, commits.ToArray());
                break;
            }
            case var p when p == $"/repos/octo-org/shop/zipball/{ShaB}":
                await Send(c, 200, null, type: "application/zip", bytes: Zip(("octo-org-shop-bbbbbbb/specs/001-a/spec.md", "# A")));
                break;
            default: await Send(c, 404, new { message = "Not Found" }); break;
        }
    }

    private static byte[] Zip(params (string Path, string Text)[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (p, t) in files) { using var w = new StreamWriter(zip.CreateEntry(p).Open()); w.Write(t); }
        return ms.ToArray();
    }

    [Fact]
    public async Task Validation_signs_in_with_the_token_as_a_bearer_and_says_who()
    {
        var result = await Client().ValidateAsync(default);

        result.Should().Match<GitHubValidationResult>(r => r.Success && r.SignedInAs == "tester" && r.CredentialSource == GitHubCredentialSource.PersonalAccessToken);
        _requests.Should().OnlyContain(r => r.Method == "GET" && r.Authorization == "Bearer " + FakeToken, "read-only: GET only");
    }

    [Fact]
    public async Task Branches_follow_the_Link_header_across_pages_with_main_first()
    {
        var branches = await Client().BranchesAsync("octo-org", "shop", default);

        branches.Items.Select(b => b.Name).Should().Equal("main", "develop", "release/1.0");
        branches.Truncated.Should().BeFalse();
        _requests.Count(r => r.Path.StartsWith("/repos/octo-org/shop/branches")).Should().Be(2);
    }

    [Fact]
    public void A_next_link_is_read_from_the_Link_header_only_when_there_is_one()
    {
        GitHubApiClient.NextLink("<https://api.github.com/x?page=2>; rel=\"next\", <https://api.github.com/x?page=5>; rel=\"last\"").Should().Be("https://api.github.com/x?page=2");
        GitHubApiClient.NextLink("<https://api.github.com/x?page=1>; rel=\"prev\"").Should().BeNull();
        GitHubApiClient.NextLink(null).Should().BeNull();
    }

    [Fact]
    public async Task A_next_link_to_another_host_is_never_followed_with_the_token()
    {
        _override = c => c.Request.Url!.AbsolutePath == "/repos/octo-org/shop/branches"
            ? Send(c, 200, new[] { new { name = "main", commit = new { sha = ShaA } } }, new() { ["Link"] = "<https://evil.example/steal?page=2>; rel=\"next\"" })
            : Send(c, 404, null);

        var branches = await Client().BranchesAsync("octo-org", "shop", default);

        branches.Items.Should().ContainSingle();
        _requests.Should().ContainSingle();
    }

    [Fact]
    public async Task A_rate_limit_says_when_to_retry_and_is_not_called_access_denied()
    {
        var reset = Mon0700.AddDays(1).AddMinutes(30).ToUnixTimeSeconds().ToString();
        _override = c => Send(c, 403, new { message = "API rate limit exceeded" }, new() { ["x-ratelimit-remaining"] = "0", ["x-ratelimit-reset"] = reset });

        var act = () => Client().BranchesAsync("octo-org", "shop", default);

        var ex = (await act.Should().ThrowAsync<GitHubException>()).Which;
        ex.Status.Should().Be(HttpStatusCode.TooManyRequests);
        ex.Message.Should().Contain("rate limit").And.Contain("07:30 UTC").And.Contain("30 min").And.NotContain(FakeToken);
    }

    [Theory]
    [InlineData(429, "rate limit")]
    [InlineData(401, "did not accept the credential")]
    [InlineData(403, "denies access to repository octo-org/shop")]
    [InlineData(404, "was not found, or the credential cannot see it")]
    [InlineData(500, "HTTP 500")]
    public async Task Refusals_are_plain_and_never_hold_the_token(int status, string expected)
    {
        _override = c => Send(c, status, new { message = "x" }, status == 429 ? new() { ["Retry-After"] = "60" } : null);

        var ex = (await ((Func<Task>)(() => Client().BranchesAsync("octo-org", "shop", default))).Should().ThrowAsync<GitHubException>()).Which;

        ex.Message.Should().Contain(expected).And.NotContain(FakeToken).And.NotContain("Bearer");
    }

    [Fact]
    public async Task The_commit_is_the_latest_at_or_before_the_time_and_only_that_commit_is_downloaded()
    {
        var client = Client();
        var commit = await client.ResolveAsync("octo-org", "shop", "main", Mon0700.AddHours(3), default);

        commit.Should().NotBeNull();
        commit!.CommitId.Should().Be(ShaB, "the commit two hours in is the newest before three hours in; the next day's commit is never used");
        commit.IsGitHub.Should().BeTrue();
        commit.Organization.Should().Be("octo-org");
        commit.CommitMessage.Should().Be("Fixes #12", "the first line only");
        (await client.ResolveAsync("octo-org", "shop", "main", Mon0700.AddHours(-1), default)).Should().BeNull("no commit existed then");

        var zip = await client.ArchiveAsync("octo-org", "shop", commit.CommitId, default);
        zip.Should().NotBeEmpty();
        _requests.Should().Contain(r => r.Path == $"/repos/octo-org/shop/zipball/{ShaB}");
    }

    [Fact]
    public async Task A_branch_name_is_never_downloaded_because_a_branch_can_move()
    {
        var act = () => Client().ArchiveAsync("octo-org", "shop", "main", default);

        (await act.Should().ThrowAsync<GitHubException>()).Which.Message.Should().Contain("Resolve the commit first");
        _requests.Should().BeEmpty("refused before any request");
    }

    [Fact]
    public async Task Git_Credential_Manager_is_asked_only_when_GitHub_is_called_and_its_absence_is_said_plainly()
    {
        _store.Save(new("octo-org", "shop", null, GitHubCredentialSource.GitCredentialManager, null));
        var signedIn = new Fill(FakeToken);
        (await Client(signedIn).ValidateAsync(default)).Success.Should().BeTrue();
        signedIn.Calls.Should().Be(1);

        var none = new Fill(null, "Git Credential Manager has no GitHub sign-in.");
        var result = await Client(none).ValidateAsync(default);
        result.Success.Should().BeFalse();
        result.Message.Should().Contain("Git Credential Manager has no GitHub sign-in");
        result.CredentialSource.Should().Be(GitHubCredentialSource.GitCredentialManager);
    }
}

/// <summary>The GitHub connection store and token source: Git Credential Manager first (nothing stored), the PAT encrypted and never returned.</summary>
public sealed class GitHubCredentialTests : IDisposable
{
    private const string FakePat = "github_pat_stand_in_1111111111111111111111";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-github-credential-tests", Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class Fill(string? token) : IGitCredentialFill
    {
        public int Calls { get; private set; }
        public Task<(string? Token, string? Problem)> FillAsync(CancellationToken ct) { Calls++; return Task.FromResult((token, token is null ? "none" : null)); }
    }

    [Fact]
    public void The_PAT_is_stored_encrypted_never_returned_kept_on_edit_and_removed_for_Git_Credential_Manager()
    {
        var store = new GitHubConnectionStore(_dir);
        var view = store.Save(new("https://github.com/octo-org/shop", null, null, GitHubCredentialSource.PersonalAccessToken, FakePat)).Connection!;

        view.Should().Match<GitHubConnectionView>(v => v.Owner == "octo-org" && v.DefaultRepository == "shop" && v.DefaultBranch == "main" && v.PatStored);
        File.ReadAllText(Path.Combine(_dir, "connection.json")).Should().NotContain(FakePat);
        JsonSerializer.Serialize(view).Should().NotContain(FakePat);
        store.Pat().Should().Be(FakePat);

        store.Save(new("octo-org", "shop", "develop", GitHubCredentialSource.PersonalAccessToken, null)).Connection!.PatStored.Should().BeTrue("an empty field keeps the token");
        store.Pat().Should().Be(FakePat);

        store.Save(new("octo-org", "shop", null, GitHubCredentialSource.GitCredentialManager, null)).Connection!.PatStored.Should().BeFalse();
        store.Pat().Should().BeNull("nothing is kept unused");
    }

    [Theory]
    [InlineData("", "Enter the GitHub owner")]
    [InlineData("-bad", "Enter the GitHub owner")]
    [InlineData("octo-org", "Enter a fine-grained personal access token")]
    public void Invalid_input_is_refused_plainly(string owner, string expected)
    {
        var (connection, error) = new GitHubConnectionStore(_dir).Save(new(owner, null, null, GitHubCredentialSource.PersonalAccessToken, null));
        connection.Should().BeNull();
        error.Should().StartWith(expected);
    }

    [Fact]
    public async Task The_token_source_asks_Git_Credential_Manager_only_in_its_mode()
    {
        var store = new GitHubConnectionStore(_dir);
        var fill = new Fill("from-gcm");
        (await new GitHubTokenSource(store, fill).GetAsync(default)).Problem.Should().Be(GitHubSourceControlConnections.NoConnection);

        store.Save(new("octo-org", null, null, GitHubCredentialSource.PersonalAccessToken, FakePat));
        (await new GitHubTokenSource(store, fill).GetAsync(default)).Token.Should().Be(FakePat);
        fill.Calls.Should().Be(0, "the PAT mode never runs git credential fill");

        store.Save(new("octo-org", null, null, GitHubCredentialSource.GitCredentialManager, null));
        (await new GitHubTokenSource(store, fill).GetAsync(default)).Should().Match<(string? Token, GitHubCredentialSource Source, string? Problem)>(t =>
            t.Token == "from-gcm" && t.Source == GitHubCredentialSource.GitCredentialManager);
        fill.Calls.Should().Be(1);
    }

    [Fact]
    public void The_credential_helper_answer_is_read_from_the_password_line_only()
    {
        GitCredentialManagerFill.Parse("protocol=https\r\nhost=github.com\r\nusername=tester\r\npassword=gho_abc\r\n").Should().Be("gho_abc");
        GitCredentialManagerFill.Parse("protocol=https\nhost=github.com\n").Should().BeNull();
    }

    [Fact]
    public void The_code_provider_is_GitHub_only_with_a_saved_connection_and_other_defaults_stay()
    {
        var ado = new AzureDevOpsConnectionStore(_dir);
        var defaults = new SourceControlDefaultsStore(_dir);
        var gitHub = new GitHubConnectionStore(Path.Combine(_dir, "github"));
        var connections = new AzureDevOpsSourceControlConnections(ado, new AzureDevOpsTestPlanSettingsStore(_dir), defaults, null, gitHub);
        defaults.Save(new SourceControlDefaults { Project = "M2LB", Branch = "develop" });

        defaults.SetCodeProvider(SourceControlProvider.GitHub);
        connections.CodeProvider.Should().Be(SourceControlProvider.AzureDevOps, "no GitHub connection yet: never a half-configured switch");
        gitHub.Save(new("octo-org", "shop", null, GitHubCredentialSource.GitCredentialManager, null));
        connections.CodeProvider.Should().Be(SourceControlProvider.GitHub);
        connections.Status().Should().Match<SourceControlStatus>(s => s.CodeProvider == SourceControlProvider.GitHub && s.GitHub!.Owner == "octo-org");
        defaults.Get().Should().Match<SourceControlDefaults>(d => d.Project == "M2LB" && d.Branch == "develop", "changing the provider keeps the other defaults");

        defaults.Save(new SourceControlDefaults { Project = "Other" }).Saved!.CodeProvider.Should().Be(SourceControlProvider.GitHub, "the «Work items and code» card does not send it");
        defaults.Save(new SourceControlDefaults { CodeProvider = SourceControlProvider.AzureDevOps }).Saved!.CodeProvider.Should().BeNull();
    }

    [Fact]
    public void The_target_uses_the_request_then_the_connection_defaults()
    {
        var store = new GitHubConnectionStore(_dir);
        var connections = new GitHubSourceControlConnections(store, new FixedSourceControlConnections(null));
        connections.Target().Reason.Should().Be(GitHubSourceControlConnections.NoConnection);
        store.Save(new("octo-org", null, null, GitHubCredentialSource.GitCredentialManager, null));
        connections.Target().Reason.Should().Be(GitHubSourceControlConnections.NoRepository);
        connections.Target("shop").Should().Be(("octo-org", "shop", "main", (string?)null));
        connections.Target("other-org/api", "release/2").Should().Be(("other-org", "api", "release/2", (string?)null));
    }
}

/// <summary>Change Traceability with GitHub: #123, «Fixes #123», issue/PR links and AB#123, and unlinked commits shown as unlinked.</summary>
public sealed class GitHubTraceabilityLinkingTests
{
    private const string Repo = "octo-org/shop";

    [Fact]
    public void References_are_read_as_GitHub_and_Azure_Boards_write_them()
    {
        var refs = GitHubReferences.InText("Fixes #12, see #13 and AB#1234; also https://github.com/octo-org/shop/issues/14 and other/repo#99", Repo, inPullRequest: true);

        refs.Should().ContainEquivalentOf(new GitHubReference(false, 12, GitHubLinkReason.ClosingKeyword, GitHubLinkConfidence.Confirmed));
        refs.Should().ContainEquivalentOf(new GitHubReference(false, 13, GitHubLinkReason.IssueReference, GitHubLinkConfidence.Likely));
        refs.Should().ContainEquivalentOf(new GitHubReference(true, 1234, GitHubLinkReason.AzureBoardsReference, GitHubLinkConfidence.Likely));
        refs.Should().ContainEquivalentOf(new GitHubReference(false, 14, GitHubLinkReason.IssueReference, GitHubLinkConfidence.Likely));
        refs.Should().NotContain(r => r.Number == 99, "another repository's issue");
        refs.Should().NotContain(r => !r.WorkItem && r.Number == 1234, "AB#1234 is never GitHub issue #1234");
    }

    [Theory]
    [InlineData("closes #7")]
    [InlineData("Resolved: #7")]
    [InlineData("FIXED #7")]
    public void Closing_keywords_are_confirmed_only_in_a_pull_request(string text)
    {
        GitHubReferences.InText(text, Repo, inPullRequest: true).Single().Confidence.Should().Be(GitHubLinkConfidence.Confirmed);
        GitHubReferences.InText(text, Repo, inPullRequest: false).Single().Confidence.Should().Be(GitHubLinkConfidence.Likely);
    }

    [Fact]
    public void Branch_names_and_typed_requests_are_understood_and_OpenSpec_keys_are_not_issues()
    {
        GitHubReferences.InBranch("feature/123-login").Should().ContainSingle(r => !r.WorkItem && r.Number == 123 && r.Reason == GitHubLinkReason.BranchName);
        GitHubReferences.InBranch("users/kari/AB1234-fix").Should().ContainSingle(r => r.WorkItem && r.Number == 1234);
        GitHubReferences.InBranch("release/1.2").Should().BeEmpty();

        var (issues, items, unknown) = GitHubReferences.Requested("#12, 15 AB#1234 os:login osc:add-login");
        issues.Should().Equal(12, 15);
        items.Should().Equal(1234);
        unknown.Should().Equal("os:login", "osc:add-login");
    }

    [Fact]
    public void Commits_link_through_pull_requests_by_reference_or_not_at_all_and_unlinked_is_never_hidden()
    {
        var commits = new GitHubCommitFact[]
        {
            new("1111111", "Add login form", "Dev", null),
            new("2222222", "Fix typo for #12", "Dev", null),
            new("3333333", "Bump version", "Bot", null),
            new("4444444", "Merge pull request #5 from octo-org/feature/12-login", "Dev", null),
        };
        var prs = new GitHubPullRequestFact[]
        {
            new(5, "Login form", "Fixes #12\n\nAB#4321", "closed", true, "feature/12-login", "main", "https://github.com/octo-org/shop/pull/5", "4444444", ["1111111"]),
            new(6, "Chore", null, "closed", true, "chore/deps", "main", null, null, ["3333333-not-on-branch"]),
        };
        var issues = new Dictionary<int, GitHubIssueFact?> { [12] = new(12, "Login", "closed", "https://github.com/octo-org/shop/issues/12", false), [40] = null };

        var report = GitHubTraceabilityLinker.Link("octo-org", "shop", "main", commits, prs, issues, [12, 40], [4321, 9999], truncated: false);

        report.Commits.Select(c => (c.Sha, c.Link)).Should().Equal(
            ("1111111", GitHubCommitLink.PullRequest), ("2222222", GitHubCommitLink.ReferenceOnly), ("3333333", GitHubCommitLink.Unlinked), ("4444444", GitHubCommitLink.PullRequest));
        var issue12 = report.Items.Single(i => i.Kind == "Issue" && i.Number == 12);
        issue12.Confidence.Should().Be(GitHubLinkConfidence.Confirmed, "«Fixes #12» in pull request #5");
        issue12.PullRequests.Single().Number.Should().Be(5);
        issue12.CommitShas.Should().Contain(["2222222", "1111111"]);
        report.Items.Single(i => i.Kind == "AzureBoards" && i.Number == 4321).Confidence.Should().Be(GitHubLinkConfidence.Likely, "AB# in text is a reference, not a recorded link");
        report.Items.Single(i => i.Kind == "AzureBoards" && i.Number == 9999).Confidence.Should().Be(GitHubLinkConfidence.Missing);
        report.Items.Single(i => i.Number == 40).Confidence.Should().Be(GitHubLinkConfidence.Missing);
        report.Gaps.Should().Contain("#40 was not found in octo-org/shop.")
            .And.Contain(g => g.StartsWith("1 of 4 commit(s) on main are not linked"))
            .And.Contain("Pull request #6 was merged without naming an issue or work item.");
    }

    [Fact]
    public void Without_a_request_everything_the_pull_requests_and_commits_name_is_traced()
    {
        var report = GitHubTraceabilityLinker.Link("octo-org", "shop", "main",
            [new("aaaaaaa", "Work on AB#77", null, null)], [new(3, "Refs #8", null, "open", false, "x", "main", null, null, [])],
            new Dictionary<int, GitHubIssueFact?>(), [], [], truncated: true);

        report.Items.Select(i => (i.Kind, i.Number)).Should().Equal(("Issue", 8), ("AzureBoards", 77));
        report.Truncated.Should().BeTrue();
    }
}

/// <summary>GitHub Actions runs for Pipeline Review: result, duration and commit; an unfinished run has no result and no duration.</summary>
public sealed class GitHubActionsRunsMappingTests
{
    [Fact]
    public void Runs_map_to_workflow_branch_result_duration_and_commit()
    {
        var runs = JsonNode.Parse("""
            { "workflow_runs": [
              { "id": 2, "name": "CI", "path": ".github/workflows/ci.yml", "head_branch": "main", "event": "push", "status": "completed", "conclusion": "failure",
                "head_sha": "abcdef1234567890", "run_started_at": "2026-12-14T07:00:00Z", "updated_at": "2026-12-14T07:03:30Z", "html_url": "https://github.com/o/r/actions/runs/2", "run_number": 41 },
              { "id": 3, "name": "CI", "head_branch": "feature/x", "event": "pull_request", "status": "in_progress", "conclusion": null,
                "head_sha": "1234567abcdef", "run_started_at": "2026-12-14T08:00:00Z", "updated_at": "2026-12-14T08:01:00Z", "run_number": 42 },
              { "name": "no id" }
            ] }
            """)!["workflow_runs"]!.AsArray().OfType<JsonNode>();

        var mapped = GitHubActionsRuns.MapAll(runs);

        mapped.Should().HaveCount(2);
        mapped[0].Should().Match<GitHubWorkflowRunItem>(r => r.Id == 3 && r.Conclusion == null && r.DurationSeconds == null && r.Status == "in_progress");
        mapped[1].Should().Match<GitHubWorkflowRunItem>(r => r.Workflow == "CI" && r.Branch == "main" && r.Conclusion == "failure" && r.DurationSeconds == 210
            && r.ShortCommit == "abcdef1" && r.RunNumber == 41 && r.WorkflowPath == ".github/workflows/ci.yml");
    }

    [Fact]
    public void A_GitHub_snapshot_has_its_own_source_identity_and_type()
    {
        var at = new DateTimeOffset(2026, 12, 14, 7, 0, 0, TimeSpan.Zero);
        var gh = new DeliveryAzureDevOpsSource("octo-org", "octo-org", "shop", "main", new string('b', 40), at) { Provider = DeliveryAzureDevOpsSource.GitHubProvider };
        var ado = new DeliveryAzureDevOpsSource("bufdir", "M2LB", "shop", "main", new string('b', 40), at);

        var ghId = DeliverySourceIdentity.Of(DeliverySourceType.GitHub, "shop@bbbbbbb.zip", gh);
        ghId.Provenance.Should().Be("GitHub octo-org/shop @ main");
        ghId.Id.Should().StartWith("repo:github/").And.NotBe(DeliverySourceIdentity.Of(DeliverySourceType.AzureDevOps, "x", ado).Id);
        DeliveryReportingText.Source(DeliverySourceType.GitHub).Should().Be("GitHub");
        JsonSerializer.Deserialize<DeliveryAzureDevOpsSource>("""{"organization":"bufdir","project":"M2LB","repository":"r","branch":"main","commitId":"x","commitAt":"2026-12-14T07:00:00Z"}""",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!.IsGitHub.Should().BeFalse("rows stored before 2026-12-15 are Azure DevOps");
    }
}
