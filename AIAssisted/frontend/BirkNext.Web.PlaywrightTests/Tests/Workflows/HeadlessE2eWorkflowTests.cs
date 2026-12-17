using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.GitSources;
using BirkNext.HeadlessE2E;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-14: Headless E2E end to end in the browser, with stand-ins only. Nothing outside this machine is contacted: the repository is a LOCAL
/// bare git repository made by the test (main refuses direct pushes, like Azure DevOps' branch policy), the QA Target Environment is a stand-in
/// on example.test, and no TRX from a real pipeline is used. The settings and the Git Sources link are put back at the end.
/// <list type="number">
/// <item>The menu has its own section «Headless E2E»; Oversikt lists the prerequisites and none of them is green before a push or a run.</item>
/// <item>Testflyter: «Barneprofil» with the test child from Test Data (B022-0059) and the part with no API as «Ikke dekket».</item>
/// <item>2026-12-15 (Oppsett removed): System Settings › Git Sources links the local repository with the role «Test automation»; Azure DevOps ›
/// Pipelines has no password field; Oversikt shows the active stand-in QA («Bruk det aktive miljøet») and the linked repository.</item>
/// <item>Generer og gjennomgå: the files and the library as its own group; «Godkjenn og send» says why it is disabled until a name is given; the
/// branch birknext/headless-e2e/… reaches the local repository and main is unchanged; no pull request link for a non-Azure DevOps repository.</item>
/// <item>Resultater: the plain empty state. Stable on open; no horizontal scroll at 1440 and 390 px; screenshots of every step.</item>
/// <item>Proof of concept (2026-12-14): Oversikt names one «Neste steg»; «Sjekk oppsettet» (on Oversikt since 2026-12-15) lists each check with a state and never
/// asks for a password; «Godkjenn og send» stays disabled with its reason until «Sjekk før sending» passed for this preview (the compile runs
/// dotnet build on this machine, nothing is sent).</item>
/// </list>
/// Phase 2 (Testflyter, second test; Testflyt 2026-12-14: «Ny testflyt fra testplan» with stand-in cases): saved real calls are a stand-in answer (the AQR store of this PC is not touched and no proxy session is
/// needed); a call that changes data cannot be chosen; «Foreslå flyt» adds a draft; the seeded «Barneprofil» is edited (a check off) on the real
/// backend, becomes «Utkast», is approved again («Godkjent») and BirkNext's flow is put back with «Reset to default» at the end.
/// «Ny flyt fra koden eller for hånd» reads a stand-in source answer (no import is touched): a mutation cannot be chosen and both buttons say
/// why they are disabled until an operation and a name are given.
/// Integration flows (third test, 2026-12-14): the seeded «Skolenærvær rapport» on the real backend — an «Utkast» marked «Integrasjon», its chain
/// with identities, wait limits («antatt» and «fra Terraform»), the stages BirkNext cannot observe, the receiver «Bekreftet indirekte» and
/// Bufdata «Ikke implementert»; «Godkjenn flyt» stays disabled with its reason (no child is
/// marked for integration flows). Test Data shows the integration card and Azure DevOps › Pipelines the ID-porten TEST names (never values). Resultater shows a stand-in nightly run
/// (a time-out) as a chain: Altinn, ID-porten and the pipeline are never contacted, and nothing is approved or saved.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class HeadlessE2eWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string SettingsKey = "birknext:frontend-analysis-settings";
    private static readonly Dictionary<string, string> ApiHeaders = new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "birknext-pw-headless-e2e-" + Guid.NewGuid().ToString("N")[..8]);

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { if (Directory.Exists(_root)) { foreach (var f in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(_root, true); } }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Git(string workingDirectory, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) start.ArgumentList.Add(a);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)}: {stderr}");
        return stdout.Trim();
    }

    /// <summary>A local bare «M2lbE2eTests» with one commit on main, and a pre-receive hook refusing pushes to main (TF402455, like Azure DevOps).</summary>
    private string CreateLocalRepository()
    {
        var remote = Path.Combine(_root, "M2lbE2eTests.git");
        Directory.CreateDirectory(_root);
        Git(_root, "init", "--bare", "-q", "-b", "main", remote);
        var seed = Path.Combine(_root, "seed");
        Git(_root, "clone", "-q", remote, seed);
        File.WriteAllText(Path.Combine(seed, "README.md"), "# M2lbE2eTests\n");
        Git(seed, "add", "-A");
        Git(seed, "-c", "user.name=Owner", "-c", "user.email=owner@example.no", "commit", "-q", "-m", "Initial");
        Git(seed, "push", "-q", "origin", "HEAD:refs/heads/main");
        File.WriteAllText(Path.Combine(remote, "hooks", "pre-receive"),
            "#!/bin/sh\nwhile read old new ref; do\n  if [ \"$ref\" = \"refs/heads/main\" ]; then echo \"TF402455: Pushes to this branch are not permitted\" >&2; exit 1; fi\ndone\nexit 0\n");
        return remote;
    }

    [BrowserFact]
    public async Task A_flow_is_generated_reviewed_and_sent_as_a_branch_to_a_local_repository_without_touching_main()
    {
        var remote = CreateLocalRepository();
        var mainBefore = Git(_root, "--git-dir", remote, "rev-parse", "main");
        await _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('{{SettingsKey}}', JSON.stringify({ activeProfileId: 'he-m2lb-qa', profiles: [
              { id: 'he-m2lb-qa', name: 'M2LB QA (stand-in)', environmentType: 'QA', targetUrl: 'https://m2lb-qa.example.test/', restBaseUrl: 'https://m2lb-qa-api.example.test/',
                authentication: { requiresAuthentication: false, authenticationType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "he").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var settingsBefore = "";
        string? linkBefore = null;
        try
        {
            // The shared context bar resolves Target Environments within the selected project. Give this isolated journey a small stand-in
            // project so its QA profile is offered there, without borrowing a developer's current project.
            var project = SyntheticProjects.NewName("PwHeadless");
            await SyntheticProjects.ImportAndUseAsync(page, project, SyntheticProjects.SpecificationArchive(project));

            // The test child comes from Test Data (the seeded «qa-testbarn»); put it back if an earlier run removed it.
            await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/seeds/test-data/qa-testbarn/restore-missing", new() { Headers = ApiHeaders });
            settingsBefore = await (await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/headless-e2e/settings", new() { Headers = ApiHeaders })).TextAsync();
            var savedSettings = JsonSerializer.Deserialize<HeadlessE2eSettingsView>(settingsBefore, Web)
                ?? throw new InvalidOperationException("Headless E2E settings were not returned by the local stand-in.");
            var identities = savedSettings.Identities.Where(i => !i.Primary && i.Name != "testbruker-begrenset")
                .Select(i => new HeadlessE2eIdentityInput(i.Name, i.Account))
                .Append(new HeadlessE2eIdentityInput("testbruker-begrenset", "testbruker-begrenset@example.test"))
                .ToArray();
            var configuredSettings = new HeadlessE2eSettingsUpdate(savedSettings.RepositoryUrl, savedSettings.TargetBranch,
                savedSettings.VariableGroup, savedSettings.TestAccount, savedSettings.Target, savedSettings.RoleConfirmedByUser, Identities: identities);
            var configured = await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/headless-e2e/settings",
                new() { Headers = new Dictionary<string, string>(ApiHeaders) { ["Content-Type"] = "application/json" },
                    DataString = JsonSerializer.Serialize(configuredSettings, Web) });
            configured.Status.Should().Be(200, "the journey configures its fake sign-in identity without a secret; response: {0}", await configured.TextAsync());
            var linkResponse = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/git-sources/test-automation", new() { Headers = ApiHeaders });
            linkBefore = linkResponse.Status == 200 ? await linkResponse.TextAsync() : null;

            await steps.RunAsync("Test Data: mark a synthetic child for the integration flow", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data?section=messages", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var messagesTab = page.GetByTestId("td-section-messages");
                await Assertions.Expect(messagesTab).ToBeVisibleAsync(new() { Timeout = 120000 });
                if (await messagesTab.GetAttributeAsync("aria-selected") != "true") await messagesTab.ClickAsync();
                await Assertions.Expect(page.GetByTestId("td-panel-messages")).ToBeVisibleAsync();
                var card = page.GetByTestId("td-headless-integration");
                await Assertions.Expect(card).ToBeVisibleAsync(new() { Timeout = 120000 });
                var child = card.GetByTestId("td-headless-child");
                var alias = await child.Locator("option").Nth(1).GetAttributeAsync("value");
                alias.Should().NotBeNullOrWhiteSpace("the local installation has a built-in synthetic Test-Norge child");
                await child.SelectOptionAsync(alias!);
                await card.GetByTestId("td-headless-child-marked").CheckAsync();
                await card.GetByTestId("td-headless-registrering").FillAsync(Guid.NewGuid().ToString("D"));
                await card.GetByTestId("td-headless-integration-save").ClickAsync();
                await Assertions.Expect(card.GetByTestId("td-headless-saved")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(card.GetByTestId("td-headless-child-mark")).ToBeVisibleAsync();
                return "synthetic child marked in the isolated Test Data store";
            });

            await steps.RunAsync("The menu has its own Headless E2E section; Oversikt is one readiness card, never Klar before a push or a run", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.Locator("nav a[href$='headless-e2e/review']").First).ToBeAttachedAsync(new() { Timeout = 120000 });
                var card = page.GetByTestId("he-readiness-card");
                await Assertions.Expect(card).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(card).Not.ToHaveAttributeAsync("data-state", "Checking", new() { Timeout = 60000 });
                var state = await card.GetAttributeAsync("data-state");
                state.Should().NotBe("Ready", "the repository, the secret, the sign-in and the pipeline are never green before BirkNext saw them");
                await Assertions.Expect(page.GetByTestId("he-readiness-pill")).ToHaveAttributeAsync("data-state", state!);
                var items = await card.GetByTestId("he-readiness-card-items").Locator("li").AllInnerTextsAsync();
                await Assertions.Expect(page.GetByTestId("he-no-results")).ToContainTextAsync("Resultater");
                if (state == "NotReady")
                    await Assertions.Expect(page.GetByTestId("he-next-step")).ToHaveCountAsync(0); // the card's first blocker is the next step
                else
                {
                    await Assertions.Expect(page.GetByTestId("he-next-step-action")).ToHaveCountAsync(1);
                    (await page.GetByTestId("he-next-step").GetAttributeAsync("data-key")).Should().NotBeNullOrEmpty("«Neste steg» always names one action");
                }
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-overview-1440.png"), FullPage = true });
                return state + ": " + string.Join(" | ", items.Select(i => i.Split('\n')[0].Trim()));
            });

            await steps.RunAsync("Stable on open (no flicker)", async () => (await StableRender.AssertStableAsync(page, "Headless E2E overview")).ToString());

            await steps.RunAsync("Testflyter: Barneprofil with B022-0059 from Test Data and the part with no API as «Ikke dekket»", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/flows", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=he-flow-row][data-flow='hl-e2e:barneprofil'] [data-testid=he-flow-open]").ClickAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/headless-e2e/flows\?flow=hl-e2e%3Abarneprofil$"));
                var flow = page.GetByTestId("he-flow");
                await Assertions.Expect(flow).ToContainTextAsync("Barneprofil", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("he-flow-row")).ToHaveCountAsync(0);
                await Assertions.Expect(flow.GetByTestId("he-flow-inputs")).ToContainTextAsync("B022-0059");
                await Assertions.Expect(flow.GetByTestId("he-flow-not-covered")).ToContainTextAsync("Ikke dekket");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flow-detail-1440.png"), FullPage = true });
                var count = await flow.GetByTestId("he-flow-step").CountAsync();
                await page.GetByTestId("he-flow-back").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-flow-table")).ToBeVisibleAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flows-1440.png"), FullPage = true });
                return count + " steps";
            });

            await steps.RunAsync("Git Sources: the local repository is linked with the role «Test automation»; no password or PAT field", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}{GitTestAutomation.LinkHref}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var card = page.GetByTestId("gss-test-automation");
                await Assertions.Expect(card.GetByTestId("gss-ta-url")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(card).ToContainTextAsync(GitTestAutomation.RoleLabel);
                await Assertions.Expect(card.GetByTestId("gss-ta-rules")).ToContainTextAsync("no personal access token");
                (await card.Locator("input[type=password]").CountAsync()).Should().Be(0, "git signs in with Git Credential Manager; BirkNext never asks for a PAT");
                await card.GetByTestId("gss-ta-url").FillAsync(remote);
                await card.GetByTestId("gss-ta-branch").FillAsync("main");
                await card.GetByTestId("gss-ta-save").ClickAsync();
                await Assertions.Expect(card.GetByTestId("gss-ta-notice")).ToContainTextAsync("Nothing was cloned or fetched", new() { Timeout = 60000 });
                await Assertions.Expect(card.GetByTestId("gss-ta-state")).ToHaveTextAsync("Linked");
                await Assertions.Expect(card.GetByTestId("gss-ta-repository")).ToHaveTextAsync(remote);
                await card.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-settings-git-sources-1440.png") });
                return remote;
            });

            await steps.RunAsync("Azure DevOps › Pipelines: variable group and identities by name only, no password field", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=azure-devops&tab=pipelines", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var section = page.GetByTestId("ado-section");
                await Assertions.Expect(section.GetByTestId("ado-pipelines-group")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(section.GetByTestId("ado-tab-pipelines")).ToHaveAttributeAsync("aria-selected", "true");
                (await section.Locator("input[type=password]").CountAsync()).Should().Be(0, "names only; the PAT is never used for Headless E2E");
                await Assertions.Expect(section.GetByTestId("ado-pipelines-identities")).ToContainTextAsync("E2E_TEST_PASSWORD");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-settings-ado-pipelines-1440.png"), FullPage = true });
                return await section.GetByTestId("ado-pipelines-variable-names-text").TextContentAsync() ?? "";
            });

            await steps.RunAsync("Oversikt: the stand-in QA chosen in the header is taken into use (no button) and the linked repository is the repository item's detail", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("context-bar-environment-trigger")).ToContainTextAsync("M2LB QA (stand-in)", new() { Timeout = 120000 });
                var card = page.GetByTestId("he-readiness-card");
                await Assertions.Expect(card).Not.ToHaveAttributeAsync("data-state", "Checking", new() { Timeout = 120000 });
                await card.GetByTestId("he-readiness-card-toggle").ClickAsync();
                var items = card.GetByTestId("he-readiness-card-items").Locator("li");
                var differs = items.Filter(new() { HasText = "Lagret QA-miljø er et annet" });
                if (await differs.CountAsync() > 0) await differs.GetByTestId("he-readiness-card-fix-action").ClickAsync(); // an earlier saved one: only on request
                await Assertions.Expect(items.Filter(new() { HasText = "QA-miljø" })).ToHaveCountAsync(0, new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByText("Bruk det aktive miljøet")).ToHaveCountAsync(0);
                await Assertions.Expect(page.GetByTestId("he-environment")).ToHaveCountAsync(0); // no separate box
                var settings = await (await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/headless-e2e/settings", new() { Headers = ApiHeaders })).TextAsync();
                settings.Should().Contain("M2LB QA (stand-in)", "the active QA is saved for Headless E2E");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-overview-environment-1440.png"), FullPage = true });
                return "Saved";
            });

            await steps.RunAsync("Sjekk oppsettet on Oversikt («Sjekk på nytt» in the readiness card): checked time shown, nothing about QA missing, no password asked", async () =>
            {
                var card = page.GetByTestId("he-readiness-card");
                await card.GetByTestId("he-readiness-card-check-again").ClickAsync();
                await Assertions.Expect(card.GetByTestId("he-readiness-card-checked")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(card).Not.ToHaveAttributeAsync("data-state", "Checking", new() { Timeout = 60000 });
                await Assertions.Expect(card.GetByTestId("he-readiness-card-items").Locator("li").Filter(new() { HasText = "QA-miljø" })).ToHaveCountAsync(0);
                (await page.Locator("[data-testid=he-page] input[type=password]").CountAsync()).Should().Be(0);
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-setup-check-1440.png"), FullPage = true });
                var items = await card.Locator("li").AllInnerTextsAsync();
                return (await card.GetAttributeAsync("data-state")) + ": " + string.Join(" | ", items.Select(i => i.Split('\n')[0].Trim()));
            });

            await steps.RunAsync("Generer og gjennomgå: files, the library as its own group, send disabled with its reason until a name is given", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("he-prepare")).ToBeEnabledAsync(new() { Timeout = 120000 });
                await page.GetByTestId("he-prepare").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-prepare-result")).ToBeVisibleAsync(new() { Timeout = 180000 });
                await Assertions.Expect(page.GetByTestId("he-branch")).ToContainTextAsync("birknext/headless-e2e/");
                (await page.GetByTestId("he-file").CountAsync()).Should().BeGreaterThan(0);
                await Assertions.Expect(page.GetByTestId("he-library-group")).ToBeAttachedAsync();
                await Assertions.Expect(page.GetByTestId("he-send")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("he-send-why")).Not.ToBeEmptyAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-review-1440.png"), FullPage = true });
                return await page.GetByTestId("he-branch").InnerTextAsync();
            });

            await steps.RunAsync("Sjekk før sending: «Godkjenn og send» says why until every check is green for this preview", async () =>
            {
                await page.GetByTestId("he-approved-by").FillAsync("Playwright");
                await Assertions.Expect(page.GetByTestId("he-send")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("he-send-why")).ToContainTextAsync("Sjekk før sending");
                await page.GetByTestId("he-send-check").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-send-check-summary")).ToHaveAttributeAsync("data-passed", "true", new() { Timeout = 360000 });
                var items = page.GetByTestId("he-send-check-items");
                foreach (var key in new[] { "approved", "testdata", "secrets", "lock", "compile" })
                    await Assertions.Expect(items.Locator($"[data-testid=he-check-item][data-key={key}]")).ToHaveAttributeAsync("data-state", "Ok");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-send-check-1440.png"), FullPage = true });
                return await page.GetByTestId("he-send-check-summary").InnerTextAsync();
            });

            await steps.RunAsync("Godkjenn og send: the branch is in the local repository, main is unchanged, no pull request link", async () =>
            {
                await Assertions.Expect(page.GetByTestId("he-send")).ToBeEnabledAsync(new() { Timeout = 30000 });
                await page.GetByTestId("he-send").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-send-result")).ToHaveAttributeAsync("data-sent", "true", new() { Timeout = 180000 });
                await Assertions.Expect(page.GetByTestId("he-no-pr-link")).ToBeVisibleAsync();
                var branches = Git(_root, "--git-dir", remote, "for-each-ref", "--format=%(refname:short)", "refs/heads");
                branches.Should().MatchRegex(new Regex("birknext/headless-e2e/\\d{8}-\\d{4}").ToString());
                Git(_root, "--git-dir", remote, "rev-parse", "main").Should().Be(mainBefore, "BirkNext never pushes to main");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-sent-1440.png"), FullPage = true });
                return branches.Replace('\n', ' ');
            });

            await steps.RunAsync("Resultater: the plain empty state before a TRX is imported", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/results", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("he-trx-input")).ToBeAttachedAsync(new() { Timeout = 120000 });
                return await page.GetByTestId("he-results").InnerTextAsync();
            });

            await steps.RunAsync("The old Oppsett address and ?tab=setup open Oversikt; the menu has no Oppsett", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/setup", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/headless-e2e$"), new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("he-readiness-card")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e?tab=setup", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page).ToHaveURLAsync(new Regex(@"/headless-e2e$"), new() { Timeout = 120000 });
                await Assertions.Expect(page.Locator("nav a[href$='headless-e2e/setup']")).ToHaveCountAsync(0);
                return page.Url;
            });

            await steps.RunAsync("No horizontal scroll at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("he-readiness-card")).ToBeVisibleAsync(new() { Timeout = 120000 });
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-390-overview.png"), FullPage = true });
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                return "ok";
            });

            steps.AssertAllPassed();
            pageErrors.Should().BeEmpty();
        }
        finally
        {
            // Put the settings and the Git Sources link back, so the next run (and the person's own setup) starts from what was there.
            try
            {
                if (linkBefore is not null && JsonSerializer.Deserialize<GitSourceLink>(linkBefore, Web) is { } before)
                    await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/git-sources/test-automation",
                        new() { Headers = new Dictionary<string, string>(ApiHeaders) { ["Content-Type"] = "application/json" },
                            DataString = JsonSerializer.Serialize(new GitTestAutomationRequest(GitTestAutomation.RepositoryOf(before), before.Branch), Web) });
                else
                {
                    // There was none: remove the link this test made (the link only; nothing else is touched).
                    var made = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/git-sources/test-automation", new() { Headers = ApiHeaders });
                    if (made.Status == 200 && JsonSerializer.Deserialize<GitSourceLink>(await made.TextAsync(), Web) is { } link)
                        await page.Context.APIRequest.DeleteAsync($"{BrowserTestServers.BackendUrl}/api/git-sources/links/{Uri.EscapeDataString(link.Id)}?environmentId={Uri.EscapeDataString(link.EnvironmentId)}",
                            new() { Headers = ApiHeaders });
                }
            }
            catch (PlaywrightException) { }
            if (settingsBefore.Length > 0)
            {
                try
                {
                    await page.Context.APIRequest.PutAsync($"{BrowserTestServers.BackendUrl}/api/headless-e2e/settings",
                        new() { Headers = new Dictionary<string, string>(ApiHeaders) { ["Content-Type"] = "application/json" }, DataString = settingsBefore });
                }
                catch (PlaywrightException) { }
            }
            await page.CloseAsync();
        }
    }

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>A Headless E2E API address with or without «?project=» (the pages send the selected project since Testflyt, 2026-12-14).</summary>
    private static System.Text.RegularExpressions.Regex Api(string path) => new($"/api/headless-e2e/{System.Text.RegularExpressions.Regex.Escape(path)}(\\?.*)?$");

    private static readonly Guid PwPlanId = Guid.Parse("7e2a6c1d-0b3f-4e8a-9c5d-1f2e3a4b5c6d");

    /// <summary>Stand-in testplan cases (Teknisk testing) and a stand-in «Lag testflyt» answer: no testplan of this PC is read or changed.</summary>
    private static async Task StubTestplanCasesAsync(IPage page, List<TestflowFromCasesRequest> sent)
    {
        var cases = new TestflowCasesView(null,
        [
            new(PwPlanId, "PW US 51990 Skoletjeneste",
            [
                new("pw-c1", "US51990-01", "Hent skoletjenesten", "US51990-01", TestflowReadinessState.Ready, "Klar for generering", "Kallet, Test Data og sjekkene kan brukes.", [], [], false, true, []),
                new("pw-c2", "US51990-02", "Lagre skoletjenesten", "US51990-02", TestflowReadinessState.NotReady, "Ikke klar", "Mangler: endrer data (mutation).", ["endrer data (mutation)"], [], false, true, []),
            ]),
        ]);
        var cover = new TestflowCoverView(1, "US51990-01", "Hent skoletjenesten", PwPlanId, "PW US 51990 Skoletjeneste", "pw-c1");
        var flow = new HeadlessE2eFlowView("hl-e2e:pw-skoletjeneste", "PW Skoletjeneste", "Stand-in.", "Hovedsaksbehandler", "Leser bare", "Ikke godkjent", [],
            [new(1, "Hent skoletjenesten", "/api/skole", "GraphQL", "POST", "/api/skole/graphql", "Skoletjeneste", "query Skoletjeneste { x }", null, [], ["Ingen feil"], "Testtilfelle:pw-c1") { Key = "s1", Case = cover }],
            [], [])
        { Source = "TestplanCases", SourceText = "Fra testplan", StateReason = "Ikke godkjent ennå.", Covers = [cover] };
        await page.RouteAsync(Api("testflow-cases"), r => r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(cases, Web) }));
        await page.RouteAsync(Api("flows/from-cases"), r =>
        {
            if (r.Request.PostData is { } body && JsonSerializer.Deserialize<TestflowFromCasesRequest>(body, Web) is { } request) sent.Add(request);
            return r.FulfillAsync(new() { Status = 200, ContentType = "application/json",
                Body = JsonSerializer.Serialize(new HeadlessE2eProposeResult(true, "Foreslått testflyt «PW Skoletjeneste» med 1 steg. Se over og godkjenn den.", flow, [], []), Web) });
        });
    }

    /// <summary>Stand-in saved calls (AQR › Real calls) and a stand-in proposal: nothing is read from or sent to QA.</summary>
    /// <summary>2026-12-15 (layout): «Ny testflyt» is one menu above the list; the chosen form opens as one card.</summary>
    private static async Task NewFlowAsync(IPage page, string kind, string formTestId)
    {
        await page.GetByTestId("he-new-flow-menu").ClickAsync(new() { Timeout = 120000 });
        await page.GetByTestId($"he-new-flow-from-{kind}").ClickAsync();
        await Assertions.Expect(page.GetByTestId(formTestId)).ToBeVisibleAsync();
    }

    private static async Task StubSavedCallsAsync(IPage page)
    {
        var at = DateTimeOffset.Parse("2026-12-14T08:00:00Z");
        var calls = new HeadlessE2eSavedCallsView("M2LB QA (stand-in)", null,
        [
            new("pw-search", "SearchBarn", "GraphQL", "Person", "POST", "/api/person/graphql", "SearchBarn", "Query", 200, at, true, null),
            new("pw-tjenester", "GetTjenesterForBarn", "GraphQL", "Tjeneste", "POST", "/api/tjeneste/graphql", "GetTjenesterForBarn", "Query", 200, at.AddMinutes(1), true, null),
            new("pw-mutation", "LagreNotat", "GraphQL", "Person", "POST", "/api/person/graphql", "LagreNotat", "Mutation", 200, at.AddMinutes(2), true,
                "Bare spørringer (query) kan være med i en testflyt som bare leser; en GraphQL-mutation endrer data."),
        ]);
        var flow = new HeadlessE2eFlowView("hl-e2e:pw-barn-og-tjenester", "PW Barn og tjenester", "Stand-in.", "Hovedsaksbehandler", "Leser bare", "Ikke godkjent",
            [new("child.birkId", "Testbarnets BirkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}", "B022-0059", null)],
            [new(1, "SearchBarn", "/api/person", "GraphQL", "POST", "/api/person/graphql", "SearchBarn", "query SearchBarn { x }", null, [], ["HTTP-status er 2xx"], "Lagret kall") { Key = "s1" }],
            [], [])
        { Source = "SavedCalls", SourceText = "Lagrede kall", StateReason = "Ikke godkjent ennå." };
        await page.RouteAsync(Api("saved-calls"), r => r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(calls, Web) }));
        await page.RouteAsync(Api("flows/propose"), r => r.FulfillAsync(new()
        {
            Status = 200, ContentType = "application/json",
            Body = JsonSerializer.Serialize(new HeadlessE2eProposeResult(true, "Foreslått testflyt «PW Barn og tjenester» med 1 steg. Se over og godkjenn den.", flow, [], []), Web),
        }));
    }

    /// <summary>A stand-in answer for the imported M2LB source: one page, two reads and a refused mutation (no Source Analysis snapshot is touched).</summary>
    private static async Task StubSourceAsync(IPage page)
    {
        var source = new HeadlessE2eSourceView(null, "M2LB (stand-in) · 14.12.2026",
            [
                new("graphql:person:barn", "barn", "GraphQL", "/api/person", "query", null, ["birkId"], "GraphQL/Person/Schema.graphql"),
                new("graphql:person:tjenester", "tjenester", "GraphQL", "/api/person", "query", null, ["barnId"], "GraphQL/Person/Schema.graphql"),
                new("graphql:person:endreBarn", "endreBarn", "GraphQL", "/api/person", "mutation", "En mutation endrer data og tas aldri med.", ["input"], "GraphQL/Person/Schema.graphql"),
            ],
            [new("Barneprofil", "Pages/Barneprofil.razor", ["graphql:person:barn", "graphql:person:tjenester"], 2, 0)]);
        await page.RouteAsync(Api("source"), r => r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(source, Web) }));
    }

    [BrowserFact]
    public async Task A_flow_is_proposed_from_saved_calls_and_the_seeded_flow_is_edited_and_approved_again()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "he-flows").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        const string seeds = "/api/seeds/headless-e2e-flows/flows";
        try
        {
            await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/seeds/test-data/qa-testbarn/restore-missing", new() { Headers = ApiHeaders });
            await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}{seeds}/reset-to-default", new() { Headers = ApiHeaders });
            await StubSavedCallsAsync(page);
            await StubSourceAsync(page);
            var fromCases = new List<TestflowFromCasesRequest>();
            await StubTestplanCasesAsync(page, fromCases);

            await steps.RunAsync("Testflyter: the table with source, status and last result; Barneprofil is «Fra BirkNext» and «Godkjent for kjøring»", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/flows", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var row = page.Locator("[data-testid=he-flow-row][data-flow='hl-e2e:barneprofil']");
                await Assertions.Expect(row).ToContainTextAsync("Forslag fra kode", new() { Timeout = 120000 });
                await Assertions.Expect(row.GetByTestId("he-flow-state")).ToHaveTextAsync("Godkjent for kjøring");
                await Assertions.Expect(row.Locator(".ui-seed-tag")).ToBeVisibleAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flows-table-1440.png"), FullPage = true });
                return await row.InnerTextAsync();
            });

            await steps.RunAsync("Stable on open (no flicker)", async () => (await StableRender.AssertStableAsync(page, "Headless E2E flows")).ToString());

            await steps.RunAsync("Ny testflyt fra lagrede kall: a mutation cannot be chosen; «Foreslå testflyt» says why until calls and a name are given; the draft is listed", async () =>
            {
                await NewFlowAsync(page, "calls", "he-new-flow");
                await Assertions.Expect(page.GetByTestId("he-call-pw-mutation")).ToBeDisabledAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=he-saved-call][data-call=pw-mutation]")).ToContainTextAsync("mutation endrer data");
                await Assertions.Expect(page.GetByTestId("he-propose")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("he-propose-why")).ToContainTextAsync("Velg minst ett lagret kall.");
                await page.GetByTestId("he-call-pw-search").CheckAsync();
                await page.GetByTestId("he-call-pw-tjenester").CheckAsync();
                await page.GetByTestId("he-new-flow-name").FillAsync("PW Barn og tjenester");
                await Assertions.Expect(page.GetByTestId("he-propose")).ToBeEnabledAsync();
                await page.GetByTestId("he-propose").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-flow-message")).ToContainTextAsync("Foreslått testflyt", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("he-new-flow")).ToHaveCountAsync(0);
                var row = page.Locator("[data-testid=he-flow-row][data-flow='hl-e2e:pw-barn-og-tjenester']");
                await Assertions.Expect(row.GetByTestId("he-flow-state")).ToHaveTextAsync("Utkast");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flows-proposed-1440.png"), FullPage = true });
                return await row.InnerTextAsync();
            });

            await steps.RunAsync("Ny testflyt fra testplan (stand-in cases): a case that is not ready cannot be chosen; «Lag testflyt» says why until a case and a name are given; the step shows its case", async () =>
            {
                await NewFlowAsync(page, "plan", "he-from-plan");
                await page.GetByTestId("he-from-plan-plan").SelectOptionAsync(PwPlanId.ToString());
                await Assertions.Expect(page.GetByTestId("he-plan-case")).ToHaveCountAsync(2, new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=he-plan-case][data-case=pw-c1] [data-testid=he-case-readiness]")).ToHaveTextAsync("Klar for generering");
                await Assertions.Expect(page.GetByTestId("he-plan-case-pw-c2")).ToBeDisabledAsync();
                await Assertions.Expect(page.Locator("[data-testid=he-plan-case][data-case=pw-c2]")).ToContainTextAsync("endrer data");
                await Assertions.Expect(page.GetByTestId("he-from-plan-make")).ToBeDisabledAsync();
                await page.GetByTestId("he-plan-case-pw-c1").CheckAsync();
                await page.GetByTestId("he-from-plan-name").FillAsync("PW Skoletjeneste");
                await Assertions.Expect(page.GetByTestId("he-from-plan-make")).ToBeEnabledAsync();
                await page.GetByTestId("he-from-plan-make").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-flow-message")).ToContainTextAsync("Foreslått testflyt «PW Skoletjeneste»", new() { Timeout = 60000 });
                fromCases.Should().ContainSingle().Which.CaseIds.Should().Equal("pw-c1");
                await page.GetByTestId("he-flow-open-new").ClickAsync();
                var card = page.Locator("[data-testid=he-flow][data-flow='hl-e2e:pw-skoletjeneste']");
                await Assertions.Expect(card.GetByTestId("he-step-case")).ToContainTextAsync("US51990-01");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flows-from-testplan-1440.png"), FullPage = true });
                return await card.GetByTestId("he-step-case").InnerTextAsync();
            });

            await steps.RunAsync("Ny testflyt fra koden eller for hånd: a mutation cannot be chosen; both buttons say why until an operation and a name are given", async () =>
            {
                await page.GetByTestId("he-flow-back").ClickAsync();
                await NewFlowAsync(page, "code", "he-from-code");
                await Assertions.Expect(page.GetByTestId("he-source-snapshot")).ToContainTextAsync("3 operasjoner", new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=he-code-operation][data-refused=true]")).ToHaveCountAsync(1);
                await Assertions.Expect(page.GetByTestId("he-op-graphql:person:endreBarn")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("he-code-propose-ops")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("he-code-manual")).ToBeDisabledAsync();
                await Assertions.Expect(page.GetByTestId("he-code-ops-why")).ToContainTextAsync("Velg minst én operasjon.");
                await page.GetByTestId("he-op-graphql:person:barn").CheckAsync();
                await Assertions.Expect(page.GetByTestId("he-code-ops-why")).ToContainTextAsync("Gi testflyten et navn.");
                await page.GetByTestId("he-code-name").FillAsync("PW fra kode");
                await Assertions.Expect(page.GetByTestId("he-code-propose-ops")).ToBeEnabledAsync();
                await Assertions.Expect(page.GetByTestId("he-code-manual")).ToBeEnabledAsync();
                await Assertions.Expect(page.GetByTestId("he-code-propose-page")).ToBeDisabledAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flows-from-code-1440.png"), FullPage = true });
                return await page.GetByTestId("he-code-page-why").InnerTextAsync();
            });

            await steps.RunAsync("Endre testflyt (real backend): Barneprofil is shared, so «Lag kopi» opens the copy; a check turned off makes the copy «Utkast»; «Godkjenn for kjøring» says why until a name is given", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/flows?flow=hl-e2e%3Abarneprofil", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var shared = page.Locator("[data-testid=he-flow][data-flow='hl-e2e:barneprofil']");
                await Assertions.Expect(shared.GetByTestId("he-edit")).ToBeDisabledAsync(new() { Timeout = 120000 });
                await shared.GetByTestId("he-copy").ClickAsync();
                await Assertions.Expect(page.GetByTestId("he-flow-message")).ToContainTextAsync("Kopien er et Utkast", new() { Timeout = 60000 });
                var card = page.GetByTestId("he-flow");
                (await card.GetAttributeAsync("data-flow")).Should().NotBe("hl-e2e:barneprofil", "the copy opens");
                await card.GetByTestId("he-edit").ClickAsync();
                var check = card.Locator("[data-testid^='he-edit-check-s1-']").First;
                await check.UncheckAsync();
                await card.GetByTestId("he-edit-save").ClickAsync();
                await Assertions.Expect(card).ToHaveAttributeAsync("data-state", "Utkast", new() { Timeout = 60000 });
                await Assertions.Expect(card.GetByTestId("he-approve")).ToBeDisabledAsync();
                await Assertions.Expect(card.GetByTestId("he-approve-why")).ToContainTextAsync("Skriv hvem som godkjenner.");
                (await card.Locator("[data-testid=he-flow-checks] li[data-enabled=false]").CountAsync()).Should().BeGreaterThan(0, "the check that is off is still listed");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-flows-edited-1440.png"), FullPage = true });
                var state = card.GetByTestId("he-flow-detail-state");
                (await state.GetAttributeAsync("title") ?? "").Should().Contain("Ikke godkjent", "the status badge carries the reason after the shared flow is copied and edited");
                return await state.GetAttributeAsync("title") ?? "";
            });

            await steps.RunAsync("Godkjenn for kjøring: the copy is «Godkjent for kjøring»", async () =>
            {
                var card = page.GetByTestId("he-flow");
                var id = await card.GetAttributeAsync("data-flow");
                await card.Locator("[data-testid^='he-approve-by-']").FillAsync("Playwright");
                await card.GetByTestId("he-approve").ClickAsync();
                await Assertions.Expect(card).ToHaveAttributeAsync("data-state", "Godkjent", new() { Timeout = 60000 });
                await Assertions.Expect(card.GetByTestId("he-flow-detail-state")).ToHaveTextAsync("Godkjent for kjøring");
                var reason = await card.GetByTestId("he-flow-detail-state").GetAttributeAsync("title") ?? "";
                await page.GetByTestId("he-flow-back").ClickAsync();
                await Assertions.Expect(page.Locator($"[data-testid=he-flow-row][data-flow='{id}'] [data-testid=he-flow-state]")).ToHaveTextAsync("Godkjent for kjøring");
                return reason;
            });

            await steps.RunAsync("No horizontal scroll on Testflyter at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/flows", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("he-flow-table")).ToBeVisibleAsync(new() { Timeout = 120000 });
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-390-flows.png"), FullPage = true });
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                return "ok";
            });

            steps.AssertAllPassed();
            pageErrors.Should().BeEmpty();
        }
        finally
        {
            // BirkNext's flow as shipped again (the seeding rule's «Reset to default» keeps flows a person made).
            try { await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}{seeds}/reset-to-default", new() { Headers = ApiHeaders }); }
            catch (PlaywrightException) { }
            await page.CloseAsync();
        }
    }

    /// <summary>A stand-in nightly run of «Skolenærvær rapport» that timed out on stage 2 (no pipeline, no TRX from Azure DevOps).</summary>
    private static async Task StubIntegrationRunAsync(IPage page)
    {
        var run = new HeadlessE2eRunView
        {
            Id = "pw-nightly", FileName = "headless-e2e.trx (stand-in)", ImportedAt = DateTimeOffset.Parse("2026-12-15T06:00:00Z"), RunStartedAt = DateTimeOffset.Parse("2026-12-15T03:00:00Z"),
            Flows =
            [
                new("hl-e2e:skolenaervaer-rapport", "Skolenærvær rapport", HeadlessE2eStatus.Blokkert, "Tidsavbrudd",
                    "Tidsavbrudd i «Altinn-instansen er avsluttet, 10 min». Siste tilstand: prosessen står på Task_1.",
                    [
                        new(1, "Send inn rapporten i Altinn TT02", HeadlessE2eStatus.Bestatt, "Rapporten er sendt inn") { Reference = "inst-6a1b2c3d", Elapsed = "4 s" },
                        new(2, "Altinn-instansen er avsluttet", HeadlessE2eStatus.Blokkert, "Tidsavbrudd etter 10 min.") { Reference = "inst-6a1b2c3d", Elapsed = "600 s" },
                        new(3, "MU har hentet rapporten", HeadlessE2eStatus.IkkeNadd, "Ikke nådd: stadium 2 stoppet kjeden."),
                        new(4, "M2LB-mottaket har levert rapporten til SkoleService", HeadlessE2eStatus.IkkeNadd, "Ikke nådd: stadium 2 stoppet kjeden."),
                    ])
                { IsIntegration = true, Coverage = "4 av 7 stadier kan observeres; 1 er ikke implementert ennå og er utenfor dommen" },
            ],
        };
        await page.RouteAsync(Api("runs"), r => r.Request.Method == "GET"
            ? r.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(new[] { run }, Web) })
            : r.AbortAsync());
    }

    [BrowserFact]
    public async Task The_seeded_integration_flow_shows_its_chain_cannot_be_approved_without_a_marked_child_and_a_nightly_run_reads_as_a_chain()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "he-integration").Attach();
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        try
        {
            await page.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/seeds/headless-e2e-flows/flows/reset-to-default", new() { Headers = ApiHeaders });
            await StubIntegrationRunAsync(page);

            await steps.RunAsync("Testflyter: «Skolenærvær rapport» is an Utkast marked «Integrasjon» with its chain, identities, wait limits, the indirect receiver and Bufdata «Ikke implementert»", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/flows", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var row = page.Locator("[data-testid=he-flow-row][data-flow='hl-e2e:skolenaervaer-rapport']");
                await Assertions.Expect(row.GetByTestId("he-flow-integration")).ToHaveTextAsync("Integrasjon", new() { Timeout = 120000 });
                await Assertions.Expect(row.GetByTestId("he-flow-state")).ToHaveTextAsync("Utkast");
                await row.GetByTestId("he-flow-open").ClickAsync();
                var card = page.Locator("[data-testid=he-flow][data-flow='hl-e2e:skolenaervaer-rapport']");
                await Assertions.Expect(card.GetByTestId("he-flow-stage")).ToHaveCountAsync(7);
                await Assertions.Expect(card.Locator("[data-testid=he-flow-stage][data-observable=true]")).ToHaveCountAsync(4);
                await Assertions.Expect(card.GetByTestId("he-stage-not-observable")).ToHaveCountAsync(2);
                await Assertions.Expect(card.GetByTestId("he-stage-not-implemented")).ToHaveCountAsync(1);
                await Assertions.Expect(card.Locator("[data-testid=he-flow-stage][data-stage='7'] [data-testid=he-stage-not-implemented]")).ToBeVisibleAsync();
                await Assertions.Expect(card.GetByTestId("he-stage-confirmed-by")).ToContainTextAsync("Bekreftet indirekte av stadium 6");
                await Assertions.Expect(card.GetByTestId("he-flow-coverage")).ToContainTextAsync("4 av 7");
                await Assertions.Expect(card.GetByTestId("he-flow-changes-data")).ToContainTextAsync("Endrer data i TT02/QA");
                (await card.GetByTestId("he-stage-wait-assumed").CountAsync()).Should().BeGreaterThan(0, "no measured time gives a wait limit yet");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-integration-flow-1440.png"), FullPage = true });
                return await card.GetByTestId("he-flow-coverage").InnerTextAsync();
            });

            await steps.RunAsync("Stable on open (no flicker)", async () => (await StableRender.AssertStableAsync(page, "Headless E2E integration flow")).ToString());

            await steps.RunAsync("«Godkjenn for kjøring» stays disabled with its reason until a child is marked for integration flows", async () =>
            {
                var card = page.Locator("[data-testid=he-flow][data-flow='hl-e2e:skolenaervaer-rapport']");
                var problems = card.GetByTestId("he-flow-problems");
                await Assertions.Expect(problems).ToBeVisibleAsync();
                var why = problems.Locator("details > summary");
                await Assertions.Expect(why).ToBeVisibleAsync();
                await why.ClickAsync();
                await Assertions.Expect(problems).ToContainTextAsync("integrasjonsflyter");
                await card.Locator("[data-testid^='he-approve-by-']").FillAsync("Playwright");
                await card.GetByTestId("he-confirm-creates-data").CheckAsync();
                await Assertions.Expect(card.GetByTestId("he-approve")).ToBeDisabledAsync();
                return await card.GetByTestId("he-approve-why").InnerTextAsync();
            });

            await steps.RunAsync("Test Data and Azure DevOps › Pipelines: the integration child card and the ID-porten TEST names, never values", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/test-data?section=messages#td-headless-integration", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var card = page.GetByTestId("td-headless-integration");
                await Assertions.Expect(card).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(card.GetByTestId("td-headless-reporter")).ToBeVisibleAsync();
                if (string.IsNullOrEmpty(await card.GetByTestId("td-headless-child").InputValueAsync()))
                    await Assertions.Expect(card.GetByTestId("td-headless-child-marked")).ToBeDisabledAsync();
                (await card.Locator("input[type=password]").CountAsync()).Should().Be(0);
                await card.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-test-data-integration-1440.png") });
                var reporter = await card.GetByTestId("td-headless-reporter").InnerTextAsync();

                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/admin/system-settings?section=azure-devops&tab=pipelines#ado-pipelines-idporten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var idporten = page.GetByTestId("ado-pipelines-idporten");
                await Assertions.Expect(idporten).ToBeVisibleAsync(new() { Timeout = 120000 });
                await page.GetByTestId("ado-pipelines-idporten-fold").Locator("summary").First.ClickAsync();
                await Assertions.Expect(idporten.GetByTestId("ado-pipelines-idporten-variables")).ToBeVisibleAsync();
                await Assertions.Expect(idporten.GetByTestId("ado-pipelines-idporten-names-text")).ToContainTextAsync("IDPORTEN_TEST_CLIENT_SECRET");
                await Assertions.Expect(idporten.GetByTestId("ado-pipelines-idporten-variables")).ToContainTextAsync("E2E_INTEGRATION_CHILD_PID");
                (await page.Locator("input[type=password]").CountAsync()).Should().Be(0);
                await idporten.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-integration-setup-1440.png") });

                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                // Never green before a nightly run showed it: the ID-porten TEST client is listed in the readiness card (missing or a limit).
                await Assertions.Expect(page.GetByTestId("he-readiness-card-items").Locator("li").Filter(new() { HasText = "ID-porten TEST-klient" })).ToHaveCountAsync(1, new() { Timeout = 120000 });
                return reporter;
            });

            await steps.RunAsync("Resultater (stand-in run): the chain with the followed reference, the time used, Blokkert as orange and later stages «Ikke nådd»", async () =>
            {
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/results", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var flow = page.Locator("[data-testid=he-flow-result][data-flow='hl-e2e:skolenaervaer-rapport']");
                await Assertions.Expect(flow.GetByTestId("he-flow-status")).ToHaveTextAsync("Blokkert · Tidsavbrudd", new() { Timeout = 120000 });
                await Assertions.Expect(flow.Locator("[data-testid=he-chain] [data-stage]")).ToHaveCountAsync(4);
                await Assertions.Expect(flow.Locator("[data-testid=he-chain] [data-stage='stadium-2']")).ToHaveAttributeAsync("data-state", "Blocked");
                await Assertions.Expect(flow.Locator("[data-testid=he-stage][data-stage='1']")).ToContainTextAsync("inst-6a1b2c3d");
                await Assertions.Expect(flow.Locator("[data-testid=he-stage][data-stage='4']")).ToContainTextAsync("Ikke nådd");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-integration-results-1440.png"), FullPage = true });
                return await flow.InnerTextAsync();
            });

            await steps.RunAsync("No horizontal scroll on Resultater at 1440 and 390 px", async () =>
            {
                var wide = await steps.NoHorizontalScrollAsync();
                await page.SetViewportSizeAsync(390, 844);
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/headless-e2e/results", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("he-chain")).ToBeVisibleAsync(new() { Timeout = 120000 });
                var narrow = await steps.NoHorizontalScrollAsync();
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "he-390-integration-results.png"), FullPage = true });
                wide.Should().BeTrue("no horizontal scroll at 1440 px");
                narrow.Should().BeTrue("no horizontal scroll at 390 px");
                return "ok";
            });

            steps.AssertAllPassed();
            pageErrors.Should().BeEmpty();
        }
        finally
        {
            await page.CloseAsync();
        }
    }
}
