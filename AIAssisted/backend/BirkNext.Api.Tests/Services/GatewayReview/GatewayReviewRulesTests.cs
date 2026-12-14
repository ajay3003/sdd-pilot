using BirkNext.GatewayReview;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.GatewayReview;

/// <summary>
/// 2026-12-14: Gateway Review's pure rules (shared/GatewayReviewRules.cs): environments (production hidden), findings, changes since the previous
/// import, the check plan, expected statuses, latency, «frontend uses only the gateway», run safety (never production), case verdicts and the
/// story closure hook.
/// </summary>
public sealed class GatewayReviewRulesTests
{
    private static GatewayEvidence Ev(int line) => new("src/Proxy/appsettings.json", line, "fact");

    private static GatewayRoute Route(string id, string? path, string? policy = "orders", string env = "QA", string? address = "https://svc.example.test/",
        GatewayHealthCheck? health = null, string? timeout = "00:00:30", int? order = null, IReadOnlyList<string>? methods = null) => new()
    {
        RouteId = id, Environment = env, Path = path, AuthorizationPolicy = policy, ClusterId = "c-" + id, Timeout = timeout, Order = order,
        Methods = methods ?? [], Health = health ?? new GatewayHealthCheck(true, false, "/health", null, null),
        Destinations = address is null ? [] : [new GatewayDestination("d1", address, Ev(20))], Evidence = [Ev(10)],
    };

    // ── Environments ──

    [Theory]
    [InlineData("Production", GatewayEnvironmentKind.Production)]
    [InlineData("prod", GatewayEnvironmentKind.Production)]
    [InlineData("Qa", GatewayEnvironmentKind.QA)]
    [InlineData("TT02", GatewayEnvironmentKind.Test)]
    [InlineData("Development", GatewayEnvironmentKind.Dev)]
    [InlineData("Local", GatewayEnvironmentKind.Local)]
    [InlineData("Staging", GatewayEnvironmentKind.Unknown)]
    public void Environments_are_classified_and_only_test_environments_are_visible(string name, GatewayEnvironmentKind kind)
    {
        GatewayEnvironments.Classify(name).Should().Be(kind);
        GatewayEnvironments.Visible(name).Should().Be(kind is not (GatewayEnvironmentKind.Production or GatewayEnvironmentKind.Unknown), "production and unknown are never shown");
    }

    [Fact]
    public void A_target_environment_finds_its_route_environment()
    {
        GatewayEnvironments.Match(["Development", "Qa"], "QA").Should().Be("Qa");
        GatewayEnvironments.Match(["Development", "Qa"], "M2LB TT02").Should().BeNull();
    }

    // ── Findings ──

    [Fact]
    public void Findings_flag_what_is_worth_a_look()
    {
        var routes = new List<GatewayRoute>
        {
            Route("open", "/api/open/{**rest}", policy: null),
            Route("plain", "/api/plain/{**rest}", address: "http://plain.internal.example.test/"),
            Route("all", "/{**catch-all}", order: 100),
            Route("slow", "/api/slow", timeout: null, health: new GatewayHealthCheck(false, false, null, null, null)),
            Route("broad", "/api/orders/{**rest}", order: 0),
            Route("narrow", "/api/orders/graphql", order: 1),
        };
        var code = new GatewayCodeFacts
        {
            CorrelationHeader = "X-Correlation-ID", CorsPolicies = [new GatewayCorsPolicy("open", true, true, [], Ev(5))],
        };
        var findings = GatewayFindingRules.For(routes, code);
        Rules(findings, "open").Should().Contain(GatewayFindingRules.NoPolicy);
        findings.Single(f => f.RouteId == "open" && f.Rule == GatewayFindingRules.NoPolicy).Severity.Should().Be(GatewayFindingSeverity.Attention);
        Rules(findings, "plain").Should().Contain(GatewayFindingRules.HttpDestination);
        Rules(findings, "all").Should().Contain(GatewayFindingRules.CatchAll);
        Rules(findings, "slow").Should().Contain([GatewayFindingRules.NoTimeout, GatewayFindingRules.NoHealthCheck]);
        Rules(findings, "narrow").Should().Contain(GatewayFindingRules.Shadowed);
        findings.Should().Contain(f => f.Rule == GatewayFindingRules.CorsAnyWithCredentials && f.Severity == GatewayFindingSeverity.Attention);
        findings.Should().Contain(f => f.Rule == GatewayFindingRules.CorrelationNotForwarded && f.Severity == GatewayFindingSeverity.Attention);
        findings.Where(f => f.RouteId is not null).Should().OnlyContain(f => f.Evidence.Count > 0, "every route finding points at its file and line");
    }

    [Fact]
    public void A_fallback_policy_and_a_default_timeout_soften_the_findings_and_local_http_is_fine()
    {
        var routes = new List<GatewayRoute> { Route("r", "/api/r", policy: null, timeout: null), Route("l", "/api/l", env: "Local", address: "http://localhost:5001/") };
        var findings = GatewayFindingRules.For(routes, new GatewayCodeFacts { FallbackRequiresSignIn = true, DefaultTimeout = "30", CorrelationForwarded = true, CorrelationHeader = "X-Correlation-ID" });
        findings.Single(f => f.RouteId == "r" && f.Rule == GatewayFindingRules.NoPolicy).Severity.Should().Be(GatewayFindingSeverity.Info);
        findings.Should().NotContain(f => f.Rule == GatewayFindingRules.NoTimeout);
        findings.Should().NotContain(f => f.Rule == GatewayFindingRules.HttpDestination);
        findings.Should().NotContain(f => f.Rule == GatewayFindingRules.CorrelationNotForwarded);
    }

    private static IEnumerable<string> Rules(IEnumerable<GatewayFinding> findings, string route) => findings.Where(f => f.RouteId == route).Select(f => f.Rule);

    // ── Changes ──

    [Fact]
    public void Changes_since_the_previous_import_mark_a_looser_policy_and_new_open_routes()
    {
        var before = new List<GatewayRoute> { Route("a", "/api/a"), Route("b", "/api/b"), Route("gone", "/api/gone") };
        var after = new List<GatewayRoute> { Route("a", "/api/a", policy: "anonymous"), Route("b", "/api/b", address: "https://other.example.test/"), Route("new", "/api/new", policy: null) };
        var changes = GatewayChanges.Compare(before, after);
        changes.Should().Contain(c => c.Kind == GatewayChangeKind.PolicyChanged && c.RouteId == "a" && c.Attention && c.Text.Contains("looser"));
        changes.Should().Contain(c => c.Kind == GatewayChangeKind.DestinationChanged && c.RouteId == "b");
        changes.Should().Contain(c => c.Kind == GatewayChangeKind.Added && c.RouteId == "new" && c.Attention);
        changes.Should().Contain(c => c.Kind == GatewayChangeKind.Removed && c.RouteId == "gone");
        changes.First().Attention.Should().BeTrue("attention first");
        GatewayChanges.Compare(before, before).Should().BeEmpty();
        GatewayChanges.Compare([Route("a", "/api/a", policy: "anonymous")], [Route("a", "/api/a")]).Single().Attention.Should().BeFalse("stricter is not attention");
    }

    // ── Check plan ──

    [Fact]
    public void The_check_plan_is_safe_GET_only_and_robustness_only_locally()
    {
        var routes = new List<GatewayRoute>
        {
            Route("orders", "/api/orders/{**rest}") with { AreaRole = "Reader", AreaSignIn = "ClientCredentials" },
            Route("health", "/health", policy: "anonymous"),
            Route("write", "/api/write", methods: ["POST"]),
        };
        var code = new GatewayCodeFacts { CorrelationHeader = "X-Correlation-ID", SecurityHeaders = ["X-Content-Type-Options"] };
        var qa = GatewayCheckPlanner.For(routes, code, local: false);
        qa.Should().OnlyContain(c => GatewayCheckPlanner.SafeMethod(c.Method));
        qa.Should().NotContain(c => c.RouteId == "write", "a POST-only route is never called");
        qa.Should().NotContain(c => c.Kind == GatewayCheckKind.Robustness, "robustness is never run against QA");
        qa.Select(c => c.Kind).Should().Contain([GatewayCheckKind.Anonymous, GatewayCheckKind.SignedIn, GatewayCheckKind.AccessControl, GatewayCheckKind.Correlation,
            GatewayCheckKind.Latency, GatewayCheckKind.UnknownPath, GatewayCheckKind.SecurityHeaders]);
        qa.Single(c => c.Id == "orders:anonymous").Path.Should().Be("/api/orders", "the literal prefix of the route is probed");
        qa.Single(c => c.Id == "health:anonymous").Expect.Should().StartWith("2xx");
        qa.Should().NotContain(c => c.RouteId == "health" && c.Kind == GatewayCheckKind.SignedIn);
        qa.Single(c => c.Kind == GatewayCheckKind.UnknownPath).Path.Should().Be(GatewayCheckPlanner.UnknownPathProbe);

        GatewayCheckPlanner.For(routes, code, local: true).Should().Contain(c => c.Kind == GatewayCheckKind.Robustness);
        GatewayCheckPlanner.For(routes, code, local: false, signInAvailable: false).Should().NotContain(c => c.SignIn == "area");
    }

    // ── Expected statuses ──

    [Theory]
    [InlineData(GatewayCheckKind.Anonymous, false, 401, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.Anonymous, false, 403, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.Anonymous, false, 200, GatewayCheckOutcome.Failed)]
    [InlineData(GatewayCheckKind.Anonymous, true, 200, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.Anonymous, true, 302, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.Anonymous, true, 401, GatewayCheckOutcome.Failed)]
    [InlineData(GatewayCheckKind.SignedIn, false, 200, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.SignedIn, false, 401, GatewayCheckOutcome.Failed)]
    [InlineData(GatewayCheckKind.SignedIn, false, 502, GatewayCheckOutcome.Failed)]
    [InlineData(GatewayCheckKind.SignedIn, false, 403, GatewayCheckOutcome.Warning)]
    [InlineData(GatewayCheckKind.AccessControl, false, 403, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.AccessControl, false, 200, GatewayCheckOutcome.Failed)]
    [InlineData(GatewayCheckKind.UnknownPath, false, 404, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.UnknownPath, false, 200, GatewayCheckOutcome.Failed)]
    [InlineData(GatewayCheckKind.Robustness, false, 502, GatewayCheckOutcome.Passed)]
    [InlineData(GatewayCheckKind.Robustness, false, 200, GatewayCheckOutcome.NotRun)]
    public void Expected_status_rules(GatewayCheckKind kind, bool anonymousRoute, int status, GatewayCheckOutcome outcome) =>
        GatewayExpectations.Judge(kind, anonymousRoute, status, 50).Outcome.Should().Be(outcome);

    [Fact]
    public void A_hang_fails_robustness_and_a_slow_502_warns()
    {
        GatewayExpectations.Judge(GatewayCheckKind.Robustness, false, null, 15_000, "no answer within 15 s").Outcome.Should().Be(GatewayCheckOutcome.Failed);
        GatewayExpectations.Judge(GatewayCheckKind.Robustness, false, 504, 12_000).Outcome.Should().Be(GatewayCheckOutcome.Warning);
        GatewayExpectations.Judge(GatewayCheckKind.UnknownPath, false, 200, 10, catchAll: true).Outcome.Should().Be(GatewayCheckOutcome.Passed, "a catch-all answers unknown paths by design");
    }

    [Fact]
    public void Correlation_and_security_headers()
    {
        GatewayExpectations.Correlation("X-Correlation-ID", "abc", "abc", false).Outcome.Should().Be(GatewayCheckOutcome.Passed);
        GatewayExpectations.Correlation("X-Correlation-ID", "abc", "gw-1", false).Outcome.Should().Be(GatewayCheckOutcome.Warning);
        GatewayExpectations.Correlation("X-Correlation-ID", "abc", "gw-1", false, replacesCaller: true).Outcome.Should().Be(GatewayCheckOutcome.Passed);
        GatewayExpectations.Correlation("X-Correlation-ID", "abc", null, forwardedOnly: true).Outcome.Should().Be(GatewayCheckOutcome.Warning);
        GatewayExpectations.Correlation("X-Correlation-ID", "abc", null, forwardedOnly: false).Outcome.Should().Be(GatewayCheckOutcome.Failed);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["x-content-type-options"] = "nosniff" };
        GatewayExpectations.SecurityHeaders(["X-Content-Type-Options"], headers).Outcome.Should().Be(GatewayCheckOutcome.Passed);
        GatewayExpectations.SecurityHeaders(["X-Content-Type-Options", "Strict-Transport-Security"], headers).Summary.Should().Contain("Strict-Transport-Security");
    }

    [Fact]
    public void Latency_is_judged_only_against_the_testers_threshold()
    {
        double[] ms = [10, 20, 30, 40, 200];
        var none = GatewayExpectations.Latency(ms, null);
        none.Outcome.Should().Be(GatewayCheckOutcome.NotRun, "no default threshold is invented");
        none.P50.Should().Be(30);
        none.P95.Should().BeGreaterThan(40);
        GatewayExpectations.Latency(ms, 1000).Outcome.Should().Be(GatewayCheckOutcome.Passed);
        GatewayExpectations.Latency(ms, 50).Outcome.Should().Be(GatewayCheckOutcome.Failed);
        GatewayExpectations.Latency([], 50).Outcome.Should().Be(GatewayCheckOutcome.NotRun);
    }

    // ── Frontend hosts ──

    [Fact]
    public void Frontend_uses_only_the_gateway()
    {
        var through = GatewayFrontendHosts.Analyze(["https://gw.example.test/api/orders/1", "https://app.example.test/_framework/x.js"], "gw.example.test", "app.example.test", [], null);
        through.Verdict.Should().Be(GatewayFrontendVerdict.Passed);

        var direct = GatewayFrontendHosts.Analyze(["https://gw.example.test/api/orders/1", "https://orders.example.test/api/orders/2"], "gw.example.test", "app.example.test", ["orders.example.test"], null);
        direct.Verdict.Should().Be(GatewayFrontendVerdict.Attention);
        direct.Hosts.Should().Contain(h => h.Host == "orders.example.test" && h.Role == GatewayHostRole.Backend);

        GatewayFrontendHosts.Analyze(null, "gw.example.test", null, [], null).Verdict.Should().Be(GatewayFrontendVerdict.NotChecked, "no capture: not checked, never passed");
        GatewayFrontendHosts.Analyze(["https://cdn.other.test/lib.js"], "gw.example.test", null, [], null).Verdict.Should().Be(GatewayFrontendVerdict.NotChecked);
    }

    // ── Run safety ──

    [Theory]
    [InlineData("", "QA", "QA", "https://gw.qa.example.test", true)]
    [InlineData("p", "Prod", "Production", "https://gw.example.test", true)]
    [InlineData("p", "QA", "RC", "https://gw.qa.example.test", true)]
    [InlineData("p", "Production copy", "QA", "https://gw.qa.example.test", true)]
    [InlineData("p", "QA", "QA", "https://gw-prod.example.test", true)]
    [InlineData("p", "QA", "QA", "http://gw.qa.example.test", true)]
    [InlineData("p", "QA", "QA", "https://gw.qa.example.test", false)]
    [InlineData("p", "Local stand-in", "Local", "http://127.0.0.1:5199", false)]
    [InlineData("p", "Dev", "Development", "http://127.0.0.1:5199", true)]
    public void Runs_fail_closed_and_never_reach_production(string id, string name, string type, string url, bool refused) =>
        (GatewayRunSafety.Refusal(id, name, type, url) is not null).Should().Be(refused);

    // ── Testplan verdicts ──

    private static GatewayCheckRun Run(params (GatewayCheckKind Kind, GatewayCheckOutcome Outcome)[] results) =>
        new("run-1", "qa", "QA", "https://gw.qa.example.test", "Qa", DateTimeOffset.UtcNow, null,
            [.. results.Select((r, i) => new GatewayCheckResult(new GatewayCheck($"c{i}", r.Kind, "orders", "GET", "/api/orders", "none", ""), r.Outcome, $"s{i}", []))], "Shop Proxy (YARP)", null);

    [Fact]
    public void A_case_passes_when_every_named_check_passed_and_fails_when_one_failed()
    {
        var names = GatewayCaseChecks.Parse("anonym; ukjent sti");
        names.Select(n => n.Kind).Should().Equal(GatewayCheckKind.Anonymous, GatewayCheckKind.UnknownPath);
        GatewayCaseChecks.Judge(names, Run((GatewayCheckKind.Anonymous, GatewayCheckOutcome.Passed), (GatewayCheckKind.UnknownPath, GatewayCheckOutcome.Passed))).Kind.Should().Be(ReviewCaseVerdictKind.Passed);
        GatewayCaseChecks.Judge(names, Run((GatewayCheckKind.Anonymous, GatewayCheckOutcome.Failed), (GatewayCheckKind.UnknownPath, GatewayCheckOutcome.Passed))).Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        GatewayCaseChecks.Judge(names, Run((GatewayCheckKind.Anonymous, GatewayCheckOutcome.Passed))).Kind.Should().Be(ReviewCaseVerdictKind.PartlyChecked);
        GatewayCaseChecks.Judge(names, Run((GatewayCheckKind.Latency, GatewayCheckOutcome.Passed))).Kind.Should().Be(ReviewCaseVerdictKind.NotChecked);
        GatewayCaseChecks.Parse("nonsense").Should().BeEmpty();
    }

    [Fact]
    public void The_smoke_plan_has_the_critical_and_high_cases_in_Norwegian()
    {
        var cases = GatewaySmokePlan.Cases("Shop Proxy");
        cases.Where(c => c.Priority == "Kritisk").Select(c => c.Checks).Should().BeEquivalentTo(["anonymous", "access-control", "routing", "unknown-path"]);
        cases.Where(c => c.Priority == "Høy").Select(c => c.Checks).Should().Contain(["latency", "robustness", "correlation"]);
        cases.Single(c => c.Checks == "robustness").Execution.Should().Be(TestExecutionMethod.Manual, "robustness in QA is manual");
        cases.Should().OnlyContain(c => GatewayCaseChecks.Parse(c.Checks).Count == 1, "every case names a known check");
        GatewayNames.SmokePlanName(GatewayKind.Yarp).Should().Be("Proxy røyktest");
        GatewayNames.SmokePlanName(GatewayKind.AzureApiManagement).Should().Be("Gateway røyktest");
    }

    // ── Story closure hook ──

    [Fact]
    public void A_story_that_changes_the_proxy_or_a_package_it_uses_is_told_to_run_the_smoke_test()
    {
        var facts = new GatewayContractFacts("Shop Proxy (YARP)", GatewayKind.Yarp, ["src/Shop.Proxy"], ["Shop.Common", "Yarp.ReverseProxy"], "Proxy røyktest",
            new GatewayLatestCheck("run-1", "QA", new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero), 9, 1, 0, 0));
        var byPath = GatewayStoryImpact.For(facts, ["src/Shop.Proxy/Program.cs"], null);
        byPath.TouchesGateway.Should().BeTrue();
        byPath.Recommendation.Should().StartWith("Run Proxy røyktest in QA").And.Contain("Latest check: Failed in QA");
        GatewayStoryImpact.For(facts, null, ["shop.common"]).Reasons.Should().ContainSingle(r => r.Contains("shop.common"));
        GatewayStoryImpact.For(facts, ["src/Shop.Api/Program.cs"], ["Other"]).TouchesGateway.Should().BeFalse();
        GatewayStoryImpact.For(null, ["src/Shop.Proxy/Program.cs"], null).TouchesGateway.Should().BeFalse();
    }
}
