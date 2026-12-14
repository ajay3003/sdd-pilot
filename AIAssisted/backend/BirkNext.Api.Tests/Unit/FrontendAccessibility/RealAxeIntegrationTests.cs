using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.FrontendAccessibility;
using BirkNext.Api.Services.FrontendBrowserRuntime;
using BirkNext.Api.Tests.TestInfrastructure;
using Deque.AxeCore.Commons;
using Microsoft.Extensions.Logging.Abstractions;

namespace BirkNext.Api.Tests.Unit.FrontendAccessibility;

[Trait("Category", "FrontendAccessibilityIntegration")]
[Collection("Frontend accessibility browser")]
public sealed class RealAxeIntegrationTests : IAsyncLifetime
{
    private LocalHtmlServer? _server;
    private FrontendAccessibilityReviewService? _service;

    public async ValueTask InitializeAsync()
    {
        _server = new LocalHtmlServer();
        await _server.StartAsync();
        var options = Microsoft.Extensions.Options.Options.Create(new FrontendAccessibilityOptions { Enabled = true });
        _service = new FrontendAccessibilityReviewService(
            NullLogger<FrontendAccessibilityReviewService>.Instance,
            new BrowserTargetValidator(allowLoopback: true),
            new AccessibilityNormalizer(new AccessibilityEvidenceSanitizer()),
            options);
    }

    public async ValueTask DisposeAsync()
    {
        if (_server is not null) await _server.DisposeAsync();
    }

    [Fact]
    public async Task Accessibility_HealthyPage_ExecutesRealAxe()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var healthy = await Review("/healthy");
        Assert.Equal(AccessibilityExecutionStatus.Assessed, healthy.ExecutionStatus);
        Assert.StartsWith("4.13", healthy.AxeVersion);
        Assert.Equal("Chromium", healthy.BrowserName);
        Assert.False(string.IsNullOrWhiteSpace(healthy.BrowserVersion));
        Assert.Equal(0, healthy.ViolationCount);
        Assert.True(healthy.PassCount > 0);
        Assert.Contains(FrontendAccessibilityReviewService.ManualTestingLimitation, healthy.Limitations);
    }

    [Fact]
    public async Task Accessibility_MissingButtonName_ReportsViolation()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var button = await Review("/button");
        var buttonFinding = Assert.Single(button.Findings.Where(f => f.RuleId == "button-name" && f.Kind == AccessibilityFindingKind.Violation));
        Assert.True(button.ViolationCount >= 1);
        Assert.Equal("critical", buttonFinding.Impact);
        Assert.Equal(AccessibilityFindingSeverity.Critical, buttonFinding.Severity);
        Assert.True(buttonFinding.AffectedNodeCount >= 1);
        Assert.Contains(buttonFinding.Selectors, selector => selector.Contains("#empty-button", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Accessibility_MissingImageAlt_ReportsViolation()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var image = await Review("/image");
        Assert.Contains(image.Findings, f => f.RuleId == "image-alt" && f.Kind == AccessibilityFindingKind.Violation);
        Assert.Contains(image.Findings.SelectMany(f => f.Selectors), selector => selector.Contains("#hero", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Accessibility_SecretEvidence_IsSanitized()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var secret = await Review("/secret");
        var evidence = JsonSerializer.Serialize(secret.Findings);
        Assert.DoesNotContain("SECRET-AXE-DOM-12345", evidence);
        Assert.Contains("#secret-input", evidence);
    }

    [Fact]
    public async Task Accessibility_Readiness_ReportsAxeAndChromiumVersions()
    {
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var readiness = await _service!.CheckReadinessAsync();
        Assert.True(readiness.Available, readiness.Error);
        Assert.Equal(AccessibilityReadinessState.Ready, readiness.State);
        Assert.StartsWith("4.13", readiness.AxeVersion);
        Assert.Equal("Chromium", readiness.BrowserName);
        Assert.False(string.IsNullOrWhiteSpace(readiness.BrowserVersion));
    }

    [Fact]
    public async Task Accessibility_PageWithStrictContentSecurityPolicy_IsStillAssessed()
    {
        // A strict CSP (no inline scripts) is the recommended setting; it refused the injected axe <script>, so no such site could be reviewed.
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Review("/csp");
        Assert.Equal(AccessibilityExecutionStatus.Assessed, result.ExecutionStatus);
        Assert.Contains(result.Findings, f => f.RuleId == "image-alt" && f.Kind == AccessibilityFindingKind.Violation);
    }

    [Fact]
    public async Task Accessibility_PageWithSeveralDefects_IsAssessedWithEveryRule()
    {
        // axe shares objects between results; transferred as a browser object, a repeated reference arrived where an array was expected and
        // the engine failed with "requires an element of type 'Array'".
        if (!ExternalFrontendQualityTestGate.IsEnabled) return;
        var result = await Review("/many");
        Assert.Equal(AccessibilityExecutionStatus.Assessed, result.ExecutionStatus);
        Assert.Contains(result.Findings, f => f.RuleId == "image-alt");
        Assert.Contains(result.Findings, f => f.RuleId == "button-name");
        Assert.Contains(result.Findings, f => f.RuleId == "html-has-lang");
        Assert.Contains(result.Findings, f => f.RuleId == "document-title");
    }

    private async Task<AccessibilityReviewResult> Review(string path)
    {
        return await _service!.ReviewAsync(_server!.Url(path), new AccessibilityReviewOptions(StabilizationMs: 50));
    }

    private sealed class LocalHtmlServer : IAsyncDisposable
    {
        private TcpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _loop;
        public int Port { get; private set; }
        public string Url(string path) => $"http://127.0.0.1:{Port}{path}";

        public Task StartAsync()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _cts = new CancellationTokenSource();
            // On the thread pool: the page server must answer while xUnit's workers are blocked (see LoopbackHttpTestServer).
            _loop = Task.Run(() => AcceptAsync(_cts.Token));
            return Task.CompletedTask;
        }

        private async Task AcceptAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var client = await _listener!.AcceptTcpClientAsync(ct);
                    await using var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    var request = await reader.ReadLineAsync(ct) ?? "GET /healthy HTTP/1.1";
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(ct))) { }
                    var path = request.Split(' ')[1];
                    var body = Html(path);
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var csp = path == "/csp" ? "Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self'\r\n" : "";
                    var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n{csp}Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header, ct);
                    await stream.WriteAsync(bytes, ct);
                }
                catch (OperationCanceledException) { break; }
            }
        }

        private static string Html(string path) => path switch
        {
            "/button" => Shell("<main><h1>Test</h1><button id='empty-button'></button></main>"),
            "/image" => Shell("<main><h1>Test</h1><img id='hero' src='data:image/gif;base64,R0lGODlhAQABAAAAACw='></main>"),
            "/csp" => Shell("<main><h1>Test</h1><img id='hero' src='data:image/gif;base64,R0lGODlhAQABAAAAACw='></main>"),
            "/many" => "<!doctype html><html><head><meta charset='utf-8'></head><body><main><h1>Children</h1>"
                + "<img src='data:image/gif;base64,R0lGODlhAQABAAAAACw='><img src='data:image/gif;base64,R0lGODlhAQABAAAAACw='>"
                + "<form><input type='text' name='q'><button type='submit'></button><button type='button'></button></form>"
                + "<p style='color:#c8c8c8'>Opening hours</p></main></body></html>",
            "/secret" => Shell("<main><h1>Test</h1><input id='secret-input' value='SECRET-AXE-DOM-12345'></main>"),
            _ => Shell("<main><h1>Accessible test</h1><button type='button'>Continue</button><img alt='Decorative sample' src='data:image/gif;base64,R0lGODlhAQABAAAAACw='></main>")
        };

        private static string Shell(string body) => $"<!doctype html><html lang='en'><head><meta charset='utf-8'><title>Accessibility fixture</title></head><body>{body}</body></html>";

        public async ValueTask DisposeAsync()
        {
            _cts?.Cancel();
            _listener?.Stop();
            if (_loop is not null) try { await _loop; } catch { }
            _cts?.Dispose();
        }
    }

}

[CollectionDefinition("Frontend accessibility browser", DisableParallelization = true)]
public sealed class FrontendAccessibilityBrowserCollection;
