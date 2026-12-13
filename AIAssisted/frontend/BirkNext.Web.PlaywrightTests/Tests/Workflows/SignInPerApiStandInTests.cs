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
/// 2026-12-13 (user: «After opening dedicated browser I have to go to /person and search for child. Can't we open the dedicated browser directly
/// with /person and Anand as search criteria so that we don't have to check sign-ins manually?»): Target Environments → Authentication → Sign-in
/// per API → «Open in dedicated browser» on Person opens /person in the dedicated browser's signed-in tab, types the Test Data search term (a QA
/// test child's surname) into the child search box, and the line flips to «Signed in» WITHOUT pressing «Check sign-ins».
/// <para>
/// THE APPLICATION IS <see cref="PersonServiceStandIn"/>, a local stand-in on this machine, NOT M2LB QA: one token per API (like M2LB's one Entra
/// sign-in per API); its start page signs in to Autorisasjon only and its person lookup there is refused (401), so Person needs a search on
/// /person — the page shaped like M2LB's (child search box «Søk etter barn med navn eller barn-ID», plus a list filter). The dedicated browser is
/// Chromium with the REAL Browser Companion extension, paired for the stand-in's origin, going through the isolated BirkNext's Local HTTPS proxy.
/// </para>
/// Prerequisites as <see cref="Kode67StandInTests"/> (the stand-in certificate; scripts/run-workflow-tests.ps1 sets them only when they hold).
/// <para>
/// 2026-12-13 (audit G3/G4, user: «fix»): a SECOND tab of the application is open in the dedicated browser (opened after sign-in, without the
/// sign-in), and the one click still searches in the tab the tester signed in with. A run on Person before its sign-in is refused (401); after
/// the environment changes, that «Refused (401)» is not shown for the new environment.
/// </para>
/// <para>
/// 2026-12-13 (user: «In the older version we had /person in Check sign-ins. How is it handled now?»): after the environment change the proxy
/// runs a FRESH session in which the dedicated browser has called nothing yet; Person is still listed («Not used yet», known from the earlier
/// session) with its «Open in dedicated browser» on /person and the Test Data term, and «Sign in to all remaining» counts it — before /person
/// is visited in the new session.
/// </para>
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class SignInPerApiStandInTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string ProfileId = "pw-signin-standin";
    private static readonly string Origin = $"https://{PersonServiceStandIn.Host}";
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    /// <summary>An API's sign-in state from /api/local-https-proxy/sign-in-areas: the API writes the enum as its number (no string enum
    /// converter), the panel shows its name, so the journey compares names.</summary>
    private static string StateOf(JsonNode? area) => area!["state"] is JsonValue v && v.TryGetValue<int>(out var n)
        ? ((BirkNext.LocalHttpsProxy.ApiSignInState)n).ToString() : area["state"]!.GetValue<string>();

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
        return store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false).OfType<X509Certificate2>().FirstOrDefault()
            ?? throw new InvalidOperationException($"No certificate {thumbprint} in CurrentUser\\My.");
    }

    private static string ExtensionSource()
    {
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } root)
            foreach (var candidate in new[] { Path.Combine(root, "browser-companion"), Path.Combine(root, "AIAssisted", "browser-companion") })
                if (File.Exists(Path.Combine(candidate, "manifest.json"))) return candidate;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "browser-companion", "manifest.json"))) return Path.Combine(dir.FullName, "browser-companion");
        throw new DirectoryNotFoundException("browser-companion (the Companion extension) was not found above the test output.");
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source).Where(d => Path.GetFileName(d) is not ("dist" or "tests" or "node_modules")))
            CopyDirectory(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    private const string SearchBarnQuery = "query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { totalCount } }";

    [BrowserFact(AqrUs52881RunWorkflowTests.PortVariable, AqrUs52881RunWorkflowTests.CertificateVariable)]
    public async Task One_click_opens_person_in_the_dedicated_browser_searches_the_Test_Data_child_and_the_API_signs_in_without_Check_sign_ins()
    {
        var target = $"{Origin}/";
        await _fixture.Context.AddInitScriptAsync($$"""
            localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
              name: 'M2LB stand-in, one sign-in per API (Test, local)', environmentType: 'Test', targetUrl: '{{target}}',
              authentication: { requiresAuthentication: true, authenticationType: 'MicrosoftEntraId', authenticatedTestingMethod: 'LocalHttpsProxy' }, apiAuth: { authType: 'None' }, integrations: [] }] }));
            """);
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var steps = new JourneySteps(page, output, "signin").Attach();
        PersonServiceStandIn? standIn = null;
        IPlaywright? playwright = null;
        IBrowserContext? dedicated = null;
        IPage? appTab = null;
        IPage? otherTab = null;
        string? profileDir = null;
        JsonNode? proxy = null;
        var fingerprint = "";
        var term = "";
        var checksPressed = 0;
        page.Request += (_, request) => { if (request.Url.EndsWith("/api/local-https-proxy/sign-in-areas", StringComparison.Ordinal)) Interlocked.Increment(ref checksPressed); };

        try
        {
            await steps.RunAsync("Import: an application with M2LB's service folders brings its Test Data (the QA test children)", async () =>
            {
                var project = SyntheticProjects.NewName("PwSignIn");
                await SyntheticProjects.ImportAndUseAsync(page, project, PipelineReviewSecurityWorkflowTests.PipelineArchive(project));
                // The term the panel must offer: Test Data's test children, chosen by the product's own rule (no name in this test).
                var resources = JsonSerializer.Deserialize<List<BirkNext.TestData.TestDataResourceView>>((await ApiAsync("GET", "/api/test-data/resources")).ToJsonString(),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
                var chosen = BirkNext.Web.Services.ApiSignInSearchTerms.Choose(resources, ProfileId, "Test");
                chosen.Should().NotBeNull("the import seeds Test Data with test children");
                term = chosen!.Term;
                return $"project {project} · Test Data term «{term}» from «{chosen.Source}» ({chosen.Child})";
            });

            await steps.RunAsync("Target Environment (Test, sign-in per API) on the stand-in; the Local HTTPS proxy runs for it", async () =>
            {
                var children = PersonServiceStandIn.ChildrenFrom((await ApiAsync("GET", "/api/test-data/resources/kode67-barn"))["content"]!);
                var people = PersonServiceStandIn.PeopleFrom((await ApiAsync("GET", "/api/test-data/resources/kode67-saksbehandlere"))["content"]!);
                standIn = new PersonServiceStandIn(int.Parse(Environment.GetEnvironmentVariable(AqrUs52881RunWorkflowTests.PortVariable)!), StandInCertificate(), children, people);
                standIn.Start();
                await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/api-quality-review", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
                var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
                var settings = JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(saved,
                    new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
                fingerprint = BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(settings.Profiles.Single(p => p.Id == ProfileId));
                proxy = await ApiAsync("POST", "/api/local-https-proxy/start", new
                {
                    profileId = ProfileId, contextFingerprint = fingerprint, environmentType = "Test", targetUrl = target, approvedHosts = new[] { PersonServiceStandIn.Host },
                });
                proxy["sessionId"]?.GetValue<string>().Should().NotBeNullOrEmpty($"the proxy starts for the stand-in ({proxy["failureReason"]})");
                proxy["port"]!.GetValue<int>().Should().NotBe(8888, "never the developer's own proxy port");
                return $"proxy port {proxy["port"]} · environment Test {target}";
            });

            await steps.RunAsync("The dedicated browser: Chromium with the real Browser Companion (paired for the stand-in) through the proxy; caseworker A signs in", async () =>
            {
                profileDir = Directory.CreateTempSubdirectory("birknext-signin-dedicated-").FullName;
                var extension = Path.Combine(profileDir, "extension");
                CopyDirectory(ExtensionSource(), extension);
                // Headless cannot accept the optional host-permission prompt: pregrant the stand-in origin only; a generated key fixes the extension id.
                var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(extension, "manifest.json"))).RootElement;
                var patched = JsonSerializer.Deserialize<Dictionary<string, object>>(manifest.GetRawText())!;
                patched["host_permissions"] = manifest.GetProperty("host_permissions").EnumerateArray().Select(e => e.GetString()!).Append($"{Origin}/*").ToArray();
                using var key = System.Security.Cryptography.RSA.Create(2048);
                var publicKey = key.ExportSubjectPublicKeyInfo();
                patched["key"] = Convert.ToBase64String(publicKey);
                var extensionId = string.Concat(System.Security.Cryptography.SHA256.HashData(publicKey).Take(16).SelectMany(b => new[] { (char)('a' + (b >> 4)), (char)('a' + (b & 0xF)) }));
                await File.WriteAllTextAsync(Path.Combine(extension, "manifest.json"), JsonSerializer.Serialize(patched));

                playwright = await Playwright.CreateAsync();
                dedicated = await playwright.Chromium.LaunchPersistentContextAsync(Path.Combine(profileDir, "user"), new()
                {
                    Channel = "chromium", Headless = false, IgnoreHTTPSErrors = true, ViewportSize = new() { Width = 1280, Height = 900 },
                    // Only the application goes through the proxy; loopback (the BirkNext backend the companion talks to) stays direct, as in the
                    // dedicated Edge BirkNext starts.
                    Args = ["--headless=new", $"--disable-extensions-except={extension}", $"--load-extension={extension}", $"--proxy-server=127.0.0.1:{proxy!["port"]}"],
                });
                await BrowserTestServers.ConnectAsync(dedicated);
                var start = await dedicated.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/browser-companion/pairing/start", new()
                {
                    DataObject = new { profileId = ProfileId, environmentName = "M2LB stand-in (Test)", environmentType = "Test", approvedOrigins = new[] { Origin } },
                    Headers = Headers,
                });
                start.Ok.Should().BeTrue(await start.TextAsync());
                var pairingCode = JsonDocument.Parse(await start.TextAsync()).RootElement.GetProperty("pairingCode").GetString();
                var popup = await dedicated.NewPageAsync();
                await popup.GotoAsync($"chrome-extension://{extensionId}/popup.html");
                await popup.EvaluateAsync("backend => chrome.storage.local.set({ backend })", BrowserTestServers.BackendUrl);
                var paired = await popup.EvaluateAsync<JsonElement>("code => chrome.runtime.sendMessage({ type: 'popup:pair', pairingCode: code })", pairingCode);
                paired.GetProperty("state").GetString().Should().Be("connected", paired.GetRawText());

                // Caseworker A signs in (one token per API, as the application's sign-in would give the tab): the start page calls Autorisasjon.
                var a = standIn!.People.Single(p => p.Row == "saksbehandler-a");
                var expires = DateTimeOffset.UtcNow.AddHours(1);
                appTab = await dedicated.NewPageAsync();
                await appTab.GotoAsync($"{Origin}/start#autorisasjon={standIn.TokenFor(a, expires, "autorisasjon")}&person={standIn.TokenFor(a, expires, "person")}",
                    new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
                await appTab.Locator("body[data-done=true]").WaitForAsync(new() { Timeout = 60000 });
                (await appTab.Locator("#state").InnerTextAsync()).Should().Be("Innlogget som saksbehandler-a", "Autorisasjon answered A's token; the person lookup with it was refused");
                await popup.EvaluateAsync("() => chrome.alarms.create('birknext-heartbeat', { delayInMinutes: 0.01, periodInMinutes: 0.1 })");
                await popup.CloseAsync();

                // G3: the tester opens a SECOND tab of the application afterwards (no sign-in in that tab: the tokens are per tab, as MSAL's
                // sessionStorage cache in M2LB) and switches to it last. Several tabs used to make «Open in dedicated browser» refuse.
                otherTab = await dedicated.NewPageAsync();
                await otherTab.GotoAsync($"{Origin}/start", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
                await otherTab.Locator("body[data-done=true]").WaitForAsync(new() { Timeout = 60000 });
                (await otherTab.Locator("#state").InnerTextAsync()).Should().StartWith("Feil", "the second tab holds no sign-in");
                await otherTab.BringToFrontAsync();

                static bool CalledAutorisasjon(JsonNode? p) => p?["apiAreas"]?.AsArray().Any(a => a!.GetValue<string>().EndsWith("/api/autorisasjon", StringComparison.Ordinal)) == true;
                JsonArray pages = [];
                for (var i = 0; i < 90; i++)
                {
                    await Task.Delay(500);
                    var companion = await ApiAsync("POST", "/api/browser-companion/status", new { profileId = ProfileId });
                    pages = companion["live"]?["livePages"]?.AsArray() ?? [];
                    if (pages.Count == 2 && pages.Any(CalledAutorisasjon)) break;
                }
                // What the signed-in tab's own resource timing holds (the extension reads the same entries): names the cause when no area arrives.
                var timing = await appTab.EvaluateAsync<string>("() => JSON.stringify(performance.getEntriesByType('resource').map(e => [new URL(e.name).pathname, e.initiatorType, e.responseStatus ?? 'n/a']))");
                pages.Count.Should().Be(2, $"the companion reports both open tabs of the stand-in (live pages {pages.ToJsonString()})");
                pages.Count(CalledAutorisasjon).Should().Be(1, $"only the signed-in tab's call to Autorisasjon answered 2xx (live pages {pages.ToJsonString()}; signed-in tab's resource timing {timing})");
                return $"extension {extensionId} paired · «{await appTab.Locator("#state").InnerTextAsync()}» · second tab «{await otherTab.Locator("#state").InnerTextAsync()}» · "
                    + $"live tabs [{string.Join("; ", pages.Select(p => $"{p!["pageId"]} {p["route"]} areas={p["apiAreas"]?.ToJsonString()}"))}] · "
                    + $"stand-in hits {string.Join(", ", standIn.Hits.Select(h => $"{h.Person}:{h.Operation}:{h.Status}"))} · unauthorized {standIn.Unauthorized}";
            });

            await steps.RunAsync("A run on Person before its sign-in is refused (401): Person is «Refused (401)» for this environment", async () =>
            {
                var run = await ApiAsync("POST", "/api/local-https-proxy/observed-calls/run-case-direct", new
                {
                    profileId = ProfileId, contextFingerprint = fingerprint, environmentType = "Test", targetUrl = target, approvedHosts = new[] { PersonServiceStandIn.Host },
                    planName = "Sign-in per API (stand-in)", caseId = "pw-person-refused", caseTitle = "Person without its own sign-in",
                    operation = "POST /api/person/graphql searchBarn", graphQlQuery = SearchBarnQuery, graphQlVariables = "{ \"criteria\": { \"name\": \"zz\" } }",
                    requiresAuthentication = true,
                });
                run["status"]?.GetValue<int>().Should().Be(401, $"the environment's newest sign-in (Autorisasjon's) is refused by Person: {run.ToJsonString()}");
                var areas = await ApiAsync("POST", "/api/local-https-proxy/sign-in-areas", new { sessionId = proxy!["sessionId"]!.GetValue<string>(), profileId = ProfileId, contextFingerprint = fingerprint });
                var personState = StateOf(areas.AsArray().Single(a => a!["path"]!.GetValue<string>() == "/api/person"));
                personState.Should().Be("Refused");
                return $"run {run["outcome"]} {run["status"]} · Person {personState}";
            });

            await steps.RunAsync("Authentication → Sign-in per API: Person not signed in; «Open in dedicated browser» says it opens /person and searches the Test Data term", async () =>
            {
                await TargetEnvironmentSettingsPage.OpenAsync(page);
                await TargetEnvironmentSettingsPage.OpenTabAsync(page, "Authentication");
                var person = page.Locator("[data-testid=awf-api][data-api='/api/person']");
                await Assertions.Expect(person).ToHaveAttributeAsync("data-state", "Refused", new() { Timeout = 60000 });
                await Assertions.Expect(page.Locator("[data-testid=awf-api][data-api='/api/autorisasjon']")).ToHaveAttributeAsync("data-state", "SignedIn");
                var term_ = page.Locator("[data-testid=awf-api-term] input, input[data-testid=awf-api-term]").First;
                await Assertions.Expect(term_).ToHaveValueAsync(term, new() { Timeout = 30000 });
                var open = person.GetByTestId("awf-api-open");
                await Assertions.Expect(open).ToHaveAttributeAsync("data-route", "/person");
                await Assertions.Expect(open).ToHaveAttributeAsync("data-search", term);
                await Assertions.Expect(person.GetByTestId("awf-api-open-what")).ToHaveTextAsync($"Opens /person and searches for «{term}»");
                // The search info stands out: the Info box (kit Alert) holds «Search: <term>», what BirkNext does and the fallback.
                var box = person.GetByTestId("awf-api-search-info");
                await Assertions.Expect(box).ToHaveClassAsync(new Regex(@"\bui-alert-info\b"));
                await Assertions.Expect(box.GetByTestId("awf-api-search-chip")).ToHaveTextAsync($"Search: {term}");
                await Assertions.Expect(box.GetByTestId("awf-api-assist-advice")).ToContainTextAsync("checked automatically");
                await Assertions.Expect(box.GetByTestId("awf-api-fallback")).ToHaveTextAsync($"If the automatic search can't run: search for «{term}» on /person yourself, in the tab you signed in with.");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "signin-01-person-not-signed-in.png"), FullPage = true });
                return $"Person Refused (401), not signed in · term «{term}» · {Flat(await page.GetByTestId("awf-api-term-source").InnerTextAsync())} · tooltip «{await open.GetAttributeAsync("title")}»";
            });

            await steps.RunAsync("One click with two tabs open: /person opens and the search runs in the tab the tester signed in with; Person flips to «Signed in» without Check sign-ins", async () =>
            {
                var person = page.Locator("[data-testid=awf-api][data-api='/api/person']");
                var before = checksPressed;
                await person.GetByTestId("awf-api-open").ClickAsync();
                await Assertions.Expect(person).ToHaveAttributeAsync("data-state", "SignedIn", new() { Timeout = 120000 });
                await Assertions.Expect(person.GetByTestId("awf-api-progress")).ToHaveAttributeAsync("data-state", "SignedIn", new() { Timeout = 30000 });
                await Assertions.Expect(person.GetByTestId("awf-api-progress")).ToContainTextAsync("Waiting for /api/person… signed in");
                // The dedicated browser's own tab: /person, the term in the child search box, the stand-in answered A's search.
                appTab!.Url.Should().Be($"{Origin}/person", "the same tab the tester signed in with was taken to /person");
                otherTab!.Url.Should().Be($"{Origin}/start", "the other tab, though used last, is not touched");
                dedicated!.Pages.Count(p => p.Url.StartsWith(Origin, StringComparison.Ordinal)).Should().Be(2, "no new tab was needed: the signed-in tab was identified");
                await Assertions.Expect(person.GetByTestId("awf-api-progress")).Not.ToContainTextAsync("new tab");
                (await appTab.Locator("#sok").InputValueAsync()).Should().Be(term);
                (await appTab.Locator("#filter").InputValueAsync()).Should().BeEmpty("the list filter is not the search box");
                standIn!.Searches.Should().Contain(new PersonServiceStandIn.Search("saksbehandler-a", term), "the application searched as A with its Person sign-in");
                standIn.Hits.Should().Contain(h => h.Person == "saksbehandler-a" && h.Operation == "searchBarn" && h.Status == 200);
                (checksPressed - before).Should().BeGreaterThan(0, "the sign-ins were read again by themselves");
                await page.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "signin-02-person-signed-in.png"), FullPage = true });
                return $"Person SignedIn · «{Flat(await person.GetByTestId("awf-api-progress").InnerTextAsync())}» · dedicated tab {appTab.Url} «{await appTab.Locator("#result").InnerTextAsync()}» · "
                    + $"other tab {otherTab.Url} · automatic reads {checksPressed - before} · searches [{string.Join(", ", standIn.Searches.Select(s => $"{s.Person}:{s.Name}"))}]";
            });

            await steps.RunAsync("The environment changes: the old «Refused (401)» is not shown for the new environment, not even briefly; Person is listed «Not used yet» in the fresh session", async () =>
            {
                // The Target Environment is changed (its health endpoint is part of the context fingerprint), as in Kode67StandInTests.
                var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
                var changed = JsonNode.Parse(saved)!;
                changed["profiles"]!.AsArray().First(p => p!["id"]!.GetValue<string>() == ProfileId)!["healthEndpoint"] = $"https://{PersonServiceStandIn.Host}/health-changed";
                var changedFingerprint = BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(changed.ToJsonString(),
                    new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!.Profiles.Single(p => p.Id == ProfileId));
                changedFingerprint.Should().NotBe(fingerprint);

                // While the old session still runs, the changed environment's list has no refusal (G4: it was kept per profile before).
                var sessionId = proxy!["sessionId"]!.GetValue<string>();
                var forChanged = (await ApiAsync("POST", "/api/local-https-proxy/sign-in-areas", new { sessionId, profileId = ProfileId, contextFingerprint = changedFingerprint })).AsArray();
                forChanged.Should().NotContain(a => StateOf(a) == "Refused", "a refusal belongs to the environment context it happened in");
                forChanged.Should().Contain(a => a!["path"]!.GetValue<string>() == "/api/person" && StateOf(a) == "NotSignedIn" && a["notUsedYet"]!.GetValue<bool>(),
                    "Person is known from the earlier session and listed before the dedicated browser calls it in this context");

                // The proxy restarts for the changed environment; its Authentication tab shows no stale «Refused (401)».
                await ApiAsync("POST", "/api/local-https-proxy/stop", new { sessionId, profileId = ProfileId, contextFingerprint = fingerprint });
                proxy = await ApiAsync("POST", "/api/local-https-proxy/start", new
                {
                    profileId = ProfileId, contextFingerprint = changedFingerprint, environmentType = "Test", targetUrl = target, approvedHosts = new[] { PersonServiceStandIn.Host },
                });
                fingerprint = changedFingerprint;
                proxy["sessionId"]?.GetValue<string>().Should().NotBeNullOrEmpty($"the proxy starts for the changed environment ({proxy["failureReason"]})");
                await using var other = await _fixture.Context.Browser!.NewContextAsync();
                await BrowserNetworkGuard.InstallAsync(other);
                await BrowserTestServers.ConnectAsync(other);
                await other.AddInitScriptAsync($"localStorage.setItem('birknext:frontend-analysis-settings', {JsonSerializer.Serialize(changed.ToJsonString())});");
                var tab = await other.NewPageAsync();
                await tab.SetViewportSizeAsync(1440, 900);
                await TargetEnvironmentSettingsPage.OpenAsync(tab);
                await TargetEnvironmentSettingsPage.OpenTabAsync(tab, "Authentication");
                await Assertions.Expect(tab.GetByTestId("awf-api-check")).ToBeVisibleAsync(new() { Timeout = 60000 });
                await Assertions.Expect(tab.Locator("[data-testid=awf-api][data-state=Refused]")).ToHaveCountAsync(0);
                // The fresh session has called nothing: Person is still listed, with its one-click sign-in on /person and the Test Data term.
                var freshPerson = tab.Locator("[data-testid=awf-api][data-api='/api/person']");
                await Assertions.Expect(freshPerson).ToHaveAttributeAsync("data-state", "NotSignedIn", new() { Timeout = 60000 });
                await Assertions.Expect(freshPerson.GetByTestId("awf-api-state")).ToHaveTextAsync("Not used yet");
                await Assertions.Expect(freshPerson.GetByTestId("awf-api-open")).ToHaveAttributeAsync("data-route", "/person");
                await Assertions.Expect(freshPerson.GetByTestId("awf-api-open")).ToHaveAttributeAsync("data-search", new Regex(".+"), new() { Timeout = 30000 });
                await Assertions.Expect(tab.GetByTestId("awf-api-open-all")).ToContainTextAsync("Sign in to all remaining");
                var refreshed = (await ApiAsync("POST", "/api/local-https-proxy/sign-in-areas", new { sessionId = proxy!["sessionId"]!.GetValue<string>(), profileId = ProfileId, contextFingerprint = fingerprint })).AsArray();
                refreshed.Single(a => a!["path"]!.GetValue<string>() == "/api/person")!["notUsedYet"]!.GetValue<bool>().Should().BeTrue("/person has not been visited in the fresh session");
                var lines = await tab.Locator("[data-testid=awf-api]").EvaluateAllAsync<string[]>("els => els.map(e => e.dataset.api + ':' + e.dataset.state)");
                await tab.ScreenshotAsync(new() { Path = Path.Combine(JourneySteps.ShotDirectory, "signin-03-changed-environment-no-stale-refusal.png"), FullPage = true });
                return $"changed environment: server [{string.Join(", ", forChanged.Select(a => $"{a!["path"]}:{StateOf(a)}"))}] · panel [{string.Join(", ", lines)}]";
            });

            steps.AssertAllPassed();
        }
        finally
        {
            if (proxy?["sessionId"]?.GetValue<string>() is { Length: > 0 } sid)
            {
                try
                {
                    await _fixture.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/local-https-proxy/stop", new()
                    { Headers = Headers, DataObject = new { sessionId = sid, profileId = ProfileId, contextFingerprint = fingerprint } });
                }
                catch (PlaywrightException e) { output.WriteLine("Stopping the proxy failed: " + e.Message); }
            }
            if (dedicated is not null) await dedicated.CloseAsync();
            playwright?.Dispose();
            if (standIn is not null) await standIn.DisposeAsync();
            if (profileDir is not null) try { Directory.Delete(profileDir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
