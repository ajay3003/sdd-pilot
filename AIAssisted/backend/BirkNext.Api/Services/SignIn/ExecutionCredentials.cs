using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.ContractAnalysis;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.ExecutionEvidence;
using Microsoft.AspNetCore.DataProtection;

namespace BirkNext.Api.Services.ExecutionEvidence;

/// <summary>
/// Unattended API service credentials, one per Target Environment: OAuth2 client credentials (token endpoint, client id, scope, client secret) or
/// an API key (header name, key). Same storage rule as the unattended browser login: configuration in a JSON file without secrets, the secret
/// encrypted with ASP.NET Core Data Protection (a key ring dedicated to this purpose; on Windows the keys are DPAPI-protected for the current
/// user) under the backend's App_Data — never appsettings, the database, Test Data or evidence. Secrets are never returned.
/// </summary>
public sealed partial class ApiServiceCredentialStore
{
    public const string ProtectionPurpose = "BirkNext.ApiServiceCredential.Secret.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static readonly string[] ForbiddenHeaders = ["authorization", "cookie", "host", "content-type", "content-length", "proxy-authorization", "x-birknext-execution-id"];
    [GeneratedRegex("^[A-Za-z0-9-]{1,64}$")] private static partial Regex HeaderName();
    private readonly string _directory;
    private readonly string _settingsPath;
    private readonly IDataProtector _protector;
    private readonly object _gate = new();

    /// <summary>One credential: the environment's own (<see cref="ApiArea"/> null) or one API area's (2026-12-11, a path prefix).</summary>
    private sealed record Entry(string EnvironmentId, ExecutionAuthenticationKind Kind, string? TokenUrl, string? ClientId, string? Scope, string? HeaderName, int Version, DateTimeOffset UpdatedAt,
        string? ApiArea = null);

    [GeneratedRegex(@"^(/[A-Za-z0-9._~-]+)+$")] private static partial Regex AreaPattern();

    /// <summary>«/api/skole/v1/utdanning» from what a tester writes («api/skole/v1/utdanning/», a full URL); null for empty; a problem text when it is
    /// not a plain path.</summary>
    public static (string? Area, string? Problem) NormalizeArea(string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) return (null, null);
        if (Uri.TryCreate(text, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https") text = absolute.AbsolutePath;
        text = "/" + text.Trim('/');
        if (text == "/") return (null, null);
        return text.Length <= 200 && AreaPattern().IsMatch(text) ? (text, null)
            : (null, "API area: a plain path such as /api/skole/v1/utdanning (letters, digits, '-', '.', '_', '~').");
    }

    /// <summary>Whether <paramref name="path"/> is in <paramref name="area"/> (the area itself or below it; segment boundary, case-insensitive).</summary>
    public static bool InArea(string area, string path) =>
        path.Equals(area, StringComparison.OrdinalIgnoreCase) || path.StartsWith(area + "/", StringComparison.OrdinalIgnoreCase);

    private static string Key(string environmentId, string? area) => area is null ? environmentId : $"{environmentId}|{area.ToLowerInvariant()}";

    public ApiServiceCredentialStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _directory = directory;
        _settingsPath = System.IO.Path.Combine(directory, "api-service-credentials.json");
        var provider = DataProtectionProvider.Create(new DirectoryInfo(System.IO.Path.Combine(directory, "keys")), builder =>
        {
            builder.SetApplicationName("BirkNext.ApiServiceCredential");
            if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi();
        });
        _protector = provider.CreateProtector(ProtectionPurpose);
    }

    public static string DefaultDirectory(IHostEnvironment environment) => System.IO.Path.Combine(BirkNext.Api.Services.AppDataLocation.Root(environment), "api-service-credentials");

    public IReadOnlyList<ApiServiceCredentialView> List() { lock (_gate) return [.. Load().Values.Select(View)]; }
    /// <summary>Every credential of one environment: its own first, then the API areas.</summary>
    public IReadOnlyList<ApiServiceCredentialView> List(string environmentId)
    {
        lock (_gate) return [.. Load().Values.Where(e => e.EnvironmentId == environmentId).OrderBy(e => e.ApiArea is not null).ThenBy(e => e.ApiArea, StringComparer.OrdinalIgnoreCase).Select(View)];
    }
    /// <summary>The environment's own credential (every API), or one API area's when <paramref name="area"/> is given.</summary>
    public ApiServiceCredentialView? Get(string environmentId, string? area = null)
    {
        lock (_gate) return Load().TryGetValue(Key(environmentId, NormalizeArea(area).Area), out var e) ? View(e) : null;
    }
    /// <summary>The credential a call to <paramref name="url"/> uses: the longest API area that contains its path, else the environment's own.</summary>
    public ApiServiceCredentialView? For(string environmentId, string? url)
    {
        var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath.TrimEnd('/') : "";
        lock (_gate)
        {
            var all = Load().Values.Where(e => e.EnvironmentId == environmentId).ToList();
            var area = all.Where(e => e.ApiArea is { } a && InArea(a, path)).OrderByDescending(e => e.ApiArea!.Length).FirstOrDefault();
            return (area ?? all.FirstOrDefault(e => e.ApiArea is null)) is { } hit ? View(hit) : null;
        }
    }

    public (ApiServiceCredentialView? View, string? Error) Save(ApiServiceCredentialSave save, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(save.EnvironmentId) || save.EnvironmentId.Length > 200) return (null, "Select a Target Environment.");
        var (area, areaProblem) = NormalizeArea(save.ApiArea);
        if (areaProblem is not null) return (null, areaProblem);
        var key = Key(save.EnvironmentId, area);
        if (save.Kind is not (ExecutionAuthenticationKind.ClientCredentials or ExecutionAuthenticationKind.ApiKey))
            return (null, "An unattended API credential is OAuth2 client credentials or an API key.");
        lock (_gate)
        {
            var all = Load();
            all.TryGetValue(key, out var existing);
            var secret = string.IsNullOrEmpty(save.Secret) ? null : save.Secret;
            if (secret is null && (existing is null || existing.Kind != save.Kind || !File.Exists(SecretPath(save.EnvironmentId, area))))
                return (null, save.Kind == ExecutionAuthenticationKind.ApiKey ? "Enter the API key." : "Enter the client secret.");
            if (secret is { Length: > 4096 }) return (null, "The secret is too long.");
            if (save.Kind == ExecutionAuthenticationKind.ClientCredentials)
            {
                if (TokenEndpointProblem(save.TokenUrl) is { } problem) return (null, problem);
                if (string.IsNullOrWhiteSpace(save.ClientId) || save.ClientId.Length > 200) return (null, "Enter the client id.");
                if (save.Scope is { Length: > 500 }) return (null, "The scope is too long.");
            }
            else if (save.HeaderName is not { } header || !HeaderName().IsMatch(header) || ForbiddenHeaders.Contains(header.ToLowerInvariant()))
                return (null, "The API key header is a plain header name (letters, digits, '-') and not Authorization, Cookie, Host or a content header.");
            var entry = new Entry(save.EnvironmentId, save.Kind, save.Kind == ExecutionAuthenticationKind.ClientCredentials ? save.TokenUrl!.Trim() : null,
                save.Kind == ExecutionAuthenticationKind.ClientCredentials ? save.ClientId!.Trim() : null, save.Kind == ExecutionAuthenticationKind.ClientCredentials ? save.Scope?.Trim() : null,
                save.Kind == ExecutionAuthenticationKind.ApiKey ? save.HeaderName : null, (existing?.Version ?? 0) + 1, now, area);
            if (secret is not null) Write(SecretPath(save.EnvironmentId, area), _protector.Protect(secret));
            all[key] = entry;
            Write(_settingsPath, JsonSerializer.Serialize(all.Values.ToList(), Json));
            return (View(entry), null);
        }
    }

    public bool Delete(string environmentId, string? area = null)
    {
        area = NormalizeArea(area).Area;
        lock (_gate)
        {
            var all = Load();
            if (!all.Remove(Key(environmentId, area))) return false;
            if (File.Exists(SecretPath(environmentId, area))) File.Delete(SecretPath(environmentId, area));
            Write(_settingsPath, JsonSerializer.Serialize(all.Values.ToList(), Json));
            return true;
        }
    }

    /// <summary>The decrypted secret for one execution (backend memory only). Null when none is stored or it cannot be decrypted here.</summary>
    internal string? ReadSecret(string environmentId, string? area = null)
    {
        string text;
        lock (_gate) { if (!File.Exists(SecretPath(environmentId, area))) return null; text = File.ReadAllText(SecretPath(environmentId, area)); }
        try { return _protector.Unprotect(text); } catch (CryptographicException) { return null; }
    }

    /// <summary>A token endpoint is fetched by the backend, so it follows the contract-source policy and, for plain HTTP, must be loopback.</summary>
    public static string? TokenEndpointProblem(string? url)
    {
        var (uri, problem) = ContractSourcePolicy.Validate(url);
        if (uri is null) return "Token endpoint: " + problem;
        return uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback ? null : "Token endpoint: plain HTTP is allowed only for a loopback address; use HTTPS.";
    }

    public static string Reference(string environmentId, ExecutionAuthenticationKind kind, int version, string? area = null) =>
        $"api-credential:{environmentId}:{kind}:v{version}{(area is null ? "" : "@" + area)}";

    private static ApiServiceCredentialView View(Entry e) => new(e.EnvironmentId, e.Kind, Reference(e.EnvironmentId, e.Kind, e.Version, e.ApiArea), e.TokenUrl, e.ClientId, e.Scope, e.HeaderName,
        true, e.Version, e.UpdatedAt, e.ApiArea);

    private Dictionary<string, Entry> Load()
    {
        if (!File.Exists(_settingsPath)) return new(StringComparer.Ordinal);
        try
        {
            var all = new Dictionary<string, Entry>(StringComparer.Ordinal);
            foreach (var e in JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_settingsPath), Json) ?? []) all[Key(e.EnvironmentId, e.ApiArea)] = e;
            return all;
        }
        catch (JsonException) { return new(StringComparer.Ordinal); }
    }

    /// <summary>The environment's own secret keeps its file name from before API areas (2026-12-11); an area's secret is named by environment and area.</summary>
    private string SecretPath(string environmentId, string? area = null) =>
        System.IO.Path.Combine(_directory, $"secret-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Key(environmentId, area))))[..16].ToLowerInvariant()}.bin");

    private static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, text);
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Whether a run's credential can be used for a target now (null problem = usable). From the common sign-in engine.</summary>
public sealed record ApiCredentialPrepared(string Mode, string Reference, string? Problem);

/// <summary>
/// The outcome of applying a run's credential to one attempt. <see cref="Session"/> names the credential instance used without its value
/// ("attended-session:{env}#g2" = the second credential observed for the environment; "api-credential:…:v1#t3" = the third token obtained
/// for that configuration). <see cref="Identity"/> is the non-reversible identity reference of an attended session.
/// </summary>
public sealed record ApiCredentialApplied(IReadOnlyList<string> Headers, string? Problem, string? Session = null, string? Identity = null, bool SessionUnavailable = false);

/// <summary>
/// Part of the common sign-in engine (<see cref="BirkNext.Api.Services.SignIn.RuntimeSignInEngine"/>, 2026-12-14): tools ask the engine, which
/// uses this resolver for the credential itself. Resolves and applies the credential of a run inside the backend. Attended: the Local HTTPS proxy credential of the run's own Target Environment
/// profile (HTTPS + approved authorities only; re-validated per attempt). Unattended: the environment's API service credential — an OAuth2
/// client-credentials token (fetched by the backend, cached in memory until shortly before it expires) or an API key — sent only over HTTPS, or
/// over HTTP to a loopback target of a Local environment. The value never leaves the request: evidence records the header as redacted and the
/// run records only the configuration reference.
/// </summary>
public sealed class ExecutionCredentialResolver(TransientAuthenticatedApiContextStore? attended, ApiServiceCredentialStore? service, IHttpClientFactory http,
    TimeProvider? clock = null, ILogger<ExecutionCredentialResolver>? logger = null, BirkNext.Api.Services.SignIn.IUnattendedApiTokens? unattendedTokens = null)
{
    public const string TokenClientName = "api-service-token";
    public const int MaxTokenResponseBytes = 64 * 1024;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt, int Acquisition)> Tokens = new();
    // One token request at a time per credential: concurrent calls of a run (or of parallel runs) wait for it instead of each requesting a token.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> TokenGates = new();
    private static readonly ConcurrentDictionary<string, int> Acquisitions = new();


    public static string Label(ExecutionAuthenticationKind kind) => kind switch
    {
        ExecutionAuthenticationKind.AttendedSession => "Attended: the tester's own session (Local HTTPS proxy)",
        ExecutionAuthenticationKind.ClientCredentials => "Unattended: OAuth2 client credentials",
        ExecutionAuthenticationKind.ApiKey => "Unattended: API key",
        ExecutionAuthenticationKind.UnattendedLogin => "Unattended: the automation identity's login (unattended login)",
        _ => "None",
    };

    /// <summary>The API credential a call to <paramref name="target"/> uses (2026-12-11: the longest matching API area, else the environment's own).</summary>
    private ApiServiceCredentialView? Credential(ExecutionRunRequest r, Uri target) => service?.For(r.EnvironmentId, target.AbsoluteUri);

    public static ExecutionAuthenticationKind Effective(ExecutionRunRequest r) =>
        r.Authentication != ExecutionAuthenticationKind.None ? r.Authentication : r.UseTargetAuthentication ? ExecutionAuthenticationKind.AttendedSession : ExecutionAuthenticationKind.None;

    /// <summary>Whether the run's credential can be used for <paramref name="origin"/> now (null problem = usable). Checked before anything is sent.</summary>
    public ApiCredentialPrepared Prepare(ExecutionRunRequest r, Uri origin)
    {
        var kind = Effective(r);
        switch (kind)
        {
            case ExecutionAuthenticationKind.None: return new("None", "none", null);
            case ExecutionAuthenticationKind.UnattendedLogin:
            {
                var reference = $"unattended-login:{r.EnvironmentId}";
                if (unattendedTokens is null) return new(Label(kind), reference, "Unattended login is not available in this BirkNext instance.");
                if (origin.Scheme != Uri.UriSchemeHttps) return new(Label(kind), reference, "The unattended login's sign-in is sent only over HTTPS.");
                var applies = unattendedTokens.For(r.TargetUrl ?? "");
                return new(Label(kind), applies.Identity is { } who ? $"{reference}:{who}" : reference, applies.Applies ? null : applies.Reason);
            }
            case ExecutionAuthenticationKind.AttendedSession:
            {
                var reference = $"attended-session:{r.EnvironmentId}";
                if (attended is null) return new(Label(kind), reference, "The Local HTTPS proxy credential store is not available in this BirkNext instance.");
                if (r.ProfileId is not { Length: > 0 } profile || r.ContextFingerprint is not { Length: > 0 } fingerprint)
                    return new(Label(kind), reference, "The Target Environment's proxy identity was not sent with the run.");
                if (!string.Equals(profile, r.EnvironmentId, StringComparison.Ordinal))
                    return new(Label(kind), reference, "The attended session belongs to another Target Environment than this run.");
                if (attended.Describe(profile, fingerprint) is null)
                    return new(Label(kind), reference, "No attended session: sign in to the application through the Local HTTPS proxy, then run again.");
                return ((ITransientCredentialSink)attended).ScopeOf(profile, fingerprint)?.ContainsUri(origin) == true
                    ? new(Label(kind), reference, null)
                    : new(Label(kind), reference, "The attended session covers only HTTPS hosts approved for this Target Environment; this target is not one of them.");
            }
            default:
            {
                var view = Credential(r, origin);
                var reference = view is null ? $"api-credential:{r.EnvironmentId}:{kind}:none" : view.Reference;
                if (view is null) return new(Label(kind), reference, "No unattended API credential is configured for this Target Environment.");
                if (view.Kind != kind) return new(Label(kind), reference, $"The configured unattended credential is {Label(view.Kind)}, not {Label(kind)}.");
                if (origin.Scheme != Uri.UriSchemeHttps && !(origin.IsLoopback && string.Equals(r.EnvironmentType, "Local", StringComparison.OrdinalIgnoreCase)))
                    return new(Label(kind), reference, "Unattended credentials are sent only over HTTPS (plain HTTP only to a loopback target of a Local environment).");
                return new(Label(kind), reference, null);
            }
        }
    }

    /// <summary>Applies the run's credential to one attempt: the header names set (for redaction) and the credential instance used, or the reason
    /// it could not be applied. <see cref="ApiCredentialApplied.SessionUnavailable"/> marks an attended session that is missing or expired (renewable by signing in).</summary>
    public async Task<ApiCredentialApplied> ApplyAsync(ExecutionRunRequest r, HttpRequestMessage message, CancellationToken ct)
    {
        var kind = Effective(r);
        if (kind == ExecutionAuthenticationKind.None) return new([], null);
        if (Prepare(r, message.RequestUri!) is { Problem: { } problem })
            return new([], problem, SessionUnavailable: kind == ExecutionAuthenticationKind.AttendedSession && attended is not null
                && r.ProfileId is { Length: > 0 } && r.ContextFingerprint is { Length: > 0 } && attended.Describe(r.ProfileId, r.ContextFingerprint) is null);
        switch (kind)
        {
            case ExecutionAuthenticationKind.AttendedSession:
                return ((ITransientCredentialSink)attended!).TryApply(r.ProfileId!, r.ContextFingerprint!, message, out var stamp) && stamp is not null
                    ? new(["Authorization"], null, $"attended-session:{r.EnvironmentId}#g{stamp.Generation}", stamp.Identity)
                    : new([], "The attended session expired or no longer covers this host.", SessionUnavailable: true);
            case ExecutionAuthenticationKind.UnattendedLogin:
            {
                // The bearer the application sends to this very API after the unattended sign-in (memory only, renewed before it expires).
                var (token, tokenProblem) = await unattendedTokens!.GetAsync(r.TargetUrl!, message.RequestUri!, ct);
                if (token is null) return new([], tokenProblem ?? "The unattended login gave no sign-in for this API.");
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return new(["Authorization"], null, $"unattended-login:{r.EnvironmentId}", unattendedTokens.For(r.TargetUrl!).Identity);
            }
            case ExecutionAuthenticationKind.ApiKey:
            {
                var view = Credential(r, message.RequestUri!)!;
                if (service!.ReadSecret(r.EnvironmentId, view.ApiArea) is not { } key) return new([], "The API key cannot be decrypted on this machine; save it again.");
                message.Headers.TryAddWithoutValidation(view.HeaderName!, key);
                return new([view.HeaderName!], null, view.Reference);
            }
            default:
            {
                var view = Credential(r, message.RequestUri!)!;
                var (token, tokenProblem, acquisition) = await TokenAsync(view, ct);
                if (token is null) return new([], tokenProblem);
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return new(["Authorization"], null, $"{view.Reference}#t{acquisition}");
            }
        }
    }

    /// <summary>OAuth2 client-credentials token for the environment (RFC 6749 § 4.4), memory-only, reused until 30 s before expiry. Single-flight per
    /// credential: concurrent callers wait for one token request (no refresh race). The acquisition number counts token requests that succeeded.</summary>
    private async Task<(string? Token, string? Problem, int Acquisition)> TokenAsync(ApiServiceCredentialView view, CancellationToken ct)
    {
        var cacheKey = view.Reference;
        if (Fresh(cacheKey) is { } hit) return (hit.Token, null, hit.Acquisition);
        var gate = TokenGates.GetOrAdd(cacheKey, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (Fresh(cacheKey) is { } renewed) return (renewed.Token, null, renewed.Acquisition);
            var (token, problem) = await RequestTokenAsync(view, ct);
            return token is null ? (null, problem, 0) : (token, null, Tokens[cacheKey].Acquisition);
        }
        finally { gate.Release(); }
    }

    private (string Token, int Acquisition)? Fresh(string cacheKey) =>
        Tokens.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > _clock.GetUtcNow().AddSeconds(30) ? (cached.Token, cached.Acquisition) : null;

    /// <summary>How many tokens were obtained for a credential reference since the backend started (diagnostics and tests).</summary>
    public static int TokenAcquisitions(string reference) => Acquisitions.TryGetValue(reference, out var n) ? n : 0;

    private async Task<(string? Token, string? Problem)> RequestTokenAsync(ApiServiceCredentialView view, CancellationToken ct)
    {
        var cacheKey = view.Reference;
        if (ApiServiceCredentialStore.TokenEndpointProblem(view.TokenUrl) is { } endpointProblem) return (null, endpointProblem);
        if (service!.ReadSecret(view.EnvironmentId, view.ApiArea) is not { } secret) return (null, "The client secret cannot be decrypted on this machine; save it again.");
        var form = new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["client_id"] = view.ClientId!, ["client_secret"] = secret };
        if (!string.IsNullOrWhiteSpace(view.Scope)) form["scope"] = view.Scope;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await http.CreateClient(TokenClientName).PostAsync(view.TokenUrl, new FormUrlEncodedContent(form), timeout.Token);
            if (!response.IsSuccessStatusCode) return (null, $"The token endpoint refused the client credentials (HTTP {(int)response.StatusCode}).");
            // A token response is small: read at most MaxTokenResponseBytes, never an unbounded body.
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            var buffer = new byte[MaxTokenResponseBytes + 1];
            var read = 0;
            for (int n; read < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(read), timeout.Token)) > 0;) read += n;
            if (read > MaxTokenResponseBytes) return (null, $"The token endpoint's answer is larger than {MaxTokenResponseBytes / 1024} KB.");
            using var doc = JsonDocument.Parse(buffer.AsMemory(0, read), new JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("access_token", out var at) || at.ValueKind != JsonValueKind.String
                || at.GetString() is not { Length: > 0 } token)
                return (null, "The token endpoint answered without an access_token.");
            if (token.Length > 16 * 1024 || token.Any(c => c is < '!' or > '~'))
                return (null, "The token endpoint's access_token is not a usable bearer token.");
            var lifetime = doc.RootElement.TryGetProperty("expires_in", out var ei) && ei.TryGetInt32(out var seconds) ? Math.Clamp(seconds, 1, 86400) : 300;
            Tokens[cacheKey] = (token, _clock.GetUtcNow().AddSeconds(lifetime), Acquisitions.AddOrUpdate(cacheKey, 1, (_, n) => n + 1));
            logger?.LogInformation("Unattended API token obtained for {Reference}; valid {Seconds} s.", cacheKey, lifetime);
            return (token, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        { return (null, $"The token endpoint could not be reached or answered unreadably ({ex.GetType().Name})."); }
    }

    /// <summary>Forgets cached tokens of an environment (after its credential changes or is removed).</summary>
    public static void Forget(string environmentId)
    {
        foreach (var key in Tokens.Keys.Where(k => k.StartsWith($"api-credential:{environmentId}:", StringComparison.Ordinal))) Tokens.TryRemove(key, out _);
        foreach (var key in Acquisitions.Keys.Where(k => k.StartsWith($"api-credential:{environmentId}:", StringComparison.Ordinal))) Acquisitions.TryRemove(key, out _);
    }
}
