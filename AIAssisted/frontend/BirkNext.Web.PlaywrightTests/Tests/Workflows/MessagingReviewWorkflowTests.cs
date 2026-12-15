using System.IO.Compression;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14 Messaging Review (Verktøy) in a real browser. A tester imports a synthetic «Shop» (journey-data/messaging-review/source: two
/// services on Wolverine over Azure Service Bus and their Service Bus in Terraform for qa, tt02 and prod; zipped in memory at test time, never
/// into testdata) as a new project, then: the menu has Messaging Review under Verktøy; Handlers shows the handlers with their policies and
/// file:line, the default-policy text, the findings and the Terraform match per environment without production; Checks says it never
/// touches QA above the Run button and runs the stand-in; Testplans shows the seeded «Meldinger røyktest» and «Record in testplans» writes
/// the stand-in result once; no horizontal scroll at 1440 and 390 px; no flicker; screenshots. No message is sent anywhere.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class MessagingReviewWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Journey = "messaging-review";
    private BirkNextWebApplicationFixture _fixture = null!;

    /// <summary>Everything production in the synthetic Terraform: none of it may reach the page.</summary>
    private static readonly string[] Production = ["reconcile-prod", "sb-shop-prod", "rg-shop-prod", "prod.tfvars", "infra/prod/"];

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    /// <summary>journey-data/messaging-review/source of the repository (BIRKNEXT_REPOSITORY_ROOT, or found by walking up).</summary>
    private static string SourceFolder()
    {
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } repo && Directory.Exists(Path.Combine(repo, "journey-data", Journey, "source")))
            return Path.Combine(repo, "journey-data", Journey, "source");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", Journey, "source"))) return Path.Combine(dir.FullName, "journey-data", Journey, "source");
        throw new DirectoryNotFoundException($"journey-data/{Journey}/source not found (set BIRKNEXT_REPOSITORY_ROOT).");
    }

    /// <summary>The synthetic source as a ZIP under a project-named root (the same files build-messaging-zip.ps1 zips).</summary>
    private static byte[] Zip(string project)
    {
        var root = SourceFolder();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                zip.CreateEntryFromFile(file, $"{project}/" + Path.GetRelativePath(root, file).Replace('\\', '/'));
        return buffer.ToArray();
    }

    [BrowserFact]
    public async Task A_tester_reviews_the_messaging_runs_the_stand_in_and_records_the_smoke_test()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "msg").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwMsg");
        var frontend = BrowserTestServers.FrontendUrl;
        try
        {
            await steps.RunAsync("Import the synthetic shop as a new project", async () =>
            {
                await SyntheticProjects.ImportAndUseAsync(page, project, Zip(project));
                return project;
            });

            await steps.RunAsync("Messaging Review is under Verktøy", async () =>
            {
                await page.GotoAsync($"{frontend}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.GetByTestId("nav-workspace-view").SelectOptionAsync(new SelectOptionValue { Label = "Technical Testing" });
                var link = page.Locator("nav a[href$='messaging-review']").First;
                await Assertions.Expect(link).ToBeVisibleAsync(new() { Timeout = 120000 });
                await link.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/messaging-review"), new() { Timeout = 60000 });
                return "Verktøy › Messaging Review";
            });

            await steps.RunAsync("Handlers: policies with file:line, the default policy, the findings", async () =>
            {
                await Assertions.Expect(page.GetByTestId("mr-handlers")).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.Locator("[data-testid=mr-page] h1").First).ToHaveTextAsync("Messaging Review", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("mr-evidence")).ToContainTextAsync("Wolverine", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("mr-evidence")).ToContainTextAsync("Azure Service Bus");
                await Assertions.Expect(page.GetByTestId("mr-readiness-pill")).ToContainTextAsync("Ready with limits", new() { Timeout = 60000 });
                var payments = page.Locator("[data-testid=mr-handler][data-handler='PaymentReceivedHandler.Handle']");
                await Assertions.Expect(payments).ToContainTextAsync("Handlers.cs:");
                await Assertions.Expect(page.Locator("[data-testid=mr-handler][data-handler='InvoiceCreatedHandler.Handle']")).ToContainTextAsync("No error policy");
                var findings = page.GetByTestId("mr-findings");
                await Assertions.Expect(findings.Locator("[data-testid=mr-finding][data-finding^='no-outbox:']").First).ToBeVisibleAsync();
                await Assertions.Expect(findings.Locator("[data-testid=mr-finding][data-finding^='unbounded:']").First).ToBeVisibleAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "msg-handlers-1440.png"), FullPage = true });
                return $"{await StableRender.AssertStableAsync(page, "Messaging Review after load")}";
            });

            await steps.RunAsync("Queues and topics against Terraform, production never shown", async () =>
            {
                await page.GetByTestId("mr-extra-queues").ClickAsync();
                var broker = page.GetByTestId("mr-broker");
                await Assertions.Expect(broker).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=mr-broker-row][data-entity='payments']")).ToHaveAttributeAsync("data-state", "Matches", new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=mr-broker-row][data-entity='shipping-orders']")).ToHaveAttributeAsync("data-state", "InCodeNotInTerraform");
                await Assertions.Expect(page.Locator("[data-testid=mr-broker-row][data-entity='legacy-export']")).ToHaveAttributeAsync("data-state", "InTerraformNotInCode");
                await Assertions.Expect(page.GetByTestId("mr-broker-note")).ToHaveAttributeAsync("title", new Regex("Production is not shown"));
                var html = await page.GetByTestId("mr-page").InnerHTMLAsync();
                foreach (var value in Production) html.Should().NotContain(value, "production never reaches the page");
                return "Matches / In code, not in Terraform / In Terraform, not used in code; production hidden";
            });

            await steps.RunAsync("Checks: never QA, above the Run button; the stand-in runs", async () =>
            {
                await page.GetByTestId("mr-extra-checks").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("view=checks"), new() { Timeout = 60000 });
                var honesty = page.GetByTestId("mr-never-qa");
                await Assertions.Expect(honesty).ToContainTextAsync("Stand-in only, never QA", new() { Timeout = 60000 });
                var honestyBox = await honesty.BoundingBoxAsync();
                var runBox = await page.GetByTestId("mr-run").BoundingBoxAsync();
                honestyBox!.Y.Should().BeLessThan(runBox!.Y, "setup and explanation sit above the action");
                await page.GetByTestId("mr-run").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mr-check")).ToHaveCountAsync(5, new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=mr-check][data-check=msg-outbox]")).ToHaveAttributeAsync("data-result", "Failed");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "msg-checks-1440.png"), FullPage = true });
                return (await page.GetByTestId("mr-run-summary").InnerTextAsync()).Trim();
            });

            await steps.RunAsync("Testplans: «Meldinger røyktest» is seeded and the stand-in result is recorded once", async () =>
            {
                await page.GetByTestId("mr-extra-testplans").ClickAsync();
                var plan = page.Locator("[data-testid=mr-tp-plan]", new() { HasText = "Meldinger røyktest" }).First;
                await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
                var outbox = plan.Locator("[data-testid=mr-tp-case]", new() { HasText = "(outbox)" }).First;
                await Assertions.Expect(outbox).ToHaveAttributeAsync("data-recorded", "None", new() { Timeout = 60000 });
                await page.GetByTestId("mr-tp-record").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mr-tp-notice")).ToContainTextAsync("Recorded", new() { Timeout = 60000 });
                await Assertions.Expect(outbox).ToHaveAttributeAsync("data-recorded", new Regex("Passed|Failed"), new() { Timeout = 60000 });
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "msg-testplans-recorded.png"), FullPage = true });
                await page.GetByTestId("mr-tp-record").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mr-tp-notice")).ToContainTextAsync("already recorded", new() { Timeout = 60000 });
                return "recorded once; a second click adds nothing";
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                await page.GetByTestId("mr-extra-handlers").ClickAsync();
                await Assertions.Expect(page.GetByTestId("mr-handlers")).ToBeVisibleAsync(new() { Timeout = 60000 });
                var wide = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.WaitForTimeoutAsync(300);
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "msg-handlers-390.png"), FullPage = true });
                await page.GetByTestId("mr-extra-checks").ClickAsync();
                var narrowChecks = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(1440, 900);
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                narrowChecks.Should().BeTrue("no horizontal scroll on Checks at 390 px");
                return "1440 and 390 px fit";
            });

            pageErrors.Should().BeEmpty();
        }
        finally
        {
            await page.CloseAsync();
        }
    }
}
