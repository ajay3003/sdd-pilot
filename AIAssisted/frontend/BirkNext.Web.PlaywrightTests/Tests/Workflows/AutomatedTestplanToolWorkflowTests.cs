using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (user: «Technical test plan that is tagged automatisert > with correct verktøy > click on button in test plan > it opens in verktøy
/// like AQR and Dependency Review. Report of auto test that is detailed and readable.»): a source with the M2LB.Common folders is imported, so the
/// seeded «M2LB.Common – Renovate og automatisk versjonsøkning» testplan is there, Technical, «Automatisert» with Dependency Review. Its button on
/// Testplaner and on the plan page opens Dependency Review on the Automation tab; one review of the imported files answers the cases the files can
/// answer (each with a readable answer, never a pass) and lists the ones they cannot. Nothing is sent to Azure DevOps.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class AutomatedTestplanToolWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string PlanName = "M2LB.Common – Renovate og automatisk versjonsøkning";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    [BrowserFact]
    public async Task Automated_renovate_testplan_opens_in_Dependency_Review_and_reads_the_files()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwAuto");
        try
        {
            // 1. The import: its folders are M2LB.Common's, so the seeded Renovate testplan comes with it.
            await SyntheticProjects.ImportAndUseAsync(page, project, CommonArchive(project));

            // 2. Teknisk testing → Testplaner: the plan is Technical, «Automatisert», with the Dependency Review button.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator("[data-testid=mt-plan]", new() { HasText = PlanName }).First;
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(row.GetByTestId("mt-plan-automated")).ToContainTextAsync("Automatisert");
            (await row.GetByTestId("mt-plan-automated").GetAttributeAsync("data-tools")).Should().Contain("Dependency Review");
            var listButton = row.Locator("[data-testid=mt-plan-run-automated][data-tool='Dependency Review']");
            await Assertions.Expect(listButton).ToBeVisibleAsync();
            (await listButton.GetAttributeAsync("href")).Should().Contain("dependency-review").And.Contain("section=automation");

            // 3. The plan page has the same button; it opens Dependency Review on the selected project's source.
            await row.GetByTestId("mt-plan-open").ClickAsync();
            await page.Locator("[data-testid=mtp][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            var run = page.Locator("[data-testid=mtp-run-automated][data-tool='Dependency Review']");
            await Assertions.Expect(run).ToBeVisibleAsync(new() { Timeout = 60000 });
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "auto-plan.png"), FullPage = true });
            await run.ClickAsync();
            await page.WaitForURLAsync(new Regex("dependency-review.*section=automation"), new() { Timeout = 60000 });

            // 4. One review of the imported files (started by a click: a review is stored).
            await Assertions.Expect(page.GetByTestId("dr-landing")).ToBeVisibleAsync(new() { Timeout = 240000 });
            await page.GetByTestId("dr-landing-run").ClickAsync();
            var automation = page.GetByTestId("dr-automation");
            await Assertions.Expect(automation).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(page.Locator("[data-testid=dr-section][data-section=automation]")).ToHaveAttributeAsync("aria-current", "true");

            // 5. The readable report: each answered case says what the files configure; the others are listed as not answered by the files.
            var cases = automation.GetByTestId("rc-case");
            await Assertions.Expect(cases.First).ToBeVisibleAsync(new() { Timeout = 60000 });
            var answered = await cases.CountAsync();
            answered.Should().BeGreaterThan(0);
            foreach (var c in await cases.AllAsync())
            {
                var id = await c.GetAttributeAsync("data-case");
                var answer = (await c.Locator(".rc-case-answer").InnerTextAsync()).Trim();
                output.WriteLine($"{id}: {answer}");
                id.Should().StartWith("REN-");
                answer.Should().NotBeEmpty();
                (await c.InnerTextAsync()).Should().NotContain("Passed", "an answer from the files is evidence, never a result");
            }
            (await cases.EvaluateAllAsync<string[]>("cs => cs.map(c => c.dataset.case)")).Should().Contain("REN-01", "the schedule is in renovate.json");
            var open = automation.GetByTestId("dr-automation-open-case");
            output.WriteLine($"Answered from the files: {answered}; not answered by the files: {await open.CountAsync()}");
            (await open.CountAsync()).Should().BeGreaterThan(0, "pipeline runs and pull requests are not in the files");
            await automation.ScreenshotAsync(new() { Path = Path.Combine(Shots, "auto-dependency-review.png") });

            // 6. A case's link goes back to that case in the testplan.
            (await cases.First.GetByTestId("rc-case-open").GetAttributeAsync("href")).Should().Contain("draft=");

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "auto-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    /// <summary>
    /// 2026-12-09 (user: «Make sure that seeded testplan with testdata runs if its automated»): a source with SkoleService and SkoleAdapter brings
    /// the seeded «US 52881 – kodemappinger» testplan (Technical, «Automatisert» with API Quality Review) and the Test Data it names (us52881-barn).
    /// Its button opens API Quality Review with the plan selected and «Kjør automatisk»; without the Local HTTPS proxy and captured real calls
    /// nothing runs, and the page says exactly why — nothing is passed. (The run itself resends captured read calls only; that needs the proxy.)
    /// </summary>
    [BrowserFact]
    public async Task Automated_API_testplan_with_test_data_opens_in_API_Quality_Review_and_says_why_it_waits()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwApi");
        try
        {
            await SyntheticProjects.ImportAndUseAsync(page, project, SkoleArchive(project));

            // 1. The seeded plan and its Test Data came with the import.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator("[data-testid=mt-plan]", new() { HasText = "US 52881" }).First;
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            // Tagged «Automatisert» with the right tool (user: «Make sure it is tagged automatisert»).
            await Assertions.Expect(row.GetByTestId("mt-plan-automated")).ToContainTextAsync("Automatisert");
            (await row.GetByTestId("mt-plan-automated").GetAttributeAsync("data-tools")).Should().Contain("API Quality Review");
            var run = row.Locator("[data-testid=mt-plan-run-automated][data-tool='API Quality Review']");
            (await run.GetAttributeAsync("href")).Should().Contain("api-quality-review").And.Contain("autorun=1");
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("[data-testid=td-asset][data-alias='us52881-barn']")).ToBeVisibleAsync(new() { Timeout = 120000 });

            // 2. The button: API Quality Review with the plan selected; nothing runs without captured calls, and it says why.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(run).ToBeVisibleAsync(new() { Timeout = 240000 });
            await run.ClickAsync();
            await page.WaitForURLAsync(new Regex("api-quality-review"), new() { Timeout = 60000 });
            var plan = page.Locator("[data-testid=atp-plan]", new() { HasText = "US 52881" }).First;
            await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(plan.GetByTestId("atp-plan-toggle")).ToBeCheckedAsync();
            // 2026-12-10: the US 52881 cases carry their own REST route, so «Kjør automatisk» sends them straight to the Target Environment (no proxy
            // needed) and says what happened; before that change nothing could run and it said why it waited.
            var done = page.GetByTestId("atp-autorun-done");
            await Assertions.Expect(done).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(done).ToContainTextAsync(new Regex(@"Automatic run: \S"), new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("atp-autorun-waiting")).ToHaveCountAsync(0);
            output.WriteLine(await done.InnerTextAsync());
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "auto-aqr-waiting.png"), FullPage = true });

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "auto-aqr-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally { await page.CloseAsync(); }
    }

    /// <summary>A small SkoleService/SkoleAdapter-like source with a specification (the seeded US 52881 plan's markers).</summary>
    internal static byte[] SkoleArchive(string project)
    {
        var files = new Dictionary<string, string>
        {
            [$"{project}/{project}.slnx"] = "<Solution><Project Path=\"SkoleService/SkoleService.csproj\" /><Project Path=\"SkoleAdapter/SkoleAdapter.csproj\" /></Solution>",
            [$"{project}/SkoleService/SkoleService.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>",
            [$"{project}/SkoleService/Program.cs"] = "var app = WebApplication.Create(args); app.MapGet(\"/api/skole\", () => \"ok\"); app.Run();",
            [$"{project}/SkoleAdapter/SkoleAdapter.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>",
            [$"{project}/SkoleAdapter/Mapping.cs"] = "namespace SkoleAdapter; public static class Mapping { }",
            [$"{project}/SkoleService/specs/001-kodemappinger/spec.md"] = """
                # Feature Specification: Kodemappinger

                ## User Scenarios & Testing

                ### User Story 1 - Map codes (Priority: P1)

                **Acceptance Scenarios**:

                1. **Given** a registered child, **When** the school reads its codes, **Then** the codes are mapped.

                ## Requirements

                - **FR-001**: Codes MUST be mapped when read.
                """,
        };
        return Zip(files);
    }

    internal static byte[] Zip(Dictionary<string, string> files)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        return buffer.ToArray();
    }

    /// <summary>A small M2LB.Common-like source: the library and its tests (the seeded plan's markers), a package reference and renovate.json.</summary>
    internal static byte[] CommonArchive(string project)
    {
        var files = new Dictionary<string, string>
        {
            [$"{project}/{project}.slnx"] = "<Solution><Project Path=\"M2LB.Common/M2LB.Common.csproj\" /><Project Path=\"M2LB.Common.Tests/M2LB.Common.Tests.csproj\" /></Solution>",
            [$"{project}/M2LB.Common/M2LB.Common.csproj"] = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework><Version>1.4.0</Version></PropertyGroup>
                  <ItemGroup><PackageReference Include="Newtonsoft.Json" Version="13.0.1" /><PackageReference Include="Serilog" Version="3.1.1" /></ItemGroup>
                </Project>
                """,
            [$"{project}/M2LB.Common/Clock.cs"] = "namespace M2LB.Common; public static class Clock { public static System.DateTime Now => System.DateTime.UtcNow; }",
            [$"{project}/M2LB.Common.Tests/M2LB.Common.Tests.csproj"] = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
                  <ItemGroup><PackageReference Include="xunit" Version="2.6.1" /><ProjectReference Include="../M2LB.Common/M2LB.Common.csproj" /></ItemGroup>
                </Project>
                """,
            [$"{project}/M2LB.Common.Tests/ClockTests.cs"] = "namespace M2LB.Common.Tests; public class ClockTests { }",
            // A specification: the import's catalog is what the seeded testplans are recognised from.
            [$"{project}/specs/001-common/spec.md"] = """
                # Feature Specification: M2LB.Common shared library

                ## User Scenarios & Testing

                ### User Story 1 - Keep dependencies current (Priority: P1)

                **Acceptance Scenarios**:

                1. **Given** a new patch version of a dependency, **When** Renovate runs on Thursday night, **Then** one pull request is opened.

                ## Requirements

                - **FR-001**: Dependency updates MUST be proposed by Renovate on a weekly schedule.
                """,
            [$"{project}/renovate.json"] = """
                {
                  "$schema": "https://docs.renovatebot.com/renovate-schema.json",
                  "extends": ["config:recommended"],
                  "timezone": "UTC",
                  "schedule": ["* 3 * * 4"],
                  "packageRules": [
                    { "matchUpdateTypes": ["minor", "patch"], "groupName": "minor and patch", "automerge": false },
                    { "matchUpdateTypes": ["major"], "dependencyDashboardApproval": true }
                  ]
                }
                """,
        };
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        return buffer.ToArray();
    }
}
