using System.IO.Compression;
using System.Text;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// Change Traceability › Story closure check (2026-12-14) end to end on an isolated BirkNext whose Azure DevOps is the local stand-in
/// (<see cref="AzureDevOpsStandIn"/> with a synthetic story, reached through the DevelopmentBaseUrl seam; nothing external). A tester imports a
/// synthetic source, connects Azure DevOps in System Settings, checks user story 16843 and sees ONE verdict computed from the facts (never
/// greener than a row: the imported ZIP has no commit, so «Changed lines» is not verified and the verdict is «Ready with limits»), the PR's
/// «43/43» as «Reported», the pipeline run after the merge, creates the suggested Teknisk testing cases after the kit confirm (a re-check shows
/// them as created, never twice), copies the Norwegian comment (nothing posted: the stand-in records reads only), with no horizontal scroll at
/// 1440/390 px, a stable render and screenshots per step. Synthetic data only.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class StoryClosureCheckWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int StoryId = 16843;
    private const string MergeCommit = "4f1c2d3e4f5a6b7c8d9e0f1a2b3c4d5e6f7a8b9c";
    private BirkNextWebApplicationFixture _fixture = null!;

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    /// <summary>A synthetic monorepo: a pipeline, a runtime project and a test project (the story changes the pipeline and the test project).</summary>
    private static byte[] Archive(string name)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{name}/{path}").Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            Add("Proxy/azure-pipelines.yml", """
                trigger:
                  branches:
                    include: [ main ]
                  paths:
                    include: [ Proxy/* ]
                pool:
                  vmImage: ubuntu-latest
                steps:
                  - script: dotnet build Proxy/Proxy.csproj
                  - script: dotnet test Proxy/tests/Proxy.Tests/Proxy.Tests.csproj --logger trx
                  - script: dotnet list Proxy/Proxy.csproj package --vulnerable --include-transitive
                """);
            Add("Proxy/Proxy.csproj", """
                <Project Sdk="Microsoft.NET.Sdk.Web">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                </Project>
                """);
            Add("Proxy/tests/Proxy.Tests/Proxy.Tests.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup>
                  <ItemGroup><PackageReference Include="xunit" Version="2.9.3" /></ItemGroup>
                </Project>
                """);
            Add("Proxy/Program.cs", "var app = WebApplication.CreateBuilder(args).Build();\napp.Run();\n");
        }
        return buffer.ToArray();
    }

    private static AzureDevOpsStandIn.StandInStory Story()
    {
        var merged = DateTimeOffset.UtcNow.AddHours(-3);
        return new(StoryId, "Pipelines og sårbare pakker i Proxy", "Resolved", "<p>Pipelinene bygger og tester Proxy etter oppgraderingen.</p>",
            [new(101, "Fiks pipelines og pakkeversjoner", "completed", "Endringer:\n- Proxy.Tests: 43/43 tests passed\n- Oppdatert pipeline", merged, MergeCommit, ["Reviewer A"],
                ["Proxy/azure-pipelines.yml", "Proxy/tests/Proxy.Tests/Proxy.Tests.csproj"], [])],
            [new(7, "Proxy CI", "Proxy/azure-pipelines.yml")],
            [new(900, 7, "completed", "succeeded", "20261214.1", merged.AddMinutes(25), MergeCommit)]);
    }

    private static async Task<string> NoHorizontalScrollBothWidthsAsync(IPage page, JourneySteps steps)
    {
        await page.SetViewportSizeAsync(1440, 900);
        var wide = await steps.NoHorizontalScrollAsync();
        var wideWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        await page.SetViewportSizeAsync(390, 844);
        await page.WaitForTimeoutAsync(300);
        var narrow = await steps.NoHorizontalScrollAsync();
        var narrowWidth = await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth");
        await page.SetViewportSizeAsync(1440, 900);
        wide.Should().BeTrue($"no horizontal scroll at 1440 px (scrollWidth {wideWidth})");
        narrow.Should().BeTrue($"no horizontal scroll at 390 px (scrollWidth {narrowWidth})");
        return $"scrollWidth 1440→{wideWidth}, 390→{narrowWidth}";
    }

    private static async Task CheckStoryAsync(IPage page)
    {
        await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/implementation-traceability/story-closure", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByTestId("scc-work-item").FillAsync(StoryId.ToString(), new() { Timeout = 120000 });
        await page.GetByTestId("scc-project").FillAsync("M2LB");
        await page.GetByTestId("scc-check").ClickAsync();
        await Assertions.Expect(page.GetByTestId("scc-headline")).ToBeVisibleAsync(new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("scc")).ToHaveAttributeAsync("aria-busy", "false", new() { Timeout = 120000 });
    }

    [BrowserFact(AzureDevOpsStandIn.PortVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_tester_checks_whether_a_story_can_be_closed_creates_the_suggested_cases_after_confirming_and_copies_the_comment()
    {
        await using var ado = new AzureDevOpsStandIn(AzureDevOpsStandIn.ConfiguredPort!.Value);
        ado.Story = Story();
        ado.Start();
        await _fixture.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "scc").Attach();
        var project = SyntheticProjects.NewName("PwClosure");

        await steps.RunAsync("Import the synthetic source", async () =>
        {
            await SyntheticProjects.ImportAndUseAsync(page, project, Archive(project));
            return project;
        });

        await steps.RunAsync("Connect Azure DevOps (stand-in) in System Settings", async () =>
        {
            // 2026-12-15: the connection is on System Settings › Azure DevOps › Connection (was «Azure DevOps – Test Plans»).
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=azure-devops&tab=connection", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.GetByTestId("ado-section").Locator("#ado-title")).ToHaveTextAsync("Source control & work items", new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("ado-tab-connection")).ToHaveAttributeAsync("aria-selected", "true");
            // 2026-12-14: the title renders before the connections are read; deciding then skipped «Add a connection» and waited for a check
            // button that never came. Decide once the section says which state it is in.
            await page.Locator("[data-testid=ats-no-connection], [data-testid=ats-check]").First.WaitForAsync(new() { Timeout = 60000 });
            if (await page.GetByTestId("ats-no-connection").IsVisibleAsync())
            {
                await page.GetByTestId("ats-org").FillAsync(AzureDevOpsStandIn.Organization);
                await page.GetByTestId("ats-pat").FillAsync("fake-pat-for-the-local-stand-in-0000000000000000000000");
                await page.GetByTestId("ats-add-save").ClickAsync();
            }
            await page.GetByTestId("ats-check").ClickAsync(new() { Timeout = 60000 });
            await Assertions.Expect(page.GetByTestId("ats-check-result")).ToHaveTextAsync($"Connected to {AzureDevOpsStandIn.Organization}.", new() { Timeout = 60000 });
            return "connected";
        });

        await steps.RunAsync("Open Story Closure Check from the menu", async () =>
        {
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var link = page.Locator("a.nav-link[href='implementation-traceability/story-closure']");
            if (await link.CountAsync() == 0)
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/implementation-traceability/story-closure", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            else
                await link.First.ClickAsync();
            await Assertions.Expect(page.GetByTestId("scc-setup")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("scc-check-why")).ToContainTextAsync("Enter the user story's work item id");
            (await page.GetByTestId("scc-check").IsDisabledAsync()).Should().BeTrue("the button says why it is disabled");
            return "setup above the action; disabled with a reason";
        });

        await steps.RunAsync("Check the story: one verdict from the facts", async () =>
        {
            await CheckStoryAsync(page);
            var verdict = await page.GetByTestId("scc-result").GetAttributeAsync("data-verdict");
            verdict.Should().Be("ReadyWithLimits", "the imported ZIP has no commit, so «Changed lines» is not verified — never Ready");
            await Assertions.Expect(page.GetByTestId("scc-headline")).ToContainTextAsync("Ready with limits");
            await Assertions.Expect(page.Locator("[data-check=pipe-proxy-ci]")).ToHaveAttributeAsync("data-closure-status", "Verified");
            await Assertions.Expect(page.Locator("[data-check=pr-101]")).ToHaveAttributeAsync("data-closure-status", "Verified");
            await Assertions.Expect(page.Locator("[data-check=pr-101-claims]")).ToHaveAttributeAsync("data-closure-status", "Reported");
            await Assertions.Expect(page.Locator("[data-check=pr-101-claims]")).ToContainTextAsync("43/43");
            await Assertions.Expect(page.Locator("[data-check=impl-lines]")).ToHaveAttributeAsync("data-closure-status", "NotVerified");
            (await page.Locator("[data-check=impl-files]").GetAttributeAsync("data-closure-status")).Should().NotBe("Failed", "the changed files are in the imported ZIP");
            await Assertions.Expect(page.Locator("[data-check=manual]")).ToContainTextAsync("technical verification only");
            await Assertions.Expect(page.GetByTestId("scc-summary")).ToContainTextAsync("Checked");
            await StableRender.AssertStableAsync(page, "story closure result");
            return $"verdict {verdict}; {await page.GetByTestId("scc-headline").InnerTextAsync()}";
        });

        await steps.RunAsync("No horizontal scroll at 1440 and 390 px", () => NoHorizontalScrollBothWidthsAsync(page, steps));

        await steps.RunAsync("Create the suggested cases in Teknisk testing after the confirm", async () =>
        {
            var cases = await page.GetByTestId("scc-case").CountAsync();
            cases.Should().BeGreaterThan(0);
            await page.GetByTestId("scc-create-cases").ClickAsync();
            await Assertions.Expect(page.GetByTestId("ui-confirm-message")).ToContainTextAsync($"Lukkesjekk US {StoryId}", new() { Timeout = 30000 });
            await page.GetByTestId("ui-confirm-ok").ClickAsync();
            await Assertions.Expect(page.GetByTestId("scc-cases-notice")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.Locator("[data-testid=scc-case][data-created=false]")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            return $"{cases} case(s) created; {await page.GetByTestId("scc-cases-notice").InnerTextAsync()}";
        });

        await steps.RunAsync("Checking again shows the cases as created, never twice", async () =>
        {
            await page.GetByTestId("scc-recheck").ClickAsync();
            await Assertions.Expect(page.GetByTestId("scc")).ToHaveAttributeAsync("aria-busy", "false", new() { Timeout = 120000 });
            await Assertions.Expect(page.Locator("[data-testid=scc-case][data-created=false]")).ToHaveCountAsync(0, new() { Timeout = 60000 });
            (await page.GetByTestId("scc-create-cases").IsDisabledAsync()).Should().BeTrue();
            await Assertions.Expect(page.GetByTestId("scc-create-why")).ToContainTextAsync("already exists");
            return "all created; button disabled with the reason";
        });

        await steps.RunAsync("Copy the Norwegian comment (nothing is posted)", async () =>
        {
            await Assertions.Expect(page.GetByTestId("scc-comment-text")).ToContainTextAsync($"Lukkesjekk for brukerhistorie {StoryId}");
            await Assertions.Expect(page.GetByTestId("scc-comment-text")).ToContainTextAsync("Rapportert av utvikler (ikke verifisert av BirkNext):");
            await page.GetByTestId("scc-comment-copy").ClickAsync();
            await Assertions.Expect(page.GetByTestId("scc-comment-status")).ToHaveAttributeAsync("data-copied", "true", new() { Timeout = 10000 });
            var clip = await page.EvaluateAsync<string>("() => navigator.clipboard.readText()");
            clip.Should().StartWith($"Lukkesjekk for brukerhistorie {StoryId}");
            ado.WriteCount.Should().Be(0, "the check only reads Azure DevOps; the comment is copied, never posted");
            return $"{clip.Split('\n').Length} lines copied; {ado.StoryReads.Count} reads, 0 writes";
        });

        await steps.RunAsync("Change Traceability links to the check", async () =>
        {
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/implementation-traceability", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var tab = page.GetByTestId("ct-view-closure");
            if (await tab.CountAsync() == 0) return "Change Traceability is switched off here: no tab (as designed)";
            await tab.ClickAsync();
            await Assertions.Expect(page.GetByTestId("scc-setup")).ToBeVisibleAsync(new() { Timeout = 60000 });
            return "tab opens the check";
        });

        steps.AssertAllPassed();
    }
}
