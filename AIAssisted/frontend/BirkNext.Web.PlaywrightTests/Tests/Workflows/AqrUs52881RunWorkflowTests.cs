using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using BirkNext.Web.PlaywrightTests.Fixtures;
using FluentAssertions;
using Microsoft.Playwright;
using Xunit.Abstractions;

namespace BirkNext.Web.PlaywrightTests.Tests.Workflows;

/// <summary>
/// 2026-12-09 (user: «The US 52881 testplan … It should be run in AQR»; «Make sure it is tagged automatisert»): the seeded «US 52881 –
/// kodemappinger» testplan RUNS in API Quality Review, end to end, on this machine only:
/// <list type="number">
/// <item>A source with SkoleService and SkoleAdapter brings the plan (Teknisk, «Automatisert» with API Quality Review) and its Test Data
/// «us52881-barn»; the test fills each row's barnRegistreringId with a synthetic id (no real child).</item>
/// <item>A DEV Target Environment for <see cref="ReportMonthStandIn.Host"/>; BirkNext's Local HTTPS proxy is started for it with «Show real
/// values» on (the same backend calls Endpoint Discovery makes).</item>
/// <item>A browser routed through the proxy opens the stand-in's month report page once: its GetReportMonth call is captured and the bearer
/// promoted, as when a tester uses M2LB through the proxy.</item>
/// <item>The plan's «Kjør automatisk i API Quality Review» resends that call once per case with the case's child (a read-only query) and judges
/// the answer: 12 cases pass; FR04's child is answered with the opposite of what the case expects, so it FAILS — nothing passes by itself.</item>
/// <item>The proxy is stopped through the app; the stored runs hold outcomes and checks, never a body.</item>
/// </list>
/// Prerequisites (scripts/run-workflow-tests.ps1 sets them only when they hold): a certificate for <see cref="ReportMonthStandIn.Host"/> in
/// CurrentUser\My that this user trusts (the proxy validates upstream TLS the normal Windows way and never intercepts loopback names), and the
/// isolated backend started with <c>LocalHttpsProxy__UpstreamProxy</c> = the stand-in's port, so no DNS lookup or traffic leaves the machine.
/// </summary>
[Collection(BrowserServersCollection.Name)]
public sealed class AqrUs52881RunWorkflowTests(ITestOutputHelper output) : IAsyncLifetime
{
    public const string PortVariable = "BIRKNEXT_AQR_STANDIN_PORT";
    public const string CertificateVariable = "BIRKNEXT_AQR_STANDIN_CERT_THUMBPRINT";
    private const string ProfileId = "pw-aqr-us52881";
    private const string Alias = "us52881-barn";
    private const string SeedKey = "m2lb-us52881-kodemappinger";
    /// <summary>The row whose child the stand-in answers with the opposite of the case's expectation.</summary>
    private const string MismatchRow = "fr04";
    private static string Shots => Environment.GetEnvironmentVariable("BIRKNEXT_PLAYWRIGHT_SHOTS") is { Length: > 0 } dir ? dir : Path.Combine(Path.GetTempPath(), "birknext-shots");
    private BirkNextWebApplicationFixture _fixture = null!;

    public async Task InitializeAsync()
    {
        _fixture = new BirkNextWebApplicationFixture();
        await _fixture.InitializeAsync();
    }

    public async Task DisposeAsync() => await _fixture.DisposeAsync();

    private static Dictionary<string, string> Headers => new() { ["Origin"] = BrowserTestServers.FrontendUrl, ["X-BirkNext-Client"] = "playwright-tests" };

    private async Task<JsonNode> ApiAsync(string method, string path, object? body = null)
    {
        var request = _fixture.Context.APIRequest;
        var options = new APIRequestContextOptions { Headers = Headers, Method = method };
        if (body is not null) options.DataObject = body;
        var response = await request.FetchAsync($"{BrowserTestServers.BackendUrl}{path}", options);
        var text = await response.TextAsync();
        response.Ok.Should().BeTrue($"{method} {path} answered {response.Status}: {text[..Math.Min(text.Length, 400)]}");
        return JsonNode.Parse(text) ?? new JsonObject();
    }

    private static X509Certificate2 StandInCertificate()
    {
        var thumbprint = Environment.GetEnvironmentVariable(CertificateVariable)!.Trim();
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var certificate = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false).OfType<X509Certificate2>().FirstOrDefault()
            ?? throw new InvalidOperationException($"No certificate {thumbprint} in CurrentUser\\My ({CertificateVariable}).");
        certificate.HasPrivateKey.Should().BeTrue("the stand-in serves TLS with it");
        certificate.GetNameInfo(X509NameType.DnsName, false).Should().Be(ReportMonthStandIn.Host);
        using var chain = new X509Chain { ChainPolicy = { RevocationMode = X509RevocationMode.NoCheck } };
        chain.Build(certificate).Should().BeTrue($"this user must trust the certificate for {ReportMonthStandIn.Host} (see scripts/run-workflow-tests.ps1): the proxy validates upstream TLS like Windows does");
        return certificate;
    }

    [BrowserFact(PortVariable, CertificateVariable)]
    public async Task The_US_52881_testplan_runs_in_API_Quality_Review_on_captured_calls_and_a_wrong_answer_fails()
    {
        Directory.CreateDirectory(Shots);
        var port = int.Parse(Environment.GetEnvironmentVariable(PortVariable)!);
        using var certificate = StandInCertificate();
        var page = await _fixture.Context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        var pageErrors = new List<string>();
        page.PageError += (_, error) => pageErrors.Add(error);
        var project = SyntheticProjects.NewName("PwUs52881");
        JsonNode? runtime = null;
        // The environment's context fingerprint: the proxy session, the AQR panel and the stop call share it. 2026-12-12 (final hardening): it is
        // the app's own LocalHttpsProxyScope.Fingerprint of the saved Target Environment (set in step 3) — a made-up value made the server find
        // no signed-in session for the environment, and since the sign-in hold (fail closed) such a run is held, not sent without sign-in.
        var fingerprint = "";
        try
        {
            // 1. The seeded plan, tagged «Automatisert» with API Quality Review, and its Test Data.
            await SyntheticProjects.ImportAndUseAsync(page, project, AutomatedTestplanToolWorkflowTests.SkoleArchive(project));
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator("[data-testid=mt-plan]", new() { HasText = "US 52881" }).First;
            await Assertions.Expect(row).ToBeVisibleAsync(new() { Timeout = 240000 });
            await Assertions.Expect(row.GetByTestId("mt-plan-automated")).ToContainTextAsync("Automatisert");
            (await row.GetByTestId("mt-plan-automated").GetAttributeAsync("data-tools")).Should().Contain("API Quality Review");

            // 2. Test Data: one synthetic barnRegistreringId per row; the stand-in answers each with the row's expectedToReport (FR04: the opposite).
            var view = await ApiAsync("GET", $"/api/test-data/resources/{Alias}");
            var answers = new Dictionary<string, bool>(StringComparer.Ordinal);
            string? pageChild = null;
            foreach (var r in view["content"]!["rows"]!.AsArray())
            {
                var id = r!["id"]!.GetValue<string>();
                // 2026-12-10: barnRegistreringId is an M2LB id field (a UUID, validated on save); one distinct synthetic UUID per row.
                var child = new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes($"PW-52881-{id.ToUpperInvariant()}"))).ToString("D");
                var values = r["values"]!.AsArray();
                values.First(v => v!["name"]!.GetValue<string>() == "barnRegistreringId")!["value"] = child;
                var expected = values.First(v => v!["name"]!.GetValue<string>() == "expectedToReport")!["value"]!.GetValue<string>() == "true";
                answers[child] = id == MismatchRow ? !expected : expected;
                pageChild ??= child;
            }
            answers.Should().HaveCount(13, "US 52881 has 13 cases, one test child each");
            await ApiAsync("PUT", $"/api/test-data/resources/{Alias}", new
            {
                alias = Alias, label = view["label"]?.GetValue<string>(), description = view["description"]?.GetValue<string>(),
                environmentId = view["environmentId"]?.GetValue<string>(), appliesTo = view["appliesTo"], content = view["content"],
                expectedVersion = view["version"]!.GetValue<int>(), changeNote = "Playwright: synthetic test children for the stand-in",
            });

            // 3. The stand-in and the DEV Target Environment for it.
            var token = ReportMonthStandIn.UnsignedToken(DateTimeOffset.UtcNow.AddHours(1));
            await using var standIn = new ReportMonthStandIn(port, certificate, answers, token, pageChild!);
            standIn.Start();
            await page.EvaluateAsync($$"""
                () => localStorage.setItem('birknext:frontend-analysis-settings', JSON.stringify({ activeProfileId: '{{ProfileId}}', profiles: [{ id: '{{ProfileId}}',
                  name: 'M2LB stand-in (Development)', environmentType: 'Development', targetUrl: 'https://{{ReportMonthStandIn.Host}}/',
                  authentication: { requiresAuthentication: true, authenticationType: 'MicrosoftEntraId', authenticatedTestingMethod: 'LocalHttpsProxy' }, apiAuth: { authType: 'None' }, integrations: [] }] }))
                """);

            var saved = await page.EvaluateAsync<string>("() => localStorage.getItem('birknext:frontend-analysis-settings')");
            var settings = System.Text.Json.JsonSerializer.Deserialize<BirkNext.Web.Models.FrontendAnalysisSettings>(saved,
                new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } })!;
            fingerprint = BirkNext.Web.Models.LocalHttpsProxyScope.Fingerprint(settings.Profiles.Single(p => p.Id == ProfileId));
            output.WriteLine("Context fingerprint (app's own): " + fingerprint[..12] + "…");

            // 4. The Local HTTPS proxy for that environment, «Show real values» on (Endpoint Discovery's own backend calls).
            runtime = await ApiAsync("POST", "/api/local-https-proxy/start", new
            {
                profileId = ProfileId, contextFingerprint = fingerprint, environmentType = "Development", targetUrl = $"https://{ReportMonthStandIn.Host}/",
                approvedHosts = new[] { ReportMonthStandIn.Host },
            });
            output.WriteLine($"proxy: state {runtime["state"]} port {runtime["port"]} {runtime["failureReason"]}");
            var sessionId = runtime["sessionId"]?.GetValue<string>();
            sessionId.Should().NotBeNullOrEmpty($"the proxy must start for the DEV stand-in ({runtime["failureReason"]})");
            var proxyPort = runtime["port"]!.GetValue<int>();
            proxyPort.Should().NotBe(8888, "the isolated API never takes the developer's own proxy port (run-workflow-tests.ps1 sets LocalHttpsProxy__Port)");
            var session = new { sessionId, profileId = ProfileId, contextFingerprint = fingerprint };
            await ApiAsync("POST", "/api/local-https-proxy/observed-calls/values", new { sessionId, profileId = ProfileId, contextFingerprint = fingerprint, showValues = true });

            // 5. «Use the application through the proxy»: the month report page, once.
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true, Proxy = new Proxy { Server = $"http://127.0.0.1:{proxyPort}" } });
                await using var app = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
                var appPage = await app.NewPageAsync();
                await appPage.GotoAsync(standIn.PageUrl, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60000 });
                await appPage.Locator("body[data-done=true]").WaitForAsync(new() { Timeout = 60000 });
                (await appPage.Locator("#state").InnerTextAsync()).Should().Be("Lest", "the stand-in answered the page's GetReportMonth through the proxy");
            }
            JsonNode status = runtime;
            for (var i = 0; i < 60 && status["authenticatedCredentialAvailable"]?.GetValue<bool>() != true; i++)
            {
                await Task.Delay(500);
                status = await ApiAsync("POST", "/api/local-https-proxy/status", session);
            }
            status["authenticatedCredentialAvailable"]?.GetValue<bool>().Should().BeTrue($"the bearer of the 200 answer is promoted (state {status["state"]})");
            standIn.Answered.Should().Be(1);

            // 6. «Kjør automatisk i API Quality Review»: every case resent with its own child, judged; FR04 fails.
            await page.GotoAsync($"{BrowserTestServers.FrontendUrl}/technical-testing/plans", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var run = page.Locator("[data-testid=mt-plan]", new() { HasText = "US 52881" }).First.Locator("[data-testid=mt-plan-run-automated][data-tool='API Quality Review']");
            await Assertions.Expect(run).ToBeVisibleAsync(new() { Timeout = 240000 });
            (await run.GetAttributeAsync("href")).Should().Contain(SeedKey).And.Contain("autorun=1");
            await run.ClickAsync();
            await Assertions.Expect(page).ToHaveURLAsync(new Regex("api-quality-review"), new() { Timeout = 60000 });
            var done = page.GetByTestId("atp-autorun-done");
            try { await Assertions.Expect(done).ToBeVisibleAsync(new() { Timeout = 240000 }); }
            catch (PlaywrightException)
            {
                output.WriteLine("Waiting: " + string.Join(" | ", await page.GetByTestId("atp-autorun-waiting").AllInnerTextsAsync()));
                output.WriteLine("Stand-in answered: " + standIn.Answered);
                output.WriteLine("Saved environments: " + await page.EvaluateAsync<string?>("() => (localStorage.getItem('birknext:frontend-analysis-settings') || '').slice(0, 600)"));
                await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "aqr-us52881-timeout.png"), FullPage = true });
                throw;
            }
            output.WriteLine(await done.InnerTextAsync());
            await Assertions.Expect(done).ToContainTextAsync("13 sent — 12 passed, 1 failed, 0 not judged") /* 2026-12-12: AutoRunSummary — «sent» counts only answered cases */;
            foreach (var c in await page.GetByTestId("atp-case").AllAsync())
            {
                var title = await c.InnerTextAsync();
                var outcome = await c.GetByTestId("atp-case-result").GetAttributeAsync("data-outcome");
                output.WriteLine($"{outcome}: {title.Split('\n')[0]}");
                outcome.Should().Be(title.Contains("FR04", StringComparison.Ordinal) ? "Failed" : "Passed", title.Split('\n')[0]);
            }
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "aqr-us52881-run.png"), FullPage = true });
            standIn.Answered.Should().Be(14, "the page's call and one resend per case reached the stand-in, each with the bearer");
            standIn.Unauthorized.Should().Be(0);
            standIn.Refused.Should().Be(0, "only read queries were sent");

            // 7. Stored runs: outcomes and checks, never a request or response body.
            var stored = await ApiAsync("POST", "/api/local-https-proxy/observed-calls/case-runs", new { profileId = ProfileId });
            var storedText = stored.ToJsonString();
            stored.AsArray().Should().HaveCountGreaterThanOrEqualTo(13);
            storedText.Should().NotContain(ReportMonthStandIn.BodyMarker, "a stored run holds outcomes and checks, never a response body");
            pageErrors.Should().BeEmpty();
        }
        catch
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(Shots, "aqr-us52881-failure.png"), FullPage = true });
            output.WriteLine("Failed at " + page.Url);
            throw;
        }
        finally
        {
            // Stop the proxy through the app (only the session this test started).
            if (runtime?["sessionId"]?.GetValue<string>() is { Length: > 0 } sid)
            {
                try
                {
                    await _fixture.Context.APIRequest.PostAsync($"{BrowserTestServers.BackendUrl}/api/local-https-proxy/stop", new()
                    { Headers = Headers, DataObject = new { sessionId = sid, profileId = ProfileId, contextFingerprint = fingerprint } });
                }
                catch (PlaywrightException e) { output.WriteLine("Stopping the proxy failed: " + e.Message); }
            }
            await page.CloseAsync();
        }
    }
}
