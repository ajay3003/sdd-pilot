using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// The ID-porten TEST client and the synthetic reporter of an unattended integration run, read only from environment variables that the
/// pipeline maps from its Library variable group (the same client and reporter as IQR's Altinn test configuration, decision 5). The values are
/// never written, logged or returned: <see cref="ToString"/> and every problem text name the variables, never their values.
/// </summary>
public sealed class E2eIdPortenTestSettings
{
    public const string ClientIdVariable = "IDPORTEN_TEST_CLIENT_ID";
    public const string ClientSecretVariable = "IDPORTEN_TEST_CLIENT_SECRET";
    public const string RedirectUriVariable = "IDPORTEN_TEST_REDIRECT_URI";
    public const string ScopesVariable = "IDPORTEN_TEST_SCOPES";
    public const string ReporterVariable = "IDPORTEN_TEST_REPORTER_PID";
    public const string AcrVariable = "IDPORTEN_TEST_ACR";
    /// <summary>The default name of the variable that holds the synthetic child's identifier (BirkNext writes the name into qa.json).</summary>
    public const string ChildVariable = "E2E_INTEGRATION_CHILD_PID";

    /// <summary>Every variable an integration run reads, secret ones marked (for the pipeline's env mapping and the README).</summary>
    public static readonly IReadOnlyList<(string Name, bool Secret)> Variables =
    [
        (ClientIdVariable, false), (ClientSecretVariable, true), (RedirectUriVariable, false), (ScopesVariable, false), (ReporterVariable, true), (AcrVariable, false),
    ];

    public static readonly IReadOnlyList<string> AcrValues = ["idporten-loa-substantial", "idporten-loa-high"];

    private E2eIdPortenTestSettings(string clientId, string secret, Uri redirect, IReadOnlyList<string> scopes, string reporter, string acr)
    {
        ClientId = clientId; Secret = secret; Redirect = redirect; Scopes = scopes; Reporter = reporter; Acr = acr;
    }

    internal string ClientId { get; }
    internal string Secret { get; }
    internal Uri Redirect { get; }
    internal IReadOnlyList<string> Scopes { get; }
    internal string Reporter { get; }
    internal string Acr { get; }

    /// <summary>The reporter's identifier, only to compare it with the child's (never shown).</summary>
    public bool IsReporter(string? identifier) => identifier is { Length: > 0 } && string.Equals(identifier.Trim(), Reporter, StringComparison.Ordinal);

    public override string ToString() => $"ID-porten TEST-klient fra {ClientIdVariable}, innsender fra {ReporterVariable} (verdiene vises aldri)";

    /// <summary>
    /// A variable's value, or null when it is not set. Azure Pipelines leaves «$(NAME)» as literal text when the group has no such variable, so
    /// that counts as not set.
    /// </summary>
    public static string? Read(Func<string, string?> environment, string name) =>
        environment(name) is { Length: > 0 } v && v.Trim() is { Length: > 0 } t && !(t.StartsWith("$(", StringComparison.Ordinal) && t.EndsWith(')')) ? t : null;

    /// <summary>The settings, or null with every problem (each names its variable, never a value).</summary>
    public static E2eIdPortenTestSettings? FromEnvironment(Func<string, string?> environment, out IReadOnlyList<string> problems)
    {
        var list = new List<string>();
        string? Value(string name) => Read(environment, name);
        var clientId = Value(ClientIdVariable);
        var secret = Value(ClientSecretVariable);
        var redirectText = Value(RedirectUriVariable);
        var scopes = (Value(ScopesVariable) ?? "").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).ToList();
        var reporter = Value(ReporterVariable);
        var acr = Value(AcrVariable) ?? AcrValues[0];
        if (clientId is null) list.Add($"{ClientIdVariable} er ikke satt (ID-porten TEST-klienten fra IQR › Altinn-testkonfigurasjon).");
        if (secret is null) list.Add($"{ClientSecretVariable} er ikke satt: legg klienthemmeligheten inn som hemmelig verdi i variabelgruppen.");
        Uri? redirect = null;
        if (redirectText is null) list.Add($"{RedirectUriVariable} er ikke satt (den registrerte redirect-adressen til ID-porten TEST-klienten).");
        else if (!Uri.TryCreate(redirectText, UriKind.Absolute, out redirect) || !string.IsNullOrEmpty(redirect.UserInfo) || redirect.Fragment.Length > 0
            || !(redirect.Scheme == Uri.UriSchemeHttps || (redirect.Scheme == Uri.UriSchemeHttp && redirect.IsLoopback)))
        { list.Add($"{RedirectUriVariable} må være en https-adresse (eller http på localhost) uten brukernavn eller fragment."); redirect = null; }
        if (!scopes.Contains("openid", StringComparer.Ordinal)) list.Add($"{ScopesVariable} må inneholde openid (scopes fra IQR › Altinn-testkonfigurasjon).");
        if (reporter is null) list.Add($"{ReporterVariable} er ikke satt: legg identifikatoren til den syntetiske innsenderen inn som hemmelig verdi i variabelgruppen.");
        else if (!E2eSyntheticPerson.IsSynthetic(reporter)) list.Add($"{ReporterVariable} er ikke en syntetisk TestID-identifikator (Test-Norge, måned + 80).");
        if (!AcrValues.Contains(acr, StringComparer.Ordinal)) list.Add($"{AcrVariable} må være {string.Join(" eller ", AcrValues)}.");
        problems = list;
        return list.Count == 0 ? new E2eIdPortenTestSettings(clientId!, secret!, redirect!, scopes, reporter!, acr) : null;
    }
}

/// <summary>An Altinn TT02 token for the synthetic reporter, or a block (cause + plain sentence). Never written or logged.</summary>
public interface IE2eAltinnTokenSource
{
    Task<E2eToken> GetAsync(CancellationToken ct);
}

/// <summary>
/// Unattended reporter sign-in, written to the same rules as BirkNext's <c>UnattendedIdPortenTestAuthentication</c> (ID-porten TEST's
/// documented headless login for API testing): discovery pinned to ID-porten TEST; an authorization-code request with PKCE (S256), state, nonce,
/// acr_values and <c>login_hint=testid:&lt;identifier&gt;_&lt;level&gt;</c>, sent with redirects off; the 302 is read (registered redirect URI,
/// state, issuer) and never followed; the code is exchanged once with client_secret_basic; the id_token is checked (issuer, audience, nonce,
/// amr TestID, the configured reporter); then the ID-porten access token is exchanged for an Altinn TT02 token. One token per run, held in
/// memory. Every request passes <see cref="E2eAltinnGuardHandler"/>. Tokens, code, verifier and login_hint are never written.
/// </summary>
public sealed class E2eIdPortenTestSignIn(HttpClient guarded, E2eIdPortenTestSettings settings) : IE2eAltinnTokenSource
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private E2eToken? _held;

    public async Task<E2eToken> GetAsync(CancellationToken ct)
    {
        if (_held is { Value: not null } held) return held;
        await _gate.WaitAsync(ct);
        try { return _held is { Value: not null } again ? again : _held = await AcquireAsync(ct); }
        catch (E2eAltinnRefusedException e) { return E2eToken.Blocked(E2eBlockCause.Environment, e.Message); }
        catch (HttpRequestException) { return E2eToken.Blocked(E2eBlockCause.QaUnreachable, "ID-porten TEST eller Altinn TT02 kunne ikke nås."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return E2eToken.Blocked(E2eBlockCause.QaUnreachable, "ID-porten TEST eller Altinn TT02 svarte ikke i tide."); }
        catch (JsonException) { return E2eToken.Blocked(E2eBlockCause.SignIn, "ID-porten TEST svarte med et dokument som ikke kan leses."); }
        finally { _gate.Release(); }
    }

    private static E2eToken Fail(string text) => E2eToken.Blocked(E2eBlockCause.SignIn, text);

    private async Task<E2eToken> AcquireAsync(CancellationToken ct)
    {
        // Discovery, pinned: the issuer must be ID-porten TEST and both endpoints ID-porten TEST hosts.
        Uri authorizationEndpoint, tokenEndpoint;
        using (var response = await guarded.GetAsync(E2eAltinnGuard.IdPortenTestDiscovery, ct))
        {
            if (!response.IsSuccessStatusCode) return Fail($"ID-porten TEST discovery svarte HTTP {(int)response.StatusCode}.");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            if (!string.Equals(root.TryGetProperty("issuer", out var issuer) ? issuer.GetString()?.TrimEnd('/') : null, E2eAltinnGuard.IdPortenTestIssuer, StringComparison.Ordinal))
                return Fail("Discovery-dokumentet er ikke ID-porten TEST sitt (feil issuer).");
            Uri? Endpoint(string name) => root.TryGetProperty(name, out var v) && Uri.TryCreate(v.GetString(), UriKind.Absolute, out var u) && E2eAltinnGuard.IsIdPortenTestHost(u) ? u : null;
            if (Endpoint("authorization_endpoint") is not { } a || Endpoint("token_endpoint") is not { } t) return Fail("ID-porten TEST discovery har ingen godkjente endepunkter.");
            var methods = root.TryGetProperty("token_endpoint_auth_methods_supported", out var m) && m.ValueKind == JsonValueKind.Array ? m.EnumerateArray().Select(x => x.GetString()).ToList() : [];
            if (!methods.Contains("client_secret_basic")) return Fail("ID-porten TEST tilbyr ikke client_secret_basic, som den hodeløse innloggingen bruker.");
            (authorizationEndpoint, tokenEndpoint) = (a, t);
        }

        // 1. The headless authorization request: fresh state, nonce and PKCE, never leaving this method except to ID-porten.
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var state = Base64Url(RandomNumberGenerator.GetBytes(32));
        var nonce = Base64Url(RandomNumberGenerator.GetBytes(32));
        var query = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"), new("client_id", settings.ClientId), new("redirect_uri", settings.Redirect.ToString()),
            new("scope", string.Join(' ', settings.Scopes)), new("state", state), new("nonce", nonce), new("acr_values", settings.Acr),
            new("code_challenge", Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))), new("code_challenge_method", "S256"),
            new("login_hint", $"testid:{settings.Reporter}_{settings.Acr}"),
        };
        var authorize = new Uri($"{authorizationEndpoint.GetLeftPart(UriPartial.Path)}?{string.Join('&', query.Select(q => $"{Uri.EscapeDataString(q.Key)}={Uri.EscapeDataString(q.Value)}"))}");
        Uri location;
        using (var response = await guarded.GetAsync(authorize, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect))
                return Fail($"ID-porten TEST logget ikke inn den syntetiske innsenderen (HTTP {(int)response.StatusCode}, ingen videresending). Sjekk klienten, scopes, innsenderen og sikkerhetsnivået.");
            if (response.Headers.Location is not { } raw) return Fail("ID-porten TEST videresendte uten adresse.");
            location = raw.IsAbsoluteUri ? raw : new Uri(authorizationEndpoint, raw);
        }

        // 2. The redirect is read, never followed.
        if (!SameEndpoint(location, settings.Redirect)) return Fail("ID-porten TEST videresendte til en annen adresse enn den registrerte; den ble ikke fulgt.");
        var parameters = ParseQuery(location.Query);
        string? Param(string name) => parameters.TryGetValue(name, out var v) ? v : null;
        if (Param("error") is { } error) return Fail($"ID-porten TEST avviste innloggingen ({SafeCode(error)}).");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Param("state") ?? ""), Encoding.ASCII.GetBytes(state)))
            return Fail("Svaret har en annen state enn forespørselen; koden ble ikke brukt.");
        if (Param("iss") is { } iss && !string.Equals(iss.TrimEnd('/'), E2eAltinnGuard.IdPortenTestIssuer, StringComparison.Ordinal))
            return Fail("Svaret oppgir en annen utsteder enn ID-porten TEST; koden ble ikke brukt.");
        if (Param("code") is not { Length: > 0 } code) return Fail("ID-porten TEST ga ingen autorisasjonskode.");

        // 3. The code is exchanged exactly once, with client_secret_basic and the PKCE verifier.
        string accessToken;
        using (var request = new HttpRequestMessage(HttpMethod.Post, tokenEndpoint))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(settings.ClientId)}:{Uri.EscapeDataString(settings.Secret)}")));
            request.Content = new FormUrlEncodedContent(
            [
                new("grant_type", "authorization_code"), new("code", code), new("redirect_uri", settings.Redirect.ToString()),
                new("client_id", settings.ClientId), new("code_verifier", verifier),
            ]);
            using var response = await guarded.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return Fail($"ID-porten TEST avviste token-forespørselen (HTTP {(int)response.StatusCode}).");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("access_token", out var access) || access.GetString() is not { Length: > 0 } value)
                return Fail("ID-porten TEST ga ingen access token.");
            if (IdTokenProblem(root.TryGetProperty("id_token", out var id) ? id.GetString() : null, settings.ClientId, nonce, settings.Reporter) is { } problem) return Fail(problem);
            accessToken = value;
        }

        // 4. The ID-porten access token (not the id_token) for an Altinn TT02 token.
        using var exchange = new HttpRequestMessage(HttpMethod.Get, E2eAltinnGuard.TokenExchange);
        exchange.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var exchanged = await guarded.SendAsync(exchange, ct);
        if (!exchanged.IsSuccessStatusCode)
            return Fail(exchanged.StatusCode == HttpStatusCode.Unauthorized
                ? "Altinn TT02 avviste ID-porten TEST-tokenet (HTTP 401). Den syntetiske innsenderen har kanskje ingen Altinn-profil i TT02."
                : $"Altinn TT02 avviste token-vekslingen (HTTP {(int)exchanged.StatusCode}).");
        var altinn = (await exchanged.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
        return altinn.Length == 0 || altinn.Any(char.IsWhiteSpace) ? Fail("Altinn TT02 ga ingen token.") : new E2eToken(altinn);
    }

    /// <summary>
    /// The id_token's claims (it came straight from the TEST token endpoint over TLS): issuer, audience, nonce, amr=TestID and the configured
    /// reporter. The same rule as BirkNext's <c>UnattendedIdPortenTestAuthentication.IdTokenProblem</c> (contract test); null when it holds.
    /// </summary>
    public static string? IdTokenProblem(string? idToken, string clientId, string nonce, string expectedPid)
    {
        var parts = idToken?.Split('.');
        if (parts is not { Length: 3 }) return "ID-porten TEST ga ingen id_token; personen kan ikke sjekkes.";
        JsonElement claims;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=')));
            claims = json.RootElement.Clone();
        }
        catch (Exception e) when (e is FormatException or JsonException) { return "ID-porten TEST ga en id_token som ikke kan leses."; }
        static IEnumerable<string> Values(JsonElement claims, string name) => !claims.TryGetProperty(name, out var value) ? []
            : value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(item => item.GetString() ?? "") : [value.GetString() ?? ""];
        if (!Values(claims, "iss").Select(i => i.TrimEnd('/')).Contains(E2eAltinnGuard.IdPortenTestIssuer, StringComparer.Ordinal)) return "id_token er ikke utstedt av ID-porten TEST.";
        if (!Values(claims, "aud").Contains(clientId, StringComparer.Ordinal)) return "id_token er ikke til denne klienten.";
        if (!Values(claims, "nonce").Contains(nonce, StringComparer.Ordinal)) return "id_token har ikke denne forespørselens nonce.";
        if (!Values(claims, "amr").Contains("TestID", StringComparer.Ordinal)) return "id_token viser ikke en TestID-innlogging (amr=TestID); bare syntetiske TestID-innsendere er tillatt.";
        if (!Values(claims, "pid").Contains(expectedPid, StringComparer.Ordinal)) return "id_token gjelder en annen person enn den syntetiske innsenderen.";
        return null;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var name = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            var value = parts.Length == 2 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
            if (!seen.Add(name)) { map.Remove(name); continue; } // a repeated parameter is not trusted
            map[name] = value;
        }
        return map;
    }

    private static bool SameEndpoint(Uri actual, Uri expected) =>
        actual.IsAbsoluteUri && actual.Scheme == expected.Scheme && string.Equals(actual.Host, expected.Host, StringComparison.OrdinalIgnoreCase)
        && actual.Port == expected.Port && actual.AbsolutePath == expected.AbsolutePath && string.IsNullOrEmpty(actual.UserInfo);

    private static string SafeCode(string error) => error.Length <= 40 && error.All(c => char.IsAsciiLetterLower(c) || c == '_') ? error : "feil";

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
