using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-12 (coordinator: the Kode 6/7 journeys only OPENED the plan because it needs QA): the tester RUNS the seeded «Kode 6/7 – API-kall ende
/// til ende» testplan (seed <c>m2lb-kode67-api-ende-til-ende</c>) in API Quality Review › Automated testplans, as caseworker A, tilgangsforvalter C
/// and caseworker B in turn, and the results are recorded in the testplan (Testgjennomføring, Testrapport — «kjørt av API Quality Review»).
/// <para>
/// THE CALLS GO TO <see cref="PersonServiceStandIn"/>, a local stand-in on this machine, NOT M2LB QA. It answers with the seeded test children
/// (Test Data «kode67-barn») and enforces graded access from the caller's test-made JWT, following the rules the seed cites. The run therefore
/// proves BirkNext's part — each case is sent as its «Kjør som» person through the app's normal attended sign-in (the Local HTTPS proxy holds the
/// sign-in of the person who last used the application through it), the checks judge the answers, a broken answer fails with a clear reason, and
/// the outcome is written to the testplan — not that M2LB QA follows the rules.
/// </para>
/// <list type="number">
/// <item>An application with M2LB's six service folders is imported: the Kode 6/7 testplan and its Test Data are seeded.</item>
/// <item>A Target Environment of type Test for <see cref="PersonServiceStandIn.Host"/> that requires sign-in (attended, Local HTTPS proxy); the
/// proxy is started for it with «Show real values» on.</item>
/// <item>Caseworker A signs in in the dedicated browser (the stand-in's page calls the APIs with A's token); Target Environments → Authentication →
/// Sign-in per API shows the APIs signed in. AQR › Automated testplans: only A's cases can run (the others name the person they wait for);
/// Run all → K67-API-01 and -03 pass.</item>
/// <item>Tilgangsforvalter C signs in → Refresh → Run all → K67-API-06 passes. Caseworker B signs in → Run all → K67-API-02, -04, -05, -09 and
/// -10 pass (B sees neither graded child, the answers for graded children equal those for an id that does not exist, the audit log is refused).
/// K67-API-07/-08 (mutations) are never sent: BirkNext refuses writes, they are done in the application.</item>
/// <item>Every run case is recorded on the testplan as Passed by «API Quality Review»; Testgjennomføring and Testrapport show it.</item>
/// <item>A deliberate fault: the stand-in leaks the Kode 6 child to B in searchBarn. K67-API-02 is run again and FAILS with the check naming
/// the child's BirkId; the response in «Request &amp; response» contains it; the testplan records Failed.</item>
/// </list>
/// Prerequisites as <see cref="AqrUs52881RunWorkflowTests"/> (scripts/run-workflow-tests.ps1 sets them only when they hold).
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class Kode67StandInTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string ProfileId = "pw-k67-standin";
    private const string SeedKey = "m2lb-kode67-api-ende-til-ende";
    private const string PlanName = "Kode 6/7 – API-kall ende til ende";
    private const string Tool = "API Quality Review";
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    private static string Url(string route) => $"{BrowserTestServers.FrontendUrl}/{route.TrimStart('/')}";

    private static Task GoAsync(IPage page, string route) => page.GotoAsync(Url(route), new() { WaitUntil = WaitUntilState.DOMContentLoaded });

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var options = new APIRequestContextOptions { Headers = Headers, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await _fixture.Context.APIRequest.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text is { Length: > 0 } ? text : "{}") ?? new JsonObject();
    }

    private static X509Certificate2 StandInCertificate()
    {
        var thumbprint = Environment.GetEnvironmentVariable(AqrUs52881RunWorkflowTests.CertificateVariable)!.Trim();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var certificate = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false).OfType<X509Certificate2>().FirstOrDefault()
            ?? throw new InvalidOperationException($"No certificate {thumbprint} in CurrentUser\\My.");
        certificate.GetNameInfo(X509NameType.DnsName, false).Should().Be(PersonServiceStandIn.Host);
        return certificate;
    }

    /// <summary>The newest stored result of <paramref name="caseId"/> in the plan's execution (status and who recorded it), or null.</summary>
    private async Task<(string Status, string By)?> LatestAsync(string planId, string caseId)
    {
        var execution = await ApiAsync("GET", $"/api/test-plan-suggestions/drafts/{planId}/execution");
        var events = (execution["occurrences"]?.AsArray() ?? [])
            .Where(o => o?["scenarioId"]?.ToString() == caseId || (o?["caseIds"]?.AsArray().Any(c => c?.ToString() == caseId) ?? false)
                        || (o?["cases"]?.AsArray().Any(c => c?["caseId"]?.ToString() == caseId) ?? false))
            .SelectMany(o => (o?["history"]?.AsArray() ?? []).Concat((o?["cases"]?.AsArray() ?? []).Where(c => c?["caseId"]?.ToString() == caseId).Select(c => c?["latest"])))
            .Where(e => e is not null && e["status"] is not null)
            .OrderBy(e => e!["at"]?.ToString(), StringComparer.Ordinal)
            .LastOrDefault();
        return events is null ? null : (events["status"]!.ToString(), events["by"]?.ToString() ?? "");
    }

    [BrowserFact(AqrUs52881RunWorkflowTests.PortVariable, AqrUs52881RunWorkflowTests.CertificateVariable)]
    public async Task The_Kode67_testplan_runs_as_caseworkers_A_C_and_B_against_a_PersonService_stand_in_and_is_recorded_and_a_leak_fails()
    {
        var target = $"https://{PersonServiceStandIn.Host}/";
        await _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
              name: 'M2LB PersonService stand-in (Test, local)', environmentType: 'Test', targetUrl: '{{target}}',
              authentication: { requiresAuthentication: true, authenticationType: 'MicrosoftEntraId', authenticatedTestingMethod: 'LocalHttpsProxy' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "k67").Attach();
        PersonServiceStandIn? standIn = null;
        IPlaywright? playwright = null;
        IBrowser? dedicated = null;
        JsonNode? proxy = null;
        var fingerprint = "";
        var planId = "";
        var cases = new Dictionary<string, string>(StringComparer.Ordinal); // K67-API-xx → case id
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        IReadOnlyList<PersonServiceStandIn.Child> children = [];
        IReadOnlyList<PersonServiceStandIn.Person> people = [];
        PersonServiceStandIn.Person Who(string row) => people.Single(p => p.Row == row);

        ILocator Case(string code) => page.Locator("[data-testid=atp-case]", new() { HasText = code }).First;

        async Task OpenAutomatedTestplansAsync()
        {
            await GoAsync(page, "api-quality-review");
            await page.GetByTestId("aqr-page-views").GetByText("Automated testplans", new() { Exact = true }).ClickAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("aqr-testplans")).ToBeVisibleAsync(new() { Timeout = 120000 });
            await Assertions.Expect(page.GetByTestId("atp-plan").First).ToBeVisibleAsync(new() { Timeout = 120000 });
        }

        // The dedicated browser: «use the application through the proxy» as this person (the stand-in's page calls each API once with the token).
        async Task<string> SignInAsync(string row, DateTimeOffset? expires = null)
        {
            await using var app = await dedicated!.NewContextAsync(new() { IgnoreHTTPSErrors = true });
            var appPage = await app.NewPageAsync();
            await appPage.GotoAsync($"{standIn!.PageUrl}#token={standIn.TokenFor(Who(row), expires ?? DateTimeOffset.UtcNow.AddHours(1))}", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
            await appPage.Locator("body[data-done=true]").WaitForAsync(new() { Timeout = 60000 });
            var state = await appPage.Locator("#state").InnerTextAsync();
            state.Should().Be($"Innlogget som {row}", "the stand-in answered the page's three calls with this person's token through the proxy");
            JsonNode status = proxy!;
            for (var i = 0; i < 60 && status["authenticatedCredentialAvailable"]?.GetValue<bool>() != true; i++)
            {
                await Task.Delay(500);
                status = await ApiAsync("POST", "/api/local-https-proxy/status", new { sessionId = proxy!["sessionId"]!.GetValue<string>(), profileId = ProfileId, contextFingerprint = fingerprint });
            }
            status["authenticatedCredentialAvailable"]?.GetValue<bool>().Should().BeTrue($"the proxy holds the sign-in ({status["lastRejection"]})");
            return state;
        }

        // The panel lists plans and cases while it is still loading («Refreshing …»); a load that ends later replaces what was chosen or run in
        // between. Like a tester, wait until Refresh stays «Refresh» before acting.
        async Task SettledAsync()
        {
            var refresh = page.GetByTestId("atp-refresh");
            var quiet = 0;
            for (var i = 0; i < 240 && quiet < 6; i++, await page.WaitForTimeoutAsync(500))
                quiet = (await refresh.InnerTextAsync()).Trim() == "Refresh" ? quiet + 1 : 0;
            quiet.Should().BeGreaterThanOrEqualTo(6, "the panel finishes loading within two minutes");
        }

        // AQR › Automated testplans after a sign-in: Refresh, the person's cases become runnable, Run all, wait for the summary.
        async Task<string> RunAllAsAsync(string row, string[] expectedRunnable)
        {
            await page.GetByTestId("atp-refresh").ClickAsync();
            await SettledAsync();
            var name = Who(row).Name;
            foreach (var code in expectedRunnable)
                await Assertions.Expect(Case(code)).ToHaveAttributeAsync("data-runnable", "true", new() { Timeout = 60000 });
            var runnable = new List<string>();
            foreach (var item in await page.GetByTestId("atp-case").AllAsync())
                if (await item.GetAttributeAsync("data-runnable") == "true")
                    runnable.Add(Flat(await item.Locator(".atp-case-title").InnerTextAsync()).Split(' ')[0]);
            runnable.Should().BeEquivalentTo(expectedRunnable, $"signed in as {row}, exactly that person's cases can run");
            // The others say whom they wait for.
            var waiting = page.Locator("[data-testid=atp-case][data-runnable=false]:has([data-testid=atp-case-run-as][data-ready=false])").First;
            if (await waiting.CountAsync() > 0)
                (await waiting.GetByTestId("atp-run").GetAttributeAsync("title")).Should().StartWith("No sign-in as");
            var runAsBefore = (await ApiAsync("POST", "/api/local-https-proxy/observed-calls/run-as-status", new { profileId = ProfileId, contextFingerprint = fingerprint, environmentType = "Test", targetUrl = target,
                runAs = new[] { $"kode67-saksbehandlere/{row}" } })).ToJsonString();
            var savedNow = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
            var profileNow = JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(savedNow,
                new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!.Profiles.Single(p => p.Id == ProfileId);
            runAsBefore += $" · page fingerprint {(BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(profileNow) == fingerprint ? "same as the proxy's" : "DIFFERS from the proxy's")}";
            output.WriteLine($"DIAG {row} before Run all: run-as-status {runAsBefore}");
            await page.GetByTestId("atp-run-all").ClickAsync();
            var done = page.GetByTestId("atp-run-all-done");
            await Assertions.Expect(done).ToBeVisibleAsync(new() { Timeout = 180000 });
            var results = new List<string>();
            foreach (var code in expectedRunnable)
            {
                var item = Case(code);
                try { await Assertions.Expect(item.GetByTestId("atp-case-badge")).ToHaveTextAsync("Passed", new() { Timeout = 60000 }); }
                catch (PlaywrightException)
                {
                    var areas = await ApiAsync("POST", "/api/local-https-proxy/sign-in-areas", new { sessionId = proxy!["sessionId"]!.GetValue<string>(), profileId = ProfileId, contextFingerprint = fingerprint });
                    throw new InvalidOperationException($"{code} as {row} did not pass: «{Flat(await item.InnerTextAsync())}» · run-as-status before {runAsBefore} · sign-in areas {areas.ToJsonString()} · stand-in hits "
                        + string.Join(", ", standIn!.Hits.Select(h => $"{h.Person}:{h.Operation}:{h.Status}")) + $" · unauthorized {standIn.Unauthorized}");
                }
                cases[code] = (await item.GetAttributeAsync("data-case"))!;
                var title = Flat(await item.Locator(".atp-case-title").InnerTextAsync());
                titles[code] = title;
                results.Add($"{code} Passed");
            }
            var n = expectedRunnable.Length;
            await Assertions.Expect(done).ToContainTextAsync($"{n} {(n == 1 ? "case" : "cases")} run · {n} passed", new() { Timeout = 30000 });
            return $"as {name}: «{Flat(await done.InnerTextAsync())}» · {string.Join(", ", results)}";
        }

        try
        {
            await steps.RunAsync("Import: an application with M2LB's service folders brings the Kode 6/7 testplan and its Test Data", async () =>
            {
                var project = SyntheticProjects.NewName("PwK67Run");
                await SyntheticProjects.ImportAndUseAsync(page, project, PipelineReviewSecurityWorkflowTests.PipelineArchive(project));
                await GoAsync(page, "technical-testing/plans");
                await Assertions.Expect(page.GetByTestId("mt-plan").First).ToBeVisibleAsync(new() { Timeout = 240000 });
                for (var i = 0; i < 20 && await page.GetByTestId("mt-plans-more").CountAsync() > 0 && await page.GetByTestId("mt-plans-more").IsEnabledAsync(); i++)
                {
                    await page.GetByTestId("mt-plans-more").ClickAsync();
                    await page.WaitForTimeoutAsync(400);
                }
                var row = page.Locator("[data-testid=mt-plan]", new() { HasText = PlanName }).First;
                await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
                var href = await row.Locator("[data-testid=mt-plan-open]").GetAttributeAsync("href");
                planId = href!.Split("draft=")[1].Split('&')[0];
                return $"project {project} · plan «{PlanName}» {planId}";
            });

            await steps.RunAsync("Test Data: the four kode67 test children and caseworkers A, B and C are what the stand-in serves", async () =>
            {
                children = PersonServiceStandIn.ChildrenFrom((await ApiAsync("GET", "/api/test-data/resources/kode67-barn"))["content"]!);
                people = PersonServiceStandIn.PeopleFrom((await ApiAsync("GET", "/api/test-data/resources/kode67-saksbehandlere"))["content"]!);
                children.Select(c => c.Code).Should().BeEquivalentTo([3, 2, 1, 0], "one child per sikkerhetsnivå");
                people.Select(p => p.Row).Should().BeEquivalentTo(["saksbehandler-a", "saksbehandler-b", "tilgangsforvalter-c"]);
                Who("saksbehandler-a").Has("ViewGradertBarn").Should().BeTrue("A has «Se gradert barn» in the seed");
                Who("saksbehandler-b").Has("ViewGradertBarn").Should().BeFalse("B has no graded access in the seed");
                Who("tilgangsforvalter-c").Has("ManageGradertBarntilgang").Should().BeTrue();
                return string.Join(" · ", children.Select(c => $"{c.Row} {c.BirkId} code {c.Code}")) + " | "
                    + string.Join(" · ", people.Select(p => $"{p.Row} [{string.Join(",", p.Operations)}]"));
            });

            // 2026-12-13 (user: «what if I use attended auth and don't run the proxy, or don't open the dedicated browser etc»): the header names the
            // next missing step for the active environment (attended, Local HTTPS proxy, sign-in required) — no pop-up, no «Not connected».
            await steps.RunAsync("Header before the proxy runs: «Sign-in not started · Start» (attended chosen), click → Authentication at the proxy step", async () =>
            {
                await GoAsync(page, "api-quality-review");
                var light = page.GetByTestId("sign-in-status");
                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "sign-in-not-started", new() { Timeout = 60000 });
                var text = Flat(await light.InnerTextAsync());
                text.Should().Be("Sign-in not started · Start");
                var title = await light.GetAttributeAsync("title") ?? "";
                title.Should().Contain("You chose attended sign-in for M2LB PersonService stand-in (Test, local)").And.Contain("Runs that need your sign-in are held.");
                var href = await light.GetAttributeAsync("href") ?? "";
                href.Should().Contain("tab=auth").And.Contain($"profile={ProfileId}").And.MatchRegex("focus=step-(certificate|proxy)");
                await Assertions.Expect(page.GetByTestId("sign-in-expired-toast")).ToHaveCountAsync(0);
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "k67-02a-header-sign-in-not-started.png") });
                return $"«{text}» · {title} · {href}";
            });

            await steps.RunAsync("Target Environment (Test, sign-in required) on the stand-in host; the Local HTTPS proxy runs for it with real values on", async () =>
            {
                standIn = new PersonServiceStandIn(int.Parse(Environment.GetEnvironmentVariable(AqrUs52881RunWorkflowTests.PortVariable)!), StandInCertificate(), children, people);
                standIn.Start();
                await GoAsync(page, "api-quality-review");
                var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
                var settings = JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(saved,
                    new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
                fingerprint = BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(settings.Profiles.Single(p => p.Id == ProfileId));
                proxy = await ApiAsync("POST", "/api/local-https-proxy/start", new
                {
                    profileId = ProfileId, contextFingerprint = fingerprint, environmentType = "Test", targetUrl = target, approvedHosts = new[] { PersonServiceStandIn.Host },
                });
                var sessionId = proxy["sessionId"]?.GetValue<string>();
                sessionId.Should().NotBeNullOrEmpty($"the proxy starts for the stand-in ({proxy["failureReason"]})");
                proxy["port"]!.GetValue<int>().Should().NotBe(8888, "never the developer's own proxy port");
                await ApiAsync("POST", "/api/local-https-proxy/observed-calls/values", new { sessionId, profileId = ProfileId, contextFingerprint = fingerprint, showValues = true });
                playwright = await Playwright.CreateAsync();
                dedicated = await playwright.Chromium.LaunchAsync(new() { Headless = true, Proxy = new Proxy { Server = $"http://127.0.0.1:{proxy["port"]!.GetValue<int>()}" } });
                return $"proxy port {proxy["port"]} · environment Test {target}";
            });

            await steps.RunAsync("Header after the proxy starts and before any sign-in: «Open dedicated browser» (BirkNext's dedicated browser is not open)", async () =>
            {
                var runtime = await ApiAsync("GET", "/api/local-https-proxy/runtime");
                var certificate = runtime["certificate"]?["state"]?.ToString() ?? "?";
                await GoAsync(page, "api-quality-review");
                var light = page.GetByTestId("sign-in-status");
                // The Authentication tab orders the steps certificate → proxy → dedicated browser; the pill follows it. On a machine where the
                // HTTPS inspection certificate is not trusted, that step is named first (and said so here).
                var expected = certificate == "Trusted" ? "browser-not-open" : "sign-in-not-started";
                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", expected, new() { Timeout = 60000 });
                var text = Flat(await light.InnerTextAsync());
                text.Should().Be(certificate == "Trusted" ? "Open dedicated browser" : "Sign-in not started · Start");
                var title = await light.GetAttributeAsync("title") ?? "";
                if (certificate == "Trusted") title.Should().Contain("sign-in proxy").And.Contain("dedicated browser is not open");
                else title.Should().Contain("certificate");
                await Assertions.Expect(page.GetByTestId("sign-in-expired-toast")).ToHaveCountAsync(0, new() { Timeout = 1000 });
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "k67-02b-header-open-dedicated-browser.png") });
                return $"certificate {certificate} · «{text}» · {title} · {await light.GetAttributeAsync("href")}";
            });

            await steps.RunAsync("Caseworker A signs in in the dedicated browser; Sign-in per API shows the stand-in's APIs signed in", async () =>
            {
                var state = await SignInAsync("saksbehandler-a");
                await GoAsync(page, "api-quality-review");
                await Assertions.Expect(page.GetByTestId("sign-in-status")).ToHaveAttributeAsync("data-state", "attended", new() { Timeout = 60000 });
                await TargetEnvironmentSettingsPage.OpenAsync(page);
                await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Authentication");
                var check = page.GetByTestId("awf-api-check");
                await Assertions.Expect(check).ToBeVisibleAsync(new() { Timeout = 60000 });
                await check.ClickAsync();
                var person = page.Locator("[data-testid=awf-api]", new() { HasText = "/api/person" }).First;
                await Assertions.Expect(person).ToHaveAttributeAsync("data-state", "SignedIn", new() { Timeout = 60000 });
                var apis = await page.GetByTestId("awf-api").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.api + ' ' + e.dataset.state)");
                // 2026-12-13 (status honesty): the header is green «Attended» only when the session is verified and every API listed here — the
                // ones called and the ones known from M2LB's API areas — is signed in. The stand-in application calls all of them when it starts.
                apis.Should().OnlyContain(a => a.EndsWith(" SignedIn") || a.EndsWith(" NoSignInNeeded"), "caseworker A's sign-in reached every API of the application");
                return $"«{state}» · Sign-in per API: {string.Join(", ", apis)}";
            });

            await steps.RunAsync("AQR › Automated testplans: the tester selects only the Kode 6/7 testplan; every case says who it runs as", async () =>
            {
                await OpenAutomatedTestplansAsync();
                // The panel lists the plans while it is still loading («Refreshing …») and then restores the saved selection, so a choice made
                // during a load is replaced when the load ends (see the report: a load in flight wins over a click). Like a tester, wait until the
                // panel has finished loading (Refresh stays «Refresh»), then choose; repeat the choice if a load still replaced it.
                var count = page.GetByTestId("atp-plans-count");
                var plan = page.Locator($"[data-testid=atp-plan][data-seed='{SeedKey}']");
                await page.GetByTestId("atp-plan-search").FillAsync("Kode 6/7");
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    await SettledAsync();
                    // «Clear all» clears the plans in the list (all pages): show every plan for it, then search for the Kode 6/7 plan.
                    await page.GetByTestId("atp-plan-search").FillAsync("");
                    if (await page.GetByTestId("atp-plans-none").IsEnabledAsync()) await page.GetByTestId("atp-plans-none").ClickAsync();
                    await page.GetByTestId("atp-plan-search").FillAsync("Kode 6/7");
                    await Assertions.Expect(plan).ToBeVisibleAsync(new() { Timeout = 60000 });
                    if (!await plan.GetByTestId("atp-plan-toggle").IsCheckedAsync()) await plan.GetByTestId("atp-plan-toggle").ClickAsync();
                    await SettledAsync();
                    if ((await count.InnerTextAsync()).StartsWith("1 of", StringComparison.Ordinal) && await plan.GetByTestId("atp-plan-toggle").IsCheckedAsync()) break;
                }
                await Assertions.Expect(plan.GetByTestId("atp-plan-toggle")).ToBeCheckedAsync();
                await Assertions.Expect(count).ToContainTextAsync("1 of", new() { Timeout = 30000 });
                await Assertions.Expect(Case("K67-API-01")).ToBeVisibleAsync(new() { Timeout = 60000 });
                var runAs = await page.GetByTestId("atp-case-run-as").AllInnerTextsAsync();
                runAs.Should().NotBeEmpty();
                var codes = (await page.Locator("[data-testid=atp-case] .atp-case-title").AllInnerTextsAsync()).Select(t => Flat(t).Split(' ')[0]).ToList();
                codes.Should().Contain(["K67-API-01", "K67-API-02", "K67-API-03", "K67-API-04", "K67-API-05", "K67-API-06", "K67-API-09"]);
                return $"cases [{string.Join(", ", codes)}] · runs as [{string.Join(" | ", runAs.Select(Flat).Distinct())}]";
            });

            await steps.RunAsync("Signed in as A: only A's cases can run; Run all → K67-API-01 and K67-API-03 pass", () => RunAllAsAsync("saksbehandler-a", ["K67-API-01", "K67-API-03"]));

            await steps.RunAsync("Tilgangsforvalter C signs in; Refresh; Run all → K67-API-06 passes", async () =>
            {
                var state = await SignInAsync("tilgangsforvalter-c");
                return $"«{state}» · " + await RunAllAsAsync("tilgangsforvalter-c", ["K67-API-06"]);
            });

            await steps.RunAsync("Caseworker B signs in; Refresh; Run all → K67-API-02, -04, -05, -09 and -10 pass", async () =>
            {
                var state = await SignInAsync("saksbehandler-b");
                return $"«{state}» · " + await RunAllAsAsync("saksbehandler-b", ["K67-API-02", "K67-API-04", "K67-API-05", "K67-API-09", "K67-API-10"]);
            });

            await steps.RunAsync("Each case's checks, sign-in and «as» person are shown; the mutation cases K67-API-07/-08 are never sent", async () =>
            {
                var lines = new List<string>();
                foreach (var code in new[] { "K67-API-01", "K67-API-02", "K67-API-03", "K67-API-04", "K67-API-05", "K67-API-06", "K67-API-09", "K67-API-10" })
                {
                    var item = Case(code);
                    if (await item.GetByTestId("atp-case-result").IsHiddenAsync()) await item.GetByTestId("atp-case-open").ClickAsync();
                    var result = item.GetByTestId("atp-case-result");
                    await Assertions.Expect(result).ToHaveAttributeAsync("data-outcome", "Passed", new() { Timeout = 30000 });
                    await Assertions.Expect(item.GetByTestId("atp-case-recorded")).ToBeVisibleAsync();
                    var checks = await item.GetByTestId("atp-check").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.passed + ':' + e.querySelector('strong').textContent)");
                    checks.Should().NotBeEmpty($"{code} judged the answer").And.OnlyContain(c => c.StartsWith("true:"), $"{code}: every check held");
                    var ranAs = Flat(await item.GetByTestId("atp-case-ran-as").InnerTextAsync());
                    lines.Add($"{code} [{string.Join("; ", checks)}] {ranAs}");
                }
                foreach (var code in new[] { "K67-API-07", "K67-API-08" })
                {
                    var item = Case(code);
                    if (await item.CountAsync() == 0) { lines.Add($"{code}: not listed as a runnable API case"); continue; }
                    (await item.GetAttributeAsync("data-runnable")).Should().Be("false", $"{code} is a mutation: BirkNext never sends it");
                    lines.Add($"{code}: not runnable — «{await item.GetByTestId("atp-run").GetAttributeAsync("title")}»");
                }
                // Every run case passed (the refusals B gets are what K67-API-05/-10 expect): the «Last run» summary lists no problem.
                await Assertions.Expect(page.GetByTestId("atp-why-tally")).ToHaveTextAsync("8 passed", new() { Timeout = 30000 });
                (await page.GetByTestId("atp-why-line").AllInnerTextsAsync()).Should().BeEmpty("a case that passed is not listed as a problem");
                var hits = standIn!.Hits;
                hits.Should().Contain(h => h.Person == "saksbehandler-a" && h.Operation == "searchBarn");
                hits.Should().Contain(h => h.Person == "saksbehandler-a" && h.Operation == "getBarn");
                hits.Should().Contain(h => h.Person == "tilgangsforvalter-c" && h.Operation == "getGradertBarntilgang");
                hits.Count(h => h.Person == "saksbehandler-b" && h.Operation == "getBarn").Should().BeGreaterThanOrEqualTo(2, "K67-API-04 sends the graded child and a nonexistent id");
                hits.Count(h => h.Person == "saksbehandler-b" && h.Operation == "getAuditLog").Should().BeGreaterThanOrEqualTo(2, "K67-API-05 compares with a nonexistent id too");
                hits.Should().Contain(h => h.Person == "saksbehandler-b" && h.Operation == "users/{id}/barn");
                hits.Should().Contain(h => h.Person == "saksbehandler-b" && h.Operation == "reportMonth");
                standIn.Unauthorized.Should().Be(0, "every call carried a valid sign-in of the case's person");
                standIn.Refused.Should().Be(0, "no mutation or other write reached the stand-in");
                return string.Join(" | ", lines) + $" · stand-in: {hits.Count} answered ({string.Join(", ", hits.GroupBy(h => $"{h.Person}:{h.Operation}").Select(g => $"{g.Key}×{g.Count()}"))})";
            });

            await steps.RunAsync("The testplan records every run case as Passed by API Quality Review", async () =>
            {
                var recorded = new List<string>();
                foreach (var (code, caseId) in cases.OrderBy(c => c.Key, StringComparer.Ordinal))
                {
                    var latest = await LatestAsync(planId, caseId);
                    latest.Should().NotBeNull($"{code} is recorded in the testplan");
                    latest!.Value.Status.Should().Be("Passed", code);
                    latest.Value.By.Should().Be(Tool, $"{code} names the tool that ran it");
                    recorded.Add($"{code} {latest.Value.Status} by {latest.Value.By}");
                }
                recorded.Should().HaveCount(8);
                return string.Join(", ", recorded);
            });

            await steps.RunAsync("Testgjennomføring and Testrapport show the cases as run by API Quality Review", async () =>
            {
                await GoAsync(page, $"technical-testing/plan-execution?plan={planId}");
                await Assertions.Expect(page.GetByTestId("mtx-page")).ToContainTextAsync(Tool, new() { Timeout = 120000 });
                await page.GetByTestId("mtx-report-link").ClickAsync(new() { Timeout = 120000 });
                var report = page.GetByTestId("mtr-body");
                await Assertions.Expect(report).ToContainTextAsync($"kjørt av {Tool}", new() { Timeout = 240000 });
                var text = Flat(await report.InnerTextAsync());
                foreach (var code in cases.Keys) text.Should().Contain(code, "every run case is in the report");
                var at = text.IndexOf($"kjørt av {Tool}", StringComparison.Ordinal);
                return $"Testrapport «…{text[Math.Max(0, at - 160)..Math.Min(text.Length, at + 40)]}…»";
            });

            await steps.RunAsync("Fault: the stand-in leaks the Kode 6 child to B; K67-API-02 run again FAILS naming the child, and the testplan records Failed", async () =>
            {
                var kode6 = children.Single(c => c.Code == 3);
                standIn!.Active = PersonServiceStandIn.Fault.LeakKode6ToUnauthorizedInSearch;
                await OpenAutomatedTestplansAsync();
                var item = Case("K67-API-02");
                await Assertions.Expect(item.GetByTestId("atp-run")).ToBeEnabledAsync(new() { Timeout = 60000 });
                await item.GetByTestId("atp-run").ClickAsync();
                var result = item.GetByTestId("atp-case-result");
                await Assertions.Expect(result).ToHaveAttributeAsync("data-outcome", "Failed", new() { Timeout = 120000 });
                var failed = await item.Locator("[data-testid=atp-check][data-passed=false]").AllInnerTextsAsync();
                failed.Should().ContainSingle().Which.Should().Contain(kode6.BirkId, "the failed check names the leaked child's BirkId");
                var message = Flat(await result.Locator(".atp-result-line").InnerTextAsync());
                message.Should().StartWith("Failed: HTTP 200");
                await Assertions.Expect(item.GetByTestId("atp-exchange")).ToContainTextAsync(kode6.BirkId, new() { Timeout = 60000 });
                (string Status, string By)? latest = null;
                for (var deadline = DateTime.UtcNow.AddMinutes(1); DateTime.UtcNow < deadline && latest?.Status != "Failed"; await Task.Delay(1000))
                    latest = await LatestAsync(planId, cases["K67-API-02"]);
                latest?.Status.Should().Be("Failed");
                latest!.Value.By.Should().Be(Tool);
                return $"«{message}» · failed check «{Flat(failed[0])}» · recorded {latest.Value.Status} by {latest.Value.By}";
            });

            await steps.RunAsync("Testrapport after the fault: K67-API-02 is reported failed", async () =>
            {
                await GoAsync(page, $"technical-testing/plan-execution?plan={planId}");
                await Assertions.Expect(page.GetByTestId("mtx-page")).ToContainTextAsync(Tool, new() { Timeout = 120000 });
                await page.GetByTestId("mtx-report-link").ClickAsync(new() { Timeout = 120000 });
                var report = page.GetByTestId("mtr-body");
                await Assertions.Expect(report).ToContainTextAsync("K67-API-02", new() { Timeout = 240000 });
                var text = Flat(await report.InnerTextAsync());
                var at = text.IndexOf("K67-API-02", StringComparison.Ordinal);
                var around = text[Math.Max(0, at - 200)..Math.Min(text.Length, at + 300)];
                around.Should().MatchRegex("(?i)feilet|failed", "the report shows the failed run of K67-API-02");
                return $"Testrapport «…{around}…»";
            });

            await steps.RunAsync("Caseworker A signs in again after B; Refresh; Run all → K67-API-01 and K67-API-03 pass again (the run follows the person signed in now)", async () =>
            {
                standIn!.Active = PersonServiceStandIn.Fault.None;
                await SignInAsync("saksbehandler-a");
                await OpenAutomatedTestplansAsync();
                return await RunAllAsAsync("saksbehandler-a", ["K67-API-01", "K67-API-03"]);
            });

            // 2026-12-13 (TEST-REPORT open observation: the banner said «Attended» for any proxy session, while the server binds a run to the
            // sign-in of the environment's context fingerprint and holds it «no sign-in» otherwise). The light follows the server's binding.
            await steps.RunAsync("Top banner: «Attended» while the proxy session belongs to this Target Environment", async () =>
            {
                await GoAsync(page, "api-quality-review");
                var light = page.GetByTestId("sign-in-status");
                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "attended", new() { Timeout = 60000 });
                return $"«{Flat(await light.InnerTextAsync())}» · {await light.GetAttributeAsync("title")}";
            });

            await steps.RunAsync("Top banner after the Target Environment is changed: «Attended · sign in again», runs held, back to «Attended» when restored", async () =>
            {
                // This test's browser context writes the environment on every page load (init script), so the changed environment is opened in a
                // second context of the same browser — another tab of a tester whose saved Target Environment was changed (health endpoint).
                var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
                var changed = JsonNode.Parse(saved)!;
                var profile = changed["profiles"]!.AsArray().First(p => p!["id"]!.GetValue<string>() == ProfileId)!;
                profile["healthEndpoint"] = $"https://{PersonServiceStandIn.Host}/health-changed";
                var changedProfile = JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(changed.ToJsonString(),
                    new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!.Profiles.Single(p => p.Id == ProfileId);
                var changedFingerprint = BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(changedProfile);
                changedFingerprint.Should().NotBe(fingerprint, "the health endpoint is part of the environment's context fingerprint");

                await using var other = await _fixture.Context.Browser!.NewContextAsync();
                await BrowserNetworkGuard.InstallAsync(other);
                await BrowserTestServers.ConnectAsync(other);
                await other.AddInitScriptAsync($"localStorage.setItem('birknext:frontend-analysis-settings', {JsonSerializer.Serialize(changed.ToJsonString())});");
                var tab = await other.NewPageAsync();
                await GoAsync(tab, "api-quality-review");
                var light = tab.GetByTestId("sign-in-status");
                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "attended-mismatch", new() { Timeout = 60000 });
                await Assertions.Expect(light).ToContainTextAsync("Attended · sign in again");
                var title = await light.GetAttributeAsync("title") ?? "";
                title.Should().Contain("held: no sign-in").And.Contain("sign in again");
                (await light.GetAttributeAsync("href") ?? "").Should().Contain("tab=auth");
                await tab.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "k67-16b-banner-sign-in-again.png"), FullPage = true });

                // The server answers runs the same way: the changed environment gets no sign-in (held); the session's own stays bound.
                (await ApiAsync("POST", "/api/local-https-proxy/binding", new { profileId = ProfileId, contextFingerprint = changedFingerprint }))["state"]!.GetValue<string>()
                    .Should().Be("ConfigurationChanged");
                (await ApiAsync("POST", "/api/local-https-proxy/binding", new { profileId = ProfileId, contextFingerprint = fingerprint }))["state"]!.GetValue<string>()
                    .Should().Be("Bound");

                // The unchanged environment (this test's tab) is still «Attended».
                await GoAsync(page, "api-quality-review");
                await Assertions.Expect(page.GetByTestId("sign-in-status")).ToHaveAttributeAsync("data-state", "attended", new() { Timeout = 60000 });
                return $"changed: «{Flat(await light.InnerTextAsync())}» · {title} | unchanged: attended";
            });

            // 2026-12-13 (user: «When the session expires, the user only comes to know in System Settings. Can we use the header to let the user
            // know about it?»): a short-lived stand-in token expires while the tester is on another page.
            await steps.RunAsync("Header when the sign-in expires: «expires in» ahead, then «Session expired · Sign in again» on any page, one toast, the click opens Authentication", async () =>
            {
                await SignInAsync("saksbehandler-a", DateTimeOffset.UtcNow.AddSeconds(70));
                await GoAsync(page, "technical-testing/plans");
                var light = page.GetByTestId("sign-in-status");
                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "attended-expiring", new() { Timeout = 60000 });
                var ahead = Flat(await light.InnerTextAsync());
                ahead.Should().StartWith("Attended · expires in");

                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "expired", new() { Timeout = 150000 });
                await Assertions.Expect(light).ToHaveTextAsync("Session expired · Sign in again");
                (await light.GetAttributeAsync("title")).Should().Be("Your sign-in in the dedicated browser expired; automated runs that need it are held until you sign in again.");
                (await light.GetAttributeAsync("class") ?? "").Should().Contain("ui-color-danger").And.Contain("ui-status-pill-strong");
                var toast = page.GetByTestId("sign-in-expired-toast");
                await Assertions.Expect(toast).ToHaveCountAsync(1, new() { Timeout = 30000 });
                await Assertions.Expect(toast).ToContainTextAsync("Your sign-in expired");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "k67-17-header-session-expired.png") });
                (await ApiAsync("POST", "/api/local-https-proxy/binding", new { profileId = ProfileId, contextFingerprint = fingerprint }))["state"]!.GetValue<string>()
                    .Should().Be("Expired", "the server answers runs the same way");

                // Closed, it stays closed on the next polls (20 s each); the pill keeps saying it.
                await toast.GetByTestId("ui-toast-dismiss").ClickAsync();
                await Assertions.Expect(toast).ToHaveCountAsync(0);
                await page.WaitForTimeoutAsync(45000);
                await Assertions.Expect(toast).ToHaveCountAsync(0);
                await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "expired");

                await light.ClickAsync();
                await Assertions.Expect(page).ToHaveURLAsync(new Regex("^(?=.*section=target-environments)(?=.*tab=auth)"), new() { Timeout = 60000 }); // client-side navigation: the URL is asserted (polled), never a navigation «load» wait (2026-12-14: WaitForURL's navigation wait timed out on such clicks in the full run although the page had loaded)
                return $"ahead «{ahead}» → «{Flat(await light.InnerTextAsync())}» · toast once, not repeated after 2 polls · click → {page.Url.Replace(BrowserTestServers.FrontendUrl, "")}";
            });

            // 2026-12-13 (decision): the notice is also shown when BirkNext is OPENED on an expired sign-in — once per browser session and expiry
            // (sessionStorage: environment + proxy session ids and the expiry time, no token).
            await steps.RunAsync("Expired notice on page open: a new tab opened after the expiry shows it once; reload → not repeated; the tab that saw it stays quiet", async () =>
            {
                var fresh = await _fixture.Context.NewPageAsync(); // a new tab: its own sessionStorage, nobody told it yet
                try
                {
                    await GoAsync(fresh, "technical-testing/plans");
                    var light = fresh.GetByTestId("sign-in-status");
                    await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "expired", new() { Timeout = 60000 });
                    var toast = fresh.GetByTestId("sign-in-expired-toast");
                    await Assertions.Expect(toast).ToHaveCountAsync(1, new() { Timeout = 30000 });
                    await Assertions.Expect(toast).ToContainTextAsync("Your sign-in expired");
                    await Assertions.Expect(toast.GetByTestId("sign-in-expired-toast-action")).ToContainTextAsync("Sign in again");
                    var stored = await fresh.EvaluateAsync<string>("() => Object.keys(sessionStorage).filter(k => k.startsWith('birknext:sign-in-expired-notice:')).map(k => k + '=' + sessionStorage.getItem(k)).join(' ')");
                    stored.Should().Contain($"birknext:sign-in-expired-notice:{ProfileId}:").And.NotContainAny("eyJ", "Bearer");
                    await fresh.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "k67-18-expired-notice-on-open.png") });

                    await fresh.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "expired", new() { Timeout = 60000 });
                    await fresh.WaitForTimeoutAsync(3000);
                    await Assertions.Expect(toast).ToHaveCountAsync(0);

                    await GoAsync(fresh, "api-quality-review");
                    await Assertions.Expect(light).ToHaveAttributeAsync("data-state", "expired", new() { Timeout = 60000 });
                    await fresh.WaitForTimeoutAsync(3000);
                    await Assertions.Expect(toast).ToHaveCountAsync(0);

                    // The first tab saw it at the moment it expired: a reload there does not tell it again either.
                    await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                    await Assertions.Expect(page.GetByTestId("sign-in-status")).ToHaveAttributeAsync("data-state", "expired", new() { Timeout = 60000 });
                    await page.WaitForTimeoutAsync(3000);
                    await Assertions.Expect(page.GetByTestId("sign-in-expired-toast")).ToHaveCountAsync(0);
                    return $"new tab: toast once ({stored}) · reload: none · another page: none · first tab reload: none";
                }
                finally { await fresh.CloseAsync(); }
            });

            steps.AssertAllPassed();
        }
        finally
        {
            if (standIn is not null) standIn.Active = PersonServiceStandIn.Fault.None;
            if (proxy?["sessionId"]?.GetValue<string>() is { Length: > 0 } sid)
            {
                try
                {
                    await _fixture.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/local-https-proxy/stop", new()
                    { Headers = Headers, DataObject = new { sessionId = sid, profileId = ProfileId, contextFingerprint = fingerprint } });
                }
                catch (PlaywrightException e) { output.WriteLine("Stopping the proxy failed: " + e.Message); }
            }
            if (dedicated is not null) await dedicated.DisposeAsync();
            playwright?.Dispose();
            if (standIn is not null) await standIn.DisposeAsync();
            await page.CloseAsync();
        }
    }
}
