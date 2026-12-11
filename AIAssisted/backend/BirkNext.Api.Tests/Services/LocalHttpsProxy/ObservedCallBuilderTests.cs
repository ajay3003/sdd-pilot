using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Tests.Services.LocalHttpsProxy;

/// <summary>
/// The call inspector's masking contract: secrets are always masked, values only with "Show real values", structure otherwise; personal
/// data, app-side protection, data shape and GraphQL facts are detected without keeping values; bodies are decoded and bounded.
/// </summary>
public sealed class ObservedCallBuilderTests
{
    private const string Host = "api.example.test";
    private static readonly string Fnr = ValidFnr("010190123");   // synthetic, checksum-valid
    private static readonly string Jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJlc2lnbg";

    /// <summary>Completes nine digits into a checksum-valid Norwegian national identity number.</summary>
    internal static string ValidFnr(string nine)
    {
        for (var tries = 0; tries < 1000; tries++)
        {
            var baseDigits = (long.Parse(nine) + tries).ToString("D9");
            var d = baseDigits.Select(c => c - '0').ToList();
            int[] w1 = [3, 7, 6, 1, 8, 9, 4, 5, 2];
            var k1 = 11 - w1.Select((w, i) => w * d[i]).Sum() % 11;
            if (k1 == 11) k1 = 0;
            if (k1 == 10) continue;
            d.Add(k1);
            int[] w2 = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
            var k2 = 11 - w2.Select((w, i) => w * d[i]).Sum() % 11;
            if (k2 == 11) k2 = 0;
            if (k2 == 10) continue;
            var candidate = baseDigits + k1 + k2;
            if (PersonalDataDetector.IsNorwegianNationalId(candidate)) return candidate;
        }
        throw new InvalidOperationException("No valid number found.");
    }

    private static HttpHead Head(string text)
    {
        Assert.True(HttpHead.TryParse(Encoding.Latin1.GetBytes(text), out var head));
        return head;
    }

    private static BodyTap Tap(byte[] body, int limit)
    {
        var tap = new BodyTap(limit);
        tap.Append(body);
        tap.Complete = true;
        return tap;
    }

    private static ObservedCall Build(string requestHead, string responseHead, byte[] responseBody, bool showValues, byte[]? requestBody = null,
        GraphQlOperationType operation = GraphQlOperationType.None, string? operationName = null, string? document = null, int responseLimit = ObservedCallBuilder.MaxResponseCaptureBytes)
    {
        var request = Head(requestHead);
        var response = Head(responseHead);
        var exchange = new ProxyExchange
        {
            Host = Host, Port = 443, Method = request.Method, StatusCode = response.StatusCode, Path = request.Target,
            RequestContentType = request.Header("Content-Type"), ResponseContentType = response.Header("Content-Type"),
            GraphQlOperationType = operation, GraphQlOperationName = operationName, GraphQlDocument = document, DurationMs = 42,
            Referer = "https://app.example.test/barn/sok?x=1",
        };
        var capture = new ExchangeCapture
        {
            RequestHead = request, ResponseHead = response,
            RequestBody = Tap(requestBody ?? [], ObservedCallBuilder.MaxRequestCaptureBytes),
            ResponseBody = Tap(responseBody, responseLimit),
            WaitMs = 30, DownloadMs = 2,
        };
        return ObservedCallBuilder.Build(exchange, capture, showValues, bearerSent: true, DateTimeOffset.UtcNow, "id1");
    }

    private static string Get(string target, string extra = "") =>
        $"GET {target} HTTP/1.1\r\nHost: {Host}\r\nAuthorization: Bearer {Jwt}\r\nCookie: session=abc123; theme=dark\r\nAccept: application/json\r\n{extra}\r\n";

    private static string Ok(string contentType = "application/json", string extra = "") =>
        $"HTTP/1.1 200 OK\r\nContent-Type: {contentType}\r\n{extra}\r\n";

    private static readonly string ChildrenJson =
        "{\"totalCount\":3,\"items\":[" +
        $"{{\"birkId\":\"B025-0123\",\"fornavn\":\"Ola\",\"fodselsnummer\":\"{Fnr}\",\"epost\":\"ola@example.no\",\"password\":\"hunter2\",\"accessToken\":\"{Jwt}\",\"opprettet\":\"2026-01-02\"}}," +
        "{\"birkId\":\"B026-0001\",\"fornavn\":\"Kari\",\"fodselsnummer\":\"123456*****\",\"diagnose\":\"x\"}]}";

    [Fact]
    public void ValuesOff_ShowsStructureOnly_AndHidesQueryValues()
    {
        var call = Build(Get("/api/barn/sok?tekst=25-&page=1"), Ok(), Encoding.UTF8.GetBytes(ChildrenJson), showValues: false);

        var text = call.ResponseBody!.Text!;
        Assert.Equal(ObservedBodyKind.Json, call.ResponseBody.Kind);
        Assert.Contains("\"fornavn\": ‹text›", text);
        Assert.Contains("\"opprettet\": ‹date›", text);
        Assert.Contains("// 2 items, first shown", text);
        Assert.DoesNotContain("Ola", text);
        Assert.DoesNotContain("Kari", text);       // only the first item is shown
        Assert.DoesNotContain(Fnr, text);
        Assert.False(call.ValuesShown);
        Assert.Contains(call.QueryParameters, q => q.Name == "tekst" && q.Value == ObservedCallBuilder.HiddenValue && q.Masked);
        Assert.DoesNotContain("25-", call.Url);
    }

    [Fact]
    public void ValuesOn_ShowsValues_ButSecretsStayMasked()
    {
        var call = Build(Get("/api/barn/sok?tekst=25-&access_token=abc"), Ok(), Encoding.UTF8.GetBytes(ChildrenJson), showValues: true);

        var text = call.ResponseBody!.Text!;
        Assert.Contains("\"Ola\"", text);
        Assert.Contains("\"Kari\"", text);
        Assert.DoesNotContain("hunter2", text);
        Assert.DoesNotContain(Jwt, text);
        Assert.Contains(ObservedCallBuilder.SecretMask, text);
        Assert.Contains("items[].password", call.SecretFieldPaths);
        Assert.Contains("items[].accessToken", call.SecretFieldPaths);
        Assert.Contains(call.QueryParameters, q => q.Name == "tekst" && q.Value == "25-");
        Assert.Contains(call.QueryParameters, q => q.Name == "access_token" && q.Masked && q.Value == ObservedCallBuilder.SecretMask);
    }

    [Fact]
    public void CredentialHeadersAreAlwaysMasked_AndCookieNamesOnly()
    {
        foreach (var values in new[] { false, true })
        {
            var call = Build(Get("/api/x"), Ok(extra: "Set-Cookie: sid=secretvalue; Path=/; Secure; HttpOnly\r\n"), "{}"u8.ToArray(), values);
            var auth = call.RequestHeaders.Single(h => h.Name == "Authorization");
            Assert.True(auth.Masked);
            Assert.StartsWith("Bearer ", auth.Value);
            Assert.DoesNotContain("eyJ", auth.Value);
            Assert.Equal("session=••••••; theme=••••••", call.RequestHeaders.Single(h => h.Name == "Cookie").Value);
            var setCookie = call.ResponseHeaders.Single(h => h.Name == "Set-Cookie").Value;
            Assert.DoesNotContain("secretvalue", setCookie);
            Assert.Contains("HttpOnly", setCookie);
            Assert.DoesNotContain("x=1", call.RequestHeaders.FirstOrDefault(h => h.Name == "Referer")?.Value ?? "");
        }
    }

    [Fact]
    public void PersonalDataAndAppProtectionAreReported_WithoutValues()
    {
        var call = Build(Get("/api/barn"), Ok(), Encoding.UTF8.GetBytes(ChildrenJson), showValues: false);

        Assert.Contains(call.PersonalData, p => p.Kind == PersonalDataDetector.NationalId && p.FieldPath == "items[].fodselsnummer" && p.Location == "Response body");
        Assert.Contains(call.PersonalData, p => p.Kind == PersonalDataDetector.Email && p.FieldPath == "items[].epost");
        Assert.Contains(call.PersonalData, p => p.Kind == PersonalDataDetector.Health && p.SpecialCategory);
        // The masked national id is protected by the app, not personal data in clear text.
        Assert.Contains(call.FieldProtections, f => f.FieldPath == "items[].fodselsnummer" && f.Protection == FieldProtection.MaskedByApp && f.Count == 1);
        Assert.Contains(call.FieldProtections, f => f.FieldPath == "items[].fodselsnummer" && f.Protection == FieldProtection.Clear && f.Count == 1);
        Assert.Contains(call.FieldProtections, f => f.FieldPath == "items[].fornavn" && f.Protection == FieldProtection.Clear && f.Count == 2);
        var json = System.Text.Json.JsonSerializer.Serialize(call with { ResponseBody = null });
        Assert.DoesNotContain(Fnr, json);
        Assert.DoesNotContain("Ola", json);
    }

    [Fact]
    public void PseudonymisedAndHashedValuesAreRecognised()
    {
        var body = $"{{\"fnr\":\"{Guid.NewGuid()}\",\"etternavn\":\"{new string('a', 64)}\",\"navn\":\"[REDACTED]\"}}";
        var call = Build(Get("/api/x"), Ok(), Encoding.UTF8.GetBytes(body), showValues: false);
        Assert.Contains(call.FieldProtections, f => f.FieldPath == "fnr" && f.Protection == FieldProtection.PseudonymisedId);
        Assert.Contains(call.FieldProtections, f => f.FieldPath == "etternavn" && f.Protection == FieldProtection.HashedByApp);
        Assert.Contains(call.FieldProtections, f => f.FieldPath == "navn" && f.Protection == FieldProtection.MaskedByApp);
        Assert.Empty(call.PersonalData);
    }

    [Fact]
    public void DataShape_LargestList_DeclaredTotal_AndPaging()
    {
        var call = Build(Get("/api/barn/sok?tekst=x&page=2&pageSize=20"), Ok(), Encoding.UTF8.GetBytes(ChildrenJson), showValues: false);
        var shape = call.ResponseShape!;
        Assert.Equal(2, shape.LargestArrayCount);
        Assert.Equal("items", shape.LargestArrayPath);
        Assert.Equal(["page", "pageSize"], shape.PagingParameters);
        var total = Assert.Single(shape.DeclaredTotals);
        Assert.Equal(("totalCount", 3L, "items", 2), (total.TotalPath, total.Total, total.ListPath, total.ListCount));
        Assert.True(shape.MaxDepth >= 3);
    }

    [Fact]
    public void PersonalDataInTheUrlIsReported()
    {
        var call = Build(Get($"/api/person/{Fnr}?epost=ola%40example.no"), Ok(), "{}"u8.ToArray(), showValues: false);
        Assert.Contains(call.PersonalData, p => p.Kind == PersonalDataDetector.NationalId && p.Location == "URL");
        Assert.Contains(call.PersonalData, p => p.Kind == PersonalDataDetector.Email && p.Location == "URL" && p.FieldPath == "?epost");
    }

    [Fact]
    public void GzipBodyIsDecoded_AndBothSizesAreReported()
    {
        var plain = Encoding.UTF8.GetBytes(ChildrenJson);
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(plain);
        var call = Build(Get("/api/barn"), Ok(extra: "Content-Encoding: gzip\r\nTransfer-Encoding: chunked\r\n"), compressed.ToArray(), showValues: true);

        Assert.Equal("gzip", call.Sizes.ContentEncoding);
        Assert.True(call.Sizes.Chunked);
        Assert.Equal(compressed.Length, call.Sizes.ResponseBodyWireBytes);
        Assert.Equal(plain.Length, call.Sizes.ResponseBodyDecodedBytes);
        Assert.Contains("\"Ola\"", call.ResponseBody!.Text);
    }

    [Fact]
    public void ABodyLargerThanTheCaptureLimitIsMarkedIncomplete()
    {
        var big = Encoding.UTF8.GetBytes("[" + string.Join(",", Enumerable.Range(0, 5000).Select(i => $"{{\"id\":{i}}}")) + "]");
        var call = Build(Get("/api/big"), Ok(), big, showValues: false, responseLimit: 1024);
        Assert.True(call.ResponseBody!.Truncated);
        Assert.Null(call.ResponseBody.Text);
        Assert.Contains("Only the first 1 KB", call.ResponseBody.Note);
        Assert.Equal(big.Length, call.Sizes.ResponseBodyWireBytes);
    }

    [Fact]
    public void PagesAndBinariesAreCountedButNotKept()
    {
        var html = Encoding.UTF8.GetBytes("<html>secret page</html>");
        var call = Build(Get("/"), Ok("text/html; charset=utf-8"), html, showValues: true, responseLimit: 0);
        Assert.Equal(ObservedBodyKind.NotCaptured, call.ResponseBody!.Kind);
        Assert.Null(call.ResponseBody.Text);
        Assert.Equal(html.Length, call.Sizes.ResponseBodyWireBytes);
        Assert.False(ObservedCallBuilder.IsInspectable("text/html"));
        Assert.True(ObservedCallBuilder.IsInspectable("application/problem+json"));
    }

    [Fact]
    public void GraphQl_QueryVariablesAndResultAreShownPerSwitch()
    {
        var request = "{\"query\":\"query SokBarn($tekst: String!) { sokBarn(tekst: $tekst, first: 10) { totalCount nodes { birkId } } }\",\"variables\":{\"tekst\":\"25-\"},\"operationName\":\"SokBarn\"}";
        var response = "{\"data\":null,\"errors\":[{\"message\":\"Søketeksten må ha minst 2 tegn\",\"extensions\":{\"code\":\"BAD_USER_INPUT\"}}]}";
        string Head() => $"POST /graphql HTTP/1.1\r\nHost: {Host}\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(request)}\r\n\r\n";
        var normalized = "query SokBarn($tekst: String!) { sokBarn(tekst: $tekst, first: ‹int›) { totalCount nodes { birkId } } }";

        var off = Build(Head(), Ok(), Encoding.UTF8.GetBytes(response), false, Encoding.UTF8.GetBytes(request), GraphQlOperationType.Query, "SokBarn", normalized);
        Assert.Equal(normalized, off.GraphQlQuery);
        Assert.Contains("\"tekst\": ‹text›", off.GraphQlVariables!.Text);
        Assert.Equal(1, off.GraphQl!.ErrorCount);
        Assert.Equal(["BAD_USER_INPUT"], off.GraphQl.ErrorCodes);
        Assert.Empty(off.GraphQl.ErrorMessages);   // messages may carry values

        var on = Build(Head(), Ok(), Encoding.UTF8.GetBytes(response), true, Encoding.UTF8.GetBytes(request), GraphQlOperationType.Query, "SokBarn", normalized);
        Assert.Contains("first: 10", on.GraphQlQuery);
        Assert.Contains("\"tekst\": \"25-\"", on.GraphQlVariables!.Text);
        Assert.Equal(["Søketeksten må ha minst 2 tegn"], on.GraphQl!.ErrorMessages);
        Assert.False(on.GraphQl.HasData);
    }

    [Fact]
    public void InvalidJsonIsReportedPlainly()
    {
        var call = Build(Get("/api/x"), Ok(), "{\"a\":"u8.ToArray(), showValues: false);
        Assert.False(call.ResponseBody!.JsonValid);
        Assert.Contains("not valid JSON", call.ResponseBody.Note);
    }

    [Fact]
    public void LeakIndicatorsAreNamed()
    {
        var call = Build(Get("/api/x"), "HTTP/1.1 500 Internal Server Error\r\nContent-Type: text/plain\r\n\r\n",
            "System.NullReferenceException: boom\n   at Birk.Person.Search(String text) in C:\\src\\Person.cs:line 42"u8.ToArray(), showValues: false);
        Assert.Contains("exception-type", call.LeakIndicators);
        Assert.Contains("stack-trace", call.LeakIndicators);
        Assert.Null(call.ResponseBody!.Text);   // values off: text bodies are not shown
    }

    [Theory]
    [InlineData("12345678901", false)]
    [InlineData("1234567890", false)]
    [InlineData("abcdefghijk", false)]
    public void NationalIdNeedsAValidChecksum(string value, bool expected) => Assert.Equal(expected, PersonalDataDetector.IsNorwegianNationalId(value));

    [Fact]
    public void ASyntheticCheckedNationalIdIsRecognised() => Assert.True(PersonalDataDetector.IsNorwegianNationalId(Fnr));

    // ── who answered (bug 52363: a GraphQL call blocked by the WAF) ──────────────────────────────────────────

    private const string GraphQlPost = "POST /api/tjeneste/graphql/ HTTP/1.1\r\nHost: api.example.test\r\nContent-Type: application/json\r\n\r\n";
    private static readonly byte[] GraphQlBody = Encoding.UTF8.GetBytes("{\"query\":\"query Tjeneste { tjeneste(barnId: \\\"1\\\") { navn } }\"}");

    [Fact]
    public void AFrontDoorWafBlockIsShownAsBlockedBeforeTheApi_WithTheReferenceForThePlatformTeam()
    {
        var page = Encoding.UTF8.GetBytes("<html><body><h2>The request is blocked.</h2><p>0abcREF</p></body></html>");
        var call = Build(GraphQlPost, "HTTP/1.1 403 Forbidden\r\nContent-Type: text/html\r\nx-azure-ref: 20261204T101500Z-abc123\r\n\r\n", page, showValues: false,
            requestBody: GraphQlBody, operation: GraphQlOperationType.Query, operationName: "Tjeneste", responseLimit: ObservedCallBuilder.ResponseCaptureLimit("text/html", 403));
        Assert.NotNull(call.AnsweredBy);
        Assert.Equal(GatewayAnswerDetector.KindBlocked, call.AnsweredBy!.Kind);
        Assert.Contains("Front Door", call.AnsweredBy.Who);
        Assert.Contains(call.AnsweredBy.References, r => r == "x-azure-ref: 20261204T101500Z-abc123");
        Assert.Equal(ObservedBodyKind.NotCaptured, call.ResponseBody!.Kind);   // the error page itself is never shown
        Assert.Null(call.ResponseBody.Text);
    }

    [Fact]
    public void AnApplicationGatewayWafPageIsRecognisedFromTheServerHeader()
    {
        var page = Encoding.UTF8.GetBytes("<html><head><title>403 Forbidden</title></head><body><center><h1>403 Forbidden</h1></center><hr><center>Microsoft-Azure-Application-Gateway/v2</center></body></html>");
        var call = Build(GraphQlPost, "HTTP/1.1 403 Forbidden\r\nServer: Microsoft-Azure-Application-Gateway/v2\r\nContent-Type: text/html\r\n\r\n", page, showValues: false,
            requestBody: GraphQlBody, operation: GraphQlOperationType.Query, responseLimit: ObservedCallBuilder.ResponseCaptureLimit("text/html", 403));
        Assert.Equal(GatewayAnswerDetector.KindBlocked, call.AnsweredBy!.Kind);
        Assert.Equal("Azure Application Gateway", call.AnsweredBy.Who);
    }

    [Fact]
    public void AGzippedBlockPageIsStillRecognised()
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true)) gz.Write(Encoding.UTF8.GetBytes("<html>The request is blocked.</html>"));
        var call = Build(GraphQlPost, "HTTP/1.1 403 Forbidden\r\nContent-Type: text/html\r\nContent-Encoding: gzip\r\n\r\n", ms.ToArray(), showValues: false,
            requestBody: GraphQlBody, operation: GraphQlOperationType.Query, responseLimit: ObservedCallBuilder.ResponseCaptureLimit("text/html", 403));
        Assert.Equal(GatewayAnswerDetector.KindBlocked, call.AnsweredBy!.Kind);
    }

    [Fact]
    public void AGatewayErrorAndAWebPageInsteadOfDataAreTold_ButTheApisOwnErrorsAreNot()
    {
        var bad = Build(GraphQlPost, "HTTP/1.1 502 Bad Gateway\r\nServer: Microsoft-Azure-Application-Gateway/v2\r\nContent-Type: text/html\r\n\r\n",
            Encoding.UTF8.GetBytes("<html>502 Bad Gateway</html>"), showValues: false, responseLimit: GatewayAnswerDetector.SniffBytes);
        Assert.Equal(GatewayAnswerDetector.KindGatewayError, bad.AnsweredBy!.Kind);

        var page = Build("GET /api/barn HTTP/1.1\r\nHost: api.example.test\r\n\r\n", "HTTP/1.1 404 Not Found\r\nContent-Type: text/html\r\n\r\n",
            Encoding.UTF8.GetBytes("<html>Not here</html>"), showValues: false, responseLimit: GatewayAnswerDetector.SniffBytes);
        Assert.Equal(GatewayAnswerDetector.KindNotTheApi, page.AnsweredBy!.Kind);

        var apiError = Build("GET /api/barn HTTP/1.1\r\nHost: api.example.test\r\n\r\n", "HTTP/1.1 403 Forbidden\r\nContent-Type: application/problem+json\r\nx-azure-ref: r1\r\n\r\n",
            Encoding.UTF8.GetBytes("{\"title\":\"Forbidden\"}"), showValues: false);
        Assert.Null(apiError.AnsweredBy);   // a 403 from the API itself is an authorization answer, not a firewall block

        var ok = Build("GET /api/barn HTTP/1.1\r\nHost: api.example.test\r\n\r\n", "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\n\r\n", Encoding.UTF8.GetBytes("<html/>"), showValues: false, responseLimit: 0);
        Assert.Null(ok.AnsweredBy);
    }

    [Fact]
    public void SuccessfulPagesAreNeverSniffed() => Assert.Equal(0, ObservedCallBuilder.ResponseCaptureLimit("text/html", 200));
}

public sealed class ObservedCallRegistryTests
{
    private static ObservedCall Call(string path, string id, string? text = null, bool values = false) => new()
    {
        Id = id, Host = "api.example.test", Port = 443, Method = "GET", Path = path, ValuesShown = values,
        ResponseBody = text is null ? null : new ObservedBody { Kind = ObservedBodyKind.Json, Text = text, ValuesShown = values },
    };

    [Fact]
    public void KeepsTheNewestCallsPerEndpoint_NewestFirst()
    {
        var registry = new ObservedCallRegistry(callsPerEndpoint: 3);
        for (var i = 0; i < 5; i++) registry.Add(Call("/api/a", $"c{i}"), null);
        var key = ObservedCallRegistry.Key("API.example.test", 443, "get", "/api/a/", null);
        Assert.Equal(["c4", "c3", "c2"], registry.For(key, showValues: false).Select(c => c.Id));
    }

    [Fact]
    public void TurningValuesOff_WipesEveryValuesView()
    {
        var registry = new ObservedCallRegistry();
        registry.Add(Call("/api/a", "c1", "structure"), Call("/api/a", "c1", "REAL VALUE", values: true));
        var key = ObservedCallRegistry.Key("api.example.test", 443, "GET", "/api/a", null);
        Assert.Equal("REAL VALUE", registry.For(key, showValues: true).Single().ResponseBody!.Text);
        registry.WipeValues();
        Assert.Equal("structure", registry.For(key, showValues: true).Single().ResponseBody!.Text);
        Assert.DoesNotContain("REAL VALUE", System.Text.Json.JsonSerializer.Serialize(registry.All(true, includeBodies: true)));
    }

    [Fact]
    public void TheSizeBudgetEvictsTheOldestCalls()
    {
        var registry = new ObservedCallRegistry(byteBudget: 30_000);
        for (var i = 0; i < 10; i++) registry.Add(Call($"/api/{i}", $"c{i}", new string('x', 4000)), null);
        Assert.True(registry.Count < 10);
        Assert.Equal("c9", registry.All(false, includeBodies: false).First().Id);
    }

    [Fact]
    public void ClearAll_ForgetsEveryCapturedCall_AndNewCallsAreKeptAgain()
    {
        var registry = new ObservedCallRegistry();
        registry.Add(Call("/api/a", "c1", "body"), null);
        registry.Add(Call("/api/b", "c2", "body"), null);
        Assert.Equal(2, registry.Clear());
        Assert.Equal(0, registry.Count);
        Assert.Empty(registry.All(false, includeBodies: true));
        registry.Add(Call("/api/a", "c3"), null);
        Assert.Equal(["c3"], registry.All(false, includeBodies: false).Select(c => c.Id));
    }

    [Fact]
    public void AllWithoutBodies_DropsBodyText()
    {
        var registry = new ObservedCallRegistry();
        registry.Add(Call("/api/a", "c1", "body"), null);
        Assert.Null(registry.All(false, includeBodies: false).Single().ResponseBody!.Text);
    }
}

public sealed class BodyTapTests
{
    [Fact]
    public async Task AChunkedBodyIsRelayedByteForByte_AndOnlyItsDataIsObserved()
    {
        var wire = "5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n"u8.ToArray();
        using var source = new MemoryStream(wire);
        using var reader = new BufferedNetworkReader(source);
        using var relayed = new MemoryStream();
        var tap = new BodyTap(1024);
        await reader.CopyBodyAsync(relayed, new BodyFraming(BodyKind.Chunked, 0), CancellationToken.None, tap);

        Assert.Equal(wire, relayed.ToArray());                 // the stream is unchanged
        Assert.Equal("hello world", Encoding.ASCII.GetString(tap.Captured));
        Assert.Equal(11, tap.TotalBytes);
        Assert.True(tap.Complete);
    }

    [Fact]
    public async Task ACountOnlyTapKeepsNothing_AndALimitedTapKeepsAPrefix()
    {
        var body = Encoding.ASCII.GetBytes(new string('a', 5000));
        foreach (var (limit, kept) in new[] { (0, 0), (100, 100) })
        {
            using var reader = new BufferedNetworkReader(new MemoryStream(body));
            using var relayed = new MemoryStream();
            var tap = new BodyTap(limit);
            await reader.CopyBodyAsync(relayed, new BodyFraming(BodyKind.ContentLength, body.Length), CancellationToken.None, tap);
            Assert.Equal(body, relayed.ToArray());
            Assert.Equal(kept, tap.Captured.Length);
            Assert.Equal(5000, tap.TotalBytes);
            Assert.Equal(limit < 5000, tap.Truncated);
        }
    }
}
