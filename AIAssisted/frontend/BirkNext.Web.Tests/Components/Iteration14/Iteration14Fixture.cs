using System.Text.Json;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Services;

namespace BirkNext.Web.Tests.Components.Iteration14;

/// <summary>
/// Mocked M2LB traffic for the seeded testplan «M2LB – Iterasjon 14» (PermanentPlans/m2lb-iterasjon-14.json): the calls the M2LB frontend sends
/// while a tester works through the plan, as the Local HTTPS proxy captures them. Users A–F and Admin, the test children B025-*, B026-0001,
/// T1, K1/K2 and B014-0053 are the plan's own. Nothing here is real data.
/// </summary>
public static class Iteration14Fixture
{
    public const string Session = "s-i14", Profile = "m2lb-dev", Fingerprint = "fp-i14";
    public const string ApiHost = "m2lb-api.test", WebOrigin = "https://m2lb.test";
    public const string PersonGraphQl = "/api/person/graphql", TjenesteGraphQl = "/api/tjeneste/graphql/", AdminUsers = "/api/admin/users";

    /// <summary>The plan's users: a one-way reference (as the proxy shows it) and the roles in their sign-in.</summary>
    public static readonly IReadOnlyDictionary<string, (string Ref, string[] Roles)> Users = new Dictionary<string, (string, string[])>
    {
        ["A"] = ("user-a#1f3c", ["SearchBarn", "ViewBarnProfile"]),
        ["B"] = ("user-b#77d0", ["SearchBarn"]),
        ["C"] = ("user-c#90aa", ["SearchBarn", "ViewBarnProfile"]),
        ["D"] = ("user-d#4be1", ["SearchBarn", "ViewBarnProfile", "ViewGradertBarn"]),
        ["E"] = ("user-e#c2f9", ["SearchBarn", "ViewGradertBarn"]),
        ["F"] = ("user-f#0b5e", []),
        ["Admin"] = ("admin#e001", ["SearchBarn", "ViewBarnProfile", "Admin"]),
    };

    public sealed record Child(string BirkId, string Name, string BirthDate, string PersonId);
    public static readonly Child B0250123 = new("B025-0123", "Ola Testesen", "2014-03-02", "p-0123");
    public static readonly Child B0250001 = new("B025-0001", "Kari Testesen", "2013-01-11", "p-0001");
    public static readonly Child B0260001 = new("B026-0001", "Anne-Marie Testesen", "2012-06-30", "p-1001");
    public static readonly Child B0250002 = new("B025-0002", "Per Testesen", "2015-09-19", "p-0002");
    public static readonly Child T1 = new("B030-0007", "Tora Testbarn", "2016-02-14", "p-t1");
    public static readonly Child K1 = new("B031-0061", "Kode Seks", "2011-12-01", "p-k1");
    public static readonly Child K2 = new("B031-0072", "Kode Syv", "2010-05-05", "p-k2");
    public static readonly Child B0140053 = new("B014-0053", "Test 2 BIRK testesen Kværne", "2014-07-07", "p-0053");

    private const string SearchQuery = "query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { results { personId name birthDate age birkId detail } totalCount hasMore } }";
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

    // ── calls ────────────────────────────────────────────────────────────────

    /// <summary>One SearchBarn call. <paramref name="basicFor"/>: children the user may not open (BASIC: no birkId, birthDate or personId).</summary>
    public static ObservedCall Search(string id, int minute, string user, object criteria, Child[] results, long? total = null, bool hasMore = false,
        Child[]? basicFor = null, string page = "/sok", string? error = null, string? errorCode = null)
    {
        var basic = basicFor ?? [];
        var rows = results.Select(c => basic.Contains(c)
            ? (object)new { name = c.Name, age = 10, detail = "BASIC" }
            : new { personId = c.PersonId, name = c.Name, birthDate = c.BirthDate, age = 10, birkId = c.BirkId, detail = "FULL" }).ToList();
        var body = error is null
            ? Json(new { data = new { searchBarn = new { results = rows, totalCount = total ?? results.Length, hasMore } } })
            : Json(new { data = (object?)null, errors = new[] { new { message = error, extensions = new { code = errorCode } } } });
        var protections = new List<ObservedFieldProtection>();
        foreach (var c in results)
        {
            protections.Add(new("Response body", "data.searchBarn.results[].name", "Name", FieldProtection.Clear, 1));
            if (basic.Contains(c)) protections.Add(new("Response body", "data.searchBarn.results[].birkId", "Identifier", FieldProtection.Empty, 1));
        }
        return Call(id, minute, user, "POST", PersonGraphQl, page) with
        {
            GraphQlOperationType = GraphQlOperationType.Query,
            GraphQlOperationName = "SearchBarn",
            GraphQlQuery = SearchQuery,
            GraphQlVariables = JsonBody(Json(new { criteria })),
            RequestBody = JsonBody(Json(new { operationName = "SearchBarn", query = SearchQuery, variables = new { criteria } })),
            ResponseBody = JsonBody(body),
            GraphQl = error is null ? new(true, 0, [], []) : new(false, 1, errorCode is null ? [] : [errorCode], [error]),
            FieldProtections = error is null ? protections.DistinctBy(p => (p.FieldPath, p.Protection)).ToList() : [],
            PersonalData = error is null && results.Length > 0 ? [new("Name", "Response body", "data.searchBarn.results[].name", results.Length, false)] : [],
            ResponseShape = error is null ? new ObservedDataShape { MaxDepth = 4, LargestArrayCount = results.Length, LargestArrayPath = "data.searchBarn.results",
                DeclaredTotals = [new("data.searchBarn.totalCount", total ?? results.Length, "data.searchBarn.results", results.Length)] } : null,
        };
    }

    /// <summary>The child page's profile query (I14-16): a user without ViewBarnProfile gets a GraphQL access error and no data.</summary>
    public static ObservedCall BarnProfile(string id, int minute, string user, Child child, bool allowed) =>
        Call(id, minute, user, "POST", PersonGraphQl, "/barn/" + child.PersonId) with
        {
            GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "GetBarnProfile",
            GraphQlQuery = "query GetBarnProfile($personId: ID!) { barn(personId: $personId) { name birkId birthDate } }",
            GraphQlVariables = JsonBody(Json(new { personId = child.PersonId })),
            ResponseBody = JsonBody(allowed
                ? Json(new { data = new { barn = new { name = child.Name, birkId = child.BirkId, birthDate = child.BirthDate } } })
                : Json(new { data = new { barn = (object?)null }, errors = new[] { new { message = "Access denied.", extensions = new { code = "ACCESS_DENIED" } } } })),
            GraphQl = allowed ? new(true, 0, [], []) : new(false, 1, ["ACCESS_DENIED"], ["Access denied."]),
        };

    /// <summary>«Gjeldende tiltak / opphold» (I14-11/12). Blocked = the WAF answered with its own page, not the API.</summary>
    public static ObservedCall Tjeneste(string id, int minute, Child child, bool blocked, bool resent = false) =>
        Call(id, minute, "A", "POST", TjenesteGraphQl, "/barn/" + child.PersonId) with
        {
            Resent = resent,
            GraphQlOperationType = GraphQlOperationType.Query, GraphQlOperationName = "GjeldendeTiltak",
            GraphQlQuery = "query GjeldendeTiltak($barnId: ID!) { tiltak(barnId: $barnId) { type fra til } opphold(barnId: $barnId) { sted fra } }",
            GraphQlVariables = JsonBody(Json(new { barnId = child.PersonId })),
            StatusCode = blocked ? 403 : 200, ReasonPhrase = blocked ? "Forbidden" : "OK",
            ResponseBody = blocked ? new ObservedBody { Kind = ObservedBodyKind.Text, MediaType = "text/html", Text = "<html>Request Rejected. Support ID: 1874550932</html>", ValuesShown = true }
                : JsonBody(Json(new { data = new { tiltak = new[] { new { type = "Fosterhjem", fra = "2025-01-01", til = (string?)null } }, opphold = Array.Empty<object>() } })),
            GraphQl = blocked ? null : new(true, 0, [], []),
            AnsweredBy = blocked ? new("Blocked", "Web application firewall", "Blocked by the web application firewall", ["HTML page instead of JSON", "Text «Request Rejected»"],
                ["Support ID 1874550932"], "Send the support ID, the time and the GraphQL query to the platform team so they can find the rule and add an exception.") : null,
        };

    /// <summary>The admin API (I14-13/14/15). A normal role gets 403; the admin gets the list.</summary>
    public static ObservedCall Admin(string id, int minute, string user, string method = "GET", bool resent = false)
    {
        var allowed = Users[user].Roles.Contains("Admin");
        return Call(id, minute, user, method, AdminUsers, "/admin/brukere") with
        {
            Resent = resent,
            StatusCode = allowed ? (method == "GET" ? 200 : 204) : 403, ReasonPhrase = allowed ? (method == "GET" ? "OK" : "No Content") : "Forbidden",
            RequestBody = method == "GET" ? null : JsonBody(Json(new { userId = "u-77", role = "SearchBarn" })),
            ResponseBody = allowed && method == "GET" ? JsonBody(Json(new { users = new[] { new { id = "u-77", roles = new[] { "SearchBarn" } } } }))
                : allowed ? null : JsonBody(Json(new { type = "https://tools.ietf.org/html/rfc9110#section-15.5.4", title = "Forbidden", status = 403 })),
        };
    }

    private static ObservedCall Call(string id, int minute, string user, string method, string path, string page)
    {
        var (who, roles) = Users[user];
        return new ObservedCall
        {
            Id = id, ObservedAt = T0.AddMinutes(minute), ValuesShown = true, Provenance = RequestProvenance.ApplicationTraffic,
            SignedInAs = who, SignedInRoles = [.. roles], SignedInScopes = ["api://m2lb/.default"], SignedInGroupCount = 2,
            Method = method, Host = ApiHost, Port = 443, Path = path, Url = $"https://{ApiHost}{path}", BearerSent = true, PagePath = page,
            RequestHeaders = [new("Authorization", "Bearer •••", true), new("Content-Type", "application/json")],
            StatusCode = 200, ReasonPhrase = "OK",
            // The M2LB gateway sends no HSTS or nosniff on any endpoint: one finding per endpoint in «Seen in real use», shown as one card.
            ResponseHeaders = [new("Content-Type", "application/json; charset=utf-8")],
            Timing = new ObservedCallTiming { TotalMs = 120, WaitMs = 95 },
            Sizes = new ObservedCallSizes { ResponseBodyWireBytes = 900, ResponseBodyDecodedBytes = 900 },
        };
    }

    private static string Json(object value) => JsonSerializer.Serialize(value);
    private static ObservedBody JsonBody(string text) => new() { Kind = ObservedBodyKind.Json, MediaType = "application/json", Text = text, ValuesShown = true, JsonValid = true };

    // ── the plan's traffic, case by case ─────────────────────────────────────

    public static List<ObservedCall> AllCalls() =>
    [
        // I14-01: part of a BirkId, any case; the hyphen is sent as typed.
        Search("i01-a", 1, "A", new { birkId = "25-" }, [B0250123, B0250001, B0250002]),
        Search("i01-b", 2, "A", new { birkId = "-012" }, [B0250123]),
        Search("i01-c", 3, "A", new { birkId = "b025-0123" }, [B0250123]),
        // I14-02: «-0001» gives exactly the two BirkIds that contain it.
        Search("i02", 4, "A", new { birkId = "-0001" }, [B0250001, B0260001]),
        // I14-03: BirkId-like text is a BirkId search, other text a name search.
        Search("i03-birk", 5, "A", new { birkId = "B025" }, [B0250123, B0250001, B0250002]),
        Search("i03-name", 6, "A", new { name = "Anne-Marie" }, [B0260001]),
        // I14-04: «ab», «25-» and «-01» are sent; «5», «-», «5-» and «A» are not.
        Search("i04-ab", 7, "A", new { name = "ab" }, []),
        Search("i04-25", 8, "A", new { birkId = "25-" }, [B0250123, B0250001, B0250002]),
        Search("i04-01", 9, "A", new { birkId = "-01" }, [B0250123, B0250001, B0250002]),
        // I14-06 / I14-08: D sees K1; C (no ViewGradertBarn) does not, not even in the count.
        Search("i06-d", 10, "D", new { birkId = "B031" }, [K1]),
        Search("i06-c", 11, "C", new { birkId = "B031" }, []),
        Search("i08-c1", 12, "C", new { name = "Kode" }, []),
        Search("i08-c2", 13, "C", new { birkId = "-0061" }, []),
        // I14-07: A gets T1 as a full row, B as a basic row without BirkId, birth date or person id; F has no SearchBarn.
        Search("i07-a", 14, "A", new { name = "Tora" }, [T1]),
        Search("i07-b", 15, "B", new { name = "Tora" }, [T1], basicFor: [T1]),
        Search("i07-f", 16, "F", new { name = "Tora" }, [], error: "The current user is not authorized to access this resource.", errorCode: "AUTH_NOT_AUTHORIZED"),
        // I14-16: B selects T1: the profile query is refused, with no data about T1.
        BarnProfile("i16-b", 17, "B", T1, allowed: false),
        // I14-09: D (ViewGradertBarn and ViewBarnProfile for K1) gets FULL, E (only ViewGradertBarn) BASIC.
        Search("i09-d", 18, "D", new { birkId = "B031-0061" }, [K1]),
        Search("i09-e", 19, "E", new { birkId = "B031-0061" }, [K1], basicFor: [K1]),
        // I14-17: paging (page 1 has more) and an empty search that is not an error.
        Search("i17-p1", 20, "B", new { name = "Testesen" }, [B0250123, B0250001, B0260001, T1], total: 6, hasMore: true, basicFor: [T1]),
        Search("i17-empty", 21, "B", new { name = "Ingen Slikt" }, []),
        // I14-10: the whole BirkId is sent unchanged, and a name search finds the same child.
        Search("i10-birk", 22, "A", new { birkId = "B014-0053" }, [B0140053]),
        Search("i10-name", 23, "A", new { name = "Kværne" }, [B0140053]),
        // I14-11 / I14-12: the service overview; one child blocked by the WAF until the exception is deployed.
        Tjeneste("i11-ok", 24, B0250123, blocked: false),
        Tjeneste("i12-blocked", 25, B0140053, blocked: true),
        // I14-13 / I14-14 / I14-15: the admin API.
        Admin("i13-admin", 26, "Admin"),
        Admin("i15-a-post", 28, "A", "POST"),
    ];

    /// <summary>The proxy as Endpoint Discovery and «Seen in real use» see it: running, signed in, for this environment.</summary>
    public static LocalHttpsProxyStatus Status(IEnumerable<ObservedCall> calls) => new()
    {
        ProxyListening = true, RuntimeStatus = LocalHttpsProxyRuntimePhase.Running, SessionId = Session, ProfileId = Profile, ContextFingerprint = Fingerprint,
        State = LocalHttpsProxyState.Ready, AuthenticatedCredentialAvailable = true,
        ObservedNetworkEndpoints = calls.Where(c => !c.Resent).GroupBy(c => (c.Method, c.Path, c.GraphQlOperationName)).Select(g =>
        {
            var last = g.MaxBy(c => c.ObservedAt)!;
            return new ObservedNetworkEndpoint
            {
                Provenance = RequestProvenance.ApplicationTraffic, Source = EndpointDiscoverySource.AuthenticatedProxyTraffic, Confidence = ObservedEndpointConfidence.Verified,
                Category = last.GraphQlOperationType != GraphQlOperationType.None ? ObservedTrafficCategory.GraphQl : ObservedTrafficCategory.Rest,
                Scheme = "https", Host = ApiHost, Port = 443, Path = last.Path, Method = last.Method, AuthObserved = true, LastStatus = last.StatusCode, Count = g.Count(),
                OperationType = last.GraphQlOperationType, OperationName = last.GraphQlOperationName,
                FirstObservedAt = g.Min(c => c.ObservedAt), LastObservedAt = last.ObservedAt, PageOrigin = WebOrigin, PagePath = last.PagePath,
            };
        }).ToList(),
    };
}

/// <summary>A Local HTTPS proxy that serves the fixture's calls, records resends and answers them as M2LB would.</summary>
public sealed class Iteration14ProxyApi(List<ObservedCall> calls) : ILocalHttpsProxyApiService
{
    public List<ObservedCall> Calls { get; } = calls;
    public List<ObservedCallResendRequest> Resends { get; } = [];
    /// <summary>I14-12: after the WAF exception is deployed, a resend of the blocked call gets data.</summary>
    public bool WafExceptionDeployed { get; set; }

    public Task<LocalHttpsProxyStatus> GetRuntimeAsync() => Task.FromResult(Iteration14Fixture.Status(Calls));
    public Task<IReadOnlyList<ObservedCall>> ObservedCallsAsync(ObservedCallQuery query) => Task.FromResult<IReadOnlyList<ObservedCall>>(Calls
        .Where(c => c.Host == query.Host && c.Method == query.Method && c.Path == query.Path && (query.OperationName is null || c.GraphQlOperationName == query.OperationName))
        .OrderByDescending(c => c.ObservedAt).Take(10).ToList());
    public Task<ObservedCallsSnapshot> AllObservedCallsAsync(LocalHttpsProxySessionRequest request) =>
        Task.FromResult(new ObservedCallsSnapshot { SessionActive = true, ShowValues = true, Calls = [.. Calls] });
    public Task<ObservedCallValuesState> SetObservedCallValuesAsync(ObservedCallValuesRequest request) => Task.FromResult(new ObservedCallValuesState(request.ShowValues, "ok"));

    public Task<ObservedCallResendResult> ResendObservedCallAsync(ObservedCallResendRequest request)
    {
        Resends.Add(request);
        var minute = 40 + Resends.Count;
        ObservedCall answer;
        if (request.Url.EndsWith(Iteration14Fixture.TjenesteGraphQl, StringComparison.Ordinal))
            answer = Iteration14Fixture.Tjeneste($"resend-{Resends.Count}", minute, Iteration14Fixture.B0140053, blocked: !WafExceptionDeployed, resent: true);
        else if (request.Url.EndsWith(Iteration14Fixture.AdminUsers, StringComparison.Ordinal))
            answer = Iteration14Fixture.Admin($"resend-{Resends.Count}", minute, "A", request.Method, resent: true);
        else
        {
            // I14-05: the person API itself refuses a search text shorter than 2 letters or digits.
            using var vars = System.Text.Json.JsonDocument.Parse(request.GraphQlVariablesJson ?? "{}");
            var criteria = vars.RootElement.GetProperty("criteria");
            var birk = criteria.TryGetProperty("birkId", out var b) ? b.GetString() : null;
            var name = criteria.TryGetProperty("name", out var n) ? n.GetString() : null;
            var tooShort = birk is not null ? birk.Count(char.IsLetterOrDigit) < 2 : (name?.Trim().Length ?? 0) < 2;
            answer = (tooShort
                ? Iteration14Fixture.Search($"resend-{Resends.Count}", minute, "A", birk is not null ? (object)new { birkId = birk } : new { name = name ?? "" }, [],
                    error: birk is not null ? "BirkId search requires at least 2 letters or digits." : "Name search requires at least 2 characters.", errorCode: "VALIDATION")
                : Iteration14Fixture.Search($"resend-{Resends.Count}", minute, "A", new { birkId = birk }, [Iteration14Fixture.B0250123])) with { Resent = true };
        }
        Calls.Add(answer);
        return Task.FromResult(new ObservedCallResendResult(true, "Sent.", answer));
    }

    // Not used by these components.
    public Task<LocalHttpsProxyStatus> LaunchEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request) => throw new NotSupportedException();
    public Task<LocalHttpsProxyStatus> RestartEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request) => throw new NotSupportedException();
    public Task<LocalHttpsProxyStatus> CheckCompatibilityAsync(LocalHttpsProxyScopeRequest request) => throw new NotSupportedException();
    public Task<LocalHttpsProxyStatus> StartAsync(LocalHttpsProxyScopeRequest request) => throw new NotSupportedException();
    public Task<LocalHttpsProxyStatus> StatusAsync(LocalHttpsProxySessionRequest request) => GetRuntimeAsync();
    public Task<LocalHttpsProxyStatus> StopAsync(LocalHttpsProxySessionRequest request) => throw new NotSupportedException();
    public Task<ProxyCertificateStatus> InstallCertificateAsync() => throw new NotSupportedException();
    public Task<ProxyCertificateStatus> RemoveCertificateAsync() => throw new NotSupportedException();
    public Task<AuthenticatedApiExecutionResult> ExecuteRestAsync(AuthenticatedRestRequest request) => throw new NotSupportedException();
    public Task<AuthenticatedApiExecutionResult> ExecuteGraphQlAsync(AuthenticatedGraphQlRequest request) => throw new NotSupportedException();
}
