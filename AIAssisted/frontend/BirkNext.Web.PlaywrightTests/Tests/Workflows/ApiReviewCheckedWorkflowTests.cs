using System.Text.Json.Nodes;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-10 (user: «Testplans checked by API review»; «updates status automatically»; «one more badge … In Testplans»; «disabled with tooltip …
/// In Automated testplans and new tab»): a testplan case that names a check of Run API Quality Review gets its result from a stored review run,
/// end to end in the browser:
/// <list type="number">
/// <item>The seeded US 52881 plan (Skole source); one case gets «Sjekk i API review: Introspection policy» through the plan's own save API.</item>
/// <item>Testplaner shows «Sjekkes av API review» next to «Automatisert».</item>
/// <item>A review run is stored for the environment (as the review page stores every run): the case gets «Bestått» by «API Quality Review» in
/// Testgjennomføring, and the new tab shows it with the run it came from.</item>
/// <item>The plan is archived: both API Quality Review tabs show it disabled with the reason.</item>
/// </list>
/// No request leaves the machine: the review run is a stored report, not a run against a target.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ApiReviewCheckedWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string ProfileId = "pw-arc";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = Headers, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text) ?? new JsonObject();
    }

    [BrowserFact]
    public async Task A_case_checked_by_API_review_gets_its_result_from_a_stored_review_run_and_an_archived_plan_is_disabled()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwArc");
        string? archivedPlan = null;
        try
        {
            // 1. The seeded US 52881 plan; one case names a review check.
            await SyntheticProjects.ImportAndUseAsync(page, project, AutomatedTestplanToolWorkflowTests.SkoleArchive(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator("[data-testid=mt-plan]", new() { HasText = "US 52881" }).First;
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(row.GetByTestId("mt-plan-api-review")).ToHaveCountAsync(0);
            var href = await row.Locator("[data-testid=mt-plan-open]").GetAttributeAsync("href");
            var planId = href!.Split("draft=")[1].Split('&')[0];

            var draft = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
            // 2026-12-12 (final hardening): the seeded plan is shared by the application's imports and owned by the one that created it; a review
            // run is stored for the SELECTED project (as «Run API Quality Review» does), and the tab reads the selected project's runs.
            var ownerKey = draft["projectKey"]!.GetValue<string>();
            // The key the page itself sends (its current scope, «import:<id>»), read from the tab's own request — the project selector's value is a
            // selection option («app:<id>» for an application), not the scope.
            var request = await page.RunAndWaitForRequestAsync(
                () => page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review?view=api-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded }),
                r => r.Url.Contains("/api-review-checked?") && !r.Url.Contains("projectKey=&") && !r.Url.EndsWith("projectKey="), new() { Timeout = 120000 });
            var projectKey = Uri.UnescapeDataString(System.Text.RegularExpressions.Regex.Match(request.Url, "projectKey=([^&]+)").Groups[1].Value);
            projectKey.Should().StartWith("import:", "the page's scope is the current import");
            output.WriteLine($"Plan owned by {ownerKey}; the page's current scope {projectKey}.");
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            var cases = draft["cases"]!.AsArray();
            var first = cases[0]!;
            var caseId = first["source"]!["scenarioId"]!.GetValue<string>();
            var parts = new JsonArray();
            foreach (var c in cases)
            {
                var edits = c!["edits"]!.DeepClone();
                if (c["source"]!["scenarioId"]!.GetValue<string>() == caseId)
                {
                    var values = edits["templateValues"] as JsonObject ?? new JsonObject();
                    values["tech.api-review-checks"] = "Introspection policy";
                    edits["templateValues"] = values.DeepClone();
                }
                parts.Add(new JsonObject
                {
                    ["scenarioId"] = c["source"]!["scenarioId"]!.DeepClone(), ["suiteId"] = c["suiteId"]!.DeepClone(), ["edits"] = edits, ["risk"] = c["risk"]?.DeepClone(),
                    ["requirementLinks"] = c["requirementLinks"]?.DeepClone() ?? new JsonArray(), ["rejectedSuggestions"] = c["rejectedSuggestions"]?.DeepClone(),
                });
            }
            await ApiAsync("PUT", $"/api/test-plan-suggestions/drafts/{planId}", new JsonObject
            {
                ["baseRevision"] = draft["revision"]!.DeepClone(), ["planName"] = draft["planName"]!.DeepClone(), ["deliveryLabel"] = draft["deliveryLabel"]?.DeepClone(),
                ["scenarioIds"] = new JsonArray([.. cases.Select(c => (JsonNode)JsonValue.Create(c!["source"]!["scenarioId"]!.GetValue<string>())!)]),
                ["suites"] = draft["suites"]!.DeepClone(), ["cases"] = parts,
            });

            // 2. Testplaner: «Sjekkes av API review» next to «Automatisert».
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(row.GetByTestId("mt-plan-api-review")).ToHaveTextAsync("Sjekkes av API review", new() { Timeout = 120000 });
            await Assertions.Expect(row.GetByTestId("mt-plan-automated")).ToContainTextAsync("Automatisert");
            await row.ScreenshotAsync(new() { Path = Path.Combine(Shots, "arc-badge.png") });

            // 3. A stored review run (as the review page stores each run) records Bestått on the case.
            var now = DateTimeOffset.UtcNow;
            var run = await ApiAsync("POST", "/api/technical-history/api-review-runs", new JsonObject
            {
                ["projectKey"] = projectKey, ["environmentId"] = ProfileId,
                ["report"] = new JsonObject
                {
                    ["environment"] = new JsonObject { ["environmentId"] = ProfileId, ["name"] = "QA stand-in", ["environmentType"] = "QA" },
                    ["startedAt"] = now.AddSeconds(-5).ToString("o"), ["generatedAt"] = now.ToString("o"),
                    ["targets"] = new JsonArray(new JsonObject
                    {
                        ["target"] = new JsonObject { ["serviceName"] = "Person", ["apiType"] = "GraphQl", ["host"] = "person.qa.example" },
                        ["status"] = "Completed",
                        ["checks"] = new JsonArray(new JsonObject { ["checkId"] = "gql-introspection", ["title"] = "Introspection policy", ["result"] = "Pass", ["detail"] = "Disabled for a signed-in call." }),
                    }),
                },
            });
            var runId = run["id"]!.GetValue<string>();
            var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
            var recorded = execution["occurrences"]!.AsArray().SelectMany(o => o!["cases"]!.AsArray()).Single(c => c!["caseId"]!.GetValue<string>() == caseId)!["latest"]!;
            recorded["by"]!.GetValue<string>().Should().Be("API Quality Review");
            recorded["evidence"]!.AsArray().Select(e => e!.GetValue<string>()).Should().Contain($"api-review-run:{runId}");

            // The new tab shows the recorded result and the run it came from.
            await page.EvaluateAsync($$"""
                () => localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
                  name: 'QA stand-in', environmentType: 'QA', targetUrl: 'https://person.qa.example/', authentication: { requiresAuthentication: false }, apiAuth: { authType: 'None' }, integrations: [] }] }))
                """);
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review?view=api-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var tab = page.GetByTestId("aqr-review-checked");
            await Assertions.Expect(tab).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("arc-run-link")).ToHaveAttributeAsync("href", $"/api-quality-review?run={runId}", new() { Timeout = 60000 });
            var plan = page.Locator("[data-testid=arc-plan]", new() { HasText = "US 52881" });
            var theCase = plan.Locator($"[data-testid=arc-case][data-case='{caseId}']");
            await Assertions.Expect(theCase).ToHaveAttributeAsync("data-recorded", "passed");
            await Assertions.Expect(theCase.GetByTestId("arc-case-checks")).ToContainTextAsync("Introspection policy");
            await Assertions.Expect(theCase.GetByTestId("arc-case-checks")).ToContainTextAsync("also in Automated testplans");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "arc-tab.png"), FullPage = true });

            // 4. Archived in Testplaner: both API Quality Review tabs show it disabled with the reason.
            var current = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
            await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{planId}/archive", new { baseRevision = current["revision"]!.GetValue<int>() });
            archivedPlan = planId;
            await page.GetByTestId("arc-refresh").ClickAsync();
            await Assertions.Expect(plan).ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 60000 });
            await Assertions.Expect(plan).ToHaveAttributeAsync("title", "Archived in Testplaner. Restore it there to run it.");
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review?view=testplaner", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var automated = page.Locator("[data-testid=atp-plan]", new() { HasText = "US 52881" });
            await Assertions.Expect(automated).ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 120000 });
            await Assertions.Expect(automated.GetByTestId("atp-plan-toggle")).ToBeDisabledAsync();
            await Assertions.Expect(automated.GetByTestId("atp-plan-toggle")).Not.ToBeCheckedAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "arc-archived.png"), FullPage = true });

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "arc-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            // A seeded plan is ONE plan per application in the installation (every import shows it): give the next journey its active plan back.
            if (archivedPlan is not null)
            {
                var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{archivedPlan}");
                await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{archivedPlan}/unarchive", new { baseRevision = plan["revision"]!.GetValue<int>() });
            }
            await page.CloseAsync();
        }
    }
}
