using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12: two Integration Quality Review journeys that were «open only» because they needed M2LB QA, made runnable on the isolated stack
/// with the REAL M2LB import (M2LB.zip + M2LB.Common.zip) and LOCAL STAND-INS only — nothing contacts M2LB QA/DEV, TT02 or Azure.
/// <list type="bullet">
/// <item>A — Skolenærvær › Verifisering › Runtime Message Verification: the tester sets up the MM and Skolenærværsrapport integrations and the
/// telemetry source of their platform in Target Environment › Integrations (as the panel's provider rows ask), then verifies two message ids.
/// The isolated API reads MM / Skoletjenesten events from the synthetic file
/// <c>AIAssisted/testdata/journeys/iqr-message-verification/message-telemetry.json</c> (<c>BirkNext:LocalMessageTelemetryFile</c>, Local Tester Mode
/// only, set by <c>run-workflow-tests.ps1</c> for this class) and the panel must say «local stand-in» wherever it shows that evidence.</item>
/// <item>B — «Prepare test» from a finding: an Event Hub integration whose consumer contract requires a field the producer contract does not
/// define (a realistic contract fault, synthetic JSON Schemas from <c>AIAssisted/testdata/journeys/iqr-prepare-test/</c>) gives an IQR finding;
/// the finding is prepared into a new technical testplan, the case opens in Technical Testing with the finding as its origin, and «Åpne funnet»
/// goes back to exactly that IQR run. The review is scoped to that integration, which has no platform, so no probe is made.</item>
/// </list>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class IqrLocalVerificationTests(ITestOutputHelper output) : IAsyncLifetime
{
    public const string TelemetryFileVariable = "BIRKNEXT_LOCAL_MESSAGE_TELEMETRY_FILE";
    private const string DeliveredId = "5b1e2c4d-7a8f-4c3b-9d2e-1f0a6b7c8d01";
    private const string RejectedId = "5b1e2c4d-7a8f-4c3b-9d2e-1f0a6b7c8d02";
    private const string SyntheticWorkspace = "0f3c2b1a-5d4e-4f60-8a7b-9c0d1e2f3a4b";
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-iqrlocal-" + Guid.NewGuid().ToString("N")[..8]);

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";
    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private async Task<IPage> OpenAsync()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.Dialog += async (_, dialog) => await dialog.DismissAsync();
        page.PageError += (_, error) => output.WriteLine($"[page error] {page.Url}: {error}");
        page.Console += (_, message) => { if (message.Type == "error") output.WriteLine($"[console error] {page.Url}: {message.Text}"); };
        return page;
    }

    /// <summary>The tester's saved Target Environment (System Settings keeps them in the browser), made the active one.</summary>
    private static async Task UseEnvironmentAsync(IPage page, string id, string name, string type, string url)
    {
        await page.GotoAsync(Url(""), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var settings = JsonSerializer.Serialize(JsonSerializer.Serialize(new
        {
            profiles = new[] { new { id, name, environmentType = type, targetUrl = url, authentication = new { requiresAuthentication = false, authenticationType = "None" }, integrations = Array.Empty<object>() } },
            activeProfileId = id,
        }));
        await page.EvaluateAsync($"() => localStorage.setItem('birknext:frontend-analysis-settings', {settings})");
    }

    private static async Task OpenIntegrationsAsync(IPage page)
    {
        await TargetEnvironmentSettingsPage.OpenAsync(page, "tab=integrations");
        await Assertions.Expect(page.Locator("[data-testid=ip-add], [data-testid=ip-empty-add]").First).ToBeVisibleAsync(new() { Timeout = 120000 });
    }

    /// <summary>«+ Add» (or «Add manually» while the catalog is empty) → the editor, filled as a tester would → Save. Returns the new row's id.</summary>
    private static async Task<string> AddIntegrationAsync(IPage page, string name, string kind, string topic, string producer, string consumer, string? platform = null)
    {
        var before = await page.GetByTestId("ip-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.integrationId)");
        await page.Locator("[data-testid=ip-add], [data-testid=ip-empty-add]").First.ClickAsync();
        await Assertions.Expect(page.GetByTestId("ip-editor")).ToBeVisibleAsync(new() { Timeout = 60000 });
        await page.GetByTestId("ip-edit-name").FillAsync(name);
        await page.GetByTestId("ip-edit-kind").SelectOptionAsync(kind);
        await page.GetByTestId("ip-edit-topic").FillAsync(topic);
        if (platform is not null)
        {
            var value = await page.GetByTestId("ip-edit-platform").EvaluateAsync<string?>("(s, t) => [...s.options].find(o => o.textContent.includes(t))?.value ?? null", platform);
            value.Should().NotBeNull($"the platform «{platform}» is offered in the editor");
            await page.GetByTestId("ip-edit-platform").SelectOptionAsync(value!);
        }
        await page.GetByTestId("ip-edit-producer").FillAsync(producer);
        await page.GetByTestId("ip-edit-consumer").FillAsync(consumer);
        await page.GetByTestId("ip-edit-consumer").PressAsync("Tab");
        await page.GetByTestId("ip-edit-save").ClickAsync();
        await Assertions.Expect(page.GetByTestId("ip-save-status")).ToHaveAttributeAsync("data-state", "Saved", new() { Timeout = 60000 });
        await Assertions.Expect(page.GetByTestId("ip-editor")).ToHaveCountAsync(0, new() { Timeout = 30000 });
        await Assertions.Expect(page.GetByTestId("ip-row")).ToHaveCountAsync(before.Length + 1, new() { Timeout = 60000 });
        var after = await page.GetByTestId("ip-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.integrationId)");
        return after.Except(before).Single();
    }

    private static async Task OpenVerificationAsync(IPage page)
    {
        await page.GotoAsync(Url("integration-quality-review?view=skolenaervaer&tab=message-verification"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByTestId("snt-subtab-message-verification")).ToHaveAttributeAsync("aria-current", "page", new() { Timeout = 240000 });
        await Assertions.Expect(page.Locator("[data-testid=mvp-form], [data-testid=mvp-unavailable]").First).ToBeVisibleAsync(new() { Timeout = 240000 });
    }

    /// <summary>Enters the message id the tester has, the expected outcome and the window, and collects the evidence.</summary>
    private static async Task<ILocator> VerifyAsync(IPage page, string messageId, string expected, int historyBefore)
    {
        if (!await page.GetByTestId("mvp-message").IsVisibleAsync() && await page.GetByTestId("mvp-manual").CountAsync() > 0) await page.GetByTestId("mvp-manual").ClickAsync();
        await page.GetByTestId("mvp-expected").SelectOptionAsync(expected);
        await page.GetByTestId("mvp-window").SelectOptionAsync("24");
        await page.GetByTestId("mvp-message").FillAsync(messageId);
        await page.GetByTestId("mvp-message").PressAsync("Tab");
        await Assertions.Expect(page.GetByTestId("mvp-verify")).ToBeEnabledAsync(new() { Timeout = 60000 });
        await page.GetByTestId("mvp-verify").ClickAsync();
        var result = page.GetByTestId("mvp-result");
        await Assertions.Expect(result.Locator("h3")).ToHaveTextAsync($"MU message {messageId}", new() { Timeout = 120000 });
        await Assertions.Expect(page.GetByTestId("mvp-history-row")).ToHaveCountAsync(historyBefore + 1, new() { Timeout = 60000 });
        return result;
    }

    private static async Task<Dictionary<string, string>> AssertionVerdictsAsync(ILocator result)
    {
        var ids = await result.GetByTestId("mvp-assertion").EvaluateAllAsync<string[][]>("rs => rs.map(r => [r.dataset.id, r.dataset.verdict])");
        return ids.ToDictionary(pair => pair[0], pair => pair[1]);
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable, TelemetryFileVariable)]
    public async Task Runtime_message_verification_reads_the_local_stand_in_labels_it_and_stores_delivered_and_rejected_verdicts()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "iqr-local-mv").Attach();
        try
        {
            await steps.RunAsync("The real M2LB (with M2LB.Common) is the current project", async () =>
            {
                await RealM2lb.EnsureCurrentAsync(page, _folder, output);
                return "M2LB current";
            });

            // The M2LB DEV Target Environment: its integration template (catalog configuration only) carries the M2LB DEV Service Bus platform.
            // Nothing below contacts it: the isolated API has Azure off, no review/probe is run in this journey, and the browser is network-guarded.
            await steps.RunAsync("Target Environment M2LB DEV › Integrations: the M2LB DEV setup template is reviewed and applied", async () =>
            {
                await UseEnvironmentAsync(page, "iqrlocal-m2lb-dev", "M2LB DEV (local journey)", "Development", "https://m2lbdev.bufetat.no/");
                await TargetEnvironmentSettingsPage.OpenAsync(page, "tab=integrations");
                await Assertions.Expect(page.GetByTestId("ip-template")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await page.GetByTestId("ip-template-review").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ip-template-overwritten")).ToContainTextAsync("0 existing values overwritten", new() { Timeout = 30000 });
                await page.GetByTestId("ip-template-apply").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ip-template-applied")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ip-row").First).ToBeVisibleAsync(new() { Timeout = 60000 });
                return $"{await page.GetByTestId("ip-row").CountAsync()} integration(s) after applying";
            });

            await steps.RunAsync("Before setup, the verification panel says MM and Skoletjenesten evidence is not configured (and why)", async () =>
            {
                await OpenVerificationAsync(page);
                await Assertions.Expect(page.GetByTestId("mvp-form")).ToBeVisibleAsync();
                var rows = page.GetByTestId("mvp-provider");
                var texts = (await rows.AllInnerTextsAsync()).Select(Flat).ToArray();
                var mm = texts.Single(t => t.StartsWith("MM outcome events"));
                var skole = texts.Single(t => t.StartsWith("Skoletjenesten intake log"));
                mm.Should().Contain("No enabled Integration Quality Review integration names MM");
                skole.Should().Contain("No enabled Integration Quality Review integration names Skoletjenesten");
                return $"MM «{mm}» · Skole «{skole}»";
            });

            await steps.RunAsync("Integrations › Advanced › M2LB DEV Service Bus › runtime access: the Log Analytics workspace of its applications is named", async () =>
            {
                await OpenIntegrationsAsync(page);
                if (await page.GetByTestId("ip-advanced-body").CountAsync() == 0) await page.GetByTestId("ip-advanced-toggle").ClickAsync();
                var platform = page.GetByTestId("ip-platform").Filter(new() { HasText = "M2LB DEV Service Bus" });
                await Assertions.Expect(platform).ToHaveCountAsync(1, new() { Timeout = 60000 });
                await platform.GetByTestId("sb-configure-runtime").ClickAsync();
                var workspace = platform.GetByTestId("ip-runtime-workspace");
                await Assertions.Expect(workspace).ToBeVisibleAsync(new() { Timeout = 30000 });
                await workspace.FillAsync(SyntheticWorkspace);
                await workspace.PressAsync("Tab");
                await platform.GetByTestId("ip-runtime-save").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ip-save-status")).ToHaveAttributeAsync("data-state", "Saved", new() { Timeout = 60000 });
                await Assertions.Expect(platform.GetByTestId("ip-runtime-form")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                return $"saved: «{Flat(await page.GetByTestId("ip-save-status").InnerTextAsync())}»";
            });

            await steps.RunAsync("Integrations › «+ Add»: MU → MM (Service Bus) and Skolenærværsrapport → Bufdata (period closed, Service Bus) on that platform", async () =>
            {
                var mm = await AddIntegrationAsync(page, "MU → MM rapportkø (local journey)", "ServiceBus", "skolenaervaer-rapporter", "MU", "Meldingsutvekslermottak", "M2LB DEV Service Bus");
                var skole = await AddIntegrationAsync(page, "Skolenærværsrapport → Bufdata periode lukket (local journey)", "ServiceBus", "skole.perioder", "Skolenærværsrapport", "Bufdata", "M2LB DEV Service Bus");
                return $"added {mm} and {skole}";
            });

            await steps.RunAsync("The panel's providers are now ready and say the evidence comes from a local stand-in, not Azure", async () =>
            {
                await OpenVerificationAsync(page);
                var rows = page.GetByTestId("mvp-provider");
                var mm = rows.Filter(new() { HasText = "MM outcome events" });
                var skole = rows.Filter(new() { HasText = "Skoletjenesten intake log" });
                await Assertions.Expect(mm).ToHaveAttributeAsync("data-state", "Ready", new() { Timeout = 60000 });
                await Assertions.Expect(skole).ToHaveAttributeAsync("data-state", "Ready");
                await Assertions.Expect(mm).ToContainTextAsync("local stand-in");
                await Assertions.Expect(mm).ToContainTextAsync("not Azure telemetry");
                await Assertions.Expect(skole).ToContainTextAsync("local stand-in");
                await Assertions.Expect(page.GetByTestId("mvp-history-empty")).ToBeVisibleAsync();
                return $"MM «{Flat(await mm.InnerTextAsync())}»";
            });

            await steps.RunAsync($"Verify message {DeliveredId} (expected: valid report): MM delivered → Skoletjenesten answered Mottatt → receipt sent; acceptance not provable → Not evaluated", async () =>
            {
                var result = await VerifyAsync(page, DeliveredId, "valid-report", 0);
                await Assertions.Expect(result).ToHaveAttributeAsync("data-verdict", "NotEvaluated");
                var verdicts = await AssertionVerdictsAsync(result);
                verdicts.Should().Contain(new Dictionary<string, string>
                {
                    ["mm-delivered"] = "Passed", ["skole-200"] = "Passed", ["receipt-sent"] = "Passed", ["skole-accepted"] = "NotEvaluated",
                });
                var mm = result.Locator("[data-testid=mvp-system][data-system=MM]");
                await Assertions.Expect(mm).ToContainTextAsync("Local stand-in: MM outcome Mottatt");
                await Assertions.Expect(result.Locator("[data-testid=mvp-system][data-system=Skoletjenesten]")).ToContainTextAsync("Local stand-in: Answered Mottatt");
                var providers = result.GetByTestId("mvp-record-providers");
                await Assertions.Expect(providers.Locator("li[data-provider=mm-telemetry]")).ToContainTextAsync("MM outcome events (local stand-in)");
                await Assertions.Expect(providers.Locator("li[data-provider=mm-telemetry]")).ToHaveAttributeAsync("data-state", "Available");
                await Assertions.Expect(providers.Locator("li[data-provider=skole-telemetry]")).ToContainTextAsync("Skoletjenesten intake log (local stand-in)");
                await Assertions.Expect(providers).Not.ToContainTextAsync("Log Analytics");
                return $"verdict «{Flat(await result.GetByTestId("mvp-verdict").InnerTextAsync())}» · {string.Join(", ", verdicts.Select(v => $"{v.Key}={v.Value}"))}";
            });

            await steps.RunAsync($"Verify message {RejectedId} (expected: valid report): Skoletjenesten rejected it with UGYLDIG_TIMEVERDI → Failed, and the panel says so", async () =>
            {
                var result = await VerifyAsync(page, RejectedId, "valid-report", 1);
                await Assertions.Expect(result).ToHaveAttributeAsync("data-verdict", "Failed");
                await Assertions.Expect(result.GetByTestId("mvp-overview")).ToContainTextAsync("Avvist (UGYLDIG_TIMEVERDI)");
                await Assertions.Expect(result.Locator("[data-testid=mvp-system][data-system=Skoletjenesten]")).ToContainTextAsync("Answered Avvist (UGYLDIG_TIMEVERDI)");
                var verdicts = await AssertionVerdictsAsync(result);
                verdicts["mm-delivered"].Should().Be("Failed");
                verdicts["skole-200"].Should().Be("Failed");
                return $"verdict «{Flat(await result.GetByTestId("mvp-verdict").InnerTextAsync())}» · reason «{Flat(await result.GetByTestId("mvp-overview").InnerTextAsync())[..Math.Min(240, Flat(await result.GetByTestId("mvp-overview").InnerTextAsync()).Length)]}»";
            });

            await steps.RunAsync($"Verify message {RejectedId} again, expecting a Skoletjenesten rejection: the published reason code proves it → Passed", async () =>
            {
                var result = await VerifyAsync(page, RejectedId, "skole-rejection", 2);
                await Assertions.Expect(result).ToHaveAttributeAsync("data-verdict", "Passed");
                (await AssertionVerdictsAsync(result)).Should().Equal(new Dictionary<string, string> { ["skole-rejection"] = "Passed" });
                return $"verdict «{Flat(await result.GetByTestId("mvp-verdict").InnerTextAsync())}»";
            });

            await steps.RunAsync("After a reload the three verdicts are stored in «Earlier verifications» and the first opens with its own verdict", async () =>
            {
                await OpenVerificationAsync(page);
                var history = page.GetByTestId("mvp-history-row");
                await Assertions.Expect(history).ToHaveCountAsync(3, new() { Timeout = 60000 });
                var opened = new List<string>();
                for (var i = 0; i < 3; i++)
                {
                    await history.Nth(i).GetByTestId("mvp-open").ClickAsync();
                    var result = page.GetByTestId("mvp-result");
                    await Assertions.Expect(history.Nth(i).GetByTestId("mvp-open")).ToHaveAttributeAsync("aria-pressed", "true", new() { Timeout = 60000 });
                    await Assertions.Expect(result).ToBeVisibleAsync();
                    opened.Add($"{Flat(await result.Locator("h3").InnerTextAsync())}={await result.GetAttributeAsync("data-verdict")}");
                }
                opened.Should().BeEquivalentTo([$"MU message {DeliveredId}=NotEvaluated", $"MU message {RejectedId}=Failed", $"MU message {RejectedId}=Passed"]);
                return string.Join(" · ", opened);
            });
        }
        finally
        {
            steps.AssertAllPassed();
            await page.CloseAsync();
        }
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task A_contract_fault_gives_an_IQR_finding_that_is_prepared_into_a_technical_testplan_whose_case_links_back_to_that_run()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "iqr-local-ptf").Attach();
        string? integrationId = null, runId = null, planId = null, caseHref = null;
        var planName = "IQR-funn (local journey) " + Guid.NewGuid().ToString("N")[..6];
        try
        {
            await steps.RunAsync("The real M2LB (with M2LB.Common) is the current project", async () =>
            {
                await RealM2lb.EnsureCurrentAsync(page, _folder, output);
                return "M2LB current";
            });

            await steps.RunAsync("Target Environment (synthetic QA) › Integrations › «Add manually»: BIRK Person CDC → PersonService (Event Hub, no platform)", async () =>
            {
                await UseEnvironmentAsync(page, "iqrlocal-qa-ptf", "M2LB QA (synthetic, local journey)", "QA", "https://m2lb-qa.example.test/");
                await OpenIntegrationsAsync(page);
                integrationId = await AddIntegrationAsync(page, "BIRK Person CDC → PersonService (local journey)", "EventHub", "birkm2lb.dbo.person", "Debezium SQL Server CDC", "PersonService");
                return $"added {integrationId}";
            });

            await steps.RunAsync("Its contracts: the producer schema and a consumer schema that requires Fodselsnummer, which the producer does not define", async () =>
            {
                var row = page.Locator($"[data-testid=ip-row][data-integration-id='{integrationId}']");
                await row.GetByTestId("ip-row-view").ClickAsync();
                var contracts = page.GetByTestId("ip-contracts");
                await Assertions.Expect(contracts).ToBeVisibleAsync(new() { Timeout = 60000 });
                foreach (var (role, file) in new[] { ("Producer", "person-cdc.producer.schema.json"), ("Consumer", "person-cdc.consumer.schema.json") })
                {
                    var side = contracts.Locator($"[data-testid=ip-contract][data-role={role}]");
                    await side.GetByTestId("ip-contract-input").SetInputFilesAsync(JourneyTestData.File(Path.Combine("iqr-prepare-test", file)));
                    await Assertions.Expect(side.GetByTestId("ip-contract-file")).ToContainTextAsync(file, new() { Timeout = 60000 });
                }
                await Assertions.Expect(page.GetByTestId("ip-contract-error")).ToHaveCountAsync(0);
                return "both contracts stored";
            });

            await steps.RunAsync("IQR review of that integration: the contract fault is a finding (contract-incompatible), with «Prepare test»", async () =>
            {
                await page.GotoAsync(Url($"integration-quality-review?view=review&integration={Uri.EscapeDataString(integrationId!)}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var run = page.GetByTestId("iqr-run");
                await Assertions.Expect(run).ToBeEnabledAsync(new() { Timeout = 240000 });
                var response = await page.RunAndWaitForResponseAsync(() => run.ClickAsync(), r => r.Url.Contains("/api/integration-review/run") && r.Request.Method == "POST", new() { Timeout = 600000 });
                response.Status.Should().Be(200);
                using (var json = JsonDocument.Parse(await response.TextAsync())) runId = json.RootElement.GetProperty("runId").GetString();
                await Assertions.Expect(page.GetByTestId("iqr-result")).ToBeVisibleAsync(new() { Timeout = 600000 });
                var findings = int.Parse((await page.GetByTestId("iqr-result-findings").InnerTextAsync()).Trim());
                findings.Should().BeGreaterThan(0, "the consumer requires a field the producer does not define");
                await page.GetByTestId("iqr-tab-findings").ClickAsync();
                var finding = page.Locator("[data-testid=iqr-finding-row][data-rule=contract-incompatible]");
                await Assertions.Expect(finding).ToHaveCountAsync(1, new() { Timeout = 30000 });
                await Assertions.Expect(finding).ToContainTextAsync("Fodselsnummer");
                await Assertions.Expect(finding.GetByTestId("ptf-start")).ToHaveTextAsync("Prepare test", new() { Timeout = 60000 });
                return $"run {runId} · {findings} finding(s): {string.Join(", ", await page.GetByTestId("iqr-finding-row").EvaluateAllAsync<string[]>("rs => rs.map(r => r.dataset.rule)"))}";
            });

            await steps.RunAsync("Technical Testing › Testplaner › «+ Ny testplan»: an empty technical testplan to prepare the test into", async () =>
            {
                await page.GotoAsync(Url("technical-testing/plans"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.GetByTestId("ttp-new-open-form").ClickAsync(new() { Timeout = 240000 });
                await page.GetByTestId("ttp-new-name").FillAsync(planName);
                await page.GetByTestId("ttp-new-create").ClickAsync();
                var done = page.GetByTestId("ttp-new-done");
                await Assertions.Expect(done).ToContainTextAsync(planName, new() { Timeout = 120000 });
                planId = Regex.Match((await done.GetByTestId("ttp-new-plan-link").GetAttributeAsync("href"))!, @"draft=([^&]+)").Groups[1].Value;
                return $"plan «{planName}» = {planId}";
            });

            await steps.RunAsync("IQR › the same run (by its link) › Findings › «Prepare test» → the new technical testplan", async () =>
            {
                await page.GotoAsync(Url($"integration-quality-review?run={runId}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("iqr-result")).ToBeVisibleAsync(new() { Timeout = 240000 });
                await page.GetByTestId("iqr-tab-findings").ClickAsync();
                var finding = page.Locator("[data-testid=iqr-finding-row][data-rule=contract-incompatible]");
                await finding.GetByTestId("ptf-start").ClickAsync(new() { Timeout = 60000 });
                await Assertions.Expect(finding.GetByTestId("ptf-form")).ToBeVisibleAsync();
                await finding.GetByTestId("ptf-plan").SelectOptionAsync(planId!);
                await Assertions.Expect(finding.GetByTestId("ptf-kind")).ToHaveValueAsync("Technical");
                var title = await finding.GetByTestId("ptf-title").InputValueAsync();
                title.Should().StartWith("Verify: ");
                await finding.GetByTestId("ptf-add").ClickAsync();
                var open = finding.GetByTestId("ptf-open-case");
                await Assertions.Expect(open).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(finding.GetByTestId("ptf-prepared")).ToContainTextAsync(planName);
                caseHref = await open.GetAttributeAsync("href");
                caseHref.Should().Contain("technical-testing/plan").And.Contain($"draft={planId}").And.Contain("case=");
                return $"«{title}» → {caseHref}";
            });

            await steps.RunAsync("The prepared case opens in Technical Testing, keeps the finding as its origin, starts not run", async () =>
            {
                await page.Locator("[data-testid=iqr-finding-row][data-rule=contract-incompatible]").GetByTestId("ptf-open-case").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("/technical-testing/plan\\?.*case="), new() { Timeout = 60000 });
                var origin = page.GetByTestId("mtp-case-origin");
                await Assertions.Expect(origin).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(origin).ToHaveAttributeAsync("data-review", "integration-review");
                await Assertions.Expect(origin).ToContainTextAsync("Integration Review");
                var link = origin.GetByTestId("mtp-case-origin-open");
                await Assertions.Expect(link).ToHaveTextAsync("Åpne funnet");
                (await link.GetAttributeAsync("href")).Should().EndWith($"integration-quality-review?run={runId}", "the origin points at exactly the IQR run the finding came from");
                return $"{page.Url} · origin «{Flat(await origin.InnerTextAsync())}»";
            });

            await steps.RunAsync("«Åpne funnet» opens exactly that IQR run, where the finding says it is prepared and links back to the case", async () =>
            {
                await page.GetByTestId("mtp-case-origin").GetByTestId("mtp-case-origin-open").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex($"integration-quality-review\\?run={runId}"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("iqr-result")).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("iqr-linked-run-problem")).ToHaveCountAsync(0);
                await page.GetByTestId("iqr-tab-findings").ClickAsync();
                var finding = page.Locator("[data-testid=iqr-finding-row][data-rule=contract-incompatible]");
                await Assertions.Expect(finding.GetByTestId("ptf-prepared")).ToContainTextAsync(planName, new() { Timeout = 60000 });
                (await finding.GetByTestId("ptf-open-case").GetAttributeAsync("href")).Should().Be(caseHref);
                await Assertions.Expect(finding.GetByTestId("ptf-start")).ToHaveCountAsync(0);
                return $"run {runId} reopened · finding prepared in «{planName}»";
            });
        }
        finally
        {
            steps.AssertAllPassed();
            await page.CloseAsync();
        }
    }
}
