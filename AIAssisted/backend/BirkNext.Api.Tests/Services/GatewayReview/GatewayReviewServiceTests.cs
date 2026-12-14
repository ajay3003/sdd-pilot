using System.Net;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.GatewayReview;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.ExecutionEvidence;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.GatewayReview;

/// <summary>
/// 2026-12-14: Gateway Review against a stand-in gateway (an in-memory handler, never a real environment): 401 without sign-in, 200 with the API
/// key, 404 on an unknown path, its own correlation id back, and one route whose backend is down (502). Production is refused before any call,
/// the API key never appears in the evidence, runs are kept for the testplans and the story closure hook, and the Routes view follows the snapshot.
/// </summary>
public sealed class GatewayReviewServiceTests : IDisposable
{
    private const string Env = "local-standin", Key = "stand-in-key";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "birknext-gateway-tests", Guid.NewGuid().ToString("N"));
    private readonly StandIn _gateway = new();

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    /// <summary>The stand-in gateway: what a YARP proxy in front of two services answers.</summary>
    private sealed class StandIn : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls;
        public readonly List<HttpRequestMessage> Seen = [];
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            lock (Seen) Seen.Add(request);
            var path = request.RequestUri!.AbsolutePath;
            var signedIn = request.Headers.TryGetValues("X-Api-Key", out var keys) && keys.Contains(Key);
            var status = path switch
            {
                GatewayCheckPlanner.UnknownPathProbe => HttpStatusCode.NotFound,
                "/health" => HttpStatusCode.OK,
                _ when !signedIn => HttpStatusCode.Unauthorized,
                _ when path.StartsWith("/api/people", StringComparison.Ordinal) => HttpStatusCode.BadGateway,
                _ => HttpStatusCode.OK,
            };
            var response = new HttpResponseMessage(status) { Content = new StringContent(status == HttpStatusCode.OK ? "{\"ok\":true}" : "", System.Text.Encoding.UTF8, "application/json") };
            response.Headers.TryAddWithoutValidation("X-Content-Type-Options", "nosniff");
            response.Headers.TryAddWithoutValidation("X-Correlation-ID", "gw-trace-1");
            return Task.FromResult(response);
        }
    }

    private sealed class Sources(params IqrSourceSnapshot[] snapshots) : IReviewSourceEvidenceProvider
    {
        public bool SourceAnalysisEnabled => true;
        public Task<IReadOnlyList<IqrSourceSnapshot>> ListAsync(string environmentId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<IqrSourceSnapshot>>([.. snapshots.OrderByDescending(s => s.AnalyzedAt)]);
        public Task<IqrSourceSnapshot?> ResolveAsync(string environmentId, Guid snapshotId, CancellationToken ct = default) =>
            Task.FromResult(snapshots.FirstOrDefault(s => s.Id == snapshotId));
    }

    private static IqrSourceSnapshot Snapshot(GatewaySourceEvidence? evidence, DateTimeOffset at, string archive = "shop.zip") => new()
    {
        Id = Guid.NewGuid(), Archive = new SourceArchive(archive, "sha", 3), AnalyzedAt = at, GatewayEvidence = evidence,
    };

    private static GatewaySourceEvidence Proxy() => GatewaySourceAnalyzerTests.Analyze(
        ("src/Shop.Proxy/appsettings.json", GatewaySourceAnalyzerTests.Base), ("src/Shop.Proxy/appsettings.Qa.json", GatewaySourceAnalyzerTests.Qa),
        ("src/Shop.Proxy/appsettings.Production.json", GatewaySourceAnalyzerTests.Production));

    private GatewayReviewService Service(bool withKey = true, params IqrSourceSnapshot[] snapshots)
    {
        var store = new ApiServiceCredentialStore(Path.Combine(_dir, "credentials"));
        if (withKey)
            store.Save(new ApiServiceCredentialSave { EnvironmentId = Env, Kind = ExecutionAuthenticationKind.ApiKey, HeaderName = "X-Api-Key", Secret = Key }, DateTimeOffset.UtcNow)
                .Error.Should().BeNull();
        var resolver = new ExecutionCredentialResolver(null, store, _gateway);
        return new GatewayReviewService(new Sources(snapshots.Length > 0 ? snapshots : [Snapshot(Proxy(), DateTimeOffset.UtcNow)]), new GatewayCheckRunStore(Path.Combine(_dir, "runs")),
            _gateway, null, new BirkNext.Api.Services.SignIn.RuntimeSignInEngine(resolver, store));
    }

    private static GatewayCheckRunRequest Local(int? p95 = null) => new(Env, "Local stand-in", "Local", "http://127.0.0.1:5199", null, "Qa", p95, 3, null);

    private static GatewayCheckResult Result(GatewayCheckRun run, string id) => run.Results.Single(r => r.Check.Id == id);

    [Fact]
    public async Task Checks_against_the_stand_in_give_the_expected_outcomes()
    {
        var (run, refusal) = await Service().RunAsync(Local());
        refusal.Should().BeNull();
        run!.RouteEnvironment.Should().Be("Qa");
        Result(run, "orders:anonymous").Outcome.Should().Be(GatewayCheckOutcome.Passed, "401 without sign-in");
        Result(run, "orders:signed-in").Outcome.Should().Be(GatewayCheckOutcome.Passed, "200 with the API key");
        Result(run, "people:signed-in").Outcome.Should().Be(GatewayCheckOutcome.Failed, "the backend is down: 502");
        Result(run, "people:robustness").Outcome.Should().Be(GatewayCheckOutcome.Passed, "502 fast, no hang");
        Result(run, "health:anonymous").Outcome.Should().Be(GatewayCheckOutcome.Passed, "the anonymous route answers");
        Result(run, "gateway:unknown-path").Outcome.Should().Be(GatewayCheckOutcome.Passed);
        Result(run, "gateway:security-headers").Outcome.Should().Be(GatewayCheckOutcome.Passed);
        Result(run, "orders:correlation").Outcome.Should().Be(GatewayCheckOutcome.Passed, "the source says the gateway replaces the caller's id, and it did");
        var latency = Result(run, "orders:latency");
        latency.Outcome.Should().Be(GatewayCheckOutcome.NotRun, "no threshold set");
        latency.Calls.Should().HaveCount(3);
        latency.P50.Should().NotBeNull();
        _gateway.Seen.Should().OnlyContain(r => r.Method == HttpMethod.Get, "only safe GET calls");
        _gateway.Seen.Should().OnlyContain(r => r.RequestUri!.Host == "127.0.0.1");
    }

    [Fact]
    public async Task The_api_key_is_never_kept_in_the_evidence()
    {
        var (run, _) = await Service().RunAsync(Local());
        var signed = Result(run!, "orders:signed-in").Calls.Single();
        signed.RequestHeaders["X-Api-Key"].Should().StartWith("(").And.Contain("applied by BirkNext");
        run!.Results.SelectMany(r => r.Calls).SelectMany(c => c.RequestHeaders.Values).Should().NotContain(v => v.Contains(Key));
    }

    [Fact]
    public async Task A_threshold_judges_latency()
    {
        var (run, _) = await Service().RunAsync(Local(p95: 60_000));
        Result(run!, "orders:latency").Outcome.Should().Be(GatewayCheckOutcome.Passed);
    }

    [Fact]
    public async Task Without_sign_in_the_signed_in_checks_are_not_sent_and_say_why()
    {
        var (run, _) = await Service(withKey: false).RunAsync(Local());
        var signedIn = Result(run!, "orders:signed-in");
        signedIn.Outcome.Should().Be(GatewayCheckOutcome.NotRun);
        signedIn.Summary.Should().Contain("no sign-in is set up");
        signedIn.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Production", "Prod", "https://gw.example.test")]
    [InlineData("QA", "QA", "http://gw.qa.example.test")]
    [InlineData("Custom", "Staging", "https://gw.staging.example.test")]
    [InlineData("QA", "QA", "https://gw-prod.example.test")]
    public async Task Production_unknown_or_plain_http_is_refused_before_any_call(string type, string name, string url)
    {
        var (run, refusal) = await Service().RunAsync(new GatewayCheckRunRequest(Env, name, type, url, null, null, null, null, null));
        run.Should().BeNull();
        refusal.Should().NotBeNullOrWhiteSpace();
        _gateway.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Runs_are_kept_and_the_contract_facts_carry_the_latest_check()
    {
        var service = Service();
        var (run, _) = await service.RunAsync(Local());
        service.Run(run!.RunId).Should().NotBeNull();
        service.Latest(Env)!.RunId.Should().Be(run.RunId);
        new GatewayCheckRunStore(Path.Combine(_dir, "runs")).Latest(Env)!.RunId.Should().Be(run.RunId, "kept on disk for «Record in testplans» after a restart");

        var facts = await service.ContractFactsAsync(null);
        facts!.GatewayName.Should().Be("Shop Proxy (YARP)");
        facts.SmokePlanName.Should().Be("Proxy røyktest");
        facts.Paths.Should().Contain("src/Shop.Proxy");
        facts.Packages.Should().Contain("Shop.Common");
        facts.LatestCheck!.RunId.Should().Be(run.RunId);
        facts.LatestCheck.Failed.Should().BeGreaterThan(0, "the people backend is down");
        GatewayStoryImpact.For(facts, null, ["Shop.Common"]).Recommendation.Should().Contain("Proxy røyktest");
    }

    [Fact]
    public async Task The_review_hides_production_enriches_API_areas_and_compares_with_the_previous_import()
    {
        var older = Proxy();
        var previous = Snapshot(older with { Routes = [.. older.Routes.Select(r => r.RouteId == "people" ? r with { AuthorizationPolicy = "people-strict" } : r)] }, DateTimeOffset.UtcNow.AddDays(-1));
        var current = Snapshot(Proxy(), DateTimeOffset.UtcNow);
        var areas = new ApiAreaDefinition[] { new() { Area = "/api/orders", Name = "Orders API", Service = "OrderService", SignIn = ApiAreaSignIn.Person } };

        var review = GatewayReviewBuilder.Build(current, GatewayReviewBuilder.Previous([current, previous], current), areas);
        review.State.Should().Be(GatewayReviewStates.Reviewed);
        review.Environments.Should().Equal("Qa");
        review.HiddenEnvironments.Should().Be(1);
        review.Routes.Single(r => r.RouteId == "orders").ApiAreaName.Should().Be("Orders API");
        review.Routes.Single(r => r.RouteId == "orders").Service.Should().Be("OrderService");
        review.PreviousSnapshotId.Should().Be(previous.Id);
        review.Changes.Should().ContainSingle(c => c.Kind == GatewayChangeKind.PolicyChanged && c.RouteId == "people");
        review.Findings.Should().Contain(f => f.Rule == GatewayFindingRules.HttpDestination && f.RouteId == "people");
    }

    [Fact]
    public void An_old_snapshot_or_one_without_a_gateway_says_so()
    {
        GatewayReviewBuilder.Build(Snapshot(null, DateTimeOffset.UtcNow), null, []).State.Should().Be(GatewayReviewStates.NoSource);
        var none = GatewayReviewBuilder.Build(Snapshot(new GatewaySourceEvidence(1, null, [], [], [], 0, new GatewayCodeFacts(), []), DateTimeOffset.UtcNow), null, []);
        none.State.Should().Be(GatewayReviewStates.NoGateway);
        none.StateReason.Should().Contain("No reverse proxy");
        var apim = new GatewayDetection(GatewayKind.AzureApiManagement, "gw", false, "infra", [], "Detected, not reviewed: Azure API Management");
        GatewayReviewBuilder.Build(Snapshot(new GatewaySourceEvidence(1, null, [apim], [], [], 0, new GatewayCodeFacts(), []), DateTimeOffset.UtcNow), null, [])
            .State.Should().Be(GatewayReviewStates.NotReviewed);
    }
}
