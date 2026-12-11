using BirkNext.LocalHttpsProxy;
using BirkNext.PerformanceTests;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-10 (audit «can Performance Test Review reuse AQR → Real calls»; user: «PTR should be somewhat similar to AQR > Real calls», «report as
/// in AQR», «Remember Performance review uses K6»): one percentile rule, one card per operation, saved real calls as k6 steps (shape only),
/// and the HTML report of a run.
/// </summary>
public sealed class PerformanceRealCallsReuseTests : BunitContext
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Observed_latency_is_nearest_rank_and_the_call_inspector_uses_the_same_rule()
    {
        var durations = new double[] { 100, 300, 200, 400, 500, 600, 700, 800, 900, 1000 };
        ObservedLatency.Of(durations).Should().Be((500.0, 1000.0, 10));
        ObservedLatency.Of([]).Should().BeNull();
        CallInspection.Percentile([.. durations.OrderBy(d => d)], 95).Should().Be(ObservedLatency.Percentile([.. durations.OrderBy(d => d)], 95));
        ObservedLatency.Text(120, 1500, 15).Should().Be("p50 120 ms · p95 1.5 s (n 15)");
    }

    [Fact]
    public void The_same_operation_in_two_contract_files_is_one_card_listing_the_other_file()
    {
        ScenarioOperation Declared(string file, ScenarioEvidence evidence) => new()
        {
            Key = $"openapi:{file}:GET /api/person/{{id}}", Origin = ScenarioOperationOrigin.OpenApi, Evidence = evidence, Method = "GET", Path = "/api/person/{id}",
            Name = "GET /api/person/{id}", ContractName = file, ContractFile = file,
            Observation = evidence == ScenarioEvidence.DeclaredAndObserved ? new(3, T0, true, 200, [], 1, 120, 300, 3) : null,
        };
        var merged = PerformanceScenarioEngine.MergeVariants([Declared("person-v1.json", ScenarioEvidence.DeclaredOnly), Declared("person.json", ScenarioEvidence.DeclaredAndObserved),
            new ScenarioOperation { Key = "openapi:person.json:GET /api/other", Origin = ScenarioOperationOrigin.OpenApi, Evidence = ScenarioEvidence.DeclaredOnly, Method = "GET", Path = "/api/other", Name = "GET /api/other", ContractName = "person.json" }]);

        merged.Should().HaveCount(2);
        var person = merged.Single(o => o.Path == "/api/person/{id}");
        person.ContractName.Should().Be("person.json", "the observed variant ranks first");
        person.AlsoDeclaredIn.Should().Equal("person-v1.json");
        person.VariantKeys.Should().HaveCount(2).And.Contain("openapi:person-v1.json:GET /api/person/{id}");
        person.Observation!.P95Ms.Should().Be(300);
    }

    private static SavedCall Saved(string method, string path, GraphQlOperationType gql = GraphQlOperationType.None, string? query = null, string? variables = null,
        string? body = null, string name = "Hent person") => new()
    {
        Id = "s1", ProfileId = "qa", Name = name, SavedAt = T0, Group = gql == GraphQlOperationType.None ? "REST" : "GraphQL", SubGroup = "Person",
        Call = new ObservedCall
        {
            Id = "c1", ObservedAt = T0, Method = method, Host = "api.qa.example", Path = path, StatusCode = 200, BearerSent = true,
            RequestHeaders = [new("Authorization", "Bearer secret-token"), new("Cookie", "session=abc")],
            QueryParameters = path.Contains('?') ? [new("fnr", "12345678901")] : [],
            GraphQlOperationType = gql, GraphQlQuery = query, GraphQlOperationName = gql == GraphQlOperationType.None ? null : "HentPerson",
            GraphQlVariables = variables is null ? null : new ObservedBody { Text = variables },
            RequestBody = body is null ? null : new ObservedBody { Text = body },
            Timing = new ObservedCallTiming { TotalMs = 240 },
        },
    };

    [Fact]
    public void A_saved_GET_becomes_a_k6_step_with_its_shape_only_never_a_header_or_value()
    {
        var conversion = SavedCallSteps.ToStep(Saved("GET", "/api/person/12345678901/barn?fnr=12345678901"));
        conversion.Refused.Should().BeNull();
        var step = conversion.Step!;
        step.Method.Should().Be("GET");
        step.RelativePath.Should().Be("/api/person/{id}/barn");
        step.QueryParameters.Should().ContainSingle().Which.Should().Be(new PerformanceNameValue("fnr", "{fnr}"));
        step.Headers.Should().BeEmpty("headers, cookies and the sign-in are never copied");
        step.Authentication.Should().Be(StepAuthenticationMode.Inherit, "the scenario's authentication (the Target Environment API credential)");
        step.Source!.OperationKey.Should().Be("saved-call:s1");
        conversion.Placeholders.Should().Equal("id", "fnr");
        System.Text.Json.JsonSerializer.Serialize(step).Should().NotContain("12345678901").And.NotContain("secret-token").And.NotContain("session=abc");
    }

    [Fact]
    public void A_saved_GraphQL_query_keeps_its_document_and_its_variables_become_placeholders()
    {
        var conversion = SavedCallSteps.ToStep(Saved("POST", "/graphql", GraphQlOperationType.Query, "query HentPerson($id: ID!) { person(id: $id) { navn } }", "{\"id\":\"12345678901\"}"));
        var step = conversion.Step!;
        step.GraphQlQuery.Should().Contain("person(id: $id)");
        step.GraphQlVariablesJson.Should().Be("{\"id\":\"{id}\"}");
        conversion.Placeholders.Should().Equal("id");
    }

    [Theory]
    [InlineData("PUT", GraphQlOperationType.None, "PUT changes data")]
    [InlineData("DELETE", GraphQlOperationType.None, "DELETE changes data")]
    [InlineData("POST", GraphQlOperationType.Mutation, "mutation changes data")]
    [InlineData("POST", GraphQlOperationType.None, "confirm it only reads")]
    public void Calls_that_may_change_data_are_refused_with_the_reason(string method, GraphQlOperationType gql, string reason)
    {
        var conversion = SavedCallSteps.ToStep(Saved(method, "/api/person", gql, gql == GraphQlOperationType.None ? null : "mutation X { x }"));
        conversion.Step.Should().BeNull();
        conversion.Refused.Should().Contain(reason);
    }

    [Fact]
    public void A_REST_POST_the_tester_confirms_as_a_read_keeps_only_its_field_names()
    {
        var step = SavedCallSteps.ToStep(Saved("POST", "/api/sok", body: "{\"navn\":\"Ola\",\"alder\":7}"), postConfirmedRead: true).Step!;
        step.PostIsSafeRead.Should().BeTrue();
        step.BodyTemplate.Should().Be("{\"navn\":\"{navn}\",\"alder\":\"{alder}\"}");
        step.BodyTemplate.Should().NotContain("Ola");
    }

    [Fact]
    public void The_saved_calls_source_groups_like_Real_calls_and_adds_a_call_as_a_k6_step()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var proxy = new Mock<ILocalHttpsProxyApiService>();
        proxy.Setup(p => p.SavedCallsAsync("qa")).ReturnsAsync([Saved("GET", "/api/person/1"), Saved("PUT", "/api/person/1", name: "Oppdater person") with { Id = "s2" }]);
        Services.AddSingleton(proxy.Object);
        (SavedCall Call, SavedCallSteps.Conversion Conversion)? added = null;
        var cut = Render<PerformanceSavedCallsSource>(p => p.Add(c => c.ProfileId, "qa").Add(c => c.OnAdd, a => added = a));

        cut.Find("[data-testid=psc-section]").GetAttribute("data-section").Should().Be("REST APIs");
        cut.Find("[data-testid=psc-group]").GetAttribute("data-name").Should().Be("Person");
        cut.Find("[data-testid=psc-call][data-id=s2] [data-testid=psc-refused]").TextContent.Should().Contain("PUT changes data");
        cut.Find("[data-testid=psc-add]").Click();
        added!.Value.Conversion.Step!.RelativePath.Should().Be("/api/person/{id}");

        cut.Find("[data-testid=psc-filter] [data-key=usable]").Click();
        cut.FindAll("[data-testid=psc-call]").Should().ContainSingle().Which.GetAttribute("data-id").Should().Be("s1");
        cut.Find("[data-testid=psc-group-toggle]").Click();
        cut.FindAll("[data-testid=psc-call]").Should().BeEmpty("the arrow closes the group");
    }

    [Fact]
    public void Calls_saved_under_another_Target_Environment_can_be_listed_and_added()
    {
        // 2026-12-11 (gap 4): AQR may have saved the calls under another environment than the definition's.
        JSInterop.Mode = JSRuntimeMode.Loose;
        var proxy = new Mock<ILocalHttpsProxyApiService>();
        proxy.Setup(p => p.SavedCallsAsync("qa")).ReturnsAsync([]);
        proxy.Setup(p => p.SavedCallsAsync("dev")).ReturnsAsync([Saved("GET", "/api/person/1")]);
        Services.AddSingleton(proxy.Object);
        var settings = new Mock<IFrontendAnalysisSettingsService>();
        settings.SetupGet(x => x.IsLoaded).Returns(true);
        settings.SetupGet(x => x.Settings).Returns(new BirkNext.Web.Models.FrontendAnalysisSettings
        {
            Profiles = [new() { Id = "dev", Name = "Development" }, new() { Id = "qa", Name = "QA" }],
        });
        Services.AddSingleton(settings.Object);
        var cut = Render<PerformanceSavedCallsSource>(p => p.Add(c => c.ProfileId, "qa"));

        cut.Find("[data-testid=psc-empty]").TextContent.Should().Contain("another environment can be chosen above");
        cut.FindAll("[data-testid=psc-from] option").Select(o => o.GetAttribute("value")).Should().Equal(["qa", "dev"], "this definition's environment first");
        cut.Find("[data-testid=psc-from]").Change("dev");
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=psc-call]").Should().ContainSingle());
        cut.Find("[data-testid=psc-from-note]").TextContent.Should().Contain("runs against this definition's environment");
        proxy.Verify(p => p.SavedCallsAsync("dev"), Times.Once);
    }

    [Fact]
    public void The_run_report_is_html_with_thresholds_steps_and_status_meanings_and_no_secret()
    {
        var run = new PerformanceTestRun
        {
            DefinitionVersion = 3, TargetOrigin = "https://api.qa.example", EnvironmentType = "QA", RuntimeId = "k6", RuntimeVersion = "0.52",
            StartedAt = T0, FinishedAt = T0.AddMinutes(2), State = PerformanceRunState.Completed, Verdict = PerformanceQualityVerdict.Fail,
            DefinitionSnapshot = new PerformanceTestDefinition { Name = "Person <søk>" },
            Metrics = new PerformanceMetrics
            {
                RequestCount = 1000, SuccessfulRequests = 990, FailedRequests = 10, ErrorRatePercent = 1, RequestsPerSecond = 8.3, DurationSeconds = 120,
                Latency = new PerformanceLatency { P50Ms = 120, P95Ms = 450, P99Ms = 900, MaxMs = 1200 },
                Steps = [new("hent-person", 1000, 1, 450, 900, 8.3)], StatusCodes = new() { ["200"] = 990, ["503"] = 10 },
            },
            ThresholdResults = [new PerformanceThresholdResult { Metric = PerformanceMetric.LatencyP95Ms, Expected = 400, Measured = 450, Outcome = BirkNext.Applicability.CheckOutcome.Fail, Explanation = "p95 above 400 ms" }],
            Limitations = ["One load generator on a developer PC"],
        };
        var html = PerformanceRunReport.Html(run, "M2LB");
        html.Should().StartWith("<!DOCTYPE html>").And.Contain("Person &lt;s").And.NotContain("<søk>").And.Contain("p95 above 400 ms").And.Contain("hent-person")
            .And.Contain("One load generator").And.Contain("k6 0.52").And.Contain(CallInspection.StatusMeaning(503)).And.Contain("class=\"fail\"");
        PerformanceRunReport.FileName(run).Should().Be("performance-test-review-2026-12-10-0902.html");
        html.Should().Contain("<svg role=\"img\" aria-label=\"p95 latency per step\"", "gap 10: a p95 bar per step");

        // Gap 10: the same run as JSON (metrics only; the definition contributes step names, never a header or body template).
        var secret = run with { DefinitionSnapshot = run.DefinitionSnapshot with { Scenario = new PerformanceScenario { Steps = [new HttpPerformanceStep { Name = "hent-person", RelativePath = "/api/person/B022-0059", BodyTemplate = "{\"pnr\":\"x\"}", Headers = [new("X-Trace", "abc")] }] } } };
        var json = PerformanceRunReport.Json(secret);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        doc.RootElement.GetProperty("run").GetProperty("verdict").GetString().Should().Be("Fail");
        doc.RootElement.GetProperty("metrics").GetProperty("requestCount").GetInt64().Should().Be(1000);
        doc.RootElement.GetProperty("definition").GetProperty("steps")[0].GetString().Should().Be("hent-person");
        json.Should().NotContain("B022-0059").And.NotContain("pnr").And.NotContain("X-Trace");
        PerformanceRunReport.FileName(run, "json").Should().EndWith(".json");
    }
}
