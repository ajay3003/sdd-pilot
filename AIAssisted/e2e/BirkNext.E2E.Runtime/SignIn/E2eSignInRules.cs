using System.Text.RegularExpressions;

namespace BirkNext.E2E.Runtime.SignIn;

/// <summary>
/// The rules of the hidden sign-in, written to the same rules as BirkNext's unattended login (EntraFreshSignIn, EntraIdLoginFlow,
/// UnattendedApiTokenProvider). BirkNext.Api.Tests runs both implementations over the same cases (the shared contract test suite), so a difference
/// fails the build. After the proof of concept BirkNext switches to this library and the duplicate goes (design section 7).
/// </summary>
public static class E2eFreshSignIn
{
    public static readonly IReadOnlySet<string> EntraHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "login.microsoftonline.com", "login.microsoft.com" };

    /// <summary>An Entra ID authorize endpoint: an Entra host and a path ending in <c>/oauth2/v2.0/authorize</c> or <c>/oauth2/authorize</c>.</summary>
    public static bool IsAuthorize(string url, Func<string, bool> isEntraHost)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !isEntraHost(url)) return false;
        var path = uri.AbsolutePath.TrimEnd('/');
        return path.EndsWith("/oauth2/v2.0/authorize", StringComparison.OrdinalIgnoreCase) || path.EndsWith("/oauth2/authorize", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsEntraHost(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (EntraHosts.Contains(uri.Host) || EntraHosts.Contains(uri.Authority));

    /// <summary>
    /// The authorize URL with <c>prompt=login</c> (a silent <c>prompt=none</c> is kept) and <c>login_hint</c> = the test account, each once; every
    /// other parameter keeps its exact text and order. So Windows single sign-on is ignored and Entra asks about the test account only.
    /// </summary>
    public static string Rewrite(string url, string testAccount, out bool silent)
    {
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
        kept.Add("login_hint=" + Uri.EscapeDataString(testAccount.Trim()));
        return path + "?" + string.Join("&", kept) + fragment;
    }
}

/// <summary>Why a sign-in stopped at Entra. The runtime never answers or skips any of these screens.</summary>
public enum E2eSignInStop { None, MfaPrompt, MfaRegistration, ConditionalAccess, OtherAccount, WrongPassword, UnknownScreen, NoApiCall, Timeout }

/// <summary>The screen-text rules (Norwegian and English), the same expressions as BirkNext's unattended login.</summary>
public static class E2eSignInScreens
{
    public static readonly Regex SecurityInfoRegistrationText = new(
        @"register security information|more information (is )?(required|needed)|needs more information|(trenger|krever) mer informasjon|mer informasjon (er )?påkrevd|mer informasjon kreves|keep your account secure|help us protect your account",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly Regex ConditionalAccessText = new(
        @"conditional access|you can't get there from here|you cannot access this right now|device (is not|must be) (managed|compliant|registered)|blocked by (your|an?) (organization|admin|policy)|sign-?in (was )?blocked|access (has been |is )?blocked",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly Regex MfaText = new(
        @"approve (the |this |your )?sign[- ]?in( request)?|enter (the )?code|verify your identity|godkjenn påloggings(forespørsel|forespørselen)|bekreft identiteten|skriv inn kode",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly Regex StaySignedInText = new(@"Stay signed in\?|Vil du forbli pålogget\?|Forbli pålogget\?", RegexOptions.IgnoreCase);

    /// <summary>The element ids of Entra's challenge screens (proof-up first).</summary>
    public const string ProofUpMarker = "idDiv_ProofUp_Title";
    public static readonly IReadOnlyList<string> ChallengeMarkers =
        ["idDiv_SAOTCAS_Title", "idDiv_SAOTCC_Title", "idTxtBx_SAOTCC_OTC", "idDiv_SAOTCS_Title", "idDiv_ProofUp_Title", "idRichContext_DisplaySign"];

    /// <summary>
    /// The one classification of a screen: proof-up → registration; a challenge element → registration when its text says so, else MFA prompt;
    /// Conditional Access text; nothing more while a username or password field is on screen; else the text rules.
    /// </summary>
    public static E2eSignInStop Classify(E2eSignInScreen screen)
    {
        if (screen.Markers.Contains(ProofUpMarker)) return E2eSignInStop.MfaRegistration;
        if (screen.Markers.Any(ChallengeMarkers.Contains))
            return SecurityInfoRegistrationText.IsMatch(screen.Text) ? E2eSignInStop.MfaRegistration : E2eSignInStop.MfaPrompt;
        if (ConditionalAccessText.IsMatch(screen.Text)) return E2eSignInStop.ConditionalAccess;
        if (screen.PasswordField || screen.UsernameField) return E2eSignInStop.None;
        if (SecurityInfoRegistrationText.IsMatch(screen.Text)) return E2eSignInStop.MfaRegistration;
        return MfaText.IsMatch(screen.Text) ? E2eSignInStop.MfaPrompt : E2eSignInStop.None;
    }

    /// <summary>The plain sentence a stop gives (Norwegian; the cause by name, never answered).</summary>
    public static string Sentence(E2eSignInStop stop) => stop switch
    {
        E2eSignInStop.MfaPrompt => "Entra ba om MFA (godkjenning i appen eller en kode). Den blir aldri besvart av testene.",
        E2eSignInStop.MfaRegistration => "Entra ba testkontoen registrere sikkerhetsinformasjon («Trenger mer informasjon»). Den blir aldri hoppet over.",
        E2eSignInStop.ConditionalAccess => "Entra stoppet påloggingen med betinget tilgang (Conditional Access) der testene kjører. Det avgjøres utenfor BirkNext.",
        E2eSignInStop.OtherAccount => "Entra logget inn en annen konto enn testkontoen; tokenet ble ikke brukt.",
        E2eSignInStop.WrongPassword => "Entra avviste brukernavnet eller passordet til testkontoen (E2E_TEST_PASSWORD).",
        E2eSignInStop.UnknownScreen => "Påloggingen stoppet på en skjerm testene ikke kjenner igjen.",
        E2eSignInStop.NoApiCall => "Innloggingen lyktes, men appen kalte ikke API-et etter innlogging, så det finnes ikke noe token for det.",
        E2eSignInStop.Timeout => "Påloggingen ble ikke ferdig i tide.",
        _ => "Påloggingen stoppet.",
    };

    /// <summary>«Request Id» and «Correlation Id» from an Entra error page (GUIDs only), for the diagnostics.</summary>
    public static (string? RequestId, string? CorrelationId, string? ErrorCode) Details(string text)
    {
        string? Guid(string label) => Regex.Match(text, label + @"\s*:?\s*(?<v>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups["v"].Value : null;
        var code = Regex.Match(text, @"\bAADSTS(\d{5,6})\b") is { Success: true } c ? c.Groups[1].Value : null;
        return (Guid("Request Id"), Guid("Correlation Id"), code);
    }
}

/// <summary>What the sign-in sees on one screen: where it is, whether a username/password field is there, its text, and the element ids shown.</summary>
public sealed record E2eSignInScreen(string Url, bool OnEntra, bool UsernameField, bool PasswordField, string Text, IReadOnlySet<string> Markers);

/// <summary>The API area of a call: «/api/» and its first segment («https://qa.example/api/person/graphql» → «/api/person»). M2LB may use one
/// token per API, so the sign-in keeps one token per area.</summary>
public static class E2eApiArea
{
    public static string? Key(Uri api)
    {
        var segments = api.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase) ? $"/api/{segments[1].ToLowerInvariant()}" : null;
    }
}
