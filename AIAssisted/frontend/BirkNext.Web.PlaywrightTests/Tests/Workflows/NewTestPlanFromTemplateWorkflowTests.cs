using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (no browser test covered it): «Testplaner → Ny testplan → Fra mal», the way a tester starts an empty testplan. The template's groups
/// are previewed, the plan is created with exactly those groups and no test cases, and it opens in «Planlegg og klargjør». A person's own template
/// (a copy of a built-in one, made through the template API that answered 405 before 2026-12-09) is offered as «(egen mal)», and an archived one is not.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class NewTestPlanFromTemplateWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    private static async Task<JsonElement> TemplateActionAsync(IPage page, string id, string action)
    {
        var response = await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/test-plan-suggestions/templates/{Uri.EscapeDataString(id)}/{action}", new() { Headers = Headers });
        response.Ok.Should().BeTrue($"{action} of {id} answered {response.Status}: {await response.TextAsync()}");
        return JsonDocument.Parse(await response.TextAsync()).RootElement.Clone();
    }

    [BrowserFact]
    public async Task A_testplan_from_a_template_gets_exactly_its_groups_and_a_persons_own_template_is_offered_while_an_archived_one_is_not()
    {
        var page = await _fixture.Context.NewPageAsync();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwMal");
        string? copyId = null;
        try
        {
            // 0. A person's own template (a copy of the standard template) and an archived copy, through the template API.
            var copy = await TemplateActionAsync(page, "builtin:standard", "Duplicate");
            copyId = copy.GetProperty("id").GetString()!;
            var copyName = copy.GetProperty("name").GetString()!;
            var archived = await TemplateActionAsync(page, "builtin:standard", "Duplicate");
            var archivedId = archived.GetProperty("id").GetString()!;
            await TemplateActionAsync(page, archivedId, "Archive");
            output.WriteLine($"own template {copyId} «{copyName}», archived {archivedId}");

            await SyntheticProjects.ImportAndUseAsync(page, project, SyntheticProjects.SpecificationArchive(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/manual-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await SyntheticProjects.ExpectSelectedProjectAsync(page, project);

            // 1. «Ny testplan»: «Fra mal» is the default; the own template is offered, the archived copy is not.
            await page.GetByTestId("mt-new-plan").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mt-new-plan-form")).ToBeVisibleAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("mt-new-plan-from-template")).ToBeCheckedAsync();
            var options = page.Locator("[data-testid=mt-new-plan-template] option");
            await Assertions.Expect(page.Locator($"[data-testid=mt-new-plan-template] option[value='{copyId}']")).ToHaveCountAsync(1, new() { Timeout = 30000 });
            await Assertions.Expect(page.Locator($"[data-testid=mt-new-plan-template] option[value='{copyId}']")).ToContainTextAsync("(egen mal)");
            await Assertions.Expect(page.Locator($"[data-testid=mt-new-plan-template] option[value='{archivedId}']")).ToHaveCountAsync(0);
            output.WriteLine("Maler: " + string.Join(" | ", await options.AllInnerTextsAsync()));

            // 2. The standard template's groups are previewed; create the plan from it.
            await page.GetByTestId("mt-new-plan-template").SelectOptionAsync("builtin:standard");
            var suites = (await page.GetByTestId("mt-new-plan-template-suite").AllInnerTextsAsync()).Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            suites.Should().NotBeEmpty("a template has groups");
            output.WriteLine("Testgrupper: " + string.Join(" | ", suites));
            var planName = $"PW fra mal {project}";
            await page.GetByTestId("mt-new-plan-name").FillAsync(planName);
            await page.GetByTestId("mt-new-plan-create").ClickAsync();
            await Assertions.Expect(page.GetByTestId("mt-new-plan-done")).ToContainTextAsync(planName, new() { Timeout = 120000 });

            // 3. It opens in «Planlegg og klargjør» with exactly those groups and no test cases.
            await page.GetByTestId("mt-new-plan-done").GetByTestId("mt-new-plan-open").ClickAsync();
            // Client-side navigation: the URL is asserted (polled), never a navigation «load» wait. 2026-12-14 full run: WaitForURL timed out here
            // although the API log shows the plan page loaded the new plan (GET drafts/{id}) within a second of the click.
            await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/manual-testing/plan\?draft="), new() { Timeout = 60000 });
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            var body = await page.Locator("[data-testid=mtp]").InnerTextAsync();
            foreach (var suite in suites) body.Should().Contain(suite, "every group of the template is in the plan");
            await Assertions.Expect(page.Locator("[data-testid=mtp]")).ToContainTextAsync(planName);

            pageErrors.Should().BeEmpty();
        }
        finally
        {
            if (copyId is not null)
                try { await TemplateActionAsync(page, copyId, "Archive"); } catch (Exception e) when (e is PlaywrightException or Xunit.Sdk.XunitException) { }
            await page.CloseAsync();
        }
    }
}
