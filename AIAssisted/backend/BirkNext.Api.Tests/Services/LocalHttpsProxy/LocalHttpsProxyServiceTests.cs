using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.AuthenticatedReview;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.ManagedEdge;
using BirkNext.ExecutionEvidence;
using BirkNext.LocalHttpsProxy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using FluentAssertions;
using Moq;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// End-to-end loopback proof of the proxy session: loopback-only binding (A), Production/remote rejection (B, C), pass-through for
/// unrelated hosts (D), interception of approved hosts (E-H), bearer detection on a successful approved request (I), credential never
/// in status JSON or logs (J, K, M), wipe on stop / environment switch / target change (Q, R, S), expiry (T).
/// </summary>
public sealed class LocalHttpsProxyServiceTests : IAsyncLifetime
{
    private const string Target = "https://app.example.test/";
    private const string ApiHost = "api.example.test";
    private const string OtherHost = "unrelated.example.test";
    private static readonly string Fp = new('A', 64);
    private static readonly string Fp2 = new('B', 64);

    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    private readonly EphemeralCertificateStore _certificateStore = new();
    private readonly CapturingLogger<LocalHttpsProxyService> _log = new();
    private readonly Mock<IEdgeInstallationLocator> _edge = new();
    private readonly Mock<IProxyEdgeLauncher> _ownedLauncher = new();
    private readonly FakeEdgeInspector _inspector = new();
    private ProxyCertificateAuthority _authority = null!;
    private TransientAuthenticatedApiContextStore _store = null!;
    private FakeUpstream _upstream = null!;
    private LocalHttpsProxyService _service = null!;

    public async ValueTask InitializeAsync()
    {
        _upstream = await FakeUpstream.StartAsync();
        // A unique CA common name per test: SslStreamCertificateContext.Create caches the intermediate into the SChannel CurrentUser\CA
        // store, so distinct-key CAs sharing one subject would otherwise collide across tests/runs and break chain building.
        _authority = new ProxyCertificateAuthority(_certificateStore, () => _now, commonNameOverride: $"BirkNext DEV HTTPS Inspection CA {Guid.NewGuid():N}");
        _store = new TransientAuthenticatedApiContextStore(() => _now);
        _service = Create(new AuthenticatedReviewOptions { Enabled = true, Runtime = "LocalWorkstation" });
    }

    public async ValueTask DisposeAsync()
    {
        _service.Dispose();
        _authority.Dispose();
        await _upstream.DisposeAsync();
        // SslStreamCertificateContext.Create caches the intermediate into the SChannel CurrentUser\CA store, and the write can land just
        // after this test disposes. Purge only uniquely named test CAs, preserving a running developer proxy, so runs never
        // accumulate certificates or slow down chain building.
        PurgeInspectionCertificates();
    }

    internal static void PurgeInspectionCertificates()
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var name in new[] { StoreName.CertificateAuthority, StoreName.My, StoreName.Root })
            try
            {
                using var store = new X509Store(name, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);
                foreach (var certificate in store.Certificates.Cast<X509Certificate2>().Where(c => System.Text.RegularExpressions.Regex.IsMatch(c.Subject, @"CN=BirkNext DEV HTTPS Inspection CA [0-9a-f]{32}(?:,|$)")).ToArray())
                    try { store.Remove(certificate); } catch (CryptographicException) { }
            }
            catch (CryptographicException) { }
    }

    private LocalHttpsProxyService Create(AuthenticatedReviewOptions runtime) => new(
        Options.Create(new LocalHttpsProxyOptions { Port = 0, CredentialLifetimeMinutes = 30 }), Options.Create(runtime), _authority, _store,
        new TestConnector(_upstream), _edge.Object, _ownedLauncher.Object, _log, () => _now, _inspector);

    /// <summary>
    /// Stands in for reading the owned process back. By default the process carries exactly what it was launched with —
    /// the real behaviour — so a test changes <see cref="Evidence"/> only to model a process that does not.
    /// </summary>
    private sealed class FakeEdgeInspector : IOwnedEdgeProcessInspector
    {
        public bool CanAttributeConnections { get; set; } = true;
        public OwnedEdgeLaunchEvidence? Evidence { get; set; }
        public bool Readable { get; set; } = true;
        public Func<IPEndPoint, bool?> Belongs { get; set; } = _ => false;
        public List<int> ProcessesRead { get; } = [];
        public List<int> ProcessesAskedAbout { get; } = [];

        public void LaunchedWith(IReadOnlyList<string> arguments) => Evidence = new(
            arguments.FirstOrDefault(a => a.StartsWith("--proxy-server=", StringComparison.Ordinal))?["--proxy-server=".Length..],
            arguments.FirstOrDefault(a => a.StartsWith("--user-data-dir=", StringComparison.Ordinal))?["--user-data-dir=".Length..]);

        public OwnedEdgeLaunchEvidence? ReadLaunchEvidence(int processId) { lock (ProcessesRead) ProcessesRead.Add(processId); return Readable ? Evidence : null; }

        public bool? ConnectionBelongsTo(IPEndPoint client, int proxyPort, int ownedProcessId, DateTimeOffset ownedStartedAt)
        {
            lock (ProcessesAskedAbout) ProcessesAskedAbout.Add(ownedProcessId);
            return Belongs(client);
        }
    }

    private static LocalHttpsProxyScopeRequest Scope(string profile = "dev", string fingerprint = null!, string environment = "Development", string target = Target, string? tenant = null) =>
        new(profile, fingerprint ?? Fp, environment, target, [ApiHost], tenant);

    private static string Jwt(DateTimeOffset expires, Guid? tenant = null) =>
        BearerTokenInspector.BuildUnsignedJwt(new { exp = expires.ToUnixTimeSeconds(), iss = $"https://login.microsoftonline.com/{tenant ?? Guid.NewGuid()}/v2.0", tid = (tenant ?? Guid.NewGuid()).ToString(), aud = "api://dev" });

    private async Task<int> StartAsync(LocalHttpsProxyScopeRequest scope)
    {
        var status = await _service.StartAsync(scope);
        Assert.NotNull(status.SessionId);
        Assert.True(status.Port > 0);
        _sessionId = status.SessionId!;
        return status.Port;
    }

    private string _sessionId = "";
    private LocalHttpsProxySessionRequest Session(string profile = "dev", string fingerprint = null!) => new(_sessionId, profile, fingerprint ?? Fp);

    private async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(25);
        Assert.True(condition(), "Condition not reached in time.");
    }

    // ── gates ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Production")]
    [InlineData("Custom")]
    public async Task ProductionAndCustomEnvironmentsAreRejected(string environment)
    {
        var compatibility = await _service.CheckCompatibilityAsync(Scope(environment: environment));
        Assert.False(compatibility.EnvironmentAllowed);
        Assert.False(compatibility.CanStart);
        Assert.Contains("Production", compatibility.FailureReason);
        var start = await _service.StartAsync(Scope(environment: environment));
        Assert.Equal(LocalHttpsProxyState.Failed, start.State);
        Assert.Null(start.SessionId);
        Assert.Equal(0, start.Port);
    }

    [Fact]
    public async Task RemoteDeploymentIsRejected()
    {
        using var remote = Create(new AuthenticatedReviewOptions { Enabled = false, Runtime = "Unsupported" });
        var status = await remote.StartAsync(Scope());
        Assert.False(status.LocalIntegrationAvailable);
        Assert.Equal(LocalHttpsProxyState.Failed, status.State);
        Assert.Null(status.SessionId);
        Assert.Equal(LocalHttpsProxyEnvironmentPolicy.RemoteDeploymentReason, status.FailureReason);
        await Assert.ThrowsAsync<InvalidOperationException>(() => remote.InstallCertificateAsync(new(true)));
    }

    [Fact]
    public async Task IdentityAndConfirmationAreRequired()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.StartAsync(Scope(fingerprint: "short")));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.StartAsync(Scope(profile: "")));
        await Assert.ThrowsAsync<ArgumentException>(() => _service.InstallCertificateAsync(new(false)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.StatusAsync(new("nope", "dev", Fp)));
    }

    [Fact]
    public async Task StartWithNonInterceptableApprovedHostFailsClosed()
    {
        var status = await _service.StartAsync(new("dev", Fp, "Development", Target, ["login.microsoftonline.com"]));
        Assert.Equal(LocalHttpsProxyState.Failed, status.State);
        Assert.Null(status.SessionId);
        Assert.Contains("cannot be intercepted", status.FailureReason);
    }

    // ── binding ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task ProxyBindsLoopbackOnly()
    {
        var port = await StartAsync(Scope());
        var status = await _service.StatusAsync(Session());
        Assert.StartsWith("127.0.0.1:", status.Endpoint);
        using (var loopback = new TcpClient()) await loopback.ConnectAsync(IPAddress.Loopback, port);
        using (var v6 = new TcpClient(AddressFamily.InterNetworkV6))
            await Assert.ThrowsAsync<SocketException>(() => v6.ConnectAsync(IPAddress.IPv6Loopback, port));
        var lan = (await Dns.GetHostAddressesAsync(Dns.GetHostName())).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan is not null)
        {
            using var external = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Assert.ThrowsAnyAsync<Exception>(async () => await external.ConnectAsync(lan, port, cts.Token));
        }
    }

    // ── traffic ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task UnrelatedHostIsTunnelledWithoutInterception()
    {
        var port = await StartAsync(Scope());
        using var client = await ProxyClient.ConnectAsync(port, $"{OtherHost}:443");
        var payload = Encoding.ASCII.GetBytes("opaque-bytes-not-tls");
        await client.Stream.WriteAsync(payload);
        var echoed = await client.ReadExactAsync(payload.Length);
        Assert.Equal(payload, echoed);
        Assert.Contains(payload, _upstream.PlainPayloads);
        var status = await _service.StatusAsync(Session());
        Assert.Equal(1, status.PassThroughConnections);
        Assert.Equal(0, status.InterceptedRequests);
        Assert.False(status.AuthenticatedCredentialAvailable);
        Assert.Equal(LocalHttpsProxyState.WaitingForCertificateTrust, status.State);
    }

    /// <summary>2026-12-13 (TEST-REPORT open observation): the top banner said «Attended» for any proxy session with a sign-in, while a run
    /// reads the sign-in bound to its environment's context fingerprint and is held «no sign-in» otherwise. The server's binding answer uses
    /// the same lookup: Bound only for the session's own environment and configuration; another environment or a changed configuration says so.</summary>
    [Fact]
    public async Task The_binding_is_Bound_only_for_the_sessions_own_environment_and_configuration()
    {
        (await _service.BindingAsync(new("dev", Fp))).State.Should().Be(LocalHttpsProxyBindingState.NoSession);
        _authority.Install();
        var port = await StartAsync(Scope());
        (await _service.BindingAsync(new("dev", Fp))).State.Should().Be(LocalHttpsProxyBindingState.NotSignedIn);

        var response = await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/me HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", response);
        await WaitForAsync(() => _store.IsAuthenticatedApiContextAvailable("dev", Fp));
        (await _service.GetRuntimeAsync()).AuthenticatedCredentialAvailable.Should().BeTrue("the runtime status alone is what the banner used to read");

        var bound = await _service.BindingAsync(new("dev", Fp));
        (bound.State, bound.ObservedHost).Should().Be((LocalHttpsProxyBindingState.Bound, ApiHost));
        var changed = await _service.BindingAsync(new("dev", Fp2));
        changed.State.Should().Be(LocalHttpsProxyBindingState.ConfigurationChanged, "a changed Target Environment cannot use the session's sign-in");
        changed.Message.Should().Contain("held: no sign-in").And.Contain("sign in again");
        var other = await _service.BindingAsync(new("qa", Fp));
        (other.State, other.SessionProfileId).Should().Be((LocalHttpsProxyBindingState.OtherEnvironment, "dev"));
        other.Message.Should().Contain("another Target Environment (dev)");

        _now = _now.AddHours(2);
        (await _service.BindingAsync(new("dev", Fp))).State.Should().Be(LocalHttpsProxyBindingState.Expired, "an expired sign-in is never Bound");
    }

    /// <summary>2026-12-13 (user: «When the session expires, the user only comes to know in System Settings»): the header reads the binding every
    /// 20 s. While Bound it carries the sign-in's expiry (the token's own «exp», never the token) so the header can warn ahead; the moment the
    /// token's exp has passed the same session answers Expired — not NotSignedIn, not Bound — with no other event needed.</summary>
    [Fact]
    public async Task The_binding_reports_the_tokens_expiry_while_bound_and_Expired_once_exp_has_passed()
    {
        _authority.Install();
        var port = await StartAsync(Scope());
        var exp = DateTimeOffset.FromUnixTimeSeconds(_now.AddMinutes(10).ToUnixTimeSeconds());
        var response = await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/me HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(exp)}\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", response);
        await WaitForAsync(() => _store.IsAuthenticatedApiContextAvailable("dev", Fp));

        var bound = await _service.BindingAsync(new("dev", Fp));
        (bound.State, bound.ExpiresAt).Should().Be((LocalHttpsProxyBindingState.Bound, exp), "the binding says when the sign-in expires: the token's own exp");

        _now = exp.AddSeconds(-1);
        (await _service.BindingAsync(new("dev", Fp))).State.Should().Be(LocalHttpsProxyBindingState.Bound, "one second before exp the sign-in is still used");

        _now = exp.AddSeconds(1);
        var expired = await _service.BindingAsync(new("dev", Fp));
        (expired.State, expired.ExpiresAt, expired.SessionProfileId).Should().Be((LocalHttpsProxyBindingState.Expired, (DateTimeOffset?)exp, "dev"),
            "2026-12-13: Expired names WHEN it expired (a time, never the token), so the header tells each expiry once per browser session");
        expired.Message.Should().Contain("expired").And.Contain("sign in again");
        _store.IsAuthenticatedApiContextAvailable("dev", Fp).Should().BeFalse("runs get no sign-in either: the banner and the run agree");
        (await _service.BindingAsync(new("dev", Fp))).State.Should().Be(LocalHttpsProxyBindingState.Expired, "a later poll still says Expired (the wiped sign-in does not turn into «not signed in»)");
    }

    [Fact]
    public async Task BearerOnSuccessfulApprovedRequestEstablishesMemoryOnlyContextAndNothingLeaks()
    {
        _authority.Install();
        var port = await StartAsync(Scope());
        var token = Jwt(_now.AddHours(1));
        var response = await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/me HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {token}\r\nCookie: session=abc\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", response);
        Assert.Contains("{\"ok\":true}", response);
        Assert.Contains("Bearer " + token, _upstream.AuthorizationHeaders.Select(h => h ?? ""));

        await WaitForAsync(() => _store.IsAuthenticatedApiContextAvailable("dev", Fp));
        var status = await _service.StatusAsync(Session());
        Assert.Equal(LocalHttpsProxyState.Ready, status.State);
        Assert.True(status.AuthenticatedCredentialAvailable);
        Assert.True(status.RestAvailable);
        Assert.True(status.GraphQlQueryAvailable);
        Assert.False(status.BrowserDomAvailable);
        Assert.Equal(ApiHost, status.CredentialObservedHost);
        Assert.Equal("JWT", status.CredentialFormat);
        Assert.NotNull(status.CredentialExpiresAt);
        Assert.Equal(1, status.InterceptedRequests);
        Assert.Equal(1, status.AuthenticatedRequestsObserved);

        var json = JsonSerializer.Serialize(status);
        Assert.DoesNotContain(token, json);
        Assert.DoesNotContain("eyJ", json);
        Assert.DoesNotContain("session=abc", json);
        Assert.DoesNotContain("Cookie", json);
        foreach (var message in _log.Messages)
        {
            Assert.DoesNotContain(token, message);
            Assert.DoesNotContain("eyJ", message);
            // Random ids in a log line (GUIDs, hex) can spell "abc": masked, so the secret is still never allowed anywhere else in the line.
            Assert.DoesNotContain("abc", System.Text.RegularExpressions.Regex.Replace(message, "[0-9a-fA-F]{8}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{4}-?[0-9a-fA-F]{12}", "<id>"));
        }
        Assert.Contains(_log.Messages, m => m.Contains("Authenticated API context established"));
        var statusProperties = typeof(LocalHttpsProxyStatus).GetProperties().Select(p => p.Name);
        Assert.DoesNotContain(statusProperties, p => p.Contains("Token", StringComparison.OrdinalIgnoreCase) || p.Contains("Bearer", StringComparison.OrdinalIgnoreCase) || p.Contains("Cookie", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ACredentialObservedByTheProxyAuthenticatesEveryCallOfARunAndTheTargetReceivedExactlyWhatTheEvidenceRecords()
    {
        // Joins what the other tests cover separately (proxy → store here, store → run in ExecutionAuthenticationLifecycleTests): the credential a
        // run sends is the one the real proxy observed on a successful approved request, never one a test placed in the store. The target's own
        // record of what arrived is the oracle (execution-lifecycle acceptance LC-21, LC-23, LC-24, LC-29, reconciled there with a browser sign-in).
        _authority.Install();
        var port = await StartAsync(Scope());
        var token = Jwt(_now.AddHours(1));
        Assert.StartsWith("HTTP/1.1 200", await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/me HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {token}\r\n\r\n"));
        await WaitForAsync(() => _store.IsAuthenticatedApiContextAvailable("dev", Fp));
        var signInRequests = _upstream.AuthorizationHeaders.Count;

        await using var runner = Runner();
        var detail = await RunToEndAsync(runner, AttendedRun(12));

        Assert.Equal(ExecutionState.Passed, detail.Run.State);
        var received = _upstream.AuthorizationHeaders.Skip(signInRequests).ToList();
        Assert.Equal(12, received.Count);
        Assert.All(received, header => Assert.Equal("Bearer " + token, header));
        Assert.Equal(received.Count, detail.Run.WireTransmissions);
        Assert.Equal(["attended-session:dev#g1"], detail.Run.AuthenticationSessions);
        Assert.All(detail.Calls, call => Assert.Equal(CallAuthenticationOutcome.Authenticated, call.Authentication));
        var evidence = JsonSerializer.Serialize(detail, ExecutionEvidenceStore.Json);
        Assert.DoesNotContain(token, evidence);
        Assert.DoesNotContain("eyJ", evidence);

        // Ending the proxy session wipes the observed credential: the next run is refused before anything is sent.
        await _service.StopAsync(Session());
        var refused = await runner.GetRequiredService<ExecutionRunService>().StartAsync(AttendedRun(3), "test", default);
        Assert.Equal(ExecutionState.Blocked, refused.State);
        Assert.Equal(signInRequests + 12, _upstream.AuthorizationHeaders.Count);
    }

    /// <summary>The production run service and capture pipeline over the same store; its connections go to the fake TLS origin of this fixture.</summary>
    private ServiceProvider Runner()
    {
        var services = new ServiceCollection();
        var db = $"proxy-run-{Guid.NewGuid():N}";
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(db));
        services.AddLogging();
        services.AddScoped<ExecutionEvidenceStore>();
        services.AddTransient<EvidenceCaptureHandler>();
        services.AddHttpClient(ExecutionRunService.ClientName).ConfigurePrimaryHttpMessageHandler(() =>
        {
            var handler = ExecutionRunService.CreatePrimaryHandler();
            handler.UseProxy = false;
            handler.ConnectCallback = async (_, ct) =>
            {
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, _upstream.TlsPort, ct);
                return tcp.GetStream();
            };
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate?.Subject == $"CN={ApiHost}";
            return handler;
        }).AddHttpMessageHandler<EvidenceCaptureHandler>();
        services.AddSingleton<IApiEnvironmentSafetyPolicy>(ApiEnvironmentSafetyPolicy.Default);
        services.AddSingleton(_store);
        services.AddSingleton(sp => new ExecutionCredentialResolver(_store, null, sp.GetRequiredService<IHttpClientFactory>()));
        services.AddSingleton<BirkNext.Api.Services.SignIn.RuntimeSignInEngine>();
        services.AddSingleton<ExecutionRunService>();
        return services.BuildServiceProvider();
    }

    private ExecutionRunRequest AttendedRun(int calls) => new()
    {
        Name = "Proxy-observed attended session", EnvironmentId = "dev", ProfileId = "dev", ContextFingerprint = Fp, TargetUrl = $"https://{ApiHost}/",
        EnvironmentType = "Development", Authentication = ExecutionAuthenticationKind.AttendedSession,
        Calls = [.. Enumerable.Range(1, calls).Select(i => new ExecutionCallDefinition
        {
            Name = $"call {i}", Method = "GET", Path = $"/api/children/{i}", Assertions = [new("status", AssertionKind.StatusCode, AssertionOperator.Equals, null, "200")],
        })],
    };

    private static async Task<ExecutionRunDetail> RunToEndAsync(ServiceProvider runner, ExecutionRunRequest request)
    {
        var start = await runner.GetRequiredService<ExecutionRunService>().StartAsync(request, "test", default);
        Assert.True(start.RunId.HasValue, string.Join(" ", start.Blockers));
        for (var i = 0; i < 600 && ExecutionRunService.IsRunning(start.RunId!.Value); i++) await Task.Delay(50);
        using var scope = runner.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<ExecutionEvidenceStore>().GetAsync(start.RunId!.Value, new(Take: 200), default))!;
    }

    [Fact]
    public async Task WhenTheUpstreamClosesAnIdleKeepAliveConnectionTheBrowserSideIsClosedTooInsteadOfHanging()
    {
        // Regression (found by the execution-lifecycle browser acceptance): the target closed an idle keep-alive connection, the proxy kept
        // the browser's side open, and the browser's next request on it was written to a dead upstream and never answered (the app hung).
        _upstream.KeepAliveThenClose = true;
        var port = await StartAsync(Scope());
        using var client = await ProxyClient.ConnectAsync(port, $"{ApiHost}:443");
        await using var ssl = new SslStream(client.Stream, false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = ApiHost, ApplicationProtocols = [SslApplicationProtocol.Http11] });
        await ssl.WriteAsync(Encoding.ASCII.GetBytes($"GET /api/first HTTP/1.1\r\nHost: {ApiHost}\r\n\r\n"));
        await ssl.FlushAsync();
        var buffer = new byte[4096];
        var first = "";
        while (!first.EndsWith("{\"ok\":true}", StringComparison.Ordinal)) first += Encoding.ASCII.GetString(buffer, 0, await ssl.ReadAsync(buffer));
        Assert.StartsWith("HTTP/1.1 200", first);
        await Task.Delay(600);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        int read;
        try
        {
            await ssl.WriteAsync(Encoding.ASCII.GetBytes($"GET /api/second HTTP/1.1\r\nHost: {ApiHost}\r\n\r\n"), deadline.Token);
            await ssl.FlushAsync(deadline.Token);
            read = await ssl.ReadAsync(buffer, deadline.Token);
        }
        catch (IOException) { read = 0; }
        Assert.False(deadline.IsCancellationRequested, "the browser's connection must be closed, not left waiting for an answer that never comes");
        Assert.Equal(0, read);
    }

    [Fact]
    public async Task BearerOnDeniedRequestIsNotPromoted()
    {
        _upstream.NextStatus = 401;
        var port = await StartAsync(Scope());
        var response = await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/me HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 401", response);
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.AuthenticatedRequestsObserved == 1);
        var status = await _service.StatusAsync(Session());
        Assert.False(status.AuthenticatedCredentialAvailable);
        Assert.Equal(LocalHttpsProxyState.AuthenticatedTrafficDetected, status.State);
        Assert.Contains("HTTP 401", status.Evidence);
    }

    [Fact]
    public async Task ExpiredTokenAndForeignTenantAreNotPromoted()
    {
        var expectedTenant = Guid.NewGuid();
        var port = await StartAsync(Scope(tenant: expectedTenant.ToString()));
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/a HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddMinutes(-5), expectedTenant)}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.AuthenticatedRequestsObserved == 1);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        Assert.Contains("already expired", (await _service.StatusAsync(Session())).Evidence);

        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/b HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1), Guid.NewGuid())}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.AuthenticatedRequestsObserved == 2);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        Assert.Contains("different tenant", (await _service.StatusAsync(Session())).Evidence);

        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/c HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1), expectedTenant)}\r\n\r\n");
        await WaitForAsync(() => _store.IsAuthenticatedApiContextAvailable("dev", Fp));
    }

    [Fact]
    public async Task RequestsWithoutBearerAreRelayedButEstablishNothing()
    {
        var port = await StartAsync(Scope());
        var response = await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /public HTTP/1.1\r\nHost: {ApiHost}\r\n\r\n");
        Assert.StartsWith("HTTP/1.1 200", response);
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.InterceptedRequests == 1);
        var status = await _service.StatusAsync(Session());
        Assert.False(status.AuthenticatedCredentialAvailable);
        Assert.Equal(0, status.AuthenticatedRequestsObserved);
        Assert.Equal(LocalHttpsProxyState.WaitingForAuthenticatedTraffic, status.State);
    }

    // ── authenticated endpoint discovery from observed traffic ────────────────

    [Fact]
    public async Task AuthenticatedJsonGetIsDiscoveredAsAVerifiedRestEndpointFromTheRealPath()
    {
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/v2/children?page=1 HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.AuthenticatedRestObserved);
        var status = await _service.StatusAsync(Session());
        var rest = status.VerifiedRestEndpoint!;
        Assert.Equal(ObservedEndpointType.Rest, rest.EndpointType);
        Assert.Equal($"https://{ApiHost}/api/v2/children", rest.Display);   // real path, query stripped; never assumed /health
        Assert.Equal("GET", rest.Method);
        Assert.False(status.AuthenticatedGraphQlQueryObserved);
        // No credential value in the observed endpoints projection ("BearerObserved" is a safe boolean flag, not a token).
        var json = JsonSerializer.Serialize(status.ObservedEndpoints);
        Assert.DoesNotContain("eyJ", json);
        Assert.DoesNotContain("Bearer ", json);
    }

    [Fact]
    public async Task GraphQlQueryPostIsDiscoveredFromTheBodyAndRelayedVerbatim()
    {
        var port = await StartAsync(Scope());
        var gqlBody = "{\"query\":\"query Me { me { id } }\",\"operationName\":\"Me\"}";
        var request = $"POST /internal/gql HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\nContent-Type: application/json\r\nContent-Length: {gqlBody.Length}\r\n\r\n{gqlBody}";
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, request);
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.AuthenticatedGraphQlQueryObserved);
        var status = await _service.StatusAsync(Session());
        var gql = status.VerifiedGraphQlQueryEndpoint!;
        Assert.Equal(ObservedEndpointType.GraphQl, gql.EndpointType);
        Assert.Equal(GraphQlOperationType.Query, gql.OperationType);
        Assert.Equal("Me", gql.OperationName);
        Assert.Equal($"https://{ApiHost}/internal/gql", gql.Display);   // learned path, not assumed /graphql
        // The request body was relayed to the origin byte-for-byte (capture never alters the stream).
        Assert.Contains(gqlBody, _upstream.RequestBodies);
    }

    [Fact]
    public async Task GraphQlMutationIsRecordedButNeverVerifiesTheQueryCapability()
    {
        var port = await StartAsync(Scope());
        var body = "{\"query\":\"mutation Add { add(name:\\\"x\\\"){ id } }\"}";
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"POST /internal/gql HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.ObservedEndpoints.Any(e => e.EndpointType == ObservedEndpointType.GraphQl));
        var status = await _service.StatusAsync(Session());
        Assert.Contains(status.ObservedEndpoints, e => e.EndpointType == ObservedEndpointType.GraphQl && e.OperationType == GraphQlOperationType.Mutation);
        Assert.False(status.AuthenticatedGraphQlQueryObserved);
    }

    [Fact]
    public async Task AuthenticatedHtmlDocumentIsNotDiscoveredAsAVerifiedRestEndpoint()
    {
        _upstream.NextContentType = "text/html; charset=utf-8";
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /app/shell HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.ObservedEndpoints.Count > 0);
        var status = await _service.StatusAsync(Session());
        Assert.False(status.AuthenticatedRestObserved);   // the SPA document is never a REST proof
        Assert.Contains(status.ObservedEndpoints, e => e.Path == "/app/shell" && e.Confidence == ObservedEndpointConfidence.Rejected);
    }

    [Fact]
    public async Task ExplicitProbeMarkerSurvivesProxyCaptureAndCannotPromoteAnApiEndpoint()
    {
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost,
            $"GET /api/children HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\nReferer: https://{ApiHost}/admin/operations\r\nX-BirkNext-Request-Provenance: DiscoveryProbe\r\n\r\n");
        var status = await _service.StatusAsync(Session());
        for (var i = 0; i < 100 && status.ObservedNetworkEndpoints.Count == 0; i++)
        {
            await Task.Delay(10);
            status = await _service.StatusAsync(Session());
        }
        var endpoint = Assert.Single(status.ObservedNetworkEndpoints);
        Assert.Equal(RequestProvenance.DiscoveryProbe, endpoint.Provenance);
        Assert.Equal(EndpointDiscoverySource.AuthenticatedProxyTraffic, endpoint.Source);
        Assert.False(NetworkEvidencePolicy.IsApiCandidate(endpoint));
        Assert.Empty(status.ObservedEndpoints);
    }

    [Fact]
    public async Task ObservedTrafficIsCorrelatedToItsPageByRefererEndToEnd()
    {
        var port = await StartAsync(Scope());
        // An XHR carrying a Referer of the page that made it is correlated to that page.
        await ProxyClient.InterceptedRequestAsync(port, ApiHost,
            $"GET /api/children HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\nReferer: https://{ApiHost}/barn/123\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.ObservedNetworkEndpoints.Any(e => e.Category == ObservedTrafficCategory.Rest));
        var status = await _service.StatusAsync(Session());
        var rest = status.ObservedNetworkEndpoints.Single(e => e.Category == ObservedTrafficCategory.Rest && e.Path == "/api/children");
        Assert.Equal($"https://{ApiHost}", rest.PageOrigin);
        Assert.Equal("/barn/123", rest.PagePath);
        Assert.Equal(RequestProvenance.BrowserObservedTraffic, rest.Provenance);
        // No credential value in the network projection ("AuthObserved" is a safe boolean).
        var json = JsonSerializer.Serialize(status.ObservedNetworkEndpoints);
        Assert.DoesNotContain("eyJ", json);
        Assert.DoesNotContain("Bearer ", json);
    }

    [Fact]
    public async Task RequestWithoutARefererIsRecordedButNotCorrelatedToAPage()
    {
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/config HTTP/1.1\r\nHost: {ApiHost}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.ObservedNetworkEndpoints.Count > 0);
        var status = await _service.StatusAsync(Session());
        Assert.Contains(status.ObservedNetworkEndpoints, e => e.Path == "/api/config" && e.PageOrigin is null && e.PagePath is null);
    }

    [Fact]
    public async Task StoppingClearsDiscoveredEndpoints()
    {
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/children HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.AuthenticatedRestObserved);
        var stopped = await _service.StopAsync(Session());
        Assert.Empty(stopped.ObservedEndpoints);
        Assert.Empty(stopped.ObservedNetworkEndpoints);
    }

    // ── call inspector ───────────────────────────────────────────────────────

    private ObservedCallQuery CallQuery(string method, string path) => new(_sessionId, "dev", Fp, ApiHost, 443, method, path);

    private async Task<ObservedCall> WaitForCallAsync(string method, string path)
    {
        await WaitForAsync(() => _service.ObservedCallsAsync(CallQuery(method, path)).Result.Count > 0);
        return (await _service.ObservedCallsAsync(CallQuery(method, path)))[0];
    }

    [Fact]
    public async Task ACapturedCallShowsItsStructure_MasksTheCredential_AndTheRelayIsUnchanged()
    {
        var port = await StartAsync(Scope());
        await _service.SetObservedCallValuesAsync(new ObservedCallValuesRequest(_sessionId, "dev", Fp, false));   // structure only (On is the default since 2026-12-10)
        var token = BearerTokenInspector.BuildUnsignedJwt(new { exp = _now.AddHours(1).ToUnixTimeSeconds(), iss = "https://login.microsoftonline.com/t/v2.0", sub = "tester-1", roles = new[] { "Saksbehandler" }, scp = "access_as_user", groups = new[] { "g1", "g2" } });
        var response = await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/children?search=25- HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {token}\r\n\r\n");
        Assert.EndsWith("{\"ok\":true}", response);   // the browser got exactly what the server sent

        var call = await WaitForCallAsync("GET", "/api/children");
        Assert.Equal(200, call.StatusCode);
        Assert.Equal("OK", call.ReasonPhrase);
        Assert.False(call.ValuesShown);
        Assert.Contains("\"ok\": ‹true/false›", call.ResponseBody!.Text);
        Assert.Contains(call.QueryParameters, q => q.Name == "search" && q.Value == ObservedCallBuilder.HiddenValue);
        Assert.Equal(11, call.Sizes.ResponseBodyWireBytes);
        Assert.True(call.Timing.TotalMs >= 0);
        Assert.NotNull(call.SignedInAs);
        Assert.Equal(["Saksbehandler"], call.SignedInRoles);
        Assert.Equal(["access_as_user"], call.SignedInScopes);
        Assert.Equal(2, call.SignedInGroupCount);
        var json = JsonSerializer.Serialize(call);
        Assert.DoesNotContain(token, json);
        Assert.DoesNotContain("tester-1", json);
        Assert.DoesNotContain("\"g1\"", json);
        Assert.DoesNotContain("25-", json);
    }

    [Fact]
    public async Task RealValuesAreKeptOnlyWhileSwitchedOn_AndSwitchingOffWipesThem()
    {
        var port = await StartAsync(Scope());
        var state = await _service.SetObservedCallValuesAsync(new ObservedCallValuesRequest(_sessionId, "dev", Fp, true));
        Assert.True(state.ShowValues);
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/children?search=25- HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        var call = await WaitForCallAsync("GET", "/api/children");
        Assert.True(call.ValuesShown);
        Assert.Contains("\"ok\": true", call.ResponseBody!.Text);
        Assert.Contains(call.QueryParameters, q => q.Name == "search" && q.Value == "25-");

        await _service.SetObservedCallValuesAsync(new ObservedCallValuesRequest(_sessionId, "dev", Fp, false));
        var after = (await _service.ObservedCallsAsync(CallQuery("GET", "/api/children")))[0];
        Assert.False(after.ValuesShown);
        Assert.DoesNotContain("25-", JsonSerializer.Serialize(after));
    }

    // 2026-12-07 (user: «real values are never shown»): a restarted proxy kept values off until the Endpoint Discovery tab pushed the
    // switch again, so calls made before opening the tab were structure only while the switch read On.
    // 2026-12-10 (user: «Real values should be ON»): a first session is on; a tester's Off for the environment is kept for its next session.
    [Fact]
    public async Task Real_values_are_on_by_default_and_a_testers_off_is_kept_for_the_next_session()
    {
        await StartAsync(Scope());
        Assert.True((await _service.StatusAsync(Session())).ShowValues);
        await _service.SetObservedCallValuesAsync(new ObservedCallValuesRequest(_sessionId, "dev", Fp, false));
        await _service.StopAsync(Session());

        await StartAsync(Scope());
        Assert.False((await _service.StatusAsync(Session())).ShowValues);
    }

    [Fact]
    public async Task A_new_proxy_session_starts_with_the_environments_Show_real_values_choice_and_the_status_reports_it()
    {
        await StartAsync(Scope());
        await _service.SetObservedCallValuesAsync(new ObservedCallValuesRequest(_sessionId, "dev", Fp, true));
        Assert.True((await _service.StatusAsync(Session())).ShowValues);
        await _service.StopAsync(Session());

        var port = await StartAsync(Scope());
        Assert.True((await _service.StatusAsync(Session())).ShowValues);
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/children?search=25- HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        Assert.True((await WaitForCallAsync("GET", "/api/children")).ValuesShown);
    }

    [Fact]
    public async Task CapturedCallsEndWithTheSession_AndAreNeverPartOfThePolledStatus()
    {
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/children HTTP/1.1\r\nHost: {ApiHost}\r\n\r\n");
        await WaitForCallAsync("GET", "/api/children");
        Assert.True(_service.ObservedCallsForProfile("dev", Fp).Calls.Count > 0);
        Assert.Null(_service.ObservedCallsForProfile("dev", Fp2).Calls.FirstOrDefault());   // another context sees nothing
        Assert.DoesNotContain("ResponseBody", JsonSerializer.Serialize(await _service.StatusAsync(Session())));

        await _service.StopAsync(Session());
        Assert.False(_service.ObservedCallsForProfile("dev", Fp).SessionActive);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.ObservedCallsAsync(CallQuery("GET", "/api/children")));
    }

    [Fact]
    public async Task AGraphQlCallIsInspectedFromTheRelayedBody()
    {
        var port = await StartAsync(Scope());
        await _service.SetObservedCallValuesAsync(new ObservedCallValuesRequest(_sessionId, "dev", Fp, false));   // structure only (On is the default since 2026-12-10)
        var body = "{\"query\":\"query Sok($t: String!) { sok(tekst: $t) { id } }\",\"variables\":{\"t\":\"25-\"},\"operationName\":\"Sok\"}";
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"POST /internal/gql HTTP/1.1\r\nHost: {ApiHost}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}");
        await WaitForAsync(() => _service.ObservedCallsAsync(CallQuery("POST", "/internal/gql") with { OperationName = "Sok" }).Result.Count > 0);
        var call = (await _service.ObservedCallsAsync(CallQuery("POST", "/internal/gql") with { OperationName = "Sok" }))[0];
        Assert.Equal(GraphQlOperationType.Query, call.GraphQlOperationType);
        Assert.Contains("\"t\": ‹text›", call.GraphQlVariables!.Text);
        Assert.Equal(body.Length, call.Sizes.RequestBodyBytes);
        Assert.Contains(body, _upstream.RequestBodies);   // relayed verbatim
    }

    private sealed class RecordingRecorder : IEndpointObservationRecorder
    {
        public List<(string Environment, string TargetUrl, string RunId, IReadOnlyList<ObservedNetworkEndpoint> Observed)> Runs { get; } = [];
        public Task RecordAsync(string environmentId, string targetUrl, string runId, DateTimeOffset startedAt, IReadOnlyList<ObservedNetworkEndpoint> observed)
        { Runs.Add((environmentId, targetUrl, runId, observed)); return Task.CompletedTask; }
    }

    [Fact]
    public async Task StoppingACapture_RecordsItAsAnEndpointDiscoveryRun_BeforeItsInMemoryEvidenceIsCleared()
    {
        var recorder = new RecordingRecorder();
        _service.Dispose();
        _service = new LocalHttpsProxyService(Options.Create(new LocalHttpsProxyOptions { Port = 0, CredentialLifetimeMinutes = 30 }),
            Options.Create(new AuthenticatedReviewOptions { Enabled = true, Runtime = "LocalWorkstation" }), _authority, _store,
            new TestConnector(_upstream), _edge.Object, _ownedLauncher.Object, _log, () => _now, _inspector, recorder: recorder);
        var port = await StartAsync(Scope());
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/children HTTP/1.1\r\nHost: {ApiHost}\r\n\r\n");
        await WaitForAsync(() => _service.StatusAsync(Session()).Result.ObservedNetworkEndpoints.Count > 0);
        var stopped = await _service.StopAsync(Session());

        Assert.Empty(stopped.ObservedNetworkEndpoints);
        var run = Assert.Single(recorder.Runs);
        Assert.Equal("dev", run.Environment);
        Assert.Equal(stopped.RuntimeId, run.RunId);
        Assert.Contains(run.Observed, e => e.Path == "/api/children");
    }

    // ── wipe rules ───────────────────────────────────────────────────────────

    private async Task<int> StartWithCredentialAsync(LocalHttpsProxyScopeRequest? scope = null)
    {
        var effective = scope ?? Scope();
        var port = await StartAsync(effective);
        await ProxyClient.InterceptedRequestAsync(port, ApiHost, $"GET /api/me HTTP/1.1\r\nHost: {ApiHost}\r\nAuthorization: Bearer {Jwt(_now.AddHours(1))}\r\n\r\n");
        await WaitForAsync(() => _store.IsAuthenticatedApiContextAvailable(effective.ProfileId, effective.ContextFingerprint));
        return port;
    }

    [Fact]
    public async Task StatusForProfileReflectsCredentialAndIsScopedToTheProfileForReviews()
    {
        await StartWithCredentialAsync();
        var query = (ILocalHttpsProxyStatusQuery)_service;
        var status = query.StatusForProfile("dev", Fp);
        Assert.NotNull(status);
        Assert.True(status!.AuthenticatedCredentialAvailable);
        Assert.Equal(ApiHost, status.CredentialObservedHost);
        // A different profile or fingerprint sees no context (Dev credential never leaks to QA).
        Assert.Null(query.StatusForProfile("qa", Fp));
        Assert.Null(query.StatusForProfile("dev", new string('B', 64)));
        // After expiry the profile view reports the credential expired, not available.
        _now = _now.AddMinutes(31);
        var expired = query.StatusForProfile("dev", Fp);
        Assert.NotNull(expired);
        Assert.False(expired!.AuthenticatedCredentialAvailable);
        Assert.True(expired.CredentialExpired);
    }

    [Fact]
    public async Task StopWipesTheCredentialImmediatelyAndInvalidatesTheSession()
    {
        var port = await StartWithCredentialAsync();
        var stopped = await _service.StopAsync(Session());
        Assert.Equal(LocalHttpsProxyState.Stopped, stopped.State);
        Assert.False(stopped.AuthenticatedCredentialAvailable);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.StatusAsync(Session()));
        using var probe = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port));
    }

    [Fact]
    public async Task LocalDataReset_StopsTheProjectSession_ForgetsItsIdentity_AndKeepsTheCertificateAndCapability()
    {
        var port = await StartWithCredentialAsync();
        var certificateBefore = (await _service.GetRuntimeAsync()).Certificate;

        Assert.True(await _service.StopForLocalDataResetAsync());

        var after = await _service.GetRuntimeAsync();
        Assert.Null(after.SessionId);
        Assert.Null(after.RuntimeId);
        Assert.Null(after.ProfileId);
        Assert.Null(after.ContextFingerprint);
        Assert.Equal(LocalHttpsProxyState.Stopped, after.State);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        using (var probe = new TcpClient()) await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port));

        // The certificate is installation state: still discoverable, same thumbprint, and a new environment's proxy starts normally.
        var compatible = await _service.CheckCompatibilityAsync(Scope("new-dev", Fp2));
        Assert.Equal(certificateBefore.State, compatible.Certificate.State);
        Assert.Equal(certificateBefore.Thumbprint, compatible.Certificate.Thumbprint);
        Assert.True(compatible.CanStart);
        Assert.True(await StartAsync(Scope("new-dev", Fp2)) > 0);
    }

    [Fact]
    public async Task LocalDataReset_WithoutASession_IsIdempotent()
    {
        Assert.False(await _service.StopForLocalDataResetAsync());
        Assert.False(await _service.StopForLocalDataResetAsync());
        Assert.Equal(LocalHttpsProxyState.Stopped, (await _service.GetRuntimeAsync()).State);
        Assert.True((await _service.CheckCompatibilityAsync(Scope())).CanStart);
    }

    [Fact]
    public async Task AnotherEnvironmentRequiresExplicitStop()
    {
        await StartWithCredentialAsync();
        var qa = await _service.StartAsync(Scope(profile: "qa", environment: "QA"));
        Assert.Equal(_sessionId, qa.SessionId);
        Assert.NotNull(qa.FailureReason);
        Assert.True(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        await _service.StopAsync(Session());
        qa = await _service.StartAsync(Scope(profile: "qa", environment: "QA"));
        Assert.NotNull(qa.SessionId);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        Assert.False(qa.AuthenticatedCredentialAvailable);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _service.StatusAsync(Session()));
    }

    [Fact]
    public async Task TargetConfigurationChangeWipesTheCredential()
    {
        await StartWithCredentialAsync();
        // Same profile, changed target-relevant configuration => new context fingerprint => old credential must not survive.
        await _service.StopAsync(Session());
        var replaced = await _service.StartAsync(Scope(fingerprint: Fp2, target: "https://app2.example.test/"));
        Assert.NotNull(replaced.SessionId);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp2));
        Assert.False(replaced.AuthenticatedCredentialAvailable);
    }

    [Fact]
    public async Task ExpiryInvalidatesTheContextAndAsksForANewAuthenticatedAction()
    {
        await StartWithCredentialAsync();
        _now = _now.AddMinutes(31);
        var status = await _service.StatusAsync(Session());
        Assert.False(status.AuthenticatedCredentialAvailable);
        Assert.True(status.CredentialExpired);
        Assert.Equal(LocalHttpsProxyState.WaitingForAuthenticatedTraffic, status.State);
        Assert.Contains("Expired", status.Evidence);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
    }

    [Fact]
    public async Task SessionLifetimeStopsTheProxyAndWipes()
    {
        await StartWithCredentialAsync();
        _now = _now.AddMinutes(121);
        var status = await _service.StatusAsync(Session());
        Assert.Equal(LocalHttpsProxyState.Stale, status.State);
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
    }

    [Fact]
    public async Task DisposeWipesEverything()
    {
        await StartWithCredentialAsync();
        _service.Dispose();
        Assert.False(_store.IsAuthenticatedApiContextAvailable("dev", Fp));
    }

    [Fact]
    public async Task RefreshDuringStartupSeesCanonicalStartingAndCancellationDoesNotAbandonRuntime()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var authority = new Mock<IProxyCertificateAuthority>();
        authority.Setup(a => a.Status()).Returns(new ProxyCertificateStatus());
        authority.Setup(a => a.EnsureAuthority()).Returns(() =>
        {
            entered.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            return _authority.EnsureAuthority();
        });
        using var service = new LocalHttpsProxyService(Options.Create(new LocalHttpsProxyOptions { Port = 0 }),
            Options.Create(new AuthenticatedReviewOptions { Enabled = true, Runtime = "LocalWorkstation" }),
            authority.Object, _store, new TestConnector(_upstream), _edge.Object, _ownedLauncher.Object);
        using var request = new CancellationTokenSource();
        var start = Task.Run(() => service.StartAsync(Scope(), request.Token));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            var starting = await service.GetRuntimeAsync();
            Assert.Equal(LocalHttpsProxyRuntimePhase.Starting, starting.RuntimeStatus);
            request.Cancel();
            var second = service.StartAsync(Scope());
            release.Set();
            var running = await start;
            Assert.Equal(starting.RuntimeId, running.RuntimeId);
            Assert.Equal(running.RuntimeId, (await second).RuntimeId);
            Assert.True((await service.GetRuntimeAsync()).ProxyListening);
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task RefreshDuringStopSeesStoppingThenStoppedWithoutResurrection()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var process = new Mock<IProxyEdgeProcess>();
        process.SetupGet(p => p.Running).Returns(true);
        process.Setup(p => p.StopAsync()).Returns(release.Task);
        _edge.Setup(e => e.Locate()).Returns(new EdgeInstallation("msedge.exe", null));
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>())).Returns(process.Object);
        await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        var stop = _service.StopAsync(Session());
        try
        {
            Assert.Equal(LocalHttpsProxyRuntimePhase.Stopping, (await _service.GetRuntimeAsync()).RuntimeStatus);
            release.SetResult();
            await stop;
            Assert.Equal(LocalHttpsProxyRuntimePhase.Stopped, (await _service.GetRuntimeAsync()).RuntimeStatus);
            Assert.False((await _service.GetRuntimeAsync()).ProxyListening);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task UnexpectedListenerExitIsFailedAndDoesNotKeepAuthenticationAvailable()
    {
        await StartAsync(Scope());
        // Simulate an OS-level listener failure without calling the runtime's stop command.
        var session = typeof(LocalHttpsProxyService).GetField("_session", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(_service)!;
        var server = (LocalHttpsProxyServer)session.GetType().GetProperty("Server")!.GetValue(session)!;
        var listener = (TcpListener)typeof(LocalHttpsProxyServer).GetField("_listener", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(server)!;
        listener.Stop();
        await WaitForAsync(() => !server.Listening);
        var failed = await _service.GetRuntimeAsync();
        Assert.Equal(LocalHttpsProxyRuntimePhase.Failed, failed.RuntimeStatus);
        Assert.Equal(LocalHttpsProxyState.Failed, failed.State);
        Assert.False(failed.ProxyListening);
        Assert.False(failed.AuthenticatedCredentialAvailable);
    }

    [Fact]
    public async Task RequestCancellationAndConcurrentStartsKeepOneListener()
    {
        using var request = new CancellationTokenSource();
        var initial = await _service.StartAsync(Scope(), request.Token);
        request.Cancel();
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => _service.StartAsync(Scope()))));
        Assert.All(results, s => { Assert.Equal(initial.RuntimeId, s.RuntimeId); Assert.Equal(initial.Port, s.Port); });
        var queried = await _service.GetRuntimeAsync();
        Assert.True(queried.ProxyListening);
        Assert.Equal(initial.RuntimeId, queried.RuntimeId);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, initial.Port);
    }

    [Fact]
    public async Task StopIsIdempotentReleasesPortAndRestartCreatesNewIdentity()
    {
        var port = await StartAsync(Scope());
        var id = _sessionId;
        var stopped = await _service.StopAsync(Session());
        Assert.Equal(stopped, await _service.StopAsync(Session()));
        Assert.True(LocalHttpsProxyServer.IsLoopbackPortFree(port));
        Assert.Equal(LocalHttpsProxyRuntimePhase.Stopped, (await _service.GetRuntimeAsync()).RuntimeStatus);
        var restarted = await _service.StartAsync(Scope());
        Assert.NotEqual(id, restarted.RuntimeId);
        Assert.True(restarted.ProxyListening);
    }

    [Fact]
    public async Task HostShutdownStopsListenerAndFreshBackendStartsStopped()
    {
        var port = await StartAsync(Scope());
        await _service.StopAsync(CancellationToken.None);
        Assert.True(LocalHttpsProxyServer.IsLoopbackPortFree(port));
        Assert.Equal("backend shutdown", (await _service.GetRuntimeAsync()).StopReason);
        using var fresh = Create(new AuthenticatedReviewOptions { Enabled = true, Runtime = "LocalWorkstation" });
        Assert.Equal(LocalHttpsProxyRuntimePhase.Stopped, (await fresh.GetRuntimeAsync()).RuntimeStatus);
        Assert.Null((await fresh.GetRuntimeAsync()).RuntimeId);
    }

    [Fact]
    public async Task HostShutdownAfterTheShutdownBudgetIsSpent_StillStopsTheListenerWithoutThrowing()
    {
        // The host cancels its shutdown token once ShutdownTimeout elapses; services stopped after a slow one receive it already cancelled.
        var port = await StartAsync(Scope());
        await _service.StopAsync(new CancellationToken(canceled: true));
        Assert.True(LocalHttpsProxyServer.IsLoopbackPortFree(port));
        Assert.Equal("backend shutdown", (await _service.GetRuntimeAsync()).StopReason);
    }

    [Fact]
    public async Task HostShutdownPastTheDeadlineWhileAStartHoldsTheGate_ReturnsAndLeavesTheSessionToDispose()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var authority = new Mock<IProxyCertificateAuthority>();
        authority.Setup(a => a.Status()).Returns(new ProxyCertificateStatus());
        authority.Setup(a => a.EnsureAuthority()).Returns(() =>
        {
            entered.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            return _authority.EnsureAuthority();
        });
        var service = new LocalHttpsProxyService(Options.Create(new LocalHttpsProxyOptions { Port = 0 }),
            Options.Create(new AuthenticatedReviewOptions { Enabled = true, Runtime = "LocalWorkstation" }),
            authority.Object, _store, new TestConnector(_upstream), _edge.Object, _ownedLauncher.Object);
        var start = Task.Run(() => service.StartAsync(Scope()));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            await service.StopAsync(new CancellationToken(canceled: true)).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally { release.Set(); }
        var port = (await start).Port;
        Assert.True(port > 0);
        service.Dispose();
        Assert.True(LocalHttpsProxyServer.IsLoopbackPortFree(port));
        Assert.Equal("backend disposed", (await service.GetRuntimeAsync()).StopReason);
    }

    [Fact]
    public async Task DedicatedBrowserIsReusedAndOnlyOwnedHandleIsStopped()
    {
        _edge.Setup(e => e.Locate()).Returns(new EdgeInstallation("msedge.exe", null));
        var process = new Mock<IProxyEdgeProcess>();
        process.SetupGet(p => p.Id).Returns(12345);
        process.SetupGet(p => p.Running).Returns(true);
        process.Setup(p => p.StopAsync()).Returns(Task.CompletedTask);
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>())).Returns(process.Object);
        await StartAsync(Scope());
        var request = new LocalHttpsProxyEdgeLaunchRequest(_sessionId, "dev", Fp);
        var opened = await _service.LaunchEdgeAsync(request);
        await _service.LaunchEdgeAsync(request);
        await _service.StartAsync(Scope());
        var restored = await _service.GetRuntimeAsync();
        Assert.Equal(opened.EdgeProcessId, restored.EdgeProcessId);
        Assert.Equal(opened.RuntimeId, restored.RuntimeId);
        _ownedLauncher.Verify(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()), Times.Once);
        process.Verify(p => p.StopAsync(), Times.Never);
        process.SetupGet(p => p.Running).Returns(false);
        Assert.False((await _service.GetRuntimeAsync()).EdgeRunning);
        Assert.True((await _service.GetRuntimeAsync()).ProxyListening);
        await _service.StopAsync(Session());
        process.Verify(p => p.StopAsync(), Times.Once);
    }

    [Fact]
    public async Task RepeatedStartForTheSameEnvironmentReusesTheSession()
    {
        var port = await StartWithCredentialAsync();
        var again = await _service.StartAsync(Scope());
        Assert.Equal(_sessionId, again.SessionId);
        Assert.Equal(port, again.Port);
        Assert.True(again.AuthenticatedCredentialAvailable);
    }

    // ── Is the dedicated browser provably using THIS proxy? ──────────────────
    //
    // A running msedge.exe proves nothing on its own. What BirkNext can honestly claim is its own launch record: a
    // process it started, still owned by this runtime, recorded as carrying this runtime's port. Everything below pins
    // one way that claim could otherwise be overstated.

    private Mock<IProxyEdgeProcess> OwnedBrowser(int pid = 4242)
    {
        _edge.Setup(e => e.Locate()).Returns(new EdgeInstallation("msedge.exe", null));
        // Like the real OwnedProcess: running until StopAsync completes, which closes (or kills) and awaits exit.
        var running = true;
        var process = new Mock<IProxyEdgeProcess>();
        process.SetupGet(p => p.Id).Returns(pid);
        process.SetupGet(p => p.Running).Returns(() => running);
        process.Setup(p => p.StopAsync()).Callback(() => running = false).Returns(Task.CompletedTask);
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()))
            .Callback<string, IReadOnlyList<string>>((_, a) => _inspector.LaunchedWith(a)).Returns(process.Object);
        return process;
    }

    [Fact]
    public async Task ABrowserThisRuntimeLaunchedOnItsOwnPortIsConfirmed()
    {
        var process = OwnedBrowser();
        var port = await StartAsync(Scope());
        IReadOnlyList<string>? launchedWith = null;
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()))
            .Callback<string, IReadOnlyList<string>>((_, a) => { launchedWith = a; _inspector.LaunchedWith(a); }).Returns(process.Object);

        var status = await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));

        Assert.Equal(DedicatedBrowserVerification.Confirmed, status.EdgeVerification);
        Assert.Equal(DedicatedBrowserProxyArgument.Verified, status.EdgeProxyArgument);
        Assert.Equal($"127.0.0.1:{port}", status.ObservedEdgeProxyEndpoint);
        Assert.True(status.EdgeProfileVerified);
        // Configuration verified is not traffic observed: nothing has connected yet.
        Assert.Equal(DedicatedBrowserProxyTraffic.NotObserved, status.EdgeProxyTraffic);
        Assert.Equal(port, status.ExpectedProxyPort);
        Assert.Equal(port, status.EdgeProxyPort);
        Assert.True(status.ProxyArgumentConfigured);
        Assert.Equal(process.Object.Id, status.EdgeProcessId);
        // The recorded port is the one that actually went on the command line, not one inferred afterwards.
        Assert.Contains($"--proxy-server=127.0.0.1:{port}", launchedWith!);
    }

    [Fact]
    public async Task WithNoBrowserLaunchedNothingIsClaimedAboutOne()
    {
        await StartAsync(Scope());
        var status = await _service.GetRuntimeAsync();
        Assert.Equal(DedicatedBrowserVerification.NotRunning, status.EdgeVerification);
        Assert.False(status.EdgeRunning);
        Assert.Null(status.EdgeProxyPort);
        Assert.False(status.ProxyArgumentConfigured);
    }

    [Fact]
    public async Task ABrowserThatHasExitedIsNoLongerUsingTheProxy()
    {
        var process = OwnedBrowser();
        await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        process.SetupGet(p => p.Running).Returns(false);

        var status = await _service.GetRuntimeAsync();
        Assert.Equal(DedicatedBrowserVerification.NotRunning, status.EdgeVerification);
    }

    [Fact]
    public async Task ABrowserFromAnEarlierRuntimeIsNotInheritedByANewOne()
    {
        var process = OwnedBrowser();
        await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        await _service.StopAsync(Session());

        // A new runtime on a new port. The previous browser belonged to the session that just ended, so the new one
        // reports no browser at all rather than adopting a process it cannot vouch for.
        await StartAsync(Scope());
        var status = await _service.GetRuntimeAsync();
        Assert.Equal(DedicatedBrowserVerification.NotRunning, status.EdgeVerification);
        Assert.Null(status.EdgeProxyPort);
        process.Verify(p => p.StopAsync(), Times.Once);
    }

    [Fact]
    public async Task RestartingTheBrowserClosesOnlyTheOwnedProcessAndUsesTheCurrentPort()
    {
        var first = OwnedBrowser(1111);
        var port = await StartAsync(Scope());
        var request = new LocalHttpsProxyEdgeLaunchRequest(_sessionId, "dev", Fp);
        await _service.LaunchEdgeAsync(request);

        var second = new Mock<IProxyEdgeProcess>();
        second.SetupGet(p => p.Id).Returns(2222);
        second.SetupGet(p => p.Running).Returns(true);
        IReadOnlyList<string>? relaunchedWith = null;
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()))
            .Callback<string, IReadOnlyList<string>>((_, a) => { relaunchedWith = a; _inspector.LaunchedWith(a); }).Returns(second.Object);

        var status = await _service.RestartEdgeAsync(request);

        // Exactly one process was closed: the handle this runtime owned. BirkNext never searches for msedge.exe.
        first.Verify(p => p.StopAsync(), Times.Once);
        Assert.Equal(2222, status.EdgeProcessId);
        Assert.Equal(DedicatedBrowserVerification.Confirmed, status.EdgeVerification);
        Assert.Contains($"--proxy-server=127.0.0.1:{port}", relaunchedWith!);
        Assert.DoesNotContain(relaunchedWith!, a => a.Contains("Microsoft\\Edge\\User Data", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ABrowserThatCouldNotBeStartedIsNeverReportedAsUsingTheProxy()
    {
        _edge.Setup(e => e.Locate()).Returns(new EdgeInstallation("msedge.exe", null));
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>())).Returns((IProxyEdgeProcess?)null);
        await StartAsync(Scope());

        var status = await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        Assert.NotEqual(DedicatedBrowserVerification.Confirmed, status.EdgeVerification);
        Assert.False(status.ProxyArgumentConfigured);
    }

    // ── Runtime evidence: configuration read back from the owned process, traffic attributed to it ────────────────

    // The old false positive: BirkNext's own launch record was reported as "Proxy active". A launch record whose
    // process cannot be read back is configured, not verified.
    [Fact]
    public async Task TheLaunchRecordAloneIsNeverConfirmed()
    {
        OwnedBrowser();
        _inspector.Readable = false;
        await StartAsync(Scope());

        var status = await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));

        Assert.True(status.ProxyArgumentConfigured);
        Assert.Equal(DedicatedBrowserVerification.NotConfirmed, status.EdgeVerification);
        Assert.Equal(DedicatedBrowserProxyArgument.Unknown, status.EdgeProxyArgument);
        Assert.Null(status.ObservedEdgeProxyEndpoint);
        Assert.Null(status.EdgeLaunchVerifiedAt);
        Assert.Contains(_log.Messages, m => m.Contains("DedicatedEdgeProxyArgumentUnverifiable"));
    }

    [Fact]
    public async Task AProcessCarryingADifferentEndpointIsAMismatch()
    {
        var port = await StartAsync(Scope());
        LaunchesProcessCarrying(e => e with { ProxyServer = "127.0.0.1:9999" });

        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        var status = await _service.GetRuntimeAsync();

        Assert.NotEqual(9999, port);
        Assert.Equal(DedicatedBrowserVerification.Mismatch, status.EdgeVerification);
        Assert.Equal(DedicatedBrowserProxyArgument.Mismatch, status.EdgeProxyArgument);
        Assert.Equal("127.0.0.1:9999", status.ObservedEdgeProxyEndpoint);
        Assert.Contains(_log.Messages, m => m.Contains("DedicatedEdgeProxyMismatch"));
    }

    [Fact]
    public async Task AProcessWithoutAProxyArgumentIsMissing()
    {
        await StartAsync(Scope());
        LaunchesProcessCarrying(e => e with { ProxyServer = null });
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        var status = await _service.GetRuntimeAsync();

        Assert.Equal(DedicatedBrowserVerification.Missing, status.EdgeVerification);
        Assert.Equal(DedicatedBrowserProxyArgument.Missing, status.EdgeProxyArgument);
        Assert.Null(status.ObservedEdgeProxyEndpoint);
    }

    [Fact]
    public async Task TheRightEndpointOnTheWrongProfileIsNotConfirmed()
    {
        await StartAsync(Scope());
        LaunchesProcessCarrying(e => e with { UserDataDirectory = @"C:\Users\someone\AppData\Local\Microsoft\Edge\User Data" });

        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        var status = await _service.GetRuntimeAsync();

        Assert.Equal(DedicatedBrowserProxyArgument.Verified, status.EdgeProxyArgument);
        Assert.False(status.EdgeProfileVerified);
        Assert.Equal(DedicatedBrowserVerification.Mismatch, status.EdgeVerification);
    }

    // Only the process BirkNext launched is ever read or asked about.
    [Fact]
    public async Task OnlyTheOwnedProcessIsInspected()
    {
        OwnedBrowser(4242);
        var port = await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        _inspector.Belongs = _ => false;
        await ConnectAsync(port);
        await WaitForAsync(() => _inspector.ProcessesAskedAbout.Count > 0);
        await _service.GetRuntimeAsync();

        Assert.All(_inspector.ProcessesRead, pid => Assert.Equal(4242, pid));
        Assert.All(_inspector.ProcessesAskedAbout, pid => Assert.Equal(4242, pid));
    }

    [Fact]
    public async Task TrafficOwnedByTheDedicatedBrowserIsObserved()
    {
        OwnedBrowser();
        var port = await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        _inspector.Belongs = _ => true;

        await ConnectAsync(port);
        var status = await WaitForStatusAsync(s => s.EdgeProxyTraffic == DedicatedBrowserProxyTraffic.Observed);

        Assert.Equal(DedicatedBrowserProxyTraffic.Observed, status.EdgeProxyTraffic);
        Assert.Equal(_now, status.EdgeProxyTrafficObservedAt);
        Assert.Contains(_log.Messages, m => m.Contains("ProxyTrafficObserved"));
    }

    // Traffic the proxy received from some other process says nothing about the dedicated browser.
    [Fact]
    public async Task TrafficFromAnotherProcessNeverVerifiesTheDedicatedBrowser()
    {
        OwnedBrowser();
        var port = await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        _inspector.Belongs = _ => false;

        await ConnectAsync(port);
        var status = await WaitForStatusAsync(s => s.UnattributedProxyConnections > 0);

        Assert.Equal(DedicatedBrowserProxyTraffic.NotObserved, status.EdgeProxyTraffic);
        Assert.Null(status.EdgeProxyTrafficObservedAt);
        Assert.Equal(1, status.UnattributedProxyConnections);
    }

    [Fact]
    public async Task WhenConnectionOwnershipCannotBeDeterminedTrafficIsUnknown()
    {
        OwnedBrowser();
        var port = await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        _inspector.Belongs = _ => null;

        await ConnectAsync(port);
        var status = await WaitForStatusAsync(s => s.EdgeProxyTraffic == DedicatedBrowserProxyTraffic.Unknown);
        Assert.Equal(DedicatedBrowserProxyTraffic.Unknown, status.EdgeProxyTraffic);

        _inspector.CanAttributeConnections = false;
        Assert.Equal(DedicatedBrowserProxyTraffic.Unknown, (await _service.GetRuntimeAsync()).EdgeProxyTraffic);
    }

    // A closed browser leaves no stale "in use": its evidence goes with it.
    [Fact]
    public async Task ABrowserThatExitsTakesItsTrafficEvidenceWithIt()
    {
        var process = OwnedBrowser();
        var port = await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        _inspector.Belongs = _ => true;
        await ConnectAsync(port);
        await WaitForStatusAsync(s => s.EdgeProxyTraffic == DedicatedBrowserProxyTraffic.Observed);

        process.SetupGet(p => p.Running).Returns(false);
        var status = await _service.GetRuntimeAsync();

        Assert.Equal(DedicatedBrowserVerification.NotRunning, status.EdgeVerification);
        Assert.Equal(DedicatedBrowserProxyTraffic.Unknown, status.EdgeProxyTraffic);
        Assert.Null(status.EdgeProxyTrafficObservedAt);
        Assert.Equal(DedicatedBrowserProxyArgument.Unknown, status.EdgeProxyArgument);
        // The proxy service is a separate fact and is still running.
        Assert.True(status.ProxyListening);
    }

    // A browser that is still running after the stop attempt is never joined by a second one: the restart is refused,
    // the owned handle and its evidence are kept, and no launch happens.
    [Fact]
    public async Task ARestartIsRefusedWhileTheOwnedBrowserWillNotClose()
    {
        var stubborn = OwnedBrowser(1111);
        stubborn.SetupGet(p => p.Running).Returns(true);
        stubborn.Setup(p => p.StopAsync()).Returns(Task.CompletedTask);
        await StartAsync(Scope());
        var request = new LocalHttpsProxyEdgeLaunchRequest(_sessionId, "dev", Fp);
        await _service.LaunchEdgeAsync(request);

        var status = await _service.RestartEdgeAsync(request);

        Assert.Equal(1111, status.EdgeProcessId);
        Assert.Contains("could not be closed", status.FailureReason);
        _ownedLauncher.Verify(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()), Times.Once);
        stubborn.Verify(p => p.Dispose(), Times.Never);
    }

    [Fact]
    public async Task ARelaunchStartsWithNoTrafficEvidence()
    {
        OwnedBrowser(1111);
        var port = await StartAsync(Scope());
        var request = new LocalHttpsProxyEdgeLaunchRequest(_sessionId, "dev", Fp);
        await _service.LaunchEdgeAsync(request);
        _inspector.Belongs = _ => true;
        await ConnectAsync(port);
        await WaitForStatusAsync(s => s.EdgeProxyTraffic == DedicatedBrowserProxyTraffic.Observed);

        OwnedBrowser(2222);
        _inspector.Belongs = _ => false;
        var status = await _service.RestartEdgeAsync(request);

        Assert.Equal(2222, status.EdgeProcessId);
        Assert.Equal(DedicatedBrowserProxyTraffic.NotObserved, status.EdgeProxyTraffic);
        Assert.Null(status.EdgeProxyTrafficObservedAt);
    }

    // The proxy service running is not a browser, and not traffic.
    [Fact]
    public async Task AProxyWithNoBrowserClaimsNothingAboutOne()
    {
        var port = await StartAsync(Scope());
        _inspector.Belongs = _ => true;
        await ConnectAsync(port);
        await Task.Delay(100);

        var status = await _service.GetRuntimeAsync();
        Assert.True(status.ProxyListening);
        Assert.Equal(DedicatedBrowserVerification.NotRunning, status.EdgeVerification);
        Assert.Equal(DedicatedBrowserProxyTraffic.Unknown, status.EdgeProxyTraffic);
        Assert.Empty(_inspector.ProcessesAskedAbout);
    }

    // Logs carry the endpoint and the process id, never the command line.
    [Fact]
    public async Task VerificationLogsNeverContainTheCommandLine()
    {
        OwnedBrowser();
        await StartAsync(Scope());
        await _service.LaunchEdgeAsync(new(_sessionId, "dev", Fp));
        await _service.GetRuntimeAsync();

        Assert.Contains(_log.Messages, m => m.Contains("DedicatedEdgeProxyArgumentVerified"));
        Assert.DoesNotContain(_log.Messages, m => m.Contains("--user-data-dir") || m.Contains("LocalHttpsProxyEdgeProfile") || m.Contains(Target));
    }

    /// <summary>A launched process whose own arguments differ from what BirkNext passed — modelled by altering the read-back.</summary>
    private void LaunchesProcessCarrying(Func<OwnedEdgeLaunchEvidence, OwnedEdgeLaunchEvidence> actual)
    {
        var process = OwnedBrowser();
        _ownedLauncher.Setup(l => l.Launch(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>()))
            .Callback<string, IReadOnlyList<string>>((_, a) => { _inspector.LaunchedWith(a); _inspector.Evidence = actual(_inspector.Evidence!); })
            .Returns(process.Object);
    }

    private static async Task ConnectAsync(int port)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        await Task.Delay(50);
    }

    private async Task<LocalHttpsProxyStatus> WaitForStatusAsync(Func<LocalHttpsProxyStatus, bool> condition)
    {
        var status = await _service.GetRuntimeAsync();
        for (var i = 0; i < 100 && !condition(status); i++) { await Task.Delay(20); status = await _service.GetRuntimeAsync(); }
        return status;
    }

    /// <summary>
    /// The only way BirkNext ever points a browser at its proxy: a command-line flag on a SEPARATE Edge
    /// process with its own profile. A flag is not a setting — it lives and dies with that process — so there
    /// is no persistent proxy configuration for BirkNext to leak if the backend stops or is killed.
    /// </summary>
    [Fact]
    public void EdgeLaunchArgumentsNeverTouchTheNormalProfileOrGlobalProxySettings()
    {
        // A fully qualified dedicated profile on the platform running the test. (A "C:\..." literal is not fully qualified on
        // the Linux CI agents, so the dedicated-profile guard rightly rejected the old fixture there.)
        var dedicated = Path.Combine(Path.GetTempPath(), "BirkNext", "LocalHttpsProxyEdgeProfile");

        var arguments = LocalHttpsProxyService.BuildEdgeArguments(8888, dedicated, Target);

        // Exactly these flags: the proxy lives on this one Edge process; nothing points at the normal profile or changes a
        // machine-wide proxy setting (no PAC, auto-detect, system proxy or remote debugging).
        Assert.Equal(
            ["--proxy-server=127.0.0.1:8888",
             // Loopback stays proxied except the BirkNext backend, so the Companion never depends on the proxy.
             "--proxy-bypass-list=<-loopback>;127.0.0.1:5000;localhost:5000",
             $"--user-data-dir={dedicated}",
             "--no-first-run", "--no-default-browser-check", Target],
            arguments);
        Assert.DoesNotContain(arguments, a => a.Contains("remote-debugging", StringComparison.OrdinalIgnoreCase)
                                              || a.Contains("proxy-pac", StringComparison.OrdinalIgnoreCase)
                                              || a.Contains("proxy-auto-detect", StringComparison.OrdinalIgnoreCase));
        Assert.Throws<ArgumentException>(() => LocalHttpsProxyService.BuildEdgeArguments(0, dedicated, Target));
        Assert.Throws<ArgumentException>(() => LocalHttpsProxyService.BuildEdgeArguments(8888, dedicated, "ftp://x"));
    }

    /// <summary>The dedicated-profile guard: the normal Edge profile (any platform layout) is refused, wherever it is rooted.</summary>
    [Theory]
    [InlineData("Microsoft/Edge/User Data")]
    [InlineData("Microsoft/Edge Beta/User Data")]
    [InlineData(".config/microsoft-edge")]
    [InlineData(".config/microsoft-edge-beta/Default")]
    [InlineData("Library/Application Support/Microsoft Edge")]
    public void EdgeLaunchArgumentsRefuseTheNormalEdgeProfile(string normalProfileUnderRoot)
    {
        var normal = Path.Combine(Path.GetTempPath(), normalProfileUnderRoot.Replace('/', Path.DirectorySeparatorChar));

        var refused = Assert.Throws<ArgumentException>(() => LocalHttpsProxyService.BuildEdgeArguments(8888, normal, Target));
        Assert.Contains("normal Edge profile is never reused", refused.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("BirkNext/LocalHttpsProxyEdgeProfile")]
    public void EdgeLaunchArgumentsRefuseAMissingOrRelativeProfile(string profile)
    {
        Assert.Throws<ArgumentException>(() => LocalHttpsProxyService.BuildEdgeArguments(8888, profile, Target));
    }

    [Fact]
    public void EdgeLaunchArgumentsRefuseANullProfile()
    {
        Assert.ThrowsAny<ArgumentException>(() => LocalHttpsProxyService.BuildEdgeArguments(8888, null!, Target));
    }

    /// <summary>
    /// The safety invariant stated as a test: stopping the proxy cannot leave a browser proxy setting behind,
    /// because starting it never wrote one. Everything BirkNext does to a browser is the launch flag above,
    /// which cannot outlive the process it was passed to.
    /// </summary>
    [Fact]
    public async Task StoppingTheProxyLeavesNoBrowserConfigurationBehind()
    {
        await StartAsync(Scope());
        var stopped = await _service.StopAsync(Session());

        Assert.Equal(LocalHttpsProxyState.Stopped, stopped.State);
        // Nothing in the stop path describes a browser setting, because none was ever made.
        foreach (var claim in new[] { "proxy setting", "restored", "Windows proxy" })
            Assert.DoesNotContain(claim, stopped.Evidence ?? "", StringComparison.OrdinalIgnoreCase);
    }

    // ── test infrastructure ──────────────────────────────────────────────────

    /// <summary>Routes approved hosts to a fake TLS origin and everything else to a plain echo listener; accepts the fake origin certificate.</summary>
    private sealed class TestConnector(FakeUpstream upstream) : IUpstreamConnector
    {
        public RemoteCertificateValidationCallback? CertificateValidation => (_, _, _, _) => true;
        public async Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
        {
            var target = host is ApiHost or "app.example.test" or "app2.example.test" ? upstream.TlsPort : upstream.PlainPort;
            var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, target, cancellationToken);
            return tcp.GetStream();
        }
    }

    private sealed class FakeUpstream : IAsyncDisposable
    {
        private readonly TcpListener _tls = new(IPAddress.Loopback, 0);
        private readonly TcpListener _plain = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly X509Certificate2 _certificate = SelfSigned(ApiHost);
        private readonly List<string?> _authorization = [];
        private readonly List<byte[]> _plainPayloads = [];
        private readonly List<string> _requestBodies = [];
        public int TlsPort => ((IPEndPoint)_tls.LocalEndpoint).Port;
        public int PlainPort => ((IPEndPoint)_plain.LocalEndpoint).Port;
        public volatile int NextStatus = 200;
        public volatile string NextContentType = "application/json";
        /// <summary>Answers keep-alive (no "Connection: close") and then closes the idle socket, like a server's keep-alive timeout.</summary>
        public volatile bool KeepAliveThenClose;
        public IReadOnlyList<string?> AuthorizationHeaders { get { lock (_authorization) return _authorization.ToList(); } }
        public IReadOnlyList<byte[]> PlainPayloads { get { lock (_plainPayloads) return _plainPayloads.ToList(); } }
        public IReadOnlyList<string> RequestBodies { get { lock (_requestBodies) return _requestBodies.ToList(); } }

        public static Task<FakeUpstream> StartAsync()
        {
            var upstream = new FakeUpstream();
            upstream._tls.Start();
            upstream._plain.Start();
            // On the thread pool, not the caller's synchronization context: a simulated remote must answer while xUnit's workers are blocked
            // (see LoopbackHttpTestServer).
            _ = Task.Run(upstream.AcceptTlsAsync);
            _ = Task.Run(upstream.AcceptPlainAsync);
            return Task.FromResult(upstream);
        }

        private async Task AcceptTlsAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var client = await _tls.AcceptTcpClientAsync(_cts.Token);
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            using var owned = client;
                            await using var ssl = new SslStream(client.GetStream(), false);
                            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate, ApplicationProtocols = [SslApplicationProtocol.Http11] }, _cts.Token);
                            using var reader = new BufferedNetworkReader(ssl);
                            while (await reader.ReadHeadAsync(65536, _cts.Token) is { } raw && HttpHead.TryParse(raw, out var request))
                            {
                                using var bodyStream = new MemoryStream();
                                await reader.CopyBodyAsync(bodyStream, BodyFraming.ForRequest(request), _cts.Token);
                                lock (_authorization) _authorization.Add(request.Header("Authorization"));
                                lock (_requestBodies) _requestBodies.Add(Encoding.UTF8.GetString(bodyStream.ToArray()));
                                var status = NextStatus;
                                var contentType = NextContentType;
                                var body = "{\"ok\":true}";
                                var connection = KeepAliveThenClose ? "keep-alive" : "close";
                                await ssl.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {(status == 200 ? "OK" : "Denied")}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\nConnection: {connection}\r\n\r\n{body}"), _cts.Token);
                                await ssl.FlushAsync(_cts.Token);
                                if (KeepAliveThenClose) await Task.Delay(150, _cts.Token);
                                break;
                            }
                        }
                        catch { }
                    });
                }
            }
            catch { }
        }

        private async Task AcceptPlainAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var client = await _plain.AcceptTcpClientAsync(_cts.Token);
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            using var owned = client;
                            var stream = client.GetStream();
                            var buffer = new byte[4096];
                            int read;
                            while ((read = await stream.ReadAsync(buffer, _cts.Token)) > 0)
                            {
                                lock (_plainPayloads) _plainPayloads.Add(buffer[..read]);
                                await stream.WriteAsync(buffer.AsMemory(0, read), _cts.Token);
                            }
                        }
                        catch { }
                    });
                }
            }
            catch { }
        }

        private static X509Certificate2 SelfSigned(string host)
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest($"CN={host}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName(host);
            request.CertificateExtensions.Add(san.Build());
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
            return new X509Certificate2(certificate.Export(X509ContentType.Pfx), (string?)null, X509KeyStorageFlags.Exportable);
        }

        public ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _tls.Stop();
            _plain.Stop();
            _certificate.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Minimal browser stand-in: CONNECT through the proxy, then either raw bytes (pass-through) or TLS + HTTP/1.1 (interception).</summary>
    private sealed class ProxyClient : IDisposable
    {
        private readonly TcpClient _tcp;
        public Stream Stream { get; }
        private ProxyClient(TcpClient tcp, Stream stream) { _tcp = tcp; Stream = stream; }

        public static async Task<ProxyClient> ConnectAsync(int proxyPort, string authority)
        {
            var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, proxyPort);
            var stream = tcp.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"CONNECT {authority} HTTP/1.1\r\nHost: {authority}\r\n\r\n"));
            var head = await ReadHeadAsync(stream);
            Assert.StartsWith("HTTP/1.1 200", head);
            return new ProxyClient(tcp, stream);
        }

        public static async Task<string> InterceptedRequestAsync(int proxyPort, string host, string request)
        {
            // Stand-in for a browser, not part of the product. The upstream sends "Connection: close" and drops the socket after the
            // response; a strict SslStream client can see that as an abrupt reset while draining. curl and Edge tolerate it, so this
            // helper does too: the response head (which the content-asserting tests check) always arrives before the close, and the
            // proxy-side counters this test really asserts on are recorded independently.
            using var client = await ConnectAsync(proxyPort, $"{host}:443");
            await using var ssl = new SslStream(client.Stream, false, (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host, ApplicationProtocols = [SslApplicationProtocol.Http11] });
            await ssl.WriteAsync(Encoding.ASCII.GetBytes(request));
            await ssl.FlushAsync();
            using var response = new MemoryStream();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await ssl.CopyToAsync(response, cts.Token); }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { }
            return Encoding.ASCII.GetString(response.ToArray());
        }

        public async Task<byte[]> ReadExactAsync(int count)
        {
            var buffer = new byte[count];
            var offset = 0;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (offset < count)
            {
                var read = await Stream.ReadAsync(buffer.AsMemory(offset), cts.Token);
                if (read <= 0) break;
                offset += read;
            }
            return buffer[..offset];
        }

        private static async Task<string> ReadHeadAsync(Stream stream)
        {
            var builder = new StringBuilder();
            var single = new byte[1];
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (!builder.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(single, cts.Token) <= 0) break;
                builder.Append((char)single[0]);
            }
            return builder.ToString();
        }

        public void Dispose() { Stream.Dispose(); _tcp.Dispose(); }
    }
}
