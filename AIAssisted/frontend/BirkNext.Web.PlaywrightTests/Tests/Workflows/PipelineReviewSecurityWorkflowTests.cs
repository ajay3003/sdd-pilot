using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-11 (user: «Maybe we can have similar functionality as we did in AQR and PTR in Pipeline review .. new tab etc.. create seeded
/// testplan like iteration14»; «And this should be moved to verktøy + userguide»; «Journey tests for PTR and pipeline review are also
/// important»; «Also ui tests - with screenshots»). End to end in the browser, with screenshots of every view:
/// <list type="number">
/// <item>A project with M2LB's six service folders and pipelines like M2LB's: a disabled MSDO step, Trivy before the
/// push, a deployment to QA and a nightly re-scan of QA. The seeded «M2LB – Sikkerhetsskanning i pipelines» testplan comes with the import.</item>
/// <item>The main menu has Pipeline Review under Verktøy (not under Source &amp; Architecture).</item>
/// <item>Teknisk testing → Testplaner shows «Sjekkes av Pipeline Review» on the plan.</item>
/// <item>Pipeline Review → Security: the placeholder and the missing code scan fail; the image scan before the push, blocking and the
/// nightly re-scan pass.</item>
/// <item>Pipeline Review → Testplans: «Record in testplans» writes Bestått on SEC-01 and Feilet on SEC-06 by «Pipeline Review», and a second
/// click records nothing new.</item>
/// <item>The plan is archived: it is shown disabled with the reason, and nothing can be recorded.</item>
/// </list>
/// No request leaves the machine: Pipeline Review reads the imported source only.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class PipelineReviewSecurityWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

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

    private static async Task SelectSnapshotAsync(IPage page, string project)
    {
        var trigger = page.GetByTestId("pr-snapshot-trigger");
        await trigger.WaitForAsync(new() { Timeout = 120000 });
        if ((await trigger.GetAttributeAsync("title") ?? "").Contains(project, StringComparison.Ordinal)) return;

        await trigger.ClickAsync();
        var options = page.GetByTestId("pr-snapshot-option");
        var key = await options.EvaluateAllAsync<string?>(
            "(items, name) => items.find(item => item.title?.includes(name))?.dataset.key ?? null", project);
        key.Should().NotBeNull($"the imported {project} is one of the reviewed snapshots");
        await options.Locator($"[data-key='{key}']").ClickAsync();
        await Assertions.Expect(trigger).ToHaveAttributeAsync("title", new Regex(Regex.Escape(project)), new() { Timeout = 60000 });
        await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
    }

    [BrowserFact]
    public async Task Security_checks_are_shown_per_pipeline_and_recorded_on_the_seeded_testplan_and_an_archived_plan_is_disabled()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwPipe");
        string? archivedPlan = null;
        try
        {
            // 1. The import brings the seeded plan.
            await SyntheticProjects.ImportAndUseAsync(page, project, PipelineArchive(project));

            // 2. Verktøy holds Pipeline Review (and Performance Test Review).
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            // The import leaves the Manual Testing workspace selected; Verktøy is in the Technical Testing sidebar.
            await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
            var tools = page.Locator("a[href$='pipeline-review']").First;
            await Assertions.Expect(tools).ToBeVisibleAsync(new() { Timeout = 120000 });
            await page.Locator("nav").First.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-verktoy-menu.png") });

            // 3. Testplaner: the badge.
            // 2026-12-12: choosing the workspace opens its home (Teknisk testoversikt); Testplaner is opened from the sidebar, as a tester does.
            await page.Locator("nav a[href$='technical-testing/plans']").First.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/technical-testing/plans$"), new() { Timeout = 60000 }); // client-side: no «load» event
            // 2026-12-12: with the application's shared plans listed (another import of the application created them), the list is longer than
            // one page: «Vis flere» until every plan is shown, as a tester would.
            await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 240000 });
            for (var i = 0; i < 20 && await page.GetByTestId("mt-plans-more").CountAsync() > 0 && await page.GetByTestId("mt-plans-more").IsEnabledAsync(); i++)
            {
                await page.GetByTestId("mt-plans-more").ClickAsync();
                await page.WaitForTimeoutAsync(400);
            }
            var row = page.Locator("[data-testid=mt-plan]", new() { HasText = "Sikkerhetsskanning i pipelines" }).First;
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(row.GetByTestId("mt-plan-pipeline-review")).ToHaveTextAsync("Sjekkes av Pipeline Review", new() { Timeout = 120000 });
            await row.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-testplaner-badge.png") });
            var href = await row.Locator("[data-testid=mt-plan-open]").GetAttributeAsync("href");
            var planId = href!.Split("draft=")[1].Split('&')[0];

            // 4. Pipeline Review → Security.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/pipeline-review?view=security", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await SelectSnapshotAsync(page, project);
            var security = page.GetByTestId("pr-security");
            await Assertions.Expect(security).ToBeVisibleAsync(new() { Timeout = 240000 });
            async Task Result(string id, string result) =>
                await Assertions.Expect(page.Locator($"[data-testid=pr-security-check][data-check='{id}']")).ToHaveAttributeAsync("data-result", result, new() { Timeout = 60000 });
            await Result("pipe-placeholder-scans", "Fail");
            await Result("pipe-code-scan", "Fail");
            await Result("pipe-every-pipeline-scans", "Pass");
            await Result("pipe-image-scan-before-push", "Pass");
            await Result("pipe-image-scan-blocks", "Pass");
            await Result("pipe-nightly-rescan", "Pass");
            var placeholder = page.Locator("[data-testid=pr-security-check][data-check='pipe-placeholder-scans']");
            await placeholder.GetByTestId("pr-security-toggle").ClickAsync();
            await Assertions.Expect(placeholder.GetByTestId("pr-security-line").First).ToContainTextAsync("disabled");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-security.png"), FullPage = true });

            // 5. Pipeline Review → Testplans: record, then nothing new on a second click.
            await page.Locator("[data-testid=pr-tabs] a[href='/pipeline-review?view=testplans']").ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("pipeline-review\\?view=testplans"), new() { Timeout = 60000 });
            var plan = page.Locator("[data-testid=prt-plan]", new() { HasText = "Sikkerhetsskanning i pipelines" });
            await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
            var sec01 = plan.Locator("[data-testid=prt-case]", new() { HasText = "SEC-01" }).First;
            var sec06 = plan.Locator("[data-testid=prt-case]", new() { HasText = "SEC-06" }).First;
            await Assertions.Expect(sec01).ToHaveAttributeAsync("data-now", "passed");
            await Assertions.Expect(sec06).ToHaveAttributeAsync("data-now", "failed");
            await Assertions.Expect(sec01).ToHaveAttributeAsync("data-recorded", "none");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-testplans-before.png"), FullPage = true });
            await page.GetByTestId("prt-record").ClickAsync();
            await Assertions.Expect(page.GetByTestId("prt-notice")).ToContainTextAsync("Recorded", new() { Timeout = 60000 });
            await Assertions.Expect(sec01).ToHaveAttributeAsync("data-recorded", "passed", new() { Timeout = 60000 });
            await Assertions.Expect(sec06).ToHaveAttributeAsync("data-recorded", "failed");
            output.WriteLine(await page.GetByTestId("prt-notice").InnerTextAsync());
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-testplans-recorded.png"), FullPage = true });
            await page.GetByTestId("prt-record").ClickAsync();
            await Assertions.Expect(page.GetByTestId("prt-notice")).ToContainTextAsync("already recorded", new() { Timeout = 60000 });

            // The result is in the plan's own Testgjennomføring, by Pipeline Review.
            var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
            var latest = execution["occurrences"]!.AsArray().SelectMany(o => o!["cases"]!.AsArray()).Select(c => c!["latest"]).OfType<JsonNode>().ToList();
            latest.Should().Contain(l => l["by"]!.GetValue<string>() == "Pipeline Review");

            // 6. Archived: disabled with the reason; nothing to record.
            var current = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}");
            await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{planId}/archive", new { baseRevision = current["revision"]!.GetValue<int>() });
            archivedPlan = planId;
            await page.GetByTestId("prt-refresh").ClickAsync();
            await Assertions.Expect(plan).ToHaveAttributeAsync("data-archived", "true", new() { Timeout = 60000 });
            await Assertions.Expect(plan).ToHaveAttributeAsync("title", "Archived in Testplaner. Restore it there to run it.");
            await Assertions.Expect(page.GetByTestId("prt-record")).ToBeDisabledAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-testplans-archived.png"), FullPage = true });

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            // A seeded plan is one plan per application in the installation: give the next journey its active plan back.
            if (archivedPlan is not null)
            {
                var plan = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{archivedPlan}");
                await ApiAsync("POST", $"/api/test-plan-suggestions/drafts/{archivedPlan}/unarchive", new { baseRevision = plan["revision"]!.GetValue<int>() });
            }
            await page.CloseAsync();
        }
    }

    /// <summary>
    /// 2026-12-14 (test-lead audit): Pipeline Review → Tests → «Which tests each pipeline runs», on the synthetic Aspire module of
    /// <see cref="PipelineTestRunsArchive"/> (built in memory; journey-data/pipeline-test-runs/README.md). The fixed pipeline runs Aspire.Tests,
    /// builds Aspire.E2ETests without running it, shows the opt-in and publishes its TRX; the old form runs the whole solution with
    /// --report-trx (likely exit code 5) and publishes nothing. The story says the same sentence; the section fits a 390 px screen.
    /// </summary>
    [BrowserFact]
    public async Task Tests_tab_shows_which_tests_each_pipeline_runs_what_is_built_but_not_run_the_opt_in_and_result_publishing()
    {
        Directory.CreateDirectory(Shots);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwPrTests");
        try
        {
            await SyntheticProjects.ImportAndUseAsync(page, project, PipelineTestRunsArchive.Build(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/pipeline-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var tab = page.Locator("[data-testid=pr-tabs] [data-key=tests]");
            await Assertions.Expect(tab).ToBeVisibleAsync(new() { Timeout = 240000 });
            // 2026-12-14: review this journey's own snapshot. In the full run the page opened an M2LB snapshot imported by an earlier class (its
            // Aspire module also has an «aspire-validation» pipeline, which runs the whole solution), so the sentences below were read from M2LB.
            // Like a tester, choose the imported archive in «Reviewed snapshot» when it is not the one shown.
            await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
            await SelectSnapshotAsync(page, project);
            await tab.ClickAsync();
            var section = page.GetByTestId("pr-test-runs");
            await Assertions.Expect(section).ToBeVisibleAsync(new() { Timeout = 120000 });

            // The fixed form: runs Aspire.Tests; Aspire.E2ETests is built but not run; the opt-in; results published.
            var validation = section.Locator($"[data-testid=pr-test-run][data-pipeline='{PipelineTestRunsArchive.Validation}']");
            await Assertions.Expect(validation).ToHaveAttributeAsync("open", "", new() { Timeout = 60000 });
            await Assertions.Expect(validation.GetByTestId("pr-test-run-summary")).ToHaveTextAsync(
                "Builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).");
            await Assertions.Expect(validation.GetByTestId("pr-test-run-runs")).ToContainTextAsync("Aspire.Tests");
            await Assertions.Expect(validation.GetByTestId("pr-test-run-built-not-run")).ToContainTextAsync("Aspire.E2ETests");
            await Assertions.Expect(validation.Locator("[data-testid=pr-test-run-opt-in][data-variable=M2LB_RUN_E2E]")).ToContainTextAsync("set M2LB_RUN_E2E=1");
            await Assertions.Expect(validation.GetByTestId("pr-test-run-results-row")).ToHaveAttributeAsync("data-status", "Passed");

            // The old form: the whole solution with --report-trx: likely exit code 5; nothing publishes the results.
            var nightly = section.Locator($"[data-testid=pr-test-run][data-pipeline='{PipelineTestRunsArchive.Nightly}']");
            await Assertions.Expect(nightly.Locator("[data-testid=pr-test-run-observation][data-observation=reporter-missing]")).ToContainTextAsync("exit code 5");
            await Assertions.Expect(nightly.Locator("[data-testid=pr-test-run-observation][data-observation=results-not-published]")).ToHaveCountAsync(1);
            await Assertions.Expect(nightly.GetByTestId("pr-test-run-runs")).ToContainTextAsync("Aspire.E2ETests");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-test-runs.png"), FullPage = true });

            // No flicker: the user's choice holds across a re-render (another tab and back).
            await validation.GetByTestId("pr-test-run-toggle").ClickAsync();
            await Assertions.Expect(validation).Not.ToHaveAttributeAsync("open", "");
            await page.Locator("[data-testid=pr-tabs] [data-key=overview]").ClickAsync();
            await tab.ClickAsync();
            await Assertions.Expect(section).ToBeVisibleAsync(new() { Timeout = 60000 });
            await page.WaitForTimeoutAsync(1500);
            await Assertions.Expect(section.Locator($"[data-testid=pr-test-run][data-pipeline='{PipelineTestRunsArchive.Nightly}']")).ToHaveAttributeAsync("open", "");

            // The story carries the plain sentence.
            await page.Locator("[data-testid=pr-tabs] [data-key=flow]").ClickAsync();
            var story = page.GetByTestId("pr-story-details");
            await Assertions.Expect(story).ToBeVisibleAsync(new() { Timeout = 60000 });
            if (await story.GetAttributeAsync("open") is null) await story.Locator("summary").First.ClickAsync();
            await Assertions.Expect(page.Locator("[data-testid=pr-story-step]", new() { HasText = "aspire-validation builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1)." }))
                .ToHaveCountAsync(1, new() { Timeout = 60000 });

            // 390 px: no horizontal scroll.
            await page.SetViewportSizeAsync(390, 844);
            await tab.ClickAsync();
            await Assertions.Expect(section).ToBeVisibleAsync(new() { Timeout = 60000 });
            var overflow = await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth > document.documentElement.clientWidth + 1");
            overflow.Should().BeFalse("the Tests section fits a 390 px screen");
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-test-runs-390.png"), FullPage = true });

            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "pipe-test-runs-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    private static readonly string[] Services = ["SkoleService", "AutorisasjonService", "MeldingsutvekslerReceiver", "PersonService", "HendelseService", "TjenesteService"];

    /// <summary>M2LB's folders with pipelines like M2LB's (a disabled MSDO step, Trivy before the push, QA deploy, nightly QA re-scan).</summary>
    internal static byte[] PipelineArchive(string project)
    {
        var files = new Dictionary<string, string>
        {
            [$"{project}/{project}.slnx"] = "<Solution>" + string.Concat(Services.Select(x => $"<Project Path=\"{x}/{x}.csproj\" />")) + "</Solution>",
            [$"{project}/PersonService/Dockerfile"] = "FROM mcr.microsoft.com/dotnet/aspnet:8.0\nCOPY . /app\n",
            [$"{project}/Frontend/package.json"] = "{ \"name\": \"frontend\", \"version\": \"1.0.0\" }",
            [$"{project}/Frontend/src/main.ts"] = "export const app = 1;\n",
            [$"{project}/.pipeline/person-qa.yml"] = """
                trigger: none
                pool:
                  vmImage: ubuntu-latest
                stages:
                  - stage: Build
                    jobs:
                      - job: Image
                        steps:
                          - script: echo "MSDO is not enabled yet"
                            displayName: Microsoft Security DevOps (disabled)
                          - script: docker build -t person:$(Build.BuildId) PersonService
                            displayName: Build image
                          - script: trivy image --exit-code 1 --severity HIGH,CRITICAL person:$(Build.BuildId)
                            displayName: Trivy image scan
                          - script: docker push person:$(Build.BuildId)
                            displayName: Push image
                  - stage: DeployQa
                    jobs:
                      - deployment: DeployQa
                        environment: qa
                        strategy:
                          runOnce:
                            deploy:
                              steps:
                                - script: echo deploy
                """,
            [$"{project}/.pipeline/nightly-rescan.yml"] = """
                trigger: none
                schedules:
                  - cron: "30 3 * * *"
                    displayName: Nightly re-scan
                    branches:
                      include: [main]
                    always: true
                pool:
                  vmImage: ubuntu-latest
                jobs:
                  - job: qa
                    steps:
                      - script: trivy image --exit-code 1 person:latest
                        displayName: Trivy image re-scan
                """,
        };
        // Seeding reads the import's specification catalog, so the archive carries one specification (like M2LB's specs folders).
        files[$"{project}/PersonService/specs/001-pipeline/spec.md"] = """
            # Feature Specification: Person pipeline

            ## User Scenarios & Testing

            ### User Story 1 - Deploy safely (Priority: P1)

            **Acceptance Scenarios**:

            1. **Given** a change, **When** the pipeline runs, **Then** the image is scanned before it is pushed.

            ## Requirements

            - **FR-001**: The pipeline MUST scan the image before it is pushed.
            """;
        // The seeded plan belongs to M2LB: an import with its six service folders (whatever the archive is called).
        foreach (var x in Services)
        {
            files[$"{project}/{x}/{x}.csproj"] = "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";
            files[$"{project}/{x}/Program.cs"] = $"var app = WebApplication.Create(args); app.MapGet(\"/api/{x.ToLowerInvariant()}\", () => \"ok\"); app.Run();";
        }
        return AutomatedTestplanToolWorkflowTests.Zip(files);
    }
}
