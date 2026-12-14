using Microsoft.Playwright;

namespace BirkNext.Api.Services.BrowserAuthentication;

/// <summary>
/// 2026-12-14 (AVD intern sone: the automated Edge signed in with the Windows account's single sign-on, so Entra asked about that account and showed
/// «Trenger mer informasjon» before BirkNext typed anything): in the unattended login's own browser context only, every request to the Microsoft
/// Entra ID authorize endpoint (v2.0 <c>/oauth2/v2.0/authorize</c> and v1 <c>/oauth2/authorize</c>, on the Entra ID hosts the runner knows — the real
/// ones, plus the loopback stand-in in Development) is continued with the same URL, except:
/// <list type="bullet">
/// <item><c>prompt=login</c> — the documented OpenID Connect / Microsoft identity platform parameter that forces fresh credentials, so an
/// existing session or the Windows sign-in (PRT) is not used;</item>
/// <item><c>login_hint=</c> the configured test identity.</item>
/// </list>
/// Existing values are replaced, never duplicated; every other parameter (client_id, redirect_uri, state, nonce, PKCE …) keeps its exact text and
/// order. A silent request (<c>prompt=none</c>, MSAL's hidden iframe) keeps <c>prompt=none</c> — a login prompt would break silent token renewal —
/// and only gets the test identity's <c>login_hint</c>. Legitimate client-side parameters only: no policy is bypassed, and a screen Entra still
/// shows (MFA, proof-up) stops the login as before.
/// <para>Secondary guard (keeping Edge's OS single sign-on out of the context): no documented Microsoft Edge command-line switch or Playwright option
/// that turns off Windows/Entra single sign-on for an automated profile was found — Edge controls it with machine/user policies
/// (e.g. BrowserSignin, AADWebSiteSSOUsingThisProfileEnabled), which BirkNext does not change. So nothing undocumented is passed to Edge; this
/// rewrite is the guard, and the identity check after sign-in catches anything that still gets through.</para>
/// <para>Never installed for attended sign-in or the user's own browser: only <see cref="UnattendedLoginRunner"/> calls <see cref="InstallAsync"/>,
/// on the fresh context it created.</para>
/// </summary>
internal static class EntraFreshSignIn
{
    /// <summary>The Entra ID authorize endpoint: an Entra ID host and a path ending in <c>/oauth2/v2.0/authorize</c> or <c>/oauth2/authorize</c>.</summary>
    public static bool IsAuthorize(string url, Func<string, bool> isEntraHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !isEntraHost(url)) return false;
        var path = uri.AbsolutePath.TrimEnd('/');
        return path.EndsWith("/oauth2/v2.0/authorize", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/oauth2/authorize", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The authorize URL with <c>prompt=login</c> (or <c>prompt=none</c> kept for a silent request) and <c>login_hint</c> = the test identity, each
    /// once; every other parameter as it was. <paramref name="silent"/>: the request asked for <c>prompt=none</c>.
    /// </summary>
    public static string Rewrite(string url, string testIdentity, out bool silent)
    {
        // The text after «?» is taken as sent (no Uri normalisation), so every other parameter keeps its exact encoding.
        _ = new Uri(url);
        var hash = url.IndexOf('#');
        var withoutFragment = hash >= 0 ? url[..hash] : url;
        var fragment = hash >= 0 ? url[hash..] : "";
        var mark = withoutFragment.IndexOf('?');
        var path = mark >= 0 ? withoutFragment[..mark] : withoutFragment;
        var query = mark >= 0 ? withoutFragment[(mark + 1)..] : "";
        var kept = new List<string>();
        silent = false;
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = Uri.UnescapeDataString(pair.Split('=', 2)[0].Replace('+', ' '));
            if (string.Equals(name, "prompt", StringComparison.Ordinal))
            {
                var value = pair.Contains('=') ? Uri.UnescapeDataString(pair.Split('=', 2)[1].Replace('+', ' ')) : "";
                if (string.Equals(value.Trim(), "none", StringComparison.Ordinal)) silent = true;
                continue;
            }
            if (string.Equals(name, "login_hint", StringComparison.Ordinal)) continue;
            kept.Add(pair);
        }
        kept.Add(silent ? "prompt=none" : "prompt=login");
        kept.Add("login_hint=" + Uri.EscapeDataString(testIdentity.Trim()));
        return path + "?" + string.Join("&", kept) + fragment;
    }

    /// <summary>
    /// Routes the context's Entra ID authorize requests through <see cref="Rewrite"/>, records that a fresh sign-in was requested in the run's facts,
    /// and notes each rewrite in the trace — parameter names only (no URL, code, token or identity).
    /// </summary>
    public static async Task InstallAsync(IBrowserContext context, Func<string, bool> isEntraHost, string testIdentity)
    {
        UnattendedRunRecorder.Current?.Update(f => f with { FreshSignInRequested = f.FreshSignInRequested ?? false });
        var recorder = UnattendedRunRecorder.Current;
        var trace = UnattendedLoginTrace.Current;
        await context.RouteAsync(url => IsAuthorize(url, isEntraHost), async route =>
        {
            string rewritten;
            bool silent;
            try { rewritten = Rewrite(route.Request.Url, testIdentity, out silent); }
            catch (UriFormatException) { await route.ContinueAsync(); return; }
            var version = new Uri(route.Request.Url).AbsolutePath.Contains("/v2.0/", StringComparison.OrdinalIgnoreCase) ? "v2.0" : "v1";
            if (silent)
                trace?.Note($"Entra authorize request ({version}, silent prompt=none) rewritten: login_hint set to the test account; prompt=none kept");
            else
            {
                recorder?.Update(f => f with { FreshSignInRequested = true });
                trace?.Note($"Entra authorize request ({version}) rewritten for a fresh sign-in: prompt=login, login_hint set to the test account (Windows sign-in ignored)");
            }
            await route.ContinueAsync(new RouteContinueOptions { Url = rewritten });
        });
    }
}
