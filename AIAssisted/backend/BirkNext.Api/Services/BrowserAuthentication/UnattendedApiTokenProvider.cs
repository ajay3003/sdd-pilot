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
{
    /// <summary>How long the application may take after sign-in to call one of its APIs.</summary>
    public static readonly TimeSpan ObserveFor = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, (string Token, DateTimeOffset ExpiresAt)> _tokens = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>The identity shown on a result («unattended login (testbruker01@bufdir.no)»), never a token.</summary>
    public sealed record Applicability(bool Applies, string Reason, string? Identity, bool SwitchedOn = false);

    /// <summary>Whether the unattended login can sign in to <paramref name="targetUrl"/> now (configured, enabled, validated, same application).</summary>
    public Applicability For(string targetUrl)
    {
        using var scope = scopes.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<UnattendedLoginService>();
        var view = service.View();
        var on = view is { Enabled: true, Configured: true };
        if (view.State != UnattendedLoginState.Ready) return new(false, $"Unattended login is not ready ({view.StateLabel}).", null, on);
        if (service.NotApplicableReason(targetUrl) is { } reason) return new(false, reason, null, on);
        return new(true, "Unattended login is ready.", view.TestIdentity ?? view.IdentityAlias, on);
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
            var seen = run.Result ?? [];
            if (seen.Count == 0)
                return (null, $"Unattended login signed in, but the application sent no API call with a sign-in to {api.IdnHost} within {ObserveFor.TotalSeconds:0} seconds.");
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
                foreach (var url in new[] { targetUrl, AreaPage(targetUrl, api) }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (done.Task.IsCompleted) break;
                    try { await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15_000 }); }
                    catch (PlaywrightException) { }
                    await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(6), timeout.Token).ContinueWith(_ => { }, TaskScheduler.Default));
                }
                await done.Task;
            }
            lock (seen) return new(seen);
        }
        finally { page.Context.Request -= OnRequest; }
    }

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
