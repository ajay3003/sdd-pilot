using System.Net;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.ContractAnalysis;
using BirkNext.ApiReview;
using BirkNext.LocalHttpsProxy;
using Microsoft.Extensions.Logging.Abstractions;

namespace BirkNext.Api.Tests.Services.ApiQuality;

/// <summary>
/// CI-DEF-3 (contract import audit 2026-11-08): every contract-URL fetch goes through one policy. AQR used to GET any configured contract
/// URL, including a cloud metadata address; the unused fetchers blocked by host-name prefix (so "fd..."/"fc..." host names were refused).
/// </summary>
public sealed partial class ApiReviewEngineTests
{
    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/openapi.json")]
    [InlineData("http://[::ffff:169.254.169.254]/openapi.json")]
    [InlineData("http://[fe80::1]/openapi.json")]
    [InlineData("http://0.0.0.0/openapi.json")]
    [InlineData("http://224.0.0.1/openapi.json")]
    [InlineData("http://metadata.google.internal/openapi.json")]
    [InlineData("http://user:secret@api-dev.example.test/openapi.json")]
    [InlineData("file:///c:/openapi.json")]
    [InlineData("ftp://api-dev.example.test/openapi.json")]
    [InlineData("/relative/openapi.json")]
    public void ContractSourcePolicy_refuses(string url) => Assert.Null(ContractSourcePolicy.Validate(url).Uri);

    [Theory]
    [InlineData("http://localhost:5288/openapi.json")]
    [InlineData("http://127.0.0.1:5288/openapi.json")]
    [InlineData("https://api-dev.example.test/swagger/v1/swagger.json")]
    [InlineData("https://fdic-api.example.test/openapi.json")]
    [InlineData("https://fc-api.example.test/openapi.json")]
    [InlineData("http://10.1.2.3/openapi.json")]
    public void ContractSourcePolicy_allows(string url) => Assert.NotNull(ContractSourcePolicy.Validate(url).Uri);

    [Fact]
    public async Task CI_DEF_3_AQR_never_requests_a_contract_url_the_policy_refuses()
    {
        var fixture = new Fixture { Respond = (req, _) => Json(HttpStatusCode.OK, "{\"items\":[]}") };
        var report = await Engine(fixture).RunAsync(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, Rest(contract: "http://169.254.169.254/latest/meta-data/openapi.json")));

        Assert.DoesNotContain(fixture.Requests, r => r.RequestUri!.Host == "169.254.169.254");
        var contract = Assert.Single(report.Targets).Contract!;
        Assert.False(contract.Available);
        Assert.Equal(ApiReviewCheckResult.Blocked, contract.Status);
        Assert.Contains("forbidden address", contract.Note);
    }

    [Fact]
    public async Task CI_DEF_3_AQR_follows_a_same_host_redirect_but_refuses_a_redirect_to_a_metadata_address()
    {
        const string doc = """{ "openapi": "3.0.3", "info": { "title": "t", "version": "1" }, "paths": { "/api/children": { "get": { "responses": { "200": { "description": "ok" } } } } } }""";
        var fixture = new Fixture { Respond = (req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/swagger.json" => Redirect("/v2/swagger.json"),
            "/v2/swagger.json" => Json(HttpStatusCode.OK, doc),
            "/evil.json" => Redirect("http://169.254.169.254/latest/meta-data/"),
            _ => Json(HttpStatusCode.OK, "{\"items\":[]}"),
        } };

        var followed = await Engine(fixture).RunAsync(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, Rest(contract: "https://api-dev.example.test/swagger.json")));
        Assert.True(Assert.Single(followed.Targets).Contract!.Available);

        var refused = await Engine(fixture).RunAsync(Request(AuthenticatedTestingMethod.ManagedEdgeCdp, false, Rest(contract: "https://api-dev.example.test/evil.json")));
        Assert.DoesNotContain(fixture.Requests, r => r.RequestUri!.Host == "169.254.169.254");
        var contract = Assert.Single(refused.Targets).Contract!;
        Assert.Equal(ApiReviewCheckResult.Blocked, contract.Status);
        Assert.Contains("Redirect refused", contract.Note);

        static HttpResponseMessage Redirect(string location)
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
            return response;
        }
    }

    [Fact]
    public async Task CI_DEF_3_the_discovery_fetcher_uses_the_same_policy_not_a_host_name_prefix()
    {
        var fixture = new Fixture { Respond = (_, _) => Json(HttpStatusCode.OK, """{ "openapi": "3.0.3", "info": { "title": "t", "version": "1" }, "paths": {} }""") };
        var fetcher = new OpenApiSourceFetcher(new HttpClient(fixture), NullLogger<OpenApiSourceFetcher>.Instance);

        Assert.True((await fetcher.FetchAsync("https://fdic-api.example.test/openapi.json")).IsSuccess);
        var metadata = await fetcher.FetchAsync("http://169.254.169.254/openapi.json");
        Assert.Equal(OpenApiSourceFailureReason.BlockedByPolicy, metadata.FailureReason);
        Assert.DoesNotContain(fixture.Requests, r => r.RequestUri!.Host == "169.254.169.254");
    }

    [Fact]
    public async Task CI_DEF_3_the_connect_callback_lets_an_allowed_host_through()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        // The listener's port can be one another parallel test just released and still probes (e.g. a "free port" expected to refuse): such a stray
        // connection is answered 404 and the server keeps accepting until this test's own request arrives (2026-11-25; the earlier one-accept
        // server answered a stray client and left this request unanswered in the backlog until the 20 s timeout).
        var strays = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var answered = 0;
        using var stop = new CancellationTokenSource();
        // 2026-12-06: the server keeps answering until the test ends, so a retry after a stalled host (below) reaches it again.
        var serve = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                var stream = client.GetStream();
                var head = await ReadHeadAsync(stream);
                var requestLine = head.Split("\r\n", 2)[0];
                if (requestLine.StartsWith("GET /openapi.yaml ", StringComparison.Ordinal))
                {
                    var body = "openapi: 3.0.3"u8.ToArray();
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/yaml\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    await stream.WriteAsync(body);
                    Interlocked.Increment(ref answered);
                    continue;
                }
                strays.Enqueue(requestLine.Length > 0 ? requestLine : "(no request)");
                await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
            }
        });
        using var http = new HttpClient(ContractSourcePolicy.CreateHandler());
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = await new ContractSourceFetcher(http).FetchAsync($"http://127.0.0.1:{port}/openapi.yaml", CancellationToken.None);
        var elapsed = clock.Elapsed;
        // 2026-12-06 (full backend run under memory pressure): the 20 s fetch timeout fired after 80 s although this server had answered — the whole
        // test host was stalled, not the connect callback. A first attempt that overran its own timeout is a stalled host: try once more. A refusal
        // (fast) or a second stall still fails.
        var stalled = result.Status != ContractFetchStatus.Fetched && elapsed > TimeSpan.FromSeconds(25);
        if (stalled)
        {
            clock.Restart();
            result = await new ContractSourceFetcher(http).FetchAsync($"http://127.0.0.1:{port}/openapi.yaml", CancellationToken.None);
            elapsed = clock.Elapsed;
        }
        var served = Volatile.Read(ref answered) > 0;

        // Diagnostics (2026-11-25): name the cause if this ever fails inside the full parallel suite again.
        Assert.True(result.Status == ContractFetchStatus.Fetched,
            $"Expected Fetched, got {result.Status} after {elapsed.TotalSeconds:F1}s{(stalled ? " (second attempt after a stalled first)" : "")}; problem: {result.Problem}; own request answered: {served} ({serve.Status}{(serve.Exception is { } sx ? ": " + sx.GetBaseException().Message : "")}); "
            + $"stray connections: {strays.Count} [{string.Join(" | ", strays)}]; threadpool threads={System.Threading.ThreadPool.ThreadCount} pending={System.Threading.ThreadPool.PendingWorkItemCount}");
        stop.Cancel();
        try { await serve; } catch (OperationCanceledException) { }
        Assert.Equal("openapi: 3.0.3", result.Text);
        Assert.Equal(64, result.Sha256!.Length);
    }

    /// <summary>The request head up to the blank line (a request can arrive in more than one read).</summary>
    private static async Task<string> ReadHeadAsync(System.Net.Sockets.NetworkStream stream)
    {
        var buffer = new byte[8192]; var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length));
            if (read == 0) break;
            length += read;
            if (System.Text.Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
        }
        return System.Text.Encoding.ASCII.GetString(buffer, 0, length);
    }
}
