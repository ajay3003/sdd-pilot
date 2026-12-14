using System.Text.RegularExpressions;

namespace BirkNext.E2E.Runtime;

/// <summary>
/// The Altinn part of <c>testdata/qa.json</c> (integration flows only): the Altinn environment (only «TT02» is ever accepted) and the apps a
/// Start step may submit to — BirkNext's approved apps (<c>AltinnTesting:ApprovedApps</c>). Never a client id, a secret or an identifier.
/// </summary>
public sealed record E2eAltinnTarget(string Environment, IReadOnlyList<string> ApprovedApps);

/// <summary>
/// The Altinn TT02 guard of the library, written to the same rules as BirkNext's <c>AltinnTestingPolicy</c> (kept in step by the shared contract
/// test suite in BirkNext.Api.Tests): https on the default port, no credentials in a URL, a fixed production denylist checked first
/// (idporten.no, altinn.no, platform.altinn.no, *.apps.altinn.no …), and only the ID-porten TEST hosts, Altinn TT02's platform host and the apps
/// host of an approved app's org. An app must have the exact shape org/app and be on the approved list. Anything else is refused before a
/// request leaves the process.
/// </summary>
public static class E2eAltinnGuard
{
    public const string Tt02 = "TT02";
    public const string IdPortenTestIssuer = "https://test.idporten.no";
    public const string IdPortenTestDiscovery = "https://test.idporten.no/.well-known/openid-configuration";
    public const string Tt02PlatformBase = "https://platform.tt02.altinn.no/";
    public const string Tt02AppsDomain = "apps.tt02.altinn.no";
    public static readonly Uri TokenExchange = new(Tt02PlatformBase + "authentication/api/v1/exchange/id-porten");

    private static readonly string[] IdPortenTestHosts = ["test.idporten.no", "login.test.idporten.no"];
    private static readonly string[] ProductionHosts = ["idporten.no", "login.idporten.no", "altinn.no", "www.altinn.no", "platform.altinn.no"];
    private static readonly Regex AppIdPattern = new("^(?<org>[a-z0-9][a-z0-9-]{0,62})/(?<app>[a-z0-9][a-z0-9-]{0,62})$", RegexOptions.CultureInvariant);

    /// <summary>Production ID-porten and Altinn hosts: a fixed denylist, checked before anything else and never configurable.</summary>
    public static bool IsProductionHost(string host) =>
        ProductionHosts.Contains(host) || host.EndsWith(".apps.altinn.no", StringComparison.Ordinal);

    public static bool IsIdPortenTestHost(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && IdPortenTestHosts.Contains(uri.Host.ToLowerInvariant()) && uri.Port == 443;

    /// <summary>Why the Altinn target cannot be used (not TT02, no approved app), or null.</summary>
    public static string? TargetProblem(E2eAltinnTarget? target)
    {
        if (target is null) return "testdata/qa.json har ikke noe Altinn-mål. Generer testene på nytt i BirkNext.";
        if (!string.Equals(target.Environment?.Trim(), Tt02, StringComparison.Ordinal))
            return $"Altinn-miljøet er «{target.Environment}». Integrasjonsflyter sender bare inn i Altinn TT02; produksjon er aldri tillatt.";
        if (target.ApprovedApps.Count == 0) return "Ingen Altinn-app er godkjent for innsending (BirkNext › AltinnTesting:ApprovedApps).";
        return null;
    }

    /// <summary>(org, app) when the id has the exact Altinn shape and is on the approved list; otherwise null with the reason.</summary>
    public static (string Org, string App)? ApprovedApp(string? appId, E2eAltinnTarget target, out string reason)
    {
        var normalized = appId?.Trim() ?? "";
        var match = AppIdPattern.Match(normalized);
        if (!match.Success) { reason = $"«{normalized}» er ikke en Altinn-app-id på formen org/app."; return null; }
        if (!target.ApprovedApps.Any(a => string.Equals(a?.Trim(), normalized, StringComparison.Ordinal)))
        {
            reason = $"Appen {normalized} er ikke godkjent for innsending (BirkNext › AltinnTesting:ApprovedApps).";
            return null;
        }
        reason = $"Godkjent app {normalized}.";
        return (match.Groups["org"].Value, match.Groups["app"].Value);
    }

    /// <summary>The TT02 app base address, built only from a validated, approved org/app.</summary>
    public static Uri AppBase(string org, string app) => new($"https://{org}.{Tt02AppsDomain}/{org}/{app}/");

    /// <summary>
    /// Why one outgoing request is refused, or null: https on 443, no credentials, never a production host, and only an ID-porten TEST host,
    /// Altinn TT02's platform host, or the apps host of an approved app's org.
    /// </summary>
    public static string? RequestBlock(Uri uri, E2eAltinnTarget target)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps) return "Bare https-kall er tillatt.";
        if (!string.IsNullOrEmpty(uri.UserInfo)) return "Brukernavn eller passord i en adresse er ikke tillatt.";
        if (uri.Port != 443) return "Bare standardporten for https er tillatt.";
        var host = uri.Host.ToLowerInvariant();
        if (IsProductionHost(host)) return $"{host} er en produksjonsadresse og kalles aldri.";
        if (IdPortenTestHosts.Contains(host)) return null;
        if (host == new Uri(Tt02PlatformBase).Host) return null;
        var orgs = target.ApprovedApps.Select(a => AppIdPattern.Match(a?.Trim() ?? "")).Where(m => m.Success).Select(m => m.Groups["org"].Value).ToHashSet(StringComparer.Ordinal);
        if (host.EndsWith("." + Tt02AppsDomain, StringComparison.Ordinal) && orgs.Contains(host[..^(Tt02AppsDomain.Length + 1)])) return null;
        return $"{host} er ikke en godkjent ID-porten TEST- eller Altinn TT02-adresse.";
    }
}

/// <summary>Thrown by <see cref="E2eAltinnGuardHandler"/> when a request is refused; nothing was sent.</summary>
public sealed class E2eAltinnRefusedException(string message) : Exception(message);

/// <summary>Checks every request against <see cref="E2eAltinnGuard.RequestBlock"/> before it leaves the process. Redirects are never followed.</summary>
public sealed class E2eAltinnGuardHandler(E2eAltinnTarget target, HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri is not { } uri) throw new E2eAltinnRefusedException("Kallet har ingen adresse.");
        if (E2eAltinnGuard.RequestBlock(uri, target) is { } block) throw new E2eAltinnRefusedException(block);
        return base.SendAsync(request, ct);
    }

    /// <summary>The handler the session uses: no redirects, no cookies, the guard in front.</summary>
    public static HttpClient CreateClient(E2eAltinnTarget target, HttpMessageHandler? inner = null) =>
        new(new E2eAltinnGuardHandler(target, inner ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })) { Timeout = TimeSpan.FromSeconds(60) };
}
