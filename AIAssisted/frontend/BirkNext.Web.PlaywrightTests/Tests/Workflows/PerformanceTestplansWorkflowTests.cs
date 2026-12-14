using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 (user: «create same type of Automated testplan tab as you did in AQR … Move Performance Test Review to verktøy … Testplans
/// should follow status from testplans page»; «Journey tests for PTR and pipeline review are also important»; «Also ui tests - with
/// screenshots»). Performance Test Review → Automated testplans end to end in the browser, without k6 (that is PerformanceTestReviewWorkflowTests):
/// <list type="number">
/// <item>The seeded US 52881 plan (Skole source); one case is made a performance case run automatically («Verktøy: Performance»,
/// «Utførelse: Automatisert») through the plan's own save API.</item>
/// <item>The main menu has Performance Test Review under Verktøy, and it opens on Load tests | Automated testplans.</item>
/// <item>Automated testplans lists the plan with that case only.</item>
/// <item>The plan is archived in Testplaner: the tab shows it disabled with the reason; restored, it is active again.</item>
/// </list>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class PerformanceTestplansWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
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
    public async Task A_performance_case_run_automatically_is_listed_in_Automated_testplans_and_follows_the_plans_archive_status()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwPtr");
        string? archivedPlan = null;
        try
        {
            // 1. The seeded plan; one case becomes an automated performance case.
            await SyntheticProjects.ImportAndUseAsync(page, project, AutomatedTestplanToolWorkflowTests.SkoleArchive(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator("[data-testid=mt-plan]", new() { HasText = "US 52881" }).First;
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            var href = await row.Locator("[data-testid=mt-plan-open]").GetAttributeAsync("href");
            var planId = href!.Split("draft=")[1].Split('&')[0];

            var draft = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
            var cases = draft["cases"]!.AsArray();
            var caseId = cases[0]!["source"]!["scenarioId"]!.GetValue<string>();
            var parts = new JsonArray();
            foreach (var c in cases)
            {
                var edits = c!["edits"]!.DeepClone();
                if (c["source"]!["scenarioId"]!.GetValue<string>() == caseId)
                {
                    var values = edits["templateValues"] as JsonObject ?? new JsonObject();
                    values["tech.tools"] = "Performance";
                    edits["templateValues"] = values.DeepClone();
                    edits["executionMethod"] = "Automated";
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

            // 2. Verktøy → Performance Test Review → Automated testplans.
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
            var link = page.Locator("a[href$='performance-test-review']").First;
            await Assertions.Expect(link).ToBeVisibleAsync(new() { Timeout = 120000 });
            await link.ClickAsync();
            // 2026-12-12: polls the address (a client-side navigation fires no «load» event; WaitForURL waited for one and timed out).
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("performance-test-review"), new() { Timeout = 60000 });
            var views = page.GetByTestId("pt-page-views");
            await Assertions.Expect(views).ToBeVisibleAsync(new() { Timeout = 120000 });
            await views.GetByText("Automated testplans").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("performance-test-review\\?view=testplans"), new() { Timeout = 60000 });

            // 3. The plan with that case only.
            var plan = page.Locator("[data-testid=ptp-plan]", new() { HasText = "US 52881" });
            await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(plan.GetByTestId("ptp-case")).ToHaveCountAsync(1, new() { Timeout = 60000 });
            // 2026-12-12 (final hardening): the seeded plan is one per installation, shared by every import of the application — a class that ran
            // before in the same database may already have recorded a result on this case (AQR now records a held or unreachable case as «Ikke
            // kjørt»). The badge must say what is stored: none, passed, failed or other.
            var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
            var stored = (execution["occurrences"]?.AsArray() ?? new JsonArray())
                .Where(o => o?["scenarioId"]?.ToString() == caseId || (o?["caseIds"]?.AsArray().Any(c => c?.ToString() == caseId) ?? false))
                .SelectMany(o => o?["history"]?.AsArray() ?? new JsonArray())
                .OrderBy(e => e!["at"]?.ToString(), StringComparer.Ordinal)
                .LastOrDefault()?["status"]?.ToString();
            var expected = stored switch { null => "none", "Passed" => "passed", "Failed" => "failed", _ => "other" };
            output.WriteLine($"Stored result on {caseId}: {stored ?? "(none)"} → badge {expected}");
            await Assertions.Expect(plan.Locator($"[data-testid=ptp-case][data-case='{caseId}']")).ToHaveAttributeAsync("data-recorded", expected);
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "ptr-testplans.png"), FullPage = true });

            // 4. Archived → disabled with the reason; restored → active again.
            var current = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
            await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{planId}/archive", new { baseRevision = current["revision"]!.GetValue<int>() });
            archivedPlan = planId;
            await page.GetByTestId("ptp-refresh").ClickAsync();
            await Assertions.Expect(plan).ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 60000 });
            await Assertions.Expect(plan).ToHaveAttributeAsync("title", "Archived in Testplaner. Restore it there to run it.");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "ptr-testplans-archived.png"), FullPage = true });

            var archived = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
            await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{planId}/unarchive", new { baseRevision = archived["revision"]!.GetValue<int>() });
            archivedPlan = null;
            await page.GetByTestId("ptp-refresh").ClickAsync();
            await Assertions.Expect(plan).Not.ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 60000 });

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "ptr-testplans-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            if (archivedPlan is not null)
            {
                var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{archivedPlan}");
                await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{archivedPlan}/unarchive", new { baseRevision = plan["revision"]!.GetValue<int>() });
            }
            await page.CloseAsync();
        }
    }
}
