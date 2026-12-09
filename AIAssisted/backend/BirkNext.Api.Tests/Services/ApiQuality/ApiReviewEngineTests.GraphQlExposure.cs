using System.Net;
using System.Text;
using BirkNext.ApiReview;
using BirkNext.LocalHttpsProxy;
using BirkNext.RuntimeSecurity;

namespace BirkNext.Api.Tests.Services.ApiQuality;

/// <summary>2026-12-09 (US 52854): Nitro and schema download (SDL) checked against a running GraphQL service, and introspection under «Local only».
/// A refusal for lack of access (401/403) is never a pass; nothing runs without an expectation recorded in the run (older clients).</summary>
public sealed partial class ApiReviewEngineTests
{
    private static HttpResponseMessage Text(HttpStatusCode status, string body, string contentType) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, contentType) };

    private static ApiReviewRunRequest LocalOnly(ApiReviewRunRequest request, GraphQlDeveloperToolsExpectation expectation = GraphQlDeveloperToolsExpectation.LocalOnly, string environmentType = "Development") =>
        request with
        {
            Environment = request.Environment with { EnvironmentType = environmentType },
            Policy = request.Policy with { RuntimeSecurity = new ApiRuntimeSecurityPolicy { GraphQlDeveloperTools = expectation } },
        };

    private static Fixture OpenGraphQl() => new()
    {
        Respond = (req, body) => req.Method == HttpMethod.Get
            ? req.RequestUri!.Query.Contains("sdl") ? Text(HttpStatusCode.OK, "schema { query: Query }\ntype Query { person(id: ID!): Person }", "text/plain")
              : req.RequestUri.AbsolutePath.EndsWith("/schema.graphql") ? Json(HttpStatusCode.NotFound, "{\"title\":\"Not Found\"}", "application/problem+json")
              : Text(HttpStatusCode.OK, "<!DOCTYPE html><html><head><title>Nitro</title></head><body><div id=\"root\"></div></body></html>", "text/html")
            : body?.Contains("__schema") == true ? Json(HttpStatusCode.OK, "{\"data\":{\"__schema\":{\"queryType\":{\"name\":\"Query\"},\"mutationType\":null,\"subscriptionType\":null,\"types\":[{\"kind\":\"OBJECT\",\"name\":\"Query\",\"fields\":[{\"name\":\"a\",\"args\":[],\"type\":{\"kind\":\"SCALAR\",\"name\":\"Int\",\"ofType\":null},\"isDeprecated\":false}],\"inputFields\":null,\"interfaces\":[],\"enumValues\":null,\"possibleTypes\":null}],\"directives\":[]}}}")
            : Json(HttpStatusCode.OK, "{\"data\":{\"__typename\":\"Query\"}}"),
    };

    [Fact]
    public async Task GraphQl_LocalOnly_in_Development_fails_when_Nitro_schema_download_and_introspection_answer()
    {
        var fixture = OpenGraphQl();
        var report = await Engine(fixture).RunAsync(LocalOnly(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, GraphQl())));
        var target = Assert.Single(report.Targets);
        Assert.Contains(target.Checks, c => c.CheckId == "gql-nitro" && c.Result == ApiReviewCheckResult.Fail && c.Detail.Contains("should only be on in Local"));
        Assert.Contains(target.Checks, c => c.CheckId == "gql-sdl" && c.Result == ApiReviewCheckResult.Fail && c.Detail.Contains("?sdl"));
        Assert.Contains(target.Checks, c => c.CheckId == "gql-introspection" && c.Result == ApiReviewCheckResult.Fail);
        Assert.Contains(report.Findings, f => f.RuleId == "gql-nitro-exposed");
        Assert.Contains(report.Findings, f => f.RuleId == "gql-sdl-exposed");
        // Read-only: GETs and the safe POSTed queries only.
        Assert.All(fixture.Requests, r => Assert.True(r.Method == HttpMethod.Get || r.Method == HttpMethod.Post || r.Method == HttpMethod.Options || r.Method == HttpMethod.Head, r.Method.Method));
        Assert.Contains(fixture.Requests, r => r.Method == HttpMethod.Get && r.Headers.Accept.ToString().Contains("text/html"));
    }

    [Fact]
    public async Task GraphQl_LocalOnly_a_refusal_without_access_is_not_tested_never_a_pass()
    {
        var fixture = new Fixture { Respond = (_, _) => Json(HttpStatusCode.Unauthorized, "{\"errors\":[{\"message\":\"The current user is not authorized.\"}]}") };
        var report = await Engine(fixture).RunAsync(LocalOnly(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, GraphQl())));
        var target = Assert.Single(report.Targets);
        Assert.Contains(target.Checks, c => c.CheckId == "gql-nitro" && c.Result == ApiReviewCheckResult.NotTested && c.Detail.Contains("does not show whether"));
        Assert.Contains(target.Checks, c => c.CheckId == "gql-sdl" && c.Result == ApiReviewCheckResult.NotTested);
        Assert.Contains(target.Checks, c => c.CheckId == "gql-introspection" && c.Result == ApiReviewCheckResult.NotTested);
        Assert.DoesNotContain(target.Checks, c => c.CheckId is "gql-nitro" or "gql-sdl" && c.Result == ApiReviewCheckResult.Pass);
    }

    [Fact]
    public async Task GraphQl_tools_are_allowed_in_Local_and_older_runs_without_an_expectation_send_no_extra_request()
    {
        var local = await Engine(OpenGraphQl()).RunAsync(LocalOnly(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, GraphQl()), environmentType: "Local"));
        Assert.Contains(Assert.Single(local.Targets).Checks, c => c.CheckId == "gql-nitro" && c.Result == ApiReviewCheckResult.Pass && c.Detail.Contains("allowed in Local"));

        var fixture = OpenGraphQl();
        var older = await Engine(fixture).RunAsync(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, GraphQl()));
        Assert.DoesNotContain(Assert.Single(older.Targets).Checks, c => c.CheckId is "gql-nitro" or "gql-sdl");
        Assert.DoesNotContain(fixture.Requests, r => r.Method == HttpMethod.Get && r.Headers.Accept.ToString().Contains("text/html"));
    }

    [Fact]
    public void Exposure_rules_read_markers_not_bodies_and_never_pass_a_refusal()
    {
        Assert.Equal([GraphQlExposureRules.NitroMarker], GraphQlExposureRules.Markers("<html lang=\"en\"><script src=\"nitro.js\"></script></html>"));
        Assert.Equal([GraphQlExposureRules.SdlMarker], GraphQlExposureRules.Markers("\"\"\"Root\"\"\"\ntype Query { a: Int }"));
        Assert.Empty(GraphQlExposureRules.Markers("{\"errors\":[{\"message\":\"type Query\"}]}"));
        Assert.Equal(["https://x.test/api/person/graphql?sdl", "https://x.test/api/person/graphql/schema.graphql"], GraphQlExposureRules.SchemaUrls("https://x.test/api/person/graphql/"));

        Assert.Equal(GraphQlExposureObservation.RefusedWithoutAccess, GraphQlExposureRules.Classify(GraphQlExposureFeature.Nitro, 401, "application/json", []));
        Assert.Equal(GraphQlExposureObservation.NotShown, GraphQlExposureRules.Classify(GraphQlExposureFeature.Nitro, 404, null, []));
        Assert.Equal(GraphQlExposureObservation.NotShown, GraphQlExposureRules.Classify(GraphQlExposureFeature.SchemaDownload, 200, "application/json", []));
        Assert.Equal(GraphQlExposureObservation.Unclear, GraphQlExposureRules.Classify(GraphQlExposureFeature.SchemaDownload, 200, "text/html", []));
        Assert.Equal(GraphQlExposureObservation.Shown, GraphQlExposureRules.Strongest([GraphQlExposureObservation.NotShown, GraphQlExposureObservation.Shown]));

        var (signedIn, _) = GraphQlExposureRules.Assess(GraphQlExposureFeature.Nitro, GraphQlExposureObservation.NotShown, true, GraphQlDeveloperToolsExpectation.LocalOnly, "QA", "GET … → HTTP 404");
        Assert.Equal(ApiReviewCheckResult.Pass, signedIn);
        var (notSet, detail) = GraphQlExposureRules.Assess(GraphQlExposureFeature.Nitro, GraphQlExposureObservation.Shown, false, GraphQlDeveloperToolsExpectation.NotSpecified, "QA", "GET … → HTTP 200");
        Assert.Equal(ApiReviewCheckResult.Warning, notSet);
        Assert.Contains("No expectation is set", detail);
    }
}
