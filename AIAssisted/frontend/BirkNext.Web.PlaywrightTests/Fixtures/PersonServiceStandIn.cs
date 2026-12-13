using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-12 (Kode 6/7 testplan RUN, not only opened): a local stand-in for the M2LB APIs the seeded «Kode 6/7 – API-kall ende til ende» testplan
/// calls — PersonService GraphQL (<c>/api/person/graphql/</c>: searchBarn, getBarn, getAuditLog, getGradertBarntilgang), Autorisasjon REST
/// (<c>GET /api/autorisasjon/v1/users/{id}/barn</c>) and Skole GraphQL (<c>/api/skole/graphql/</c>: reportMonth, which K67-API-10 calls). It is
/// NOT M2LB: it implements the visibility rules the Test Data seed «kode67» cites, as that seed summarises them, so a run against it shows that
/// BirkNext sends each case as the right person and judges the answers — not that M2LB follows the rules.
/// <para>
/// Reached exactly like <see cref="ReportMonthStandIn"/> (same host, certificate and loopback port): the isolated backend's
/// <c>LocalHttpsProxy:UpstreamProxy</c> CONNECT tunnel to <see cref="Host"/>, then TLS. Nothing leaves the machine.
/// </para>
/// <para>
/// Sign-in: a test-made JWT (HS256 with a key made per run, known only to the test and this stand-in), whose <c>oid</c> is the caseworker's
/// brukerId from Test Data «kode67-saksbehandlere». No valid token → HTTP 401, never an answer. The tester's «dedicated browser» signs in by
/// opening <c>https://{Host}/#token=…</c>: the page calls the three APIs once with the token, as the M2LB app does, so BirkNext's Local HTTPS
/// proxy holds that person's sign-in per API area.
/// </para>
/// <para>
/// Rules (seed «kode67»: M2LB specs/004-search-barn-tiered-detail FR-005; PersonService specs/001-person-module FR-003/FR-004/FR-007): every
/// operation needs the caller's operation (PersonService:SearchBarn / ViewBarnProfile / ViewAuditLog / ManageGradertBarntilgang; Skole: ViewReport)
/// from the person's «operasjoner», else a GraphQL AUTH_NOT_AUTHORIZED error with no data. A Kode 6 or Kode 7 child is seen only with
/// PersonService:ViewGradertBarn; without it the child is left out of searchBarn's results AND totalCount, and getBarn answers exactly like an id
/// that does not exist (data null, no error). A child with hidden address is «Full» with ViewGradertBarn, else «Grunndata» (isAdressebeskyttet,
/// no address). An ungraded child is «Full». getGradertBarntilgang lists the persons holding ViewGradertBarn. Every answered lookup of a child
/// is written to the audit log getAuditLog returns (performedBy = the caller). Queries and GET only: a mutation or any other write is refused (400).
/// </para>
/// </summary>
public sealed class PersonServiceStandIn : IAsyncDisposable
{
    public const string Host = ReportMonthStandIn.Host;
    public const string Issuer = "https://aqr-standin.birknext.test/test-issuer";
    public const string Audience = "api://personservice-standin";
    /// <summary>Only in answer bodies: a stored run that contains it stored a body.</summary>
    public const string BodyMarker = "pw-person-standin-body-7c1e";

    public sealed record Child(string Row, string BirkId, string Name, Guid BarnRegistreringId, string Sikkerhetsnivaa, int Code)
    {
        public bool Graded => Code >= 2;
    }

    public sealed record Person(string Row, Guid UserId, string Name, IReadOnlySet<string> Operations)
    {
        public bool Has(string operation) => Operations.Contains(operation);
    }

    /// <summary>A deliberate fault, to prove that a run fails when the API breaks the rule.</summary>
    public enum Fault { None, LeakKode6ToUnauthorizedInSearch }

    public sealed record Hit(string Person, string Operation, int Status);

    /// <summary>2026-12-13: one answered searchBarn: who searched (Test Data row) and for which name.</summary>
    public sealed record Search(string Person, string Name);
    private readonly ConcurrentQueue<Search> _searches = new();
    public IReadOnlyList<Search> Searches => [.. _searches];

    private readonly TcpListener _listener;
    private readonly X509Certificate2 _certificate;
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<Hit> _hits = new();
    private readonly ConcurrentQueue<JsonObject> _audit = new();
    private int _unauthorized, _refused;

    public PersonServiceStandIn(int port, X509Certificate2 certificate, IReadOnlyList<Child> children, IReadOnlyList<Person> people)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _certificate = certificate;
        Children = children;
        People = people;
    }

    public IReadOnlyList<Child> Children { get; }
    public IReadOnlyList<Person> People { get; }
    public volatile Fault Active = Fault.None;
    public string PageUrl => $"https://{Host}/";
    /// <summary>Every answered API request: who (Test Data row), which operation, HTTP status.</summary>
    public IReadOnlyList<Hit> Hits => [.. _hits];
    public int Unauthorized => Volatile.Read(ref _unauthorized);
    public int Refused => Volatile.Read(ref _refused);

    // ── Test Data → stand-in data ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The children of Test Data «kode67-barn» (its <c>content</c> as the Test Data API returns it).</summary>
    public static IReadOnlyList<Child> ChildrenFrom(JsonNode content) =>
        [.. Rows(content).Select(r => new Child(r.Id, r.Values["birkId"], r.Values["navn"], Guid.Parse(r.Values["barnRegistreringId"]), r.Values["sikkerhetsnivaa"],
            int.Parse(r.Values["sikkerhetsnivaaKode"], System.Globalization.CultureInfo.InvariantCulture)))];

    /// <summary>The persons of Test Data «kode67-saksbehandlere»: brukerId and the operation names in «operasjoner» («PersonService:SearchBarn, …»).</summary>
    public static IReadOnlyList<Person> PeopleFrom(JsonNode content) =>
        [.. Rows(content).Select(r => new Person(r.Id, Guid.Parse(r.Values["brukerId"]), r.Values["navn"],
            Regex.Matches(r.Values["operasjoner"], @"[A-Za-z]+Service:([A-Za-z]+)").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal)))];

    private static IEnumerable<(string Id, Dictionary<string, string> Values)> Rows(JsonNode content) =>
        content["rows"]!.AsArray().Select(r => (r!["id"]!.GetValue<string>(),
            r["values"]!.AsArray().ToDictionary(v => v!["name"]!.GetValue<string>(), v => v!["value"]?.GetValue<string>() ?? "", StringComparer.Ordinal)));

    // ── Tokens ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A JWT for <paramref name="person"/> signed with this run's key (HS256). Test-made: it signs in to this stand-in only.
    /// 2026-12-13: with <paramref name="api"/> («person», «autorisasjon», «skole») the token is for that API only (audience
    /// <c>{Audience}/{api}</c>), like M2LB's one Entra sign-in per API; without it, for every API (as before).</summary>
    public string TokenFor(Person person, DateTimeOffset expires, string? api = null)
    {
        var header = B64(Encoding.UTF8.GetBytes("""{"alg":"HS256","typ":"JWT"}"""));
        var payload = B64(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = api is null ? Audience : $"{Audience}/{api}", ["oid"] = person.UserId.ToString(), ["sub"] = person.UserId.ToString(), ["name"] = person.Row,
            ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["exp"] = expires.ToUnixTimeSeconds(),
        }));
        return $"{header}.{payload}.{B64(HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes($"{header}.{payload}")))}";
    }

    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromB64(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    /// <summary>The person whose valid token this is (signature, issuer, audience, expiry); null otherwise. A token for one API
    /// (<see cref="TokenFor"/> with an api) is valid for that <paramref name="service"/> only — «The audience is invalid» otherwise.</summary>
    private Person? Caller(string? authorization, string? service = null)
    {
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var parts = authorization[7..].Trim().Split('.');
        if (parts.Length != 3) return null;
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(FromB64(parts[2]), HMACSHA256.HashData(_key, Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}")))) return null;
            var payload = JsonNode.Parse(FromB64(parts[1]))!;
            if (payload["iss"]?.GetValue<string>() != Issuer || (payload["aud"]?.GetValue<string>() is var aud && aud != Audience && aud != $"{Audience}/{service}")) return null;
            if (payload["exp"]?.GetValue<long>() is not { } exp || DateTimeOffset.FromUnixTimeSeconds(exp) <= DateTimeOffset.UtcNow) return null;
            return Guid.TryParse(payload["oid"]?.GetValue<string>(), out var oid) ? People.FirstOrDefault(p => p.UserId == oid) : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException) { return null; }
    }

    // ── Server ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var raw = client.GetStream();
                var reader = new ReportMonthStandIn.Reader(raw);
                var head = await reader.HeadAsync(_stop.Token);
                if (head is null) return;
                var first = head.Split("\r\n")[0].Split(' ');
                if (first.Length < 2 || !first[0].Equals("CONNECT", StringComparison.OrdinalIgnoreCase)
                    || !first[1].Split(':')[0].Equals(Host, StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Increment(ref _refused);
                    await raw.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
                    return;
                }
                await raw.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), _stop.Token);
                await using var tls = new SslStream(reader.Rest(), leaveInnerStreamOpen: false);
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate, ClientCertificateRequired = false, ApplicationProtocols = [SslApplicationProtocol.Http11],
                }, _stop.Token);
                var https = new ReportMonthStandIn.Reader(tls);
                while (!_stop.IsCancellationRequested)
                {
                    var request = await https.HeadAsync(_stop.Token);
                    if (request is null) return;
                    var body = await https.BodyAsync(request, _stop.Token);
                    var (status, type, content) = Answer(request, body);
                    var bytes = Encoding.UTF8.GetBytes(content);
                    var reason = status switch { 200 => "OK", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", _ => "Not Found" };
                    var response = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\n"
                        + (status == 401 ? "WWW-Authenticate: Bearer\r\n" : "") + "\r\n";
                    await tls.WriteAsync(Encoding.ASCII.GetBytes(response), _stop.Token);
                    await tls.WriteAsync(bytes, _stop.Token);
                    await tls.FlushAsync(_stop.Token);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { }
        }
    }

    private const string Json = "application/json";
    private static readonly Regex Root = new(@"\b(searchBarn|getBarn|getAuditLog|getGradertBarntilgang|reportMonth)\s*\(", RegexOptions.CultureInvariant);

    private (int Status, string Type, string Content) Answer(string head, byte[] body)
    {
        var lines = head.Split("\r\n");
        var start = lines[0].Split(' ');
        var (method, path) = (start[0].ToUpperInvariant(), start.Length > 1 ? start[1].Split('?')[0].TrimEnd('/') : "");
        if (method == "GET" && path == "") return (200, "text/html; charset=utf-8", Page());
        if (method == "GET" && path == "/start") return (200, "text/html; charset=utf-8", StartPage());
        if (method == "GET" && path == "/person") return (200, "text/html; charset=utf-8", PersonPage());
        var service = path switch
        {
            "/api/person/graphql" => "person",
            "/api/skole/graphql" => "skole",
            // 2026-12-13 (status honesty): M2LB's API areas also name Tjeneste and Hendelse (person sign-in). The application calls them when it
            // starts, so a signed-in dedicated browser holds every API's sign-in, as with the real application.
            "/api/tjeneste/graphql" => "tjeneste",
            "/api/hendelse/graphql" => "hendelse",
            _ when path.StartsWith("/api/autorisasjon/", StringComparison.Ordinal) => "autorisasjon",
            _ => null,
        };
        if (service is null) { Interlocked.Increment(ref _refused); return (404, "text/plain", "not found"); }
        if (service == "autorisasjon" ? method != "GET" : method != "POST") { Interlocked.Increment(ref _refused); return (400, Json, Error("The stand-in answers reads only")); }

        var caller = Caller(lines.Skip(1).FirstOrDefault(l => l.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))?[14..].Trim(), service);
        if (caller is null)
        {
            Interlocked.Increment(ref _unauthorized);
            return (401, Json, """{"errors":[{"message":"The current user is not authenticated.","extensions":{"code":"AUTH_NOT_AUTHENTICATED"}}]}""");
        }
        if (service == "autorisasjon") return Record(caller, "users/{id}/barn", UsersBarn(caller, path));

        JsonObject request;
        try { request = JsonNode.Parse(body)?.AsObject() ?? throw new JsonException(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { Interlocked.Increment(ref _refused); return (400, Json, Error("Not JSON")); }
        var query = Regex.Replace(request["query"]?.GetValue<string>() ?? "", @"#[^\n]*", "").Trim();
        if (query.StartsWith("mutation", StringComparison.OrdinalIgnoreCase) || query.StartsWith("subscription", StringComparison.OrdinalIgnoreCase))
        { Interlocked.Increment(ref _refused); return (400, Json, Error("The stand-in answers queries only; a mutation is never accepted")); }
        if (service is "tjeneste" or "hendelse")
            return query.Contains("__typename", StringComparison.Ordinal)
                ? Record(caller, service + ":__typename", (200, new JsonObject { ["data"] = new JsonObject { ["__typename"] = "Query" } }.ToJsonString()))
                : Refuse("Unknown operation for this API");
        var field = Root.Match(query) is { Success: true } m ? m.Groups[1].Value : null;
        var variables = request["variables"] as JsonObject ?? [];
        if (field is null || (service == "skole") != (field == "reportMonth")) { Interlocked.Increment(ref _refused); return (400, Json, Error("Unknown operation for this API")); }
        if (field == "searchBarn") _searches.Enqueue(new Search(caller.Row, variables["criteria"]?["name"]?.GetValue<string>() ?? ""));
        return Record(caller, field, field switch
        {
            "searchBarn" => SearchBarn(caller, variables["criteria"]?["name"]?.GetValue<string>() ?? ""),
            "getBarn" => GetBarn(caller, Id(variables)),
            "getAuditLog" => GetAuditLog(caller, Id(variables)),
            "getGradertBarntilgang" => GetGradertBarntilgang(caller, Id(variables)),
            _ => ReportMonth(caller, Id(variables)),
        });
    }

    private (int, string, string) Refuse(string message) { Interlocked.Increment(ref _refused); return (400, Json, Error(message)); }

    private (int, string, string) Record(Person caller, string operation, (int Status, string Content) answer)
    {
        _hits.Enqueue(new Hit(caller.Row, operation, answer.Status));
        return (answer.Status, Json, answer.Content);
    }

    private static Guid? Id(JsonObject variables) => Guid.TryParse(variables["barnRegistreringId"]?.GetValue<string>(), out var id) ? id : null;

    private static string Error(string message) => new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["message"] = message }) }.ToJsonString();

    /// <summary>HotChocolate's answer when the operation's policy refuses the caller: data null for the field, AUTH_NOT_AUTHORIZED.</summary>
    private static (int, string) NotAuthorized(string field) => (200, new JsonObject
    {
        ["data"] = new JsonObject { [field] = null },
        ["errors"] = new JsonArray(new JsonObject { ["message"] = "The current user is not authorized to access this resource.", ["path"] = new JsonArray(field), ["extensions"] = new JsonObject { ["code"] = "AUTH_NOT_AUTHORIZED" } }),
    }.ToJsonString());

    private static (int, string) Data(string field, JsonNode? value) => (200, new JsonObject
    {
        ["data"] = new JsonObject { [field] = value }, ["extensions"] = new JsonObject { ["standIn"] = BodyMarker },
    }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

    /// <summary>How <paramref name="caller"/> sees <paramref name="child"/>: «Full», «Grunndata» or null (hidden).</summary>
    private string? Detail(Person caller, Child child, bool inSearch = false)
    {
        var graded = caller.Has("ViewGradertBarn");
        if (child.Graded) return graded || (Active == Fault.LeakKode6ToUnauthorizedInSearch && child.Code == 3 && inSearch) ? "Full" : null;
        if (child.Code == 1) return graded ? "Full" : "Grunndata";
        return "Full";
    }

    private void Audit(Person caller, string action, Child child) => _audit.Enqueue(new JsonObject
    {
        ["auditEntryId"] = Guid.NewGuid().ToString(), ["timestamp"] = DateTimeOffset.UtcNow.ToString("O"), ["performedBy"] = caller.UserId.ToString(),
        ["action"] = action, ["entityId"] = child.BarnRegistreringId.ToString(), ["source"] = "PersonService (stand-in)",
    });

    private (int, string) SearchBarn(Person caller, string name)
    {
        if (!caller.Has("SearchBarn")) return NotAuthorized("searchBarn");
        var results = new JsonArray();
        foreach (var child in Children.Where(c => name.Length > 0 && c.Name.Contains(name, StringComparison.OrdinalIgnoreCase)))
        {
            if (Detail(caller, child, inSearch: true) is not { } detail) continue; // hidden: not in results, not in totalCount
            Audit(caller, "SearchBarn", child);
            results.Add(new JsonObject
            {
                ["barnRegistreringId"] = child.BarnRegistreringId.ToString(), ["birkId"] = child.BirkId, ["name"] = child.Name, ["birthDate"] = null, ["age"] = null,
                ["isAdressebeskyttet"] = child.Code >= 1, ["sikkerhetsnivaaCode"] = child.Code, ["detail"] = detail,
            });
        }
        return Data("searchBarn", new JsonObject { ["results"] = results, ["totalCount"] = results.Count, ["hasMore"] = false });
    }

    private (int, string) GetBarn(Person caller, Guid? id)
    {
        if (!caller.Has("ViewBarnProfile")) return NotAuthorized("getBarn");
        // A hidden child answers exactly like an id that does not exist.
        if (Children.FirstOrDefault(c => c.BarnRegistreringId == id) is not { } child || Detail(caller, child) is null) return Data("getBarn", null);
        Audit(caller, "ViewBarnProfile", child);
        return Data("getBarn", new JsonObject
        {
            ["barnRegistreringId"] = child.BarnRegistreringId.ToString(), ["birkId"] = child.BirkId, ["name"] = child.Name, ["birthDate"] = null,
            ["barnStatusTypeId"] = null, ["barnTypeId"] = null, ["kommuneNr"] = null, ["sikkerhetsnivaaCode"] = child.Code, ["personId"] = null,
        });
    }

    private (int, string) GetAuditLog(Person caller, Guid? id)
    {
        if (!caller.Has("ViewAuditLog")) return NotAuthorized("getAuditLog");
        if (Children.FirstOrDefault(c => c.BarnRegistreringId == id) is not { } child || Detail(caller, child) is null) return Data("getAuditLog", null);
        var entries = _audit.Where(e => e["entityId"]!.GetValue<string>() == child.BarnRegistreringId.ToString()).Select(e => (JsonNode)e.DeepClone()).ToArray();
        return Data("getAuditLog", new JsonObject { ["results"] = new JsonArray(entries), ["totalCount"] = entries.Length, ["hasMore"] = false });
    }

    private (int, string) GetGradertBarntilgang(Person caller, Guid? id)
    {
        if (!caller.Has("ManageGradertBarntilgang")) return NotAuthorized("getGradertBarntilgang");
        if (Children.FirstOrDefault(c => c.BarnRegistreringId == id) is not { Graded: true }) return Data("getGradertBarntilgang", new JsonArray());
        var manager = People.FirstOrDefault(p => p.Has("ManageGradertBarntilgang"));
        return Data("getGradertBarntilgang", new JsonArray([.. People.Where(p => p.Has("ViewGradertBarn")).Select(p => (JsonNode)new JsonObject
        {
            ["userId"] = p.UserId.ToString(), ["userName"] = p.Row, ["validFrom"] = "2026-12-10T00:00:00Z", ["validTo"] = null,
            ["assignedBy"] = manager?.UserId.ToString(), ["assignedByName"] = manager?.Row, ["assignedAt"] = "2026-12-10T00:00:00Z",
        })]));
    }

    /// <summary>Skole reportMonth: ViewReport, and ViewGradertBarn too for a Kode 6/7 child (K67-API-10). No report data is held here.</summary>
    private (int, string) ReportMonth(Person caller, Guid? id)
    {
        var child = Children.FirstOrDefault(c => c.BarnRegistreringId == id);
        if (!caller.Has("ViewReport") || (child is { Graded: true } && !caller.Has("ViewGradertBarn"))) return NotAuthorized("reportMonth");
        return Data("reportMonth", child is null ? null : new JsonObject { ["barnRegistreringId"] = child.BarnRegistreringId.ToString(), ["readable"] = true, ["reports"] = new JsonArray() });
    }

    /// <summary>GET /api/autorisasjon/v1/users/{id}/barn: the children user {id} may see (its own list, or any with ManageGradertBarntilgang).</summary>
    private (int, string) UsersBarn(Person caller, string path)
    {
        var match = Regex.Match(path, @"^/api/autorisasjon/v1/users/([0-9a-fA-F-]{36})/barn$");
        if (!match.Success) return (404, Error("not found"));
        if (People.FirstOrDefault(p => p.UserId == Guid.Parse(match.Groups[1].Value)) is not { } user) return (404, Error("Unknown user"));
        if (user != caller && !caller.Has("ManageGradertBarntilgang")) return (403, Error("Forbidden"));
        var list = new JsonArray([.. Children.Where(c => Detail(user, c) is not null).Select(c => (JsonNode)new JsonObject
        {
            ["barnRegistreringId"] = c.BarnRegistreringId.ToString(), ["tilgang"] = Detail(user, c),
        })]);
        return (200, new JsonObject { ["userId"] = user.UserId.ToString(), ["barn"] = list }.ToJsonString());
    }

    /// <summary>The «application»: signs in with the token in the address fragment and calls each API once (person, autorisasjon, skole).</summary>
    private string Page() => $$"""
        <!DOCTYPE html>
        <html lang="nb"><head><meta charset="utf-8"><title>M2LB (stand-in)</title></head>
        <body><h1>M2LB stand-in</h1><p id="state">Logger inn …</p>
        <script>
          const token = new URLSearchParams(location.hash.slice(1)).get('token') || '';
          const who = token ? JSON.parse(atob(token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) : {};
          const auth = { 'Authorization': 'Bearer ' + token };
          const gql = (path, operationName, query, variables) => fetch(path, { method: 'POST', headers: { ...auth, 'Content-Type': 'application/json' },
            body: JSON.stringify({ operationName, query, variables }) }).then(r => r.text().then(() => r.status));
          Promise.all([
            gql('/api/person/graphql/', 'SearchBarn', 'query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { totalCount } }', { criteria: { name: 'Anand' } }),
            fetch('/api/autorisasjon/v1/users/' + who.oid + '/barn', { headers: auth }).then(r => r.text().then(() => r.status)),
            gql('/api/skole/graphql/', 'GetReportMonth', 'query GetReportMonth($barnRegistreringId: UUID!, $period: String!) { reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) { readable } }',
              { barnRegistreringId: '00000000-0000-0000-0000-000000000000', period: '2026-12' }),
            gql('/api/tjeneste/graphql/', 'Ping', 'query Ping { __typename }', {}),
            gql('/api/hendelse/graphql/', 'Ping', 'query Ping { __typename }', {})
          ]).then(s => { document.getElementById('state').textContent = s.every(x => x === 200) ? 'Innlogget som ' + who.name : 'Feil ' + s.join(','); document.body.dataset.done = 'true'; })
            .catch(e => { document.getElementById('state').textContent = 'Feil ' + e; document.body.dataset.done = 'true'; });
        </script></body></html>
        """;

    /// <summary>
    /// 2026-12-13 (Sign-in per API → «Open in dedicated browser»): the start page of an application with one sign-in per API. It keeps the
    /// tab's tokens per API (from <c>#autorisasjon=…&amp;person=…</c>, like MSAL's cache in sessionStorage), calls Autorisasjon with its token
    /// (signed in), and makes one quick person lookup with the Autorisasjon token, which PersonService refuses (401, wrong audience — the real
    /// M2LB incident: a token for /api/autorisasjon was refused by /api/person). The dedicated browser therefore has NO Person sign-in until
    /// someone searches on <c>/person</c>. The lookup is sent without a Referer, so BirkNext only knows Person's likely page.
    /// Every answer's body is read, as the real application reads its JSON: Chromium records a fetch in the page's resource timing only once
    /// its body has been read, and the Browser Companion finds the signed-in tab from those entries (2026-12-13: with r.status alone the
    /// tab reported no API areas and «Open in dedicated browser» used the other tab).
    /// </summary>
    private static string StartPage() => """
        <!DOCTYPE html>
        <html lang="nb"><head><meta charset="utf-8"><title>M2LB (stand-in)</title></head>
        <body><h1>M2LB stand-in</h1><p id="state">Logger inn …</p>
        <script>
          const hash = new URLSearchParams(location.hash.slice(1));
          for (const api of ['autorisasjon', 'person']) { const t = hash.get(api); if (t) sessionStorage.setItem('pw-token-' + api, t); }
          if (location.hash) history.replaceState(null, '', location.pathname);
          const token = api => sessionStorage.getItem('pw-token-' + api) || '';
          const who = token('autorisasjon') ? JSON.parse(atob(token('autorisasjon').split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))) : {};
          Promise.all([
            fetch('/api/autorisasjon/v1/users/' + who.oid + '/barn', { headers: { 'Authorization': 'Bearer ' + token('autorisasjon') } }).then(r => r.text().then(() => r.status)),
            fetch('/api/person/graphql/', { method: 'POST', referrerPolicy: 'no-referrer',
              headers: { 'Authorization': 'Bearer ' + token('autorisasjon'), 'Content-Type': 'application/json' },
              body: JSON.stringify({ operationName: 'SearchBarn', query: 'query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { totalCount } }',
                variables: { criteria: { name: 'zz' } } }) }).then(r => r.text().then(() => r.status))
          ]).then(s => { document.getElementById('state').textContent = s[0] === 200 && s[1] === 401 ? 'Innlogget som ' + who.name : 'Feil ' + s.join(','); document.body.dataset.done = 'true'; })
            .catch(e => { document.getElementById('state').textContent = 'Feil ' + e; document.body.dataset.done = 'true'; });
        </script></body></html>
        """;

    /// <summary>
    /// 2026-12-13: the person page, shaped like M2LB's /person (Frontend/src/M2LB.Frontend.Web/Shared/Components/PersonSearchComponent.razor):
    /// the child search box (aria-label «Søk etter barn med navn eller barn-ID») searches 300 ms after typing, with the tab's Person token; a
    /// second search field filters the list (as M2LB's PersonListComponent), so «a search box» alone would be ambiguous. No query string.
    /// </summary>
    private static string PersonPage() => """
        <!DOCTYPE html>
        <html lang="nb"><head><meta charset="utf-8"><title>Person – M2LB (stand-in)</title></head>
        <body><h1>Søk etter barn</h1>
        <input id="sok" type="text" aria-label="Søk etter barn med navn eller barn-ID" placeholder="Søk i systemet...">
        <p id="result" role="status"></p>
        <h2>Mine barn</h2><label for="filter">Filtrer listen</label> <input id="filter" type="search" placeholder="Søk i listen">
        <script>
          const token = sessionStorage.getItem('pw-token-person') || '';
          let timer;
          document.getElementById('sok').addEventListener('input', e => { clearTimeout(timer); const text = e.target.value; timer = setTimeout(() => search(text), 300); });
          function search(text) {
            if (text.trim().length < 2) return;
            fetch('/api/person/graphql/', { method: 'POST', headers: { 'Authorization': 'Bearer ' + token, 'Content-Type': 'application/json' },
              body: JSON.stringify({ operationName: 'SearchBarn', query: 'query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { totalCount } }',
                variables: { criteria: { name: text } } }) })
              .then(r => r.json().then(j => { document.getElementById('result').textContent = r.status === 200 ? ((j.data && j.data.searchBarn ? j.data.searchBarn.totalCount : 0) + ' treff for «' + text + '»') : 'Feil ' + r.status; document.body.dataset.searched = text; }));
          }
        </script></body></html>
        """;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        _stop.Dispose();
    }
}
