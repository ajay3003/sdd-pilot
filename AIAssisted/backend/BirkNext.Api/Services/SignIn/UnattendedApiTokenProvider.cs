using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.BrowserAuthentication;
using Microsoft.Playwright;

namespace BirkNext.Api.Services.BrowserAuthentication;

/// <summary>
/// 2026-12-10 (user: «We should support both Attended and Unattended» → «yes build 1 and 2»): an API bearer token for API cases and Contract
/// Testing from the validated unattended login, so an automated run needs no person and no proxy. The automation identity signs in as for any
/// unattended run (fresh isolated browser, one attempt, MFA never automated), the application is loaded, and the bearer the application itself
/// sends to one of the environment's approved HTTPS hosts is taken from that request. It is kept in memory only, until shortly before it
/// expires, and is never written, logged or returned to a client. Only for the application the unattended login is configured for.
/// </summary>
public sealed class UnattendedApiTokenProvider(IServiceScopeFactory scopes, TimeProvider? clock = null, ILogger<UnattendedApiTokenProvider>? logger = null)
    : BirkNext.Api.Services.SignIn.IUnattendedApiTokens
{
    /// <summary>How long the application may take after sign-in to call one of its APIs.</summary>
    public static readonly TimeSpan ObserveFor = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _tokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The identity shown on a result («unattended login (testbruker01@bufdir.no)»), never a token.</summary>
    /// <remarks>2026-12-14 (common sign-in engine): <see cref="Block"/> names why it does not apply, so every tool says the same specific reason.</remarks>
    public sealed record Applicability(bool Applies, string Reason, string? Identity, bool SwitchedOn = false)
    {
        public BirkNext.Api.Services.SignIn.ApiSignInBlock Block { get; init; }
    }

    /// <summary>Whether the unattended login can sign in to <paramref name="targetUrl"/> now (configured, enabled, validated, same application).</summary>
    public Applicability For(string targetUrl)
    {
        using var scope = scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<UnattendedLoginService>();
        return Describe(service.View(), service.NotApplicableReason(targetUrl));
    }

    /// <summary>2026-12-14 (common sign-in engine): the one wording of the unattended sign-in's state for API credentials — not set up, switched off,
    /// blocked by Entra (the cause by name), not validated, or for another application.</summary>
    internal static Applicability Describe(UnattendedLoginView view, string? notApplicable)
    {
        var on = view is { Enabled: true, Configured: true };
        if (!view.Configured)
            return new(false, "Unattended sign-in is not set up: configure it in Target Environments › Authentication (Unattended authentication).", null, on)
                { Block = BirkNext.Api.Services.SignIn.ApiSignInBlock.UnattendedNotConfigured };
        if (!view.Enabled)
            return new(false, "Unattended sign-in is switched off in Target Environments › Authentication.", null, on) { Block = BirkNext.Api.Services.SignIn.ApiSignInBlock.UnattendedNotConfigured };
        if (view.State == UnattendedLoginState.ValidationFailed && BrowserAuthenticationText.Cause(view.LastValidation) is var cause && cause != UnattendedBlockCause.None)
        {
            var text = BrowserAuthenticationText.CauseShort(cause);
            return new(false, $"{char.ToUpperInvariant(text[0])}{text[1..]}. {BrowserAuthenticationText.RunAttendedFix}", null, on) { Block = BirkNext.Api.Services.SignIn.ApiSignInBlock.BlockedByEntra };
        }
        if (view.State != UnattendedLoginState.Ready)
            return new(false, $"Unattended sign-in not validated ({view.StateLabel}): validate it in Target Environments › Authentication (Unattended authentication).", null, on)
                { Block = BirkNext.Api.Services.SignIn.ApiSignInBlock.UnattendedNotValidated };
        if (notApplicable is { } reason) return new(false, reason, null, on) { Block = BirkNext.Api.Services.SignIn.ApiSignInBlock.OtherApplication };
        return new(true, "Unattended sign-in is validated.", view.TestIdentity ?? view.IdentityAlias, on);
    }

    /// <summary>The test identity the unattended sign-in is for (null = not set up); compared with the account of a token before it is used.</summary>
    public string? TestIdentity()
    {
        using var scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<UnattendedLoginService>().View().TestIdentity;
    }

    /// <summary>
    /// The bearer the application sends to <paramref name="api"/>'s API area (host + first two path segments, «/api/person») after the unattended
    /// sign-in — an application may use one token per API. When the application called only other APIs of that host while it loaded, the newest
    /// of those is used (and a refusal says so). Cached per area until shortly before it expires.
    /// </summary>
    public async Task<(string? Token, string? Problem)> GetAsync(string targetUrl, Uri api, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<UnattendedLoginService>();
        if (service.NotApplicableReason(targetUrl) is { } reason) return (null, reason);
        var view = service.View();
        // A changed identity, password or application gives a new key, so a token of the old configuration is never reused.
        var prefix = $"{view.IdentityAlias}|{view.TestIdentity}|{view.LoginUrl}|{view.CredentialUpdatedAt:O}|";
        var area = Area(api);
        var hostKey = prefix + api.IdnHost.ToLowerInvariant();
        if ((Fresh(prefix + area) ?? Fresh(hostKey)) is { } cached) return (cached, null);
        await _gate.WaitAsync(ct);
        try
        {
            if ((Fresh(prefix + area) ?? Fresh(hostKey)) is { } renewed) return (renewed, null);
            var run = await service.RunAuthenticatedAsync((page, token) => ObserveBearersAsync(page, targetUrl, api, token), ct);
            if (run.Outcome != UnattendedLoginOutcome.Succeeded)
                return (null, $"Unattended login: {BrowserAuthenticationText.Outcome(run.Outcome)}. {run.Message}".Trim());
            var observed = run.Result ?? [];
            if (observed.Count == 0)
                return (null, $"Unattended login signed in, but the application sent no API call with a sign-in to {api.IdnHost} within {ObserveFor.TotalSeconds:0} seconds.");
            // 2026-12-14 (Windows SSO in the AVD): an API sign-in for another account than the test identity is discarded — never cached or used.
            var (seen, discarded) = KeepTestIdentityTokens(observed, view.TestIdentity);
            if (discarded.Count > 0)
                logger?.LogWarning("Unattended login: Entra signed in a different account for {Areas}; those API sign-ins were discarded (not used).", string.Join(", ", discarded));
            if (discarded.Contains(area) || seen.Count == 0)
                return (null, $"Unattended login: Entra signed in a different account — the API sign-in for {(discarded.Contains(area) ? area : string.Join(", ", discarded))} was not for the test account, so it was discarded and not used.");
            foreach (var (seenArea, bearer) in seen)
            {
                var expires = Expiry(bearer) ?? _clock.GetUtcNow().Add(DefaultLifetime);
                _tokens[prefix + seenArea] = (bearer, expires);
                _tokens[hostKey] = (bearer, expires); // the newest of the host: the fallback for an area the application did not call
            }
            logger?.LogInformation("Unattended login: API sign-ins observed for {Areas} (memory only).", string.Join(", ", seen.Keys));
            return (Fresh(prefix + area) ?? Fresh(hostKey), null);
        }
        finally { _gate.Release(); }
    }

    /// <summary>2026-12-11 («Kjør som»): null when no token is held yet (known only after the first run), else whether the held tokens are this user's.</summary>
    public bool? SignedInAs(Guid objectId)
    {
        var now = _clock.GetUtcNow();
        var held = _tokens.Values.Where(t => t.ExpiresAt > now).ToList();
        return held.Count == 0 ? null : held.Any(t => BirkNext.Api.Services.LocalHttpsProxy.BearerTokenInspector.IsFor(t.Token, objectId));
    }

    /// <summary>Forgets every token (the unattended login changed, or a call was refused with 401).</summary>
    public void Forget() => _tokens.Clear();

    private string? Fresh(string key) =>
        _tokens.TryGetValue(key, out var entry) && entry.ExpiresAt - RenewBefore > _clock.GetUtcNow() ? entry.Token : null;

    internal static string Area(Uri uri) => BirkNext.Api.Services.LocalHttpsProxy.TransientAuthenticatedApiContextStore.Area(uri.IdnHost, uri.AbsolutePath) ?? uri.IdnHost.ToLowerInvariant();

    /// <summary>
    /// Loads the application again with a listener on its requests and collects the bearer of every API area it calls on <paramref name="api"/>'s
    /// host, until the area of <paramref name="api"/> is seen or <see cref="ObserveFor"/> has passed.
    /// </summary>
    internal static async Task<Dictionary<string, string>> ObserveBearersAsync(IPage page, string targetUrl, Uri api, CancellationToken ct)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        var wanted = Area(api);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRequest(object? _, IRequest request)
        {
            if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
                || !string.Equals(uri.IdnHost, api.IdnHost, StringComparison.OrdinalIgnoreCase) || uri.Port != api.Port) return;
            if (!request.Headers.TryGetValue("authorization", out var value) || !value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || value.Length <= 7) return;
            var area = Area(uri);
            lock (seen) seen[area] = value[7..].Trim();
            if (area == wanted) done.TrySetResult();
        }
        // The whole context: an application that signs in with a popup, or opens a page in a new window, still calls from this context.
        page.Context.Request += OnRequest;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ObserveFor);
            using (timeout.Token.Register(() => done.TrySetResult()))
            {
                // 2026-12-10 (M2LB QA): each API has its own token, and the landing page calls only some of them. When the wanted area is not
                // called within a few seconds, the application's own page for it is opened (/api/person → /person): a page load, no clicks.
                var first = true;
                foreach (var url in new[] { targetUrl, AreaPage(targetUrl, api) }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (done.Task.IsCompleted) break;
                    try { await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15_000 }); }
                    catch (PlaywrightException) { }
                    await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(6), timeout.Token).ContinueWith(_ => { }, TaskScheduler.Default));
                    // 2026-12-10 (user: «unattended fix»): an API the landing page does not call (Person is called on search, Skole on its list) is
                    // asked for directly: the application's own sign-in library acquires the API's token silently in the signed-in page. No clicks.
                    if (first && !done.Task.IsCompleted && AreaName(api) is { } name && await AcquireSilentlyAsync(page, name) is { } silent)
                    {
                        lock (seen) seen[wanted] = silent;
                        done.TrySetResult();
                    }
                    first = false;
                }
                await done.Task;
            }
            lock (seen) return new(seen);
        }
        finally { page.Context.Request -= OnRequest; }
    }

    /// <summary>«person» for «/api/person/graphql»; null when the path has no API area.</summary>
    internal static string? AreaName(Uri api)
    {
        var segments = api.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) ? segments[1].ToLowerInvariant() : null;
    }

    /// <summary>
    /// Asks the signed-in application's own sign-in library for the token of the API named <paramref name="name"/>, silently (no prompt, no
    /// click). The API's scope is found where the application keeps it — its MSAL cache and the JSON configuration it loaded — as an «api://…»
    /// or «…/.default» scope whose resource contains the API name. Works for Blazor WebAssembly MSAL (window.AuthenticationService) and for an
    /// application that exposes its msal-browser instance. The token is accepted only when its audience matches that scope's resource.
    /// Null when nothing applies; the caller then opens the API's page.
    /// </summary>
    internal static async Task<string?> AcquireSilentlyAsync(IPage page, string name)
    {
        try
        {
            var token = await page.EvaluateAsync<string?>(SilentAcquireScript, name);
            return token is { Length: > 20 } && token.Count(c => c == '.') == 2 ? token : null;
        }
        catch (PlaywrightException) { return null; }
    }

    /// <summary>Exposed for tests: the scope selection only (no token).</summary>
    internal static IReadOnlyList<string> ScopesFor(IEnumerable<string> texts, string name)
    {
        var all = texts.SelectMany(t => ScopePattern.Matches(t).Select(m => m.Value)).Distinct(StringComparer.Ordinal);
        return [.. all.Where(sc => Resource(sc).Contains(name, StringComparison.OrdinalIgnoreCase)).OrderBy(sc => sc.EndsWith("/.default", StringComparison.Ordinal) ? 1 : 0)];
    }

    private static string Resource(string scope) => scope.EndsWith("/.default", StringComparison.Ordinal) ? scope[..^9]
        : scope.LastIndexOf('/') is var i and > 8 ? scope[..i] : scope;

    private static readonly System.Text.RegularExpressions.Regex ScopePattern = new(@"(?:api://[A-Za-z0-9._~:-]+(?:/[A-Za-z0-9._~-]+)+|https://[A-Za-z0-9.-]+(?:/[A-Za-z0-9._~-]+)*/\.default)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private const string SilentAcquireScript = """
        async (name) => {
          const texts = [];
          for (const store of [sessionStorage, localStorage]) for (let i = 0; i < store.length; i++) { const v = store.getItem(store.key(i)); if (v && v.length < 200000) texts.push(v); }
          const own = performance.getEntriesByType('resource').map(e => e.name).filter(u => u.startsWith(location.origin) && /\.json(\?|$)/i.test(u)).slice(0, 12);
          for (const u of own) { try { const r = await fetch(u, { cache: 'force-cache' }); if (r.ok) texts.push(await r.text()); } catch (e) { } }
          const re = /(?:api:\/\/[A-Za-z0-9._~:-]+(?:\/[A-Za-z0-9._~-]+)+|https:\/\/[A-Za-z0-9.-]+(?:\/[A-Za-z0-9._~-]+)*\/\.default)/g;
          const resource = s => s.endsWith('/.default') ? s.slice(0, -9) : s.slice(0, s.lastIndexOf('/'));
          const scopes = [...new Set(texts.flatMap(t => t.match(re) || []))].filter(s => resource(s).toLowerCase().includes(name))
            .sort((a, b) => (a.endsWith('/.default') ? 1 : 0) - (b.endsWith('/.default') ? 1 : 0));
          const claims = t => { try { return JSON.parse(atob(t.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))); } catch (e) { return {}; } };
          // v1 tokens name the API in «aud»; v2 tokens carry its client id there, so the granted scope («scp») is checked too.
          const fits = (t, s, granted) => { const c = claims(t), r = resource(s).toLowerCase(), wanted = s.slice(s.lastIndexOf('/') + 1);
            const aud = [].concat(c.aud || []).map(a => String(a).toLowerCase());
            return aud.some(a => a === r || a.includes(name)) || (wanted !== '.default' && (String(c.scp || '').split(' ').includes(wanted) || (granted || []).includes(s))); };
          for (const scope of scopes) {
            const svc = window.AuthenticationService;
            if (svc && svc.getAccessToken) for (const args of [[{ scopes: [scope] }], ['', { scopes: [scope] }]]) {
              try { const r = await svc.getAccessToken(...args); const t = r && r.token && r.token.value; if (t && fits(t, scope, r.token.grantedScopes)) return t; } catch (e) { }
            }
            const msal = window.msalInstance || (window.msal && window.msal.instance);
            if (msal && msal.acquireTokenSilent && msal.getAllAccounts) {
              const account = msal.getActiveAccount ? (msal.getActiveAccount() || msal.getAllAccounts()[0]) : msal.getAllAccounts()[0];
              if (account) { try { const r = await msal.acquireTokenSilent({ scopes: [scope], account }); if (r && r.accessToken && fits(r.accessToken, scope, r.scopes)) return r.accessToken; } catch (e) { } }
            }
          }
          return null;
        }
        """;

    /// <summary>The application's page for an API area on the application's own host: «https://app/api/person/graphql» → «https://app/person».
    /// Null when the API is on another host or has no area name.</summary>
    internal static string? AreaPage(string targetUrl, Uri api)
    {
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var app) || !string.Equals(app.IdnHost, api.IdnHost, StringComparison.OrdinalIgnoreCase)) return null;
        var segments = api.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var name = segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) ? segments[1]
            : segments.Length >= 1 && !string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) ? segments[0] : null;
        return name is null ? null : $"{app.Scheme}://{app.Authority}/{Uri.EscapeDataString(name.ToLowerInvariant())}";
    }

    /// <summary>
    /// 2026-12-14: the observed API sign-ins split into those kept and the areas discarded because the token's <c>preferred_username</c>, <c>upn</c>
    /// or <c>unique_name</c> names another account than <paramref name="testIdentity"/>. A token without such a claim, or no test identity to compare
    /// with (the generic login form), is kept as before. Claims are read only to compare; nothing is logged but the area.
    /// </summary>
    internal static (Dictionary<string, string> Kept, List<string> Discarded) KeepTestIdentityTokens(IReadOnlyDictionary<string, string> seen, string? testIdentity)
    {
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        var discarded = new List<string>();
        foreach (var (area, token) in seen)
        {
            if (testIdentity is { Length: > 0 } && TokenAccount(token) is { } account && !BrowserAuthenticationText.IsTestIdentity(account, testIdentity)) discarded.Add(area);
            else kept[area] = token;
        }
        return (kept, discarded);
    }

    /// <summary>The account a JWT was issued for: <c>preferred_username</c>, else <c>upn</c>, else <c>unique_name</c>; null when none (or not a JWT).</summary>
    internal static string? TokenAccount(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            foreach (var claim in new[] { "preferred_username", "upn", "unique_name" })
                if (doc.RootElement.TryGetProperty(claim, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } name) return name.Trim();
            return null;
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException) { return null; }
    }

    /// <summary>The «exp» of a JWT (read only for the cache lifetime; the token is never validated or trusted here).</summary>
    internal static DateTimeOffset? Expiry(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            return doc.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException) { return null; }
    }
}
