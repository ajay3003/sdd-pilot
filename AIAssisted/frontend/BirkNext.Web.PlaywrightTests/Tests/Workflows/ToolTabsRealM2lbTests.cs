using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12 tab coverage of the tool pages whose content depends on the REAL M2LB (M2LB.zip + M2LB.Common.zip, opt-in like
/// <see cref="RealM2lbProjectSourcesTests"/>): every tab is opened AND its content is asserted — its own content for M2LB, or a plain empty
/// state that says why — never only that the tab opened. Integration Quality Review (every result tab after a read-only run, the Skolenærvær
/// pack's areas and sub tabs, Setup &amp; evidence › Integration journeys › Scenario capability), Pipeline Review (every section tab against
/// facts from M2LB's YAML) and Dependency Review (every source section against M2LB's renovate.json and csproj files). Read-only: nothing is
/// sent, locked, recorded or run against a target. Every step runs and is screenshotted (<see cref="JourneySteps"/>); the test fails at the
/// end with every failed step.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class ToolTabsRealM2lbTests(ITestOutputHelper output) : IAsyncLifetime
{
    private BirkNextWebApplicationFixture _fixture = null!;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "birknext-pw-tooltabs-m2lb-" + Guid.NewGuid().ToString("N")[..8]);

    public async ValueTask InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route}";

    /// <summary>The element's whole text, including collapsed disclosures (what the tab holds, not only what is unfolded).</summary>
    private static async Task<string> TextAsync(ILocator locator) => (await locator.First.TextContentAsync() ?? "").Replace(' ', ' ');

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>Selects the option whose text contains <paramref name="text"/>.</summary>
    private static async Task SelectContainingAsync(ILocator select, string text)
    {
        var value = await select.EvaluateAsync<string?>("(s, t) => [...s.options].find(o => o.textContent.includes(t))?.value ?? null", text);
        value.Should().NotBeNull($"an option containing «{text}» is offered");
        await select.SelectOptionAsync(value!);
    }

    private static async Task<string[]> AttrsAsync(ILocator locator, string attribute) =>
        await locator.EvaluateAllAsync<string[]>($"els => els.map(e => e.getAttribute('{attribute}') ?? '')");

    private async Task<IPage> OpenAsync()
    {
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        page.Dialog += async (_, dialog) => await dialog.DismissAsync();
        // A page that stops with «This page could not be shown» leaves its exception only in the browser console: keep it in the log.
        page.PageError += (_, error) => output.WriteLine($"[page error] {page.Url}: {error}");
        page.Console += (_, message) => { if (message.Type == "error") output.WriteLine($"[console error] {page.Url}: {message.Text}"); };
        return page;
    }

    /// <summary>IQR reviews the active Target Environment's integrations; without one a local profile is set (no request is sent).</summary>
    private async Task OpenIqrAsync(IPage page, string query = "")
    {
        await page.GotoAsync(Url("integration-quality-review" + query), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        try { await Assertions.Expect(page.Locator("[data-testid=iqr-views], [data-testid=iqr-error]").First).ToBeVisibleAsync(new() { Timeout = 120000 }); }
        catch (PlaywrightException) { }
        if (await page.GetByTestId("iqr-views").CountAsync() == 0)
        {
            output.WriteLine("[setup] no active Target Environment → a local one is set (localStorage)");
            var settings = JsonSerializer.Serialize(JsonSerializer.Serialize(new
            {
                profiles = new[] { new { id = "tooltabs-m2lb-local", name = "M2LB (tool tabs, local)", environmentType = "QA", targetUrl = "https://m2lb-qa.example.test/",
                    authentication = new { requiresAuthentication = false, authenticationType = "None" }, integrations = Array.Empty<object>() } },
                activeProfileId = "tooltabs-m2lb-local",
            }));
            await page.EvaluateAsync($"() => localStorage.setItem('birknext:frontend-analysis-settings', {settings})");
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        }
        await Assertions.Expect(page.GetByTestId("iqr-views")).ToBeVisibleAsync(new() { Timeout = 240000 });
        await Assertions.Expect(page.GetByTestId("iqr-integrations-loading")).ToHaveCountAsync(0, new() { Timeout = 240000 });
    }

    /// <summary>Choose the exact M2LB snapshot as the target application's primary source after IQR binds that same snapshot to its integration.</summary>
    private static async Task ChooseCanonicalM2lbProjectEvidenceAsync(IPage page, Guid snapshotId)
    {
        await TargetEnvironmentSettingsPage.OpenAsync(page);
        // IQR's local analysis profile is not a saved Target Environment; keep the isolated QA environment
        // already selected by the test stack while choosing Project Evidence.
        await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Project");
        var details = page.GetByTestId("tep-details-toggle");
        var role = page.Locator("[data-testid=tep-role][data-role='application-source']");
        if (!await role.IsVisibleAsync()) await details.ClickAsync();
        var action = role.GetByTestId("tep-role-action");
        if (await action.GetAttributeAsync("aria-expanded") != "true") await action.ClickAsync();
        var candidate = page.Locator($"[data-testid=tep-picker-candidate][data-snapshot='{snapshotId:D}']");
        await Assertions.Expect(candidate).ToBeVisibleAsync(new() { Timeout = 60000 });
        var importId = (await candidate.GetAttributeAsync("data-import"))!;
        if (await candidate.GetAttributeAsync("data-bound") != "true") await candidate.GetByTestId("tep-bind").ClickAsync();
        var row = page.Locator($"[data-testid=tep-associated-row][data-import='{importId}']");
        await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 60000 });
        await row.GetByTestId("tep-edit-roles").ClickAsync();
        var editor = page.Locator($"[data-testid=tep-role-editor][data-import='{importId}']");
        var appRole = editor.Locator("[data-testid=tep-role-option][data-role='application-source']");
        var roleCheck = appRole.GetByTestId("tep-role-check");
        if (!await roleCheck.IsCheckedAsync()) await roleCheck.CheckAsync();
        var primary = appRole.GetByTestId("tep-role-primary");
        if (!await primary.IsCheckedAsync()) await primary.CheckAsync();
        await editor.GetByTestId("tep-role-save").ClickAsync();
        await Assertions.Expect(page.Locator($"[data-testid=tep-associated-row][data-import='{importId}'] [data-testid=tep-row-role][data-role='application-source']"))
            .ToBeVisibleAsync(new() { Timeout = 60000 });
    }

    private static async Task<Guid> CurrentM2lbAnalysisSnapshotAsync(IPage page)
    {
        var response = await page.Context.APIRequest.GetAsync($"{BrowserTestServers.BackendUrl}/api/source-context", new() { Headers = new Dictionary<string, string>
        {
            ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests",
        } });
        response.Ok.Should().BeTrue(await response.TextAsync());
        using var document = JsonDocument.Parse(await response.TextAsync());
        static JsonElement? Prop(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object
            ? value.EnumerateObject().Where(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Select(p => (JsonElement?)p.Value).FirstOrDefault()
            : null;
        var snapshots = Prop(document.RootElement, "Sources") is { ValueKind: JsonValueKind.Array } sources
            ? sources.EnumerateArray().Where(s => string.Equals(Prop(s, "RepositoryKey")?.GetString(), "m2lb", StringComparison.OrdinalIgnoreCase))
                .SelectMany(s => Prop(s, "Snapshots") is { ValueKind: JsonValueKind.Array } versions ? versions.EnumerateArray().ToList() : [])
                .Where(v => Prop(v, "UsedForAnalysis")?.GetBoolean() == true)
                .Select(v => Prop(v, "SnapshotId")?.GetString()).OfType<string>().ToList()
            : [];
        snapshots.Should().ContainSingle("the real M2LB archive was selected as the analysis baseline");
        return Guid.Parse(snapshots[0]);
    }

    // The domain notes of IntegrationQualityReview.razor DomainNote(): each domain tab states its own boundary.
    private static readonly (string Tab, string Slug, string Label, string Note)[] IqrDomainTabs =
    [
        ("Configuration", "configuration", "Configuration", "Configured expectation only — never runtime proof."),
        ("Connectivity", "connectivity", "Connectivity", "Safe runtime checks only: DNS, TCP and TLS to the namespace; no event is sent."),
        ("Contracts", "contracts", "Contracts", "Contract availability, compatibility and drift are separate;"),
        ("Message flow", "message-flow", "Message flow", "Configured flow is not observed flow;"),
        ("Reliability", "reliability", "Reliability", "Checkpoint and lag need a known consumer group and checkpoint evidence."),
        ("Error handling", "error-handling", "Error-handling", "Error-handling checks, not a list of errors:"),
        ("Security", "security", "Security", "Configured authentication is not runtime authorization."),
        ("Observability", "observability", "Observability", "Monitoring configured is not monitoring healthy."),
        ("Performance", "performance", "Performance", "Measured values only; configuration values are never performance evidence."),
        ("Data quality", "data-quality", "Data quality", "Structural event evidence only; payload values are never shown."),
    ];

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Integration_Quality_Review_result_tabs_Skolenaervaer_pack_and_scenario_capability_show_their_own_content_on_M2LB()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-iqr").Attach();
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);

            // ── Review → Run → every result tab ──
            await steps.RunAsync("IQR read-only run on M2LB gives a result", async () =>
            {
                await OpenIqrAsync(page);
                var run = page.GetByTestId("iqr-run");
                await Assertions.Expect(run).ToBeEnabledAsync(new() { Timeout = 120000 });
                await run.ClickAsync();
                await Assertions.Expect(page.GetByTestId("iqr-result")).ToBeVisibleAsync(new() { Timeout = 600000 });
                var tabs = await page.Locator("[data-testid^=iqr-tab-]").EvaluateAllAsync<string[]>("ts => ts.map(t => t.dataset.testid)");
                tabs.Should().Equal(new[] { "overview", "configuration", "connectivity", "contracts", "message-flow", "reliability", "error-handling", "security", "observability", "performance", "data-quality", "findings" }.Select(s => "iqr-tab-" + s));
                return $"outcome «{await page.GetByTestId("iqr-outcome").InnerTextAsync()}» · systems {await page.GetByTestId("iqr-result-systems").InnerTextAsync()} · topics {await page.GetByTestId("iqr-result-topics").InnerTextAsync()}"
                    + $" · domains {await page.GetByTestId("iqr-result-domains").InnerTextAsync()} · findings {await page.GetByTestId("iqr-result-findings").InnerTextAsync()} · not assessed {await page.GetByTestId("iqr-result-not-assessed").InnerTextAsync()}";
            });

            await steps.RunAsync("IQR result tab Overview: findings line, ten domain cards with coverage, runtime evidence sources", async () =>
            {
                await page.GetByTestId("iqr-tab-overview").ClickAsync();
                await Assertions.Expect(page.GetByTestId("iqr-tabpanel")).ToHaveAttributeAsync("data-tab", "Overview");
                await Assertions.Expect(page.GetByTestId("iqr-tab-overview")).ToHaveAttributeAsync("aria-selected", "true");
                var findings = int.Parse((await page.GetByTestId("iqr-result-findings").InnerTextAsync()).Trim());
                await Assertions.Expect(page.GetByTestId("iqr-overview-findings")).ToContainTextAsync(findings == 0 ? "No review findings were produced." : $"{findings} finding");
                var domains = await AttrsAsync(page.GetByTestId("iqr-domain-card"), "data-domain");
                domains.Should().HaveCount(10, "one card per review domain");
                var coverage = await page.GetByTestId("iqr-domain-coverage").AllInnerTextsAsync();
                coverage.Should().OnlyContain(c => Regex.IsMatch(c, @"^(No checks|\d+ of \d+ checks assessed)"), "every domain says how much of it was assessed");
                await Assertions.Expect(page.GetByTestId("iqr-result-adapters")).ToContainTextAsync("Runtime evidence sources");
                await Assertions.Expect(page.GetByTestId("iqr-checks-table")).ToHaveCountAsync(0);
                await Assertions.Expect(page.GetByTestId("iqr-findings-table")).ToHaveCountAsync(0);
                return $"domains [{string.Join(", ", domains)}] · coverage [{string.Join(" | ", coverage)}] · gaps {await page.GetByTestId("iqr-gap").CountAsync()} · adapters «{(await page.GetByTestId("iqr-result-adapters").Locator("h3").InnerTextAsync()).Trim()}»";
            });

            string[]? previousIds = null;
            foreach (var (tab, slug, label, note) in IqrDomainTabs)
            {
                await steps.RunAsync($"IQR result tab {tab}: its own domain note and check rows (or a plain empty state)", async () =>
                {
                    await page.GetByTestId($"iqr-tab-{slug}").ClickAsync();
                    await Assertions.Expect(page.GetByTestId($"iqr-tab-{slug}")).ToHaveAttributeAsync("aria-selected", "true");
                    await Assertions.Expect(page.GetByTestId("iqr-tabpanel")).ToHaveAttributeAsync("data-tab", tab);
                    await Assertions.Expect(page.GetByTestId("iqr-domain-note")).ToContainTextAsync(note);
                    var heading = (await page.GetByTestId("iqr-checks-heading").InnerTextAsync()).Trim();
                    var match = Regex.Match(heading, $"^{Regex.Escape(label)} checks \\((\\d+)\\)$");
                    match.Success.Should().BeTrue($"the heading names this tab's domain, was «{heading}»");
                    var rows = page.GetByTestId("iqr-check-row");
                    var count = await rows.CountAsync();
                    count.Should().Be(int.Parse(match.Groups[1].Value), "the heading counts the rows shown");
                    var noteText = (await page.GetByTestId("iqr-domain-note").InnerTextAsync()).Trim();
                    if (count == 0)
                    {
                        // An empty check table is not a plain empty state: the tester must be told why this domain has nothing to show.
                        (await page.GetByTestId("iqr-checks-empty").CountAsync()).Should().BeGreaterThan(0,
                            $"«{tab}» shows a check table with no rows («{heading}», note «{noteText}»); a plain empty state that names why is expected");
                        return $"no rows · note «{noteText}»";
                    }
                    var ids = await AttrsAsync(rows, "data-check-id");
                    var statuses = await rows.Locator("td:nth-child(3)").AllInnerTextsAsync();
                    statuses.Should().OnlyContain(s => s.Trim().Length > 0, "every row states its status (observed or missing evidence)");
                    var subjects = await rows.Locator("td:nth-child(1)").AllInnerTextsAsync();
                    if (previousIds is not null) ids.Should().NotEqual(previousIds, "a tab shows its own checks, not the previous tab's");
                    previousIds = ids;
                    return $"{count} row(s): {string.Join(" | ", ids.Zip(statuses, (i, s) => $"{i}={s.Trim()}").Distinct().Take(8))} · subjects {string.Join(", ", subjects.Distinct().Take(4))} · note «{noteText}»";
                });
            }

            await steps.RunAsync("IQR result tab Findings: «Prepare test» on a finding, or the no-findings statement", async () =>
            {
                await page.GetByTestId("iqr-tab-findings").ClickAsync();
                await Assertions.Expect(page.GetByTestId("iqr-tabpanel")).ToHaveAttributeAsync("data-tab", "Findings");
                var findings = int.Parse((await page.GetByTestId("iqr-result-findings").InnerTextAsync()).Trim());
                await Assertions.Expect(page.GetByTestId("iqr-tab-findings")).ToHaveTextAsync($"Findings ({findings})");
                if (findings == 0)
                {
                    await Assertions.Expect(page.GetByTestId("iqr-no-findings")).ToHaveTextAsync("No findings on the assessed checks. Checks that could not be assessed are listed in their domain tabs, never as passes.");
                    return "0 findings on M2LB → the plain no-findings statement (no finding to prepare a test from)";
                }
                var rows = page.GetByTestId("iqr-finding-row");
                await Assertions.Expect(rows).ToHaveCountAsync(findings);
                var first = rows.First;
                await Assertions.Expect(first.GetByTestId("ptf-start")).ToHaveTextAsync("Prepare test", new() { Timeout = 60000 });
                await first.GetByTestId("ptf-start").ClickAsync();
                await Assertions.Expect(first.GetByTestId("ptf-form")).ToBeVisibleAsync();
                await first.GetByTestId("ptf-cancel").ClickAsync();
                return $"{findings} finding(s): {string.Join(" | ", await AttrsAsync(rows, "data-rule"))} · «Prepare test» opens the form (cancelled)";
            });

            await steps.RunAsync("IQR › the run is stored: after a reload «Previous runs» lists it and opens the same result", async () =>
            {
                var outcome = (await page.GetByTestId("iqr-outcome").InnerTextAsync()).Trim();
                var findings = (await page.GetByTestId("iqr-result-findings").InnerTextAsync()).Trim();
                var domains = (await page.GetByTestId("iqr-result-domains").InnerTextAsync()).Trim();
                await OpenIqrAsync(page);
                var toggle = page.GetByTestId("iqr-history-toggle");
                await Assertions.Expect(toggle).ToBeVisibleAsync(new() { Timeout = 120000 });
                if (await toggle.GetAttributeAsync("aria-expanded") != "true") await toggle.ClickAsync();
                var runs = page.Locator("[data-testid=iqr-history-list] li button");
                await Assertions.Expect(runs.First).ToBeVisibleAsync(new() { Timeout = 60000 });
                var stamps = (await runs.AllInnerTextsAsync()).Select(t => t.Trim()).ToList();
                var newest = stamps.IndexOf(stamps.Max(StringComparer.Ordinal)!);
                await runs.Nth(newest).ClickAsync();
                await Assertions.Expect(page.GetByTestId("iqr-result")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("iqr-outcome")).ToHaveTextAsync(outcome);
                await Assertions.Expect(page.GetByTestId("iqr-result-findings")).ToHaveTextAsync(findings);
                await Assertions.Expect(page.GetByTestId("iqr-result-domains")).ToHaveTextAsync(domains);
                return $"{stamps.Count} stored run(s) [{string.Join(", ", stamps)}] · reopened {stamps[newest]}: «{outcome}», findings {findings}, domains {domains}";
            });

            // ── Skolenærvær pack ──
            await steps.RunAsync("Skolenærvær › Oversikt: context, guided steps, source evidence, configuration, test data, setup per flow, flows", async () =>
            {
                await OpenIqrAsync(page, "?view=skolenaervaer");
                await Assertions.Expect(page.GetByTestId("snt-pack")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("snt-area-Overview")).ToHaveAttributeAsync("aria-current", "page");
                await Assertions.Expect(page.Locator("#snt-overview-heading")).ToHaveTextAsync("Oversikt");
                // The pack reads the active Target Environment after its first render («Ikke valgt» until then).
                await Assertions.Expect(page.GetByTestId("snt-target")).Not.ToHaveTextAsync("Ikke valgt", new() { Timeout = 60000 });
                var target = (await page.GetByTestId("snt-target").InnerTextAsync()).Trim();
                await Assertions.Expect(page.GetByTestId("snt-steps").GetByTestId("gsl-step")).ToHaveCountAsync(7, new() { Timeout = 120000 });
                (await AttrsAsync(page.GetByTestId("snt-steps").GetByTestId("gsl-step"), "data-step")).Should().Equal("sources", "integrations", "test-data", "journeys", "execution", "verify", "history");
                await Assertions.Expect(page.GetByTestId("snt-source")).ToContainTextAsync("Setup & evidence");
                await Assertions.Expect(page.GetByTestId("snt-source-requirements")).ToContainTextAsync("Kildebevis", new() { Timeout = 120000 });
                var sources = await page.GetByTestId("snt-source-summary").AllInnerTextsAsync();
                sources.Should().NotBeEmpty("the pack names the source evidence it reads");
                await Assertions.Expect(page.GetByTestId("snt-configuration")).ToContainTextAsync("Konfigurasjon");
                await Assertions.Expect(page.GetByTestId("snt-config-known")).ToContainTextAsync(new Regex(@"\d+ av \d+ kjent"));
                await Assertions.Expect(page.GetByTestId("snt-test-data")).ToContainTextAsync("Testdata");
                await Assertions.Expect(page.GetByTestId("snt-journey-setup")).ToContainTextAsync("Oppsett per flyt");
                var setup = await AttrsAsync(page.GetByTestId("snt-setup-journey"), "data-journey");
                setup.Should().BeEquivalentTo("utdanningsdata", "rapportmottak", "periodeavslutning");
                var flows = await AttrsAsync(page.GetByTestId("snt-journey"), "data-journey");
                flows.Should().BeEquivalentTo("utdanningsdata", "rapportmottak", "periodeavslutning");
                return $"target «{target}» · sources [{string.Join(" | ", sources.Select(s => s.Replace('\n', ' ')))}] · config «{await page.GetByTestId("snt-config-known").InnerTextAsync()}»"
                    + $" · setup [{string.Join(" | ", await page.GetByTestId("snt-setup-journey").AllInnerTextsAsync())}] · flows [{string.Join(", ", flows)}]";
            });

            await steps.RunAsync("Skolenærvær › Oversikt › «Fortsett oppsettet»: the first open flow's Guided Setup, focused on its next required step", async () =>
            {
                var proceed = page.GetByTestId("snt-setup-continue");
                await Assertions.Expect(proceed).ToBeVisibleAsync(new() { Timeout = 60000 });
                await proceed.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("setup=continue"), new() { Timeout = 60000 });
                var journey = Regex.Match(page.Url, "tab=([a-z-]+)").Groups[1].Value;
                journey.Should().BeOneOf("utdanningsdata", "rapportmottak", "periodeavslutning");
                await Assertions.Expect(page.GetByTestId("snt-journey-view")).ToHaveAttributeAsync("data-journey", journey, new() { Timeout = 120000 });
                var setup = page.GetByTestId("js-setup");
                await Assertions.Expect(setup).ToHaveAttributeAsync("data-journey", journey, new() { Timeout = 60000 });
                await page.GetByTestId("js-continue").ClickAsync();
                var focused = page.Locator("[data-testid=js-step]:focus");
                await Assertions.Expect(focused).ToHaveCountAsync(1, new() { Timeout = 10000 });
                await Assertions.Expect(focused).ToHaveAttributeAsync("data-required", "true");
                await Assertions.Expect(focused).Not.ToHaveAttributeAsync("data-status", "Ready");
                var title = (await focused.Locator(".js-step-head strong").InnerTextAsync()).Trim();
                var next = (await page.GetByTestId("js-next").InnerTextAsync()).Trim();
                return $"flow {journey} · next «{next}» · focused «{title}» ({await focused.GetAttributeAsync("data-kind")}, {await focused.GetAttributeAsync("data-status")})";
            });

            foreach (var (journey, extra, extraText) in new[]
                     {
                         ("utdanningsdata", "snt-handoff", "Active Event"),
                         ("rapportmottak", "snt-tt02-decision", "TT02 submission readiness"),
                         ("periodeavslutning", "snt-period-operator", "Periodeavslutning styres av driften."),
                     })
            {
                await steps.RunAsync($"Skolenærvær › Flyter › {journey}: its flow, Guided Setup with the next step, what needs attention", async () =>
                {
                    await page.GetByTestId("snt-area-Journeys").ClickAsync();
                    await Assertions.Expect(page.GetByTestId("snt-subnav")).ToBeVisibleAsync(new() { Timeout = 60000 });
                    await page.GetByTestId($"snt-subtab-{journey}").ClickAsync();
                    await Assertions.Expect(page).ToHaveURLAsync(new Regex($"tab={journey}"), new() { Timeout = 60000 });
                    await Assertions.Expect(page.GetByTestId($"snt-subtab-{journey}")).ToHaveAttributeAsync("aria-current", "page");
                    var view = page.GetByTestId("snt-journey-view");
                    await Assertions.Expect(view).ToHaveAttributeAsync("data-journey", journey, new() { Timeout = 120000 });
                    await Assertions.Expect(page.GetByTestId("snt-flow")).ToContainTextAsync("Flyt");
                    var flow = (await page.GetByTestId("snt-flow").InnerTextAsync()).Replace('\n', ' ').Trim();
                    await Assertions.Expect(page.GetByTestId(extra)).ToContainTextAsync(extraText, new() { Timeout = 60000 });
                    // Guided Setup: «Klargjør …» opens the setup panel of THIS flow with its next step.
                    await page.GetByTestId("snt-prepare-toggle").ClickAsync();
                    var setup = page.GetByTestId("js-setup");
                    await Assertions.Expect(setup).ToBeVisibleAsync(new() { Timeout = 60000 });
                    await Assertions.Expect(setup).ToHaveAttributeAsync("data-journey", journey);
                    var next = (await page.GetByTestId("js-next").InnerTextAsync()).Trim();
                    next.Should().NotBeEmpty("Guided Setup names the next step");
                    var setupSteps = await AttrsAsync(page.GetByTestId("js-step"), "data-kind");
                    setupSteps.Should().NotBeEmpty();
                    await Assertions.Expect(page.GetByTestId("snt-needs-attention")).ToBeVisibleAsync();
                    var attention = (await page.GetByTestId("snt-needs-attention").Locator("h3").First.InnerTextAsync()).Trim();
                    attention.Should().MatchRegex("^(Ingenting trenger oppfølging|\\d+ ting trenger oppfølging)$");
                    // The flow is either ready, or every required step that is not ready names what is missing and where to fix it.
                    var state = (await page.GetByTestId("js-setup-state").InnerTextAsync()).Trim();
                    var open = page.Locator("[data-testid=js-setup] [data-testid=js-step][data-required=true]:not([data-status=Ready])");
                    if (state == "Ready") (await open.CountAsync()).Should().Be(0, "a ready flow has no open required step");
                    else
                    {
                        (await open.CountAsync()).Should().BeGreaterThan(0, "an incomplete flow names its open steps");
                        foreach (var step in await open.AllAsync())
                        {
                            var named = await step.Locator("[data-testid=js-step-blocker], [data-testid=js-step-action], [data-testid=js-step-note]").CountAsync();
                            named.Should().BeGreaterThan(0, $"the open step «{Flat(await step.InnerTextAsync())[..60]}» names what is missing or where to fix it");
                        }
                    }
                    return $"flow «{flow}» · {extra} «{(await page.GetByTestId(extra).InnerTextAsync()).Replace('\n', ' ').Trim()[..Math.Min(120, (await page.GetByTestId(extra).InnerTextAsync()).Length)]}»"
                        + $" · setup {await page.GetByTestId("js-setup-state").InnerTextAsync()} · next «{next}» · steps [{string.Join(", ", setupSteps)}] · «{attention}»";
                });
            }

            await steps.RunAsync("Skolenærvær › Flyter by address with setup=continue opens Guided Setup directly", async () =>
            {
                await OpenIqrAsync(page, "?view=skolenaervaer&tab=rapportmottak&setup=continue");
                await Assertions.Expect(page.GetByTestId("snt-journey-view")).ToHaveAttributeAsync("data-journey", "rapportmottak", new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("js-setup")).ToBeVisibleAsync(new() { Timeout = 60000 });
                return $"js-setup visible · next «{(await page.GetByTestId("js-next").InnerTextAsync()).Trim()}»";
            });

            await steps.RunAsync("Skolenærvær › Utdanningsdata: the open integration step's action leads to the Integration Catalog proposals", async () =>
            {
                await OpenIqrAsync(page, "?view=skolenaervaer&tab=utdanningsdata&setup=continue");
                await Assertions.Expect(page.GetByTestId("js-setup")).ToHaveAttributeAsync("data-journey", "utdanningsdata", new() { Timeout = 120000 });
                var step = page.Locator("[data-testid=js-setup] [data-testid=js-step][data-kind=Integration]:not([data-status=Ready])").First;
                await Assertions.Expect(step).ToBeVisibleAsync(new() { Timeout = 30000 });
                var action = step.Locator("a[data-testid=js-step-action]");
                var href = await action.GetAttributeAsync("href");
                href.Should().Contain("section=target-environments").And.Contain("tab=integrations");
                var label = (await action.InnerTextAsync()).Trim();
                await action.ClickAsync();
                // Client-side navigation: the URL is asserted (polled), never WaitForURL's navigation «load» wait, which timed out on this
                // click on 2026-12-14 although the Integrations tab had opened (same fix as the other journeys in b15cfecc; every in-app link here).
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("tab=integrations"), new() { Timeout = 60000 });
                var proposals = page.GetByTestId("ip-pack-proposal");
                await Assertions.Expect(proposals.First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var cards = new List<string>();
                foreach (var card in await proposals.AllAsync())
                {
                    var ready = await card.GetAttributeAsync("data-ready");
                    // Each proposal is either ready to «Review & add», or names the decision it needs (environment values or an evidence source).
                    if (ready != "true") (await card.GetByTestId("ip-pack-proposal-decision").CountAsync()).Should().BeGreaterThan(0, "a proposal that is not ready names what is missing");
                    else await Assertions.Expect(card.GetByTestId("ip-pack-proposal-review")).ToBeEnabledAsync();
                    cards.Add($"{await card.GetAttributeAsync("data-template")}={(ready == "true" ? "ready" : string.Join("/", await AttrsAsync(card.GetByTestId("ip-pack-proposal-decision"), "data-kind")))}");
                }
                return $"«{label}» → {href} · proposals [{string.Join(", ", cards)}]";
            });

            await steps.RunAsync("Skolenærvær › Sikkerhet (Gradert tilgang): graded-access requirements and the Kode 6/7 testplan", async () =>
            {
                await OpenIqrAsync(page, "?view=skolenaervaer");
                await page.GetByTestId("snt-area-Security").ClickAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("tab=security"), new() { Timeout = 60000 });
                var security = page.GetByTestId("snt-security");
                await Assertions.Expect(security.Locator("h2")).ToContainTextAsync("Gradert tilgang", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("snt-security-purpose")).ToContainTextAsync("graded-access");
                await Assertions.Expect(page.GetByTestId("sc-consumer").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var requirements = await AttrsAsync(page.GetByTestId("sc-consumer-requirement"), "data-key");
                requirements.Should().Contain("protected-downstream-handling", "Skolenærvær declares the Kode 6/7 downstream requirement");
                var states = await page.GetByTestId("sc-consumer-state").AllInnerTextsAsync();
                await Assertions.Expect(page.GetByTestId("sc-consumers")).ToContainTextAsync("Kode 6/7");
                await Assertions.Expect(page.GetByTestId("sc-open-full-review")).ToHaveTextAsync("Run the Kode 6/7 testplan in API Quality Review");
                var summary = (await page.GetByTestId("sc-consumer-summary").First.InnerTextAsync()).Trim();
                // Follow it: the Kode 6/7 testplan opens selected in API Quality Review › Automated testplans (not run: its cases call QA).
                await page.GetByTestId("sc-open-full-review").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("api-quality-review\\?view=testplaner&plan=m2lb-kode67-api-ende-til-ende"), new() { Timeout = 60000 });
                var plan = page.Locator("[data-testid=atp-plan][data-seed=m2lb-kode67-api-ende-til-ende]");
                await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(plan.GetByTestId("atp-plan-toggle")).ToBeCheckedAsync();
                var cases = page.GetByTestId("atp-case");
                await Assertions.Expect(cases.First).ToBeVisibleAsync(new() { Timeout = 60000 });
                return $"requirements [{string.Join(", ", requirements.Zip(states, (r, s) => $"{r}={s}"))}] · summary «{summary}» → Kode 6/7 testplan selected with {await cases.CountAsync()} case(s)";
            });

            await steps.RunAsync("Skolenærvær › Verifisering › Runtime Message Verification: read-only scope and the verification panel", async () =>
            {
                await OpenIqrAsync(page, "?view=skolenaervaer");
                await page.GetByTestId("snt-area-Verify").ClickAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("tab=message-verification"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("snt-subtab-message-verification")).ToHaveAttributeAsync("aria-current", "page");
                await Assertions.Expect(page.GetByTestId("snt-pack").Locator("h2", new() { HasText = "Runtime Message Verification" })).ToBeVisibleAsync();
                await Assertions.Expect(page.GetByTestId("snt-verification-scope")).ToContainTextAsync("Én verifisert melding er bevis bare for den meldingen");
                await Assertions.Expect(page.Locator("[data-testid=mvp], [data-testid=mvp-unavailable]").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var panel = await page.GetByTestId("mvp-unavailable").CountAsync() > 0 ? "mvp-unavailable: " + await page.GetByTestId("mvp-unavailable").InnerTextAsync()
                    : $"mvp: form {await page.GetByTestId("mvp-form").CountAsync()} · history rows {await page.GetByTestId("mvp-history-row").CountAsync()} · empty {await page.GetByTestId("mvp-history-empty").CountAsync()}";
                return panel;
            });

            await steps.RunAsync("Skolenærvær › Verifisering › Source / Architecture Checks: rule results with their evidence source", async () =>
            {
                await page.GetByTestId("snt-subtab-architecture-rules").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("tab=architecture-rules"), new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("snt-pack").Locator("h2", new() { HasText = "Kilde- og arkitektursjekker" })).ToBeVisibleAsync();
                await Assertions.Expect(page.GetByTestId("snt-rules-provenance")).ToContainTextAsync("Evidence source", new() { Timeout = 120000 });
                var rules = page.GetByTestId("snt-rule");
                (await rules.CountAsync()).Should().BeGreaterThan(0, "the architecture rules are listed with their assessment");
                var outcomes = await AttrsAsync(rules, "data-outcome");
                var ids = await AttrsAsync(rules, "data-rule");
                return $"{ids.Length} rule(s): {string.Join(", ", ids.Zip(outcomes, (r, o) => $"{r}={o}").Take(10))} · provenance «{(await page.GetByTestId("snt-rules-provenance").InnerTextAsync()).Trim()}»"
                    + (await page.GetByTestId("snt-rules-summary").CountAsync() > 0 ? $" · summary «{(await page.GetByTestId("snt-rules-summary").InnerTextAsync()).Replace('\n', ' ')}»" : "");
            });

            await steps.RunAsync("Source / Architecture Checks › the summary's action: the M2LB integration is added from its Test Pack proposal, the M2LB application source is bound to it in Setup & evidence and the rules are assessed against it", async () =>
            {
                var before = await AttrsAsync(page.GetByTestId("snt-rule"), "data-outcome");
                var summaryBefore = await page.GetByTestId("snt-rules-summary").CountAsync() > 0 ? Flat(await page.GetByTestId("snt-rules-summary").InnerTextAsync()) : "";
                var action = page.GetByTestId("snt-rules-summary-action");
                await Assertions.Expect(action).ToBeVisibleAsync(new() { Timeout = 30000 });
                var label = Flat(await action.InnerTextAsync());
                if (label.StartsWith("Choose M2LB application evidence", StringComparison.Ordinal))
                {
                    before.Should().OnlyContain(outcome => outcome == "NotAssessed", "ambiguous M2LB evidence must leave these checks unassessed");
                    await action.ClickAsync();
                    await Assertions.Expect(page).ToHaveURLAsync(new Regex("target-environments"), new() { Timeout = 60000 });
                    await ChooseCanonicalM2lbProjectEvidenceAsync(page, await CurrentM2lbAnalysisSnapshotAsync(page));
                    await OpenIqrAsync(page, "?view=skolenaervaer&tab=architecture-rules");
                    action = page.GetByTestId("snt-rules-summary-action");
                    await Assertions.Expect(action).ToBeVisibleAsync(new() { Timeout = 60000 });
                    label = Flat(await action.InnerTextAsync());
                }
                // D3: the M2LB application source binds through ITS integrations (SkoleNaervaerJourneyPack: Education CDC, Period Closed); while none of
                // them is configured in the Target Environment the next step is to add one, never a binding page with nothing to bind to.
                var reason = Flat(await page.GetByTestId("snt-rules-summary-reason").InnerTextAsync());
                // Known gaps 2026-12-14 (intended change): an integration an earlier run added from the proposal but the pack does not recognize
                // (Education CDC with a synthetic topic) is named with what it needs, and the action completes it instead of adding another.
                if (label.StartsWith("Complete ", StringComparison.Ordinal))
                {
                    reason.Should().MatchRegex(@"^\d+ integrations? added but not identified: .+ needs ", $"the summary «{summaryBefore}» names the integration that is not recognized and what it needs");
                    label.Should().EndWith("in Integrations");
                }
                else
                {
                    label.Should().StartWith("Add the integration for").And.Contain("M2LB", $"the summary «{summaryBefore}» sends the tester to add the M2LB integration first");
                    reason.Should().Match(r => r.Contains("Education CDC") || r.Contains("Period Closed"), "the reason names the integrations the M2LB source is bound through");
                }
                await action.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("section=target-environments.*tab=integrations|tab=integrations.*section=target-environments"), new() { Timeout = 60000 });

                // Target Environment › Integrations: the Test Pack's proposal for Education CDC (or Period Closed) → «Review & add».
                var proposals = page.GetByTestId("ip-pack-proposal");
                await Assertions.Expect(proposals.First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var templates = await AttrsAsync(proposals, "data-template");
                var titles = (await page.Locator("[data-testid=ip-pack-proposal] .ip-proposal-title").AllInnerTextsAsync()).Select(Flat).ToArray();
                // The card is identified by its template (the integration names in the reason); its title describes the flow («… BiRK CDC → SkoleAdapter»).
                // A tester takes the one that is ready to add (data-ready); otherwise Period Closed, then Education CDC, and fills what it asks for.
                // 2026-12-14 (full run): in a shared database several stored snapshots match the M2LB application (other journeys' M2LB-derived
                // ZIPs), so both proposals «Need decision» (which evidence). Education CDC was taken then, with a synthetic topic: the pack identifies
                // Education CDC only by its CDC source table (dbo.<table> or a CDC topic naming it), which the Test Pack cannot know for an
                // environment, so the integration was saved but rightly not recognized as Education CDC and the rules stayed «Not assessed».
                // Period Closed carries its own identity from the Test Pack (channel skole.perioder), so it is the one a tester can add as proposed.
                string[] roleTemplates = ["skolenaervaer-period-closed", "skolenaervaer-education-cdc"];
                var ready = await AttrsAsync(proposals, "data-ready");
                var index = Array.FindIndex(templates, t => roleTemplates.Contains(t) && ready[Array.IndexOf(templates, t)] == "true");
                if (index < 0) index = roleTemplates.Select(t => Array.IndexOf(templates, t)).FirstOrDefault(i => i >= 0, -1);
                index.Should().BeGreaterThanOrEqualTo(0, $"the Integrations tab proposes Education CDC or Period Closed (proposals: [{string.Join(", ", templates.Zip(titles, (k, t) => $"{k}={t}"))}])");
                var proposal = proposals.Nth(index);
                var template = templates[index];
                var rowsBefore = await AttrsAsync(page.GetByTestId("ip-row"), "data-integration-id");
                await proposal.GetByTestId("ip-pack-proposal-review").ClickAsync();
                var editor = page.GetByTestId("ip-editor");
                await Assertions.Expect(editor).ToBeVisibleAsync(new() { Timeout = 60000 });
                // The template is applied where empty; if it conflicts with a value the form already has, the tester applies it where empty.
                if (await page.GetByTestId("ip-edit-template-confirm").CountAsync() > 0) await page.GetByTestId("ip-edit-template-where-empty").ClickAsync();

                // Required values the template does not know for this environment get obviously synthetic values (nothing is contacted).
                var filled = new List<string>();
                var name = page.GetByTestId("ip-edit-name");
                if (string.IsNullOrWhiteSpace(await name.InputValueAsync())) { await name.FillAsync($"{titles[index]} (synthetic test)"); await name.PressAsync("Tab"); filled.Add("name"); }
                var topic = page.GetByTestId("ip-edit-topic");
                if (await topic.CountAsync() > 0 && string.IsNullOrWhiteSpace(await topic.InputValueAsync())) { await topic.FillAsync("synthetic-test-topic-not-real"); await topic.PressAsync("Tab"); filled.Add("topic"); }
                var displayName = Flat(await name.InputValueAsync());

                // Evidence: the ambiguous M2LB application evidence is chosen as a person would — the M2LB snapshot (M2LB.zip), not M2LB.Common.
                var evidence = page.GetByTestId("ip-edit-evidence");
                await Assertions.Expect(evidence).ToBeVisibleAsync(new() { Timeout = 30000 });
                string chosen;
                if (await page.GetByTestId("ip-edit-evidence-use").CountAsync() > 0)
                {
                    chosen = Flat(await page.GetByTestId("ip-edit-evidence-candidate").InnerTextAsync());
                    if (await page.GetByTestId("ip-edit-evidence-use").GetAttributeAsync("aria-pressed") != "true") await page.GetByTestId("ip-edit-evidence-use").ClickAsync();
                }
                else
                {
                    if (await page.GetByTestId("ip-edit-evidence-choices").CountAsync() == 0)
                    {
                        (await page.GetByTestId("ip-edit-evidence-choose").CountAsync()).Should().BeGreaterThan(0,
                            $"the M2LB application evidence can be chosen in the form (evidence card «{Flat(await evidence.InnerTextAsync())}»)");
                        await page.GetByTestId("ip-edit-evidence-choose").ClickAsync();
                    }
                    var options = page.GetByTestId("ip-edit-evidence-option");
                    await Assertions.Expect(options.First).ToBeVisibleAsync(new() { Timeout = 30000 });
                    var texts = (await options.AllInnerTextsAsync()).Select(Flat).ToArray();
                    var pick = Array.FindIndex(texts, t => Regex.IsMatch(t, @"^M2LB\.zip\b", RegexOptions.IgnoreCase));
                    if (pick < 0) pick = Array.FindIndex(texts, t => t.Contains("M2LB") && !t.Contains("Common"));
                    pick.Should().BeGreaterThanOrEqualTo(0, $"the M2LB snapshot is one of the evidence choices (choices: [{string.Join(" | ", texts)}])");
                    chosen = texts[pick];
                    await options.Nth(pick).Locator("input").CheckAsync();
                }
                await Assertions.Expect(page.GetByTestId("ip-edit-evidence-confirm")).ToBeVisibleAsync(new() { Timeout = 30000 });
                var archive = Regex.Match(chosen, @"^\S+").Value;
                await Assertions.Expect(page.GetByTestId("ip-edit-evidence-confirm")).ToContainTextAsync(archive);

                await page.GetByTestId("ip-edit-save").ClickAsync();
                var status = page.GetByTestId("ip-save-status");
                await Assertions.Expect(status).ToHaveAttributeAsync("data-state", "Saved", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ip-editor")).ToHaveCountAsync(0, new() { Timeout = 30000 });
                var saved = Flat(await status.InnerTextAsync());
                await Assertions.Expect(page.GetByTestId("ip-row")).ToHaveCountAsync(rowsBefore.Length + 1, new() { Timeout = 60000 });
                // The catalog row of the new integration says its source evidence is bound (bound on save).
                var newId = (await AttrsAsync(page.GetByTestId("ip-row"), "data-integration-id")).Except(rowsBefore).Single();
                var newRow = page.Locator($"[data-testid=ip-row][data-integration-id='{newId}']");
                await Assertions.Expect(newRow.GetByTestId("ip-row-source-evidence")).ToHaveAttributeAsync("data-bound", "true", new() { Timeout = 30000 });

                // IQR › Setup & evidence: the M2LB application source is bound to that integration.
                await OpenIqrAsync(page, "?view=setup-evidence");
                var stage = page.Locator("[data-testid=iqr-stage][data-stage=binding]");
                await Assertions.Expect(stage).ToBeVisibleAsync(new() { Timeout = 120000 });
                var toggle = page.GetByTestId("iqr-source-details-toggle");
                if (await toggle.GetAttributeAsync("aria-expanded") != "true") await toggle.ClickAsync();
                await Assertions.Expect(page.GetByTestId("iqr-source-setup")).ToBeVisibleAsync(new() { Timeout = 60000 });
                var integration = page.Locator("#iqr-source-integration");
                var offered = (await integration.Locator("option").AllTextContentsAsync()).Select(Flat).Where(o => o.Length > 0 && o != "Select an integration").ToArray();
                offered.Should().Contain(displayName, $"the integration just added is offered for binding (offered: [{string.Join(", ", offered)}])");
                await SelectContainingAsync(integration, displayName);
                var primary = page.GetByTestId("iqr-primary");
                await Assertions.Expect(primary).ToBeEnabledAsync(new() { Timeout = 120000 });
                var primaryOptions = (await primary.Locator("option").AllTextContentsAsync()).Select(Flat).ToArray();
                var primaryText = primaryOptions.FirstOrDefault(o => o.Contains(archive));
                primaryText.Should().NotBeNull($"the M2LB snapshot «{archive}» is offered as the source (options: [{string.Join(" | ", primaryOptions)}])");
                // 2026-12-14 (full run): the choice is saved by a PUT; opening the next view before it answered cancelled it in the browser
                // («Failed to fetch»), so the rules stayed «Not assessed». Wait for the save to be answered, as the page does, before moving on.
                var bound = await page.RunAndWaitForResponseAsync(() => SelectContainingAsync(primary, primaryText!),
                    r => r.Request.Method == "PUT" && r.Url.Contains("/api/integration-review/evidence-bindings"), new() { Timeout = 120000 });
                bound.Ok.Should().BeTrue($"the binding is saved (HTTP {bound.Status})");
                await Assertions.Expect(page.GetByTestId("iqr-bound-empty")).ToHaveCountAsync(0, new() { Timeout = 120000 });
                // Project Evidence must name the same exact M2LB snapshot as primary; multiple imported M2LB versions
                // deliberately remain ambiguous until the tester makes this separate evidence decision.
                await ChooseCanonicalM2lbProjectEvidenceAsync(page, Guid.Parse(await primary.InputValueAsync()));

                await OpenIqrAsync(page, "?view=skolenaervaer&tab=architecture-rules");
                await Assertions.Expect(page.GetByTestId("snt-rule").First).ToBeAttachedAsync(new() { Timeout = 120000 });
                var after = await AttrsAsync(page.GetByTestId("snt-rule"), "data-outcome");
                var summaryAfter = await page.GetByTestId("snt-rules-summary").CountAsync() > 0 ? Flat(await page.GetByTestId("snt-rules-summary").InnerTextAsync()) : "";
                after.Should().Contain(o => o != "NotAssessed",
                    $"with the M2LB application source bound the rules are assessed (before [{string.Join(", ", before)}] «{summaryBefore}», after [{string.Join(", ", after)}] «{summaryAfter}»)");
                return $"«{label}» · reason «{reason}» · added {template} as «{displayName}»{(filled.Count > 0 ? $" (synthetic {string.Join("/", filled)})" : "")} with evidence «{archive}» · «{saved}» · bound via «{displayName}» → «{primaryText}» · rules [{string.Join(", ", before)}] → [{string.Join(", ", after)}]";
            });

            // ── Setup & evidence › Integration journeys › Scenario capability ──
            await steps.RunAsync("Setup & evidence › Integration journeys › Scenario capability: what each scenario needs and how far it is verifiable", async () =>
            {
                await OpenIqrAsync(page, "?view=setup-evidence");
                await Assertions.Expect(page.GetByTestId("iqr-group-active-tests-view")).ToBeVisibleAsync(new() { Timeout = 120000 });
                await page.GetByTestId("iqr-open-journeys-toggle").ClickAsync();
                var panel = page.GetByTestId("ijp-panel");
                await Assertions.Expect(panel).ToBeVisibleAsync(new() { Timeout = 120000 });
                if (await page.GetByTestId("ijp-pack-skolenaervaer").CountAsync() > 0) await page.GetByTestId("ijp-pack-skolenaervaer").CheckAsync();
                await page.GetByTestId("ijp-tab-scenarios").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ijp-tab-scenarios")).ToHaveAttributeAsync("aria-selected", "true");
                await Assertions.Expect(page.GetByTestId("ijp-tabpanel")).ToHaveAttributeAsync("data-tab", "scenarios");
                await Assertions.Expect(page.GetByTestId("ijp-capability-intro")).ToContainTextAsync("Execution and verification are separate");
                var cards = page.GetByTestId("ijp-capability");
                (await cards.CountAsync()).Should().BeGreaterThan(0, "the Skolenærvær pack declares scenarios with their capability");
                var statuses = await page.GetByTestId("ijp-capability-status").AllTextContentsAsync();
                statuses.Select(s => s.Trim()).Should().OnlyContain(s => new[] { "Runnable", "Conditionally runnable", "Operator required", "Not assessed", "Blocked" }.Contains(s));
                var executions = await page.GetByTestId("ijp-capability-execution").AllTextContentsAsync();
                executions.Select(s => s.Trim()).Should().OnlyContain(s => s.Length > 0);
                var journeys = await AttrsAsync(page.GetByTestId("ijp-capabilities"), "data-journey");
                var summaries = await page.GetByTestId("ijp-capability-summary").AllInnerTextsAsync();
                return $"{await cards.CountAsync()} scenario(s) · journeys [{string.Join(", ", journeys)}] · {string.Join(" | ", summaries)} · statuses {string.Join(", ", statuses.Select(s => s.Trim()).Distinct())}";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Pipeline_Review_section_tabs_show_M2LB_pipelines_stages_templates_and_environments()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-pr").Attach();
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);
            var tabs = page.GetByTestId("pr-tabs");

            async Task OpenTabAsync(string key)
            {
                await tabs.Locator($"[data-key={key}]").ClickAsync();
                await Assertions.Expect(tabs.Locator($"[data-key={key}]")).ToHaveAttributeAsync("aria-selected", "true");
                await Assertions.Expect(page.GetByTestId("pr-placeholder")).ToHaveCountAsync(0);
            }

            await steps.RunAsync("Pipeline Review opens M2LB's reviewed snapshot", async () =>
            {
                await page.GotoAsync(Url("pipeline-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await page.Locator("[data-testid=pr-page][aria-busy=false]").WaitForAsync(new() { Timeout = 240000 });
                await Assertions.Expect(tabs).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("pr-source-name")).ToContainTextAsync("M2LB");
                await Assertions.Expect(page.GetByTestId("pr-provider-fact")).ToContainTextAsync("Azure Pipelines");
                return $"source «{await page.GetByTestId("pr-source-name").InnerTextAsync()}» · status «{(await page.GetByTestId("pr-status").InnerTextAsync()).Trim()}»";
            });

            await steps.RunAsync("Pipeline Review › Overview: counts, DEV/QA validation cards, M2LB triggers and artifacts", async () =>
            {
                await OpenTabAsync("overview");
                await Assertions.Expect(page.GetByTestId("pr-overview")).ToBeVisibleAsync();
                var count = int.Parse(Regex.Match(await page.GetByTestId("pr-pipeline-count").InnerTextAsync(), @"\d+").Value);
                count.Should().BeGreaterThanOrEqualTo(30, "M2LB has 26 service pipelines (-dev/-qa) plus runtests, security-rescan, renovate-pipeline and aspire-validation");
                (await AttrsAsync(page.GetByTestId("pr-summary-card"), "data-key")).Should().Contain(new[] { "pipelines", "deployments", "tests", "environments", "findings" });
                (await AttrsAsync(page.GetByTestId("pr-validation-card"), "data-environment")).Should().Contain(new[] { "DEV", "QA" });
                var triggers = await TextAsync(page.GetByTestId("pr-triggers"));
                triggers.Should().Contain("person-dev").And.Contain("person-qa").And.Contain("security-rescan").And.Contain("runtests");
                await Assertions.Expect(page.GetByTestId("pr-trigger-summary")).ToContainTextAsync("Scheduled");
                var artifacts = await TextAsync(page.GetByTestId("pr-artifacts"));
                artifacts.Should().Contain("migrations").And.Contain("webapp");
                var path = await page.GetByTestId("pr-release-path").CountAsync() > 0 ? (await page.GetByTestId("pr-release-path").InnerTextAsync()).Replace('\n', ' ') : await page.GetByTestId("pr-no-environments").InnerTextAsync();
                return $"{count} pipelines · trigger summary «{(await page.GetByTestId("pr-trigger-summary").InnerTextAsync()).Replace('\n', ' ')}» · artifacts «{artifacts.Trim()}» · release path «{path[..Math.Min(160, path.Length)]}»";
            });

            await steps.RunAsync("Pipeline Review › Flow: every pipeline with its M2LB stages", async () =>
            {
                await OpenTabAsync("flow");
                await Assertions.Expect(page.GetByTestId("pr-map")).ToContainTextAsync("Delivery flow by pipeline");
                await Assertions.Expect(page.GetByTestId("pr-flow-count")).ToContainTextAsync(new Regex(@"Showing \d+ of \d+ pipelines"));
                (await page.GetByTestId("pr-flow-pipeline").CountAsync()).Should().BeGreaterThanOrEqualTo(30);
                var map = await TextAsync(page.GetByTestId("pr-map"));
                map.Should().Contain("person-dev").And.Contain("frontend-qa");
                var stages = await page.GetByTestId("pr-flow-node").Locator(".prv-node-name").AllTextContentsAsync();
                stages.Select(s => s.Trim()).Should().Contain(new[] { "Unit tests", "Build and push image" }, "the stage display names of M2LB's stage templates");
                return $"{await page.GetByTestId("pr-flow-pipeline").CountAsync()} pipelines · «{await page.GetByTestId("pr-flow-count").InnerTextAsync()}» · stages {string.Join(", ", stages.Select(s => s.Trim()).Distinct().Take(12))}";
            });

            await steps.RunAsync("Pipeline Review › Findings: source-based findings grouped, naming M2LB pipelines", async () =>
            {
                await OpenTabAsync("gaps");
                await Assertions.Expect(page.GetByTestId("pr-gaps-meaning")).ToHaveTextAsync("Findings are source-based review observations, not proof that a pipeline execution failed.");
                var groups = page.GetByTestId("pr-gap-group");
                (await groups.CountAsync()).Should().BeGreaterThan(0, "M2LB's pipelines have source findings (e.g. the placeholder security scan)");
                var categories = await AttrsAsync(groups, "data-category");
                var text = await TextAsync(page.GetByTestId("pr-gaps"));
                Regex.IsMatch(text, @"\b(person|frontend|tjeneste|skoleservice|proxy|revisjon|hendelse)-(dev|qa)\b|security-rescan|runtests|renovate-pipeline").Should().BeTrue("findings name the M2LB pipeline they are about");
                return $"«{(await page.GetByTestId("pr-gaps").Locator("h2").First.InnerTextAsync()).Trim()}» · {await groups.CountAsync()} group(s) [{string.Join(", ", categories.Distinct())}] · «{(await page.GetByTestId("pr-gaps-grouping").InnerTextAsync()).Trim()}»";
            });

            await steps.RunAsync("Pipeline Review › Tests: gating matrix and M2LB's test steps", async () =>
            {
                await OpenTabAsync("tests");
                await Assertions.Expect(page.GetByTestId("pr-tests-summary")).ToContainTextAsync("Tests & checks");
                await Assertions.Expect(page.GetByTestId("pr-tests-distinction")).ToContainTextAsync("A test that exists is not a test that gates deployment.");
                (await page.GetByTestId("pr-matrix-row").CountAsync()).Should().BeGreaterThan(0);
                // Opening Tests may preselect «Needs review»: show every test and check.
                await page.GetByTestId("pr-test-gate").SelectOptionAsync(new SelectOptionValue { Index = 0 });
                await Assertions.Expect(page.GetByTestId("pr-test-count")).ToContainTextAsync(new Regex(@"Showing (\d+) of \1 tests and checks"));
                var table = await TextAsync(page.GetByTestId("pr-test-table"));
                // Step display names from M2LB's YAML: .pipeline/runtests.yml and .pipeline/templates/image-scan-gate.yml.
                var missing = new[] { "Run AutorisasjonService UnitTests", "Run Person ApiTests", "Image vulnerability gate (Trivy)" }.Where(n => !table.Contains(n)).ToList();
                missing.Should().BeEmpty($"the test table lists M2LB's test and check steps; first rows: «{string.Join(" | ", (await page.GetByTestId("pr-test-row").AllTextContentsAsync()).Take(4).Select(r => Regex.Replace(r, @"\s+", " ").Trim()))}»");
                return $"«{await page.GetByTestId("pr-test-count").InnerTextAsync()}» · matrix rows {string.Join(", ", (await page.GetByTestId("pr-matrix-row").Locator("th").AllInnerTextsAsync()).Select(t => t.Trim()))}";
            });

            await steps.RunAsync("Pipeline Review › Security: the six pipeline security checks with results", async () =>
            {
                await OpenTabAsync("security");
                await Assertions.Expect(page.GetByTestId("pr-security")).ToBeVisibleAsync(new() { Timeout = 60000 });
                var checks = await AttrsAsync(page.GetByTestId("pr-security-check"), "data-check");
                checks.Should().BeEquivalentTo("pipe-placeholder-scans", "pipe-code-scan", "pipe-every-pipeline-scans", "pipe-image-scan-before-push", "pipe-image-scan-blocks", "pipe-nightly-rescan");
                var results = await page.GetByTestId("pr-security-result").AllInnerTextsAsync();
                results.Should().OnlyContain(r => new[] { "Configured", "Fails", "Not required", "Nothing to judge" }.Contains(r.Trim()));
                return string.Join(" · ", checks.Zip(results, (c, r) => $"{c}={r.Trim()}"));
            });

            string? planId = null;
            await steps.RunAsync("Pipeline Review › Testplans: «Record in testplans» records the security checks' results on the seeded M2LB testplan", async () =>
            {
                await page.GetByTestId("pr-page-views").GetByText("Testplans").ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("pipeline-review\\?view=testplans"), new() { Timeout = 60000 });
                var plan = page.Locator("[data-testid=prt-plan]", new() { HasText = "Sikkerhetsskanning i pipelines" }).First;
                await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 240000 });
                planId = await plan.GetAttributeAsync("data-plan");
                // 2026-12-13 (user: «I thought Trivy was already scanning»): what the current M2LB.zip's YAML says, case by case. Trivy gates the
                // image before the push and blocks in QA only (SEC-01, SEC-11); MSDO is a disabled placeholder, judged on the 24 backend
                // pipelines for SEC-06 and on the 2 frontend pipelines for SEC-07; the nightly rescan is configured (SEC-08).
                ILocator Case(string id) => plan.Locator("[data-testid=prt-case]", new() { Has = page.Locator(".prt-id", new() { HasTextRegex = new Regex($"^\\s*{id}\\s*$") }) });
                async Task<string> WhyAsync(string id) => Flat(await Case(id).GetByTestId("prt-case-now").TextContentAsync() ?? "");
                foreach (var (id, now) in new[] { ("SEC-01", "passed"), ("SEC-11", "passed"), ("SEC-06", "failed"), ("SEC-07", "failed"), ("SEC-08", "passed") })
                    await Assertions.Expect(Case(id)).ToHaveAttributeAsync("data-now", now, new() { Timeout = 60000 });
                var sec06 = await WhyAsync("SEC-06");
                sec06.Should().Contain("24 backend pipelines").And.Contain("security-devops-scan.yml").And.NotContain("frontend-dev");
                var sec07 = await WhyAsync("SEC-07");
                sec07.Should().Contain("2 frontend pipelines (frontend-dev, frontend-qa)").And.Contain("Check for vulnerable packages").And.NotContain("26 ");
                (await WhyAsync("SEC-08")).Should().Contain("registered in Azure DevOps");
                (await WhyAsync("SEC-11")).Should().Contain("Image scan blocks (QA/prod)");
                output.WriteLine($"[tt-pr] SEC-06 why «{sec06[..Math.Min(220, sec06.Length)]}» · SEC-07 why «{sec07[..Math.Min(260, sec07.Length)]}»");
                var judged = plan.Locator("[data-testid=prt-case][data-now=passed], [data-testid=prt-case][data-now=failed]");
                (await judged.CountAsync()).Should().BeGreaterThan(0, "the M2LB pipelines judge the plan's cases now");
                var record = page.GetByTestId("prt-record");
                (await record.IsEnabledAsync()).Should().BeTrue($"recording is offered (title: {await record.GetAttributeAsync("title")})");
                await record.ClickAsync();
                await Assertions.Expect(page.GetByTestId("prt-notice")).ToContainTextAsync(new Regex("Recorded|already recorded"), new() { Timeout = 60000 });
                var lines = new List<string>();
                foreach (var c in await judged.AllAsync())
                {
                    var now = await c.GetAttributeAsync("data-now");
                    await Assertions.Expect(c).ToHaveAttributeAsync("data-recorded", now!, new() { Timeout = 60000 });
                    lines.Add($"{(await c.GetAttributeAsync("data-case"))?[..8]}={now}");
                }
                return $"plan {planId} · «{Flat(await page.GetByTestId("prt-notice").InnerTextAsync())}» · recorded [{string.Join(", ", lines)}]";
            });

            await steps.RunAsync("Testgjennomføring and Testrapport show the results recorded by Pipeline Review", async () =>
            {
                planId.Should().NotBeNullOrEmpty();
                await page.GotoAsync(Url($"technical-testing/plan-execution?plan={planId}"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("mtx-page")).ToContainTextAsync("Pipeline Review", new() { Timeout = 120000 });
                await page.GetByTestId("mtx-report-link").ClickAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("mtr-body")).ToContainTextAsync("kjørt av Pipeline Review", new() { Timeout = 240000 });
                var report = Flat(await page.GetByTestId("mtr-body").InnerTextAsync());
                var at = report.IndexOf("kjørt av Pipeline Review", StringComparison.Ordinal);
                await page.GotoAsync(Url("pipeline-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(tabs).ToBeVisibleAsync(new() { Timeout = 240000 });
                return $"Testrapport «…{report[Math.Max(0, at - 120)..Math.Min(report.Length, at + 30)]}…»";
            });

            await steps.RunAsync("Pipeline Review › Environments: DEV and QA cards, M2LB deployments, progression stated", async () =>
            {
                await OpenTabAsync("environments");
                (await AttrsAsync(page.GetByTestId("pr-env-card"), "data-environment")).Should().Contain(new[] { "DEV", "QA" });
                var deployments = page.GetByTestId("pr-deployment");
                (await deployments.CountAsync()).Should().BeGreaterThan(0);
                var table = await TextAsync(page.GetByTestId("pr-deployment-table"));
                table.Should().Contain("person-dev").And.Contain("person-qa");
                await Assertions.Expect(page.Locator("[data-testid=pr-no-progression], [data-testid=pr-progression]").First).ToBeVisibleAsync();
                var progression = await page.GetByTestId("pr-no-progression").CountAsync() > 0 ? "no source relationship (stated)" : (await page.GetByTestId("pr-progression").InnerTextAsync()).Replace('\n', ' ');
                return $"{await deployments.CountAsync()} deployment(s) · progression: {progression}";
            });

            await steps.RunAsync("Pipeline Review › Dependencies: M2LB's pipelines with roles and their stage templates", async () =>
            {
                await OpenTabAsync("dependencies");
                (await page.GetByTestId("pr-pipeline-row").CountAsync()).Should().BeGreaterThanOrEqualTo(30);
                var rows = await page.GetByTestId("pr-pipeline-row").AllTextContentsAsync();
                rows.Should().Contain(r => r.Contains("security-rescan") && r.Contains("Scheduled"));
                rows.Should().Contain(r => r.Contains("runtests") && r.Contains("Pull-request validation"));
                rows.Should().Contain(r => r.Contains("deploy-container-app") && r.Contains("Template"));
                var relationships = page.GetByTestId("pr-relationship");
                (await AttrsAsync(relationships, "data-kind")).Should().Contain("IncludesTemplate");
                var relationText = await TextAsync(page.GetByTestId("pr-relationships"));
                relationText.Should().Contain("includes template").And.Contain("unit-test");
                return $"{rows.Count} pipeline row(s) · {await relationships.CountAsync()} relationship(s) · «{(await page.GetByTestId("pr-relationship-section").Locator("h2").InnerTextAsync()).Trim()}»";
            });

            await steps.RunAsync("Pipeline Review › Changes: snapshot comparison, or the plain «only one snapshot» state", async () =>
            {
                await OpenTabAsync("changes");
                await Assertions.Expect(page.GetByTestId("pr-changes-purpose")).ToContainTextAsync("Pipeline changes compares two immutable Source Analysis snapshots.");
                if (await page.GetByTestId("pr-compare-empty").CountAsync() > 0)
                {
                    await Assertions.Expect(page.GetByTestId("pr-compare-empty")).ToContainTextAsync("Only one Source Analysis snapshot exists for this Target Environment");
                    return "one snapshot → «" + (await page.GetByTestId("pr-compare-empty").InnerTextAsync()).Trim() + "»";
                }
                await Assertions.Expect(page.GetByTestId("pr-compare-current")).ToContainTextAsync("Current:");
                var options = await page.GetByTestId("pr-compare-previous").Locator("option").AllInnerTextsAsync();
                options.Should().NotBeEmpty();
                var chosen = await page.GetByTestId("pr-compare-previous").InputValueAsync();
                if (string.IsNullOrEmpty(chosen))
                {
                    await Assertions.Expect(page.GetByTestId("pr-compare")).ToBeDisabledAsync();
                    if (options.Count < 2) return $"no earlier snapshot preselected · options [{string.Join(" | ", options)}] · Compare disabled";
                    await page.GetByTestId("pr-compare-previous").SelectOptionAsync(new SelectOptionValue { Index = 1 });
                }
                await Assertions.Expect(page.GetByTestId("pr-compare-hint")).ToBeVisibleAsync();
                await page.GetByTestId("pr-compare").ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=pr-no-changes], [data-testid=pr-change-table]").First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var outcome = await page.GetByTestId("pr-no-changes").CountAsync() > 0 ? "no change" : $"{await page.GetByTestId("pr-change").CountAsync()} change(s)";
                return $"«{await page.GetByTestId("pr-compare-current").InnerTextAsync()}» vs «{await page.GetByTestId("pr-compare-previous").Locator("option:checked").InnerTextAsync()}» → {outcome}"
                    + (await page.GetByTestId("pr-compare-unrelated").CountAsync() > 0 ? " · unrelated-source warning shown" : "");
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Dependency_Review_source_sections_show_M2LB_and_M2LB_Common_rules_packages_and_versions()
    {
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-dr").Attach();
        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);
            var result = page.GetByTestId("dr-result");

            // 2026-12-15 (ReviewPage): the summary, the findings and the earlier runs are always on the page; the other sections are extra tabs.
            async Task SectionAsync(string section)
            {
                if (section is "summary" or "findings") return;
                if (section == "history")
                {
                    var runs = page.GetByTestId("dr-history");
                    if (await runs.GetAttributeAsync("open") is null) await page.GetByTestId("dr-history-toggle").ClickAsync();
                    return;
                }
                var tab = page.GetByTestId($"dr-extra-{section}");
                await tab.ClickAsync();
                await Assertions.Expect(tab).ToHaveAttributeAsync("aria-selected", "true");
            }

            await steps.RunAsync("Dependency Review reviews M2LB with M2LB.Common included", async () =>
            {
                await page.GotoAsync(Url("dependency-review"), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.GetByTestId("dr-landing")).ToBeVisibleAsync(new() { Timeout = 240000 });
                await Assertions.Expect(page.GetByTestId("dr-landing-primary")).ToContainTextAsync("M2LB", new() { Timeout = 60000 });
                var include = page.Locator("[data-testid=dr-landing-include][data-repository='M2LB.Common']");
                if (await include.CountAsync() > 0) await include.ClickAsync();
                await Assertions.Expect(page.Locator("[data-testid=dr-landing-included][data-repository='M2LB.Common']")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await page.GetByTestId("dr-landing-run").ClickAsync();
                await Assertions.Expect(result).ToBeVisibleAsync(new() { Timeout = 600000 });
                await Assertions.Expect(page.Locator("[data-testid=dr-landing-included][data-repository='M2LB.Common']")).ToHaveAttributeAsync("data-pending", "false", new() { Timeout = 600000 });
                await Assertions.Expect(page.GetByTestId("dr-coverage-value")).ToHaveTextAsync(new Regex(@"/\s*2$"), new() { Timeout = 120000 });
                return $"summary: {(await page.GetByTestId("dr-summary").InnerTextAsync()).Replace('\n', ' ')}";
            });

            await steps.RunAsync("Dependency Review › Update flow: M2LB's 51 Renovate rules, groups and the never-updated Parquet.Net", async () =>
            {
                await SectionAsync("rules");
                var m2lb = page.Locator("[data-testid=dr-rule-map][data-repository='M2LB']");
                await Assertions.Expect(m2lb.GetByTestId("dr-rule-map-facts")).ToContainTextAsync("51 rules");
                await Assertions.Expect(m2lb.GetByTestId("dr-flow-never")).ToContainTextAsync("Parquet.Net");
                var groups = await m2lb.GetByTestId("dr-rule-map-group").AllTextContentsAsync();
                groups.Select(g => g.Trim()).Should().Contain(new[] { "Aspire - NuGet packages", "Aspire - NuGet packages MAJOR UPDATE" });
                var common = page.Locator("[data-testid=dr-rule-map][data-repository='M2LB.Common']");
                await Assertions.Expect(common.GetByTestId("dr-rule-map-facts")).ToContainTextAsync("3 rules");
                var commonGroups = await common.GetByTestId("dr-rule-map-group").AllTextContentsAsync();
                commonGroups.Select(g => g.Trim()).Should().Contain("M2LB.Common - NuGet packages MAJOR UPDATE");
                return $"M2LB «{await m2lb.GetByTestId("dr-rule-map-facts").InnerTextAsync()}» · never «{(await m2lb.GetByTestId("dr-flow-never").InnerTextAsync()).Trim()}» · M2LB.Common «{await common.GetByTestId("dr-rule-map-facts").InnerTextAsync()}»";
            });

            await steps.RunAsync("Dependency Review › Findings: findings that need review and the coverage limitations", async () =>
            {
                await SectionAsync("findings");
                var count = await page.GetByTestId("dr-findings-count").InnerTextAsync();
                var rules = (await AttrsAsync(page.GetByTestId("dr-finding"), "data-finding")).Select(id => id.Split('|')[0]).Distinct().ToArray();
                if (rules.Length == 0) await Assertions.Expect(page.GetByTestId("dr-no-findings")).ToHaveTextAsync("No policy findings need review.");
                var repositories = await AttrsAsync(page.GetByTestId("dr-finding"), "data-area");
                repositories.Should().OnlyContain(r => r == "M2LB" || r == "M2LB.Common");
                (await page.GetByTestId("dr-not-checked-item").CountAsync()).Should().BeGreaterThan(0, "the offline review names what it could not evaluate (runtime automation among them) under «Not checked»");
                return $"«{count.Trim()}» · groups [{string.Join(", ", rules)}] · repositories [{string.Join(", ", repositories.Distinct())}]";
            });

            await steps.RunAsync("Dependency Review › Dependency mapping: M2LB uses M2LB.Common's package at 6.3.0", async () =>
            {
                await SectionAsync("mapping");
                await Assertions.Expect(page.GetByTestId("dr-mapping")).ToBeVisibleAsync();
                var card = page.GetByTestId("dr-mapping-card").Filter(new() { Has = page.GetByTestId("dr-mapping-producer").Filter(new() { HasText = "M2LB.Common" }) }).First;
                await Assertions.Expect(card).ToBeVisibleAsync();
                await Assertions.Expect(card.GetByTestId("dr-mapping-consumer")).ToContainTextAsync("M2LB");
                await Assertions.Expect(card.GetByTestId("dr-mapping-producer-version")).ToContainTextAsync("6.3.0");
                var state = (await card.GetByTestId("dr-mapping-state").InnerTextAsync()).Trim();
                state.Should().StartWith("Mapped");
                return $"producer «{(await card.GetByTestId("dr-mapping-producer").InnerTextAsync()).Trim()}» {await card.GetByTestId("dr-mapping-producer-version").InnerTextAsync()} → consumer «{(await card.GetByTestId("dr-mapping-consumer").InnerTextAsync()).Trim()}» · «{state}»";
            });

            await steps.RunAsync("Dependency Review › Rule check: what Renovate would do, per package of M2LB", async () =>
            {
                await SectionAsync("simulation");
                await Assertions.Expect(page.GetByTestId("rc-hero")).ToContainTextAsync("Rule check");
                await Assertions.Expect(page.GetByTestId("rc-tally")).ToBeVisibleAsync();
                var packages = await page.GetByTestId("rc-package-select").Locator("option").AllTextContentsAsync();
                packages.Should().Contain(p => p.Contains("Shouldly"), "M2LB's declared packages can be checked one by one");
                // Check one package: what Renovate does with a patch, minor and major update of Shouldly.
                await SelectContainingAsync(page.GetByTestId("rc-package-select"), "Shouldly");
                await page.GetByTestId("rc-package-run").ClickAsync();
                var scenarios = page.GetByTestId("rc-package-result").GetByTestId("rc-package-scenario");
                await Assertions.Expect(scenarios.First).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("rc-package-error")).ToHaveCountAsync(0);
                var types = (await scenarios.Locator(".rc-step-type").AllTextContentsAsync()).Select(t => t.Trim()).ToArray();
                types.Should().Contain(new[] { "Patch", "Minor", "Major" });
                var results = await AttrsAsync(scenarios, "data-result");
                results.Should().OnlyContain(r => new[] { "Allowed", "Blocked", "BlockedByVersionConstraint", "RequiresApproval", "DeferredBySchedule", "Ignored", "NotProposed", "NotAssessable" }.Contains(r));
                var outcomes = (await scenarios.AllInnerTextsAsync()).Select(Flat).ToArray();
                return $"tally «{Flat(await page.GetByTestId("rc-tally").InnerTextAsync())}» · Shouldly: {string.Join(" | ", outcomes)}";
            });

            await steps.RunAsync("Dependency Review › Usage: real NuGet packages from M2LB's csproj files with their projects", async () =>
            {
                await SectionAsync("usage");
                await Assertions.Expect(page.GetByTestId("dr-usage-lead")).ToHaveTextAsync("Which projects use each NuGet package, read from the selected sources.");
                var shouldly = page.Locator("[data-testid=dr-usage-row][data-package='Shouldly']");
                await Assertions.Expect(shouldly).ToContainTextAsync("4.3.0");
                var common = page.Locator("[data-testid=dr-usage-row][data-package='M2LB.Common']");
                await Assertions.Expect(common).ToContainTextAsync("6.3.0");
                await Assertions.Expect(page.Locator("[data-testid=dr-usage-row][data-package='Azure.Messaging.ServiceBus']")).ToContainTextAsync("7.21.0");
                return $"«{await page.GetByTestId("dr-usage-shown").InnerTextAsync()}» · Shouldly «{(await shouldly.InnerTextAsync()).Replace('\n', ' ')[..Math.Min(140, (await shouldly.InnerTextAsync()).Length)]}»";
            });

            await steps.RunAsync("Dependency Review › Version differences: packages declared at other versions in M2LB and M2LB.Common", async () =>
            {
                await SectionAsync("versions");
                await Assertions.Expect(page.GetByTestId("dr-cross-source")).ToContainTextAsync("Version differences across selected sources");
                var wolverine = page.Locator("[data-testid=dr-cross-row][data-package='WolverineFx']");
                await Assertions.Expect(wolverine).ToContainTextAsync("6.67.1");
                await Assertions.Expect(wolverine).ToContainTextAsync("6.65.1");
                var hotChocolate = page.Locator("[data-testid=dr-cross-row][data-package='HotChocolate.AspNetCore']");
                await Assertions.Expect(hotChocolate).ToContainTextAsync("16.7.8");
                await Assertions.Expect(page.Locator("[data-testid=dr-cross-row][data-package='Shouldly']")).ToHaveCountAsync(0);
                return $"«{await page.GetByTestId("dr-cross-count").InnerTextAsync()}» · WolverineFx «{(await wolverine.InnerTextAsync()).Replace('\n', ' ')}»";
            });

            await steps.RunAsync("Dependency Review › Policy & updates: M2LB's renovate.json files, managers and package rules", async () =>
            {
                await SectionAsync("policy");
                await Assertions.Expect(page.GetByTestId("dr-policy")).ToContainTextAsync("Policy & updates");
                var config = await TextAsync(page.GetByTestId("dr-config-files"));
                config.Should().Contain("renovate.json");
                var rules = await TextAsync(page.GetByTestId("dr-rules-table"));
                rules.Should().Contain("ADR-028").And.Contain("Parquet.Net").And.Contain("matchFileNames");
                (await AttrsAsync(page.GetByTestId("dr-managers").Locator("[data-manager]"), "data-manager")).Should().Contain("nuget");
                return $"«{(await page.GetByTestId("dr-policy").Locator("h3").First.InnerTextAsync()).Trim()}» · managers [{string.Join(", ", await AttrsAsync(page.GetByTestId("dr-managers").Locator("[data-manager]"), "data-manager"))}]";
            });

            await steps.RunAsync("Dependency Review › Source scope: M2LB primary with M2LB.Common related", async () =>
            {
                await SectionAsync("scope");
                await Assertions.Expect(page.GetByTestId("dr-result-related")).ToContainTextAsync("M2LB.Common");
                var roles = await AttrsAsync(page.GetByTestId("dr-result-scope-entry"), "data-role");
                roles.Should().Contain(new[] { "Primary", "Related" });
                return $"related «{await page.GetByTestId("dr-result-related").InnerTextAsync()}» · entries [{string.Join(", ", roles)}]";
            });

            await steps.RunAsync("Dependency Review › Technical details: the declared inventory of M2LB", async () =>
            {
                await SectionAsync("technical");
                await Assertions.Expect(page.GetByTestId("dr-inventory")).ToContainTextAsync("Declared inventory");
                var deps = await TextAsync(page.GetByTestId("dr-deps-table"));
                deps.Should().Contain("Shouldly").And.Contain("Azure.Identity");
                return $"«{(await page.GetByTestId("dr-inventory").Locator("h4").First.InnerTextAsync()).Trim()}» · {deps.Length} characters in the dependency table";
            });

            await steps.RunAsync("Dependency Review › History: the stored source reviews", async () =>
            {
                await SectionAsync("history");
                var options = await page.GetByTestId("dr-history-run").First.Locator("option").AllInnerTextsAsync();
                options.Should().Contain(o => o.StartsWith("Source review") && o.Contains("finding"));
                return string.Join(" | ", options.Take(4));
            });

            await steps.RunAsync("Dependency Review › «Review again» stores a second run; History lists it first and shows it", async () =>
            {
                var before = (await page.GetByTestId("dr-history-run").First.Locator("option").AllInnerTextsAsync()).Count(o => o.StartsWith("Source review"));
                var again = page.GetByTestId("dr-landing-run");
                await Assertions.Expect(again).ToHaveTextAsync(new Regex("Review again"), new() { Timeout = 60000 });
                await again.ClickAsync();
                // The review runs (the button is busy); afterwards the History section lists every stored source review.
                async Task<int> MostOptionsAsync() => (await page.GetByTestId("dr-history-run").EvaluateAllAsync<int[]>("ss => ss.map(s => s.options.length)")).DefaultIfEmpty(0).Max();
                var seen = new List<string>();
                var count = 0;
                for (var deadline = DateTime.UtcNow.AddMinutes(10); DateTime.UtcNow < deadline; await page.WaitForTimeoutAsync(3000))
                {
                    if (await page.GetByTestId("dr-error").CountAsync() > 0) throw new Xunit.Sdk.XunitException("Review again failed: " + Flat(await page.GetByTestId("dr-error").InnerTextAsync()));
                    if (!await again.IsEnabledAsync()) { seen.Add("busy"); continue; }
                    if (await page.GetByTestId("dr-history").CountAsync() > 0 && await page.GetByTestId("dr-history").GetAttributeAsync("open") is null) await page.GetByTestId("dr-history-toggle").ClickAsync();
                    count = await MostOptionsAsync();
                    seen.Add($"options {count}");
                    if (count >= before + 2) break;
                }
                count.Should().BeGreaterThanOrEqualTo(before + 2,
                    $"«Review again» stores a second source review in History (before {before} stored; observed: {string.Join(", ", seen.Distinct())}; landing «{(await page.GetByTestId("dr-landing").CountAsync() > 0 ? Flat(await page.GetByTestId("dr-landing").InnerTextAsync()) : "")}»)");
                var history = page.Locator("[data-testid=dr-history] [data-testid=dr-history-run]");
                await Assertions.Expect(history).ToBeVisibleAsync(new() { Timeout = 30000 });
                var options = (await history.Locator("option").AllInnerTextsAsync()).Skip(1).ToArray();
                (await history.InputValueAsync()).Should().Be(await history.Locator("option").Nth(1).GetAttributeAsync("value"), "the newest stored run is the one shown");
                return $"{before} → {options.Length} stored run(s) · newest «{Flat(options[0])}»";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }

    [BrowserFact(RealM2lbManualTestingTests.ArchiveVariable, RealM2lbProjectSourcesTests.ComponentsVariable, BrowserTestServers.FrontendVariable, BrowserTestServers.BackendVariable)]
    public async Task Contract_checks_import_an_M2LB_source_contract_configure_its_environment_and_see_it_in_project_coverage()
    {
        // A local, unreachable environment: configuring bindings sends nothing («Nothing was sent to any API»); M2LB QA is never called.
        await _fixture.Context.AddInitScriptAsync("""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: 'tooltabs-ct-local', profiles: [{ id: 'tooltabs-ct-local',
              name: 'M2LB contracts (tool tabs, local)', environmentType: 'Local', targetUrl: 'http://127.0.0.1:9/',
              authentication: { requiresAuthentication: false, authenticationType: 'None' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        var page = await OpenAsync();
        var steps = new JourneySteps(page, output, "tt-ctm").Attach();
        string contract = "", file = "", project = "";

        async Task ReadyAsync(string route)
        {
            await page.GotoAsync(Url(route), new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("[data-testid=ct-page][aria-busy=false]").WaitForAsync(new() { Timeout = 120000 });
        }

        try
        {
            await RealM2lb.EnsureCurrentAsync(page, _folder, output);

            await steps.RunAsync("Contract checks › Import › From Source Analysis: one of M2LB's contracts is imported with its tests generated", async () =>
            {
                await ReadyAsync("api-quality-review?view=contracts&mode=import");
                await SelectContainingAsync(page.GetByTestId("ct-project"), "M2LB");
                await page.Locator("[data-testid=ct-page][aria-busy=false]").WaitForAsync(new() { Timeout = 120000 });
                await page.GetByTestId("ct-import-source-mode").CheckAsync(new() { Timeout = 120000 });
                var rows = page.Locator("[data-testid=ct-source-contract]:has([data-testid=ct-source-import-generate]:enabled)");
                await Assertions.Expect(rows.First).ToBeVisibleAsync(new() { Timeout = 120000 });
                var summary = Flat(await page.GetByTestId("ct-source-summary").InnerTextAsync());
                var row = rows.First;
                file = (await row.GetAttributeAsync("data-file"))!;
                await row.GetByTestId("ct-source-import-generate").ClickAsync();
                var imported = page.Locator($"[data-testid=ct-source-contract][data-file='{file}'] [data-testid=ct-source-open-tests]");
                await Assertions.Expect(imported.Or(page.GetByTestId("ct-error")).First).ToBeVisibleAsync(new() { Timeout = 120000 });
                await Assertions.Expect(page.GetByTestId("ct-error")).ToHaveCountAsync(0);
                var href = (await imported.First.GetAttributeAsync("href"))!;
                contract = Regex.Match(href, "contract=([^&]+)").Groups[1].Value;
                contract.Should().NotBeEmpty();
                return $"«{summary}» · imported {file} as {contract}";
            });

            await steps.RunAsync("Configure environment: the imported contract is previewed against the local environment and its binding applied", async () =>
            {
                await ReadyAsync("api-quality-review?view=contracts&mode=configure");
                await SelectContainingAsync(page.GetByTestId("ct-project"), "M2LB");
                await page.Locator("[data-testid=ct-page][aria-busy=false]").WaitForAsync(new() { Timeout = 60000 });
                project = Flat(await page.GetByTestId("ct-project").Locator("option:checked").InnerTextAsync());
                var pick = page.Locator($"[data-testid=ct-configure-select][data-key='{contract}']");
                await Assertions.Expect(pick).ToBeVisibleAsync(new() { Timeout = 60000 });
                await pick.CheckAsync();
                await page.GetByTestId("ct-configure-auth").SelectOptionAsync("None");
                await page.GetByTestId("ct-configure-preview").ClickAsync();
                var row = page.Locator($"[data-testid=ct-configure-row][data-key='{contract}']");
                await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 60000 });
                var status = await row.GetAttributeAsync("data-status");
                var preview = Flat(await row.InnerTextAsync());
                if (status == "NeedsReview") await row.GetByTestId("ct-configure-confirm-row").CheckAsync();
                var apply = row.GetByTestId("ct-configure-apply-row");
                if (await apply.CountAsync() > 0 && !await apply.IsCheckedAsync()) await apply.CheckAsync();
                await page.GetByTestId("ct-configure-confirm-env").CheckAsync();
                await Assertions.Expect(page.GetByTestId("ct-configure-apply")).ToBeEnabledAsync();
                await page.GetByTestId("ct-configure-apply").ClickAsync();
                await Assertions.Expect(page.GetByTestId("ct-message")).ToContainTextAsync("Nothing was sent to any API.", new() { Timeout = 60000 });
                await Assertions.Expect(page.GetByTestId("ct-message")).ToContainTextAsync(new Regex(@"^[1-9]\d* binding\(s\) applied"));
                var results = await AttrsAsync(page.GetByTestId("ct-configure-result-row"), "data-status");
                return $"project «{project}» · preview {status} «{preview[..Math.Min(120, preview.Length)]}» · «{(await page.GetByTestId("ct-message").InnerTextAsync()).Trim()}» · results [{string.Join(", ", results)}]";
            });

            await steps.RunAsync("Project coverage: the contract is counted for M2LB with its generated tests", async () =>
            {
                await ReadyAsync("api-quality-review?view=contracts&mode=coverage");
                await SelectContainingAsync(page.GetByTestId("ct-project"), "M2LB");
                var row = page.Locator($"[data-testid=ct-pcov-contract][data-key='{contract}']");
                await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(row.GetByTestId("ct-pcov-figures")).ToContainTextAsync(new Regex(@"tests [1-9]\d*/"));
                var kpis = (await page.GetByTestId("ct-pcov-kpi").AllInnerTextsAsync()).Select(Flat);
                return $"«{Flat(await row.GetByTestId("ct-pcov-figures").InnerTextAsync())}» · KPIs {string.Join(" | ", kpis)}";
            });

            steps.AssertAllPassed();
        }
        finally { await page.CloseAsync(); }
    }
}
