using System.Text;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// Tells whether a response came from the API itself or from something in front of it: a web application firewall (WAF) that blocked
/// the call, a gateway that could not reach the API, or another component that answered with a web page instead of the API's data.
/// Uses response headers and the first few KB of an error page only; the page itself is never shown or stored.
/// </summary>
public static class GatewayAnswerDetector
{
    public const string KindBlocked = "Blocked";
    public const string KindGatewayError = "GatewayError";
    public const string KindNotTheApi = "NotTheApi";

    /// <summary>How much of a non-API error page (HTML etc.) is kept, in memory, to recognise who answered.</summary>
    public const int SniffBytes = 4 * 1024;

    private static readonly (string Marker, string Who, bool IsBlock)[] BodyMarkers =
    [
        ("the request is blocked", "Azure Front Door firewall (WAF)", true),
        ("microsoft-azure-application-gateway", "Azure Application Gateway", false),
        ("sorry, you have been blocked", "Cloudflare firewall", true),
        ("attention required! | cloudflare", "Cloudflare firewall", true),
        ("request rejected", "Web application firewall", true),
        ("web application firewall", "Web application firewall", true),
        ("mod_security", "ModSecurity firewall", true),
        ("modsecurity", "ModSecurity firewall", true),
        ("access denied", "Firewall or CDN", true),
    ];

    private static readonly string[] ReferenceHeaders = ["x-azure-ref", "x-msedge-ref", "x-request-id", "x-correlation-id", "cf-ray", "x-amzn-requestid", "x-amz-cf-id", "x-ms-request-id"];

    internal static ObservedGatewayAnswer? Detect(HttpHead? response, int statusCode, bool looksLikeApiCall, ReadOnlySpan<byte> sniff, bool apiBody)
    {
        if (response is null || statusCode < 400) return null;
        var evidence = new List<string>();
        var server = response.Header("Server") ?? "";
        var contentType = (response.Header("Content-Type") ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var html = contentType is "text/html" or "application/xhtml+xml" || (contentType.Length == 0 && !apiBody);
        var text = sniff.IsEmpty || apiBody ? "" : Encoding.UTF8.GetString(sniff).ToLowerInvariant();

        string? who = null;
        var block = false;
        if (response.Header("x-amzn-waf-action") is { Length: > 0 } awsAction) { who = "AWS firewall (WAF)"; block = true; evidence.Add($"Header x-amzn-waf-action: {awsAction}"); }
        if (response.Header("cf-mitigated") is { Length: > 0 } cf) { who = "Cloudflare firewall"; block = true; evidence.Add($"Header cf-mitigated: {cf}"); }
        foreach (var (marker, markerWho, isBlock) in BodyMarkers)
        {
            if (text.Length == 0 || !text.Contains(marker, StringComparison.Ordinal)) continue;
            who ??= markerWho;
            block |= isBlock;
            evidence.Add($"The error page says “{marker}”");
            break;
        }
        var gatewayServer = server.Contains("Microsoft-Azure-Application-Gateway", StringComparison.OrdinalIgnoreCase) ? "Azure Application Gateway"
            : server.Equals("cloudflare", StringComparison.OrdinalIgnoreCase) ? "Cloudflare"
            : server.Contains("AkamaiGHost", StringComparison.OrdinalIgnoreCase) ? "Akamai"
            : server.Contains("awselb", StringComparison.OrdinalIgnoreCase) || server.Equals("CloudFront", StringComparison.OrdinalIgnoreCase) ? "AWS gateway"
            : null;
        if (gatewayServer is not null) { who ??= gatewayServer; evidence.Add($"Header Server: {server}"); }
        if (response.Header("x-azure-ref") is not null && who is null && html) who = "Azure Front Door";
        if (html) evidence.Add($"The answer is a web page ({contentType}), not API data");

        var references = ReferenceHeaders
            .Select(h => (Name: h, Value: response.Header(h)))
            .Where(r => r.Value is { Length: > 0 and <= 200 })
            .Select(r => $"{r.Name}: {r.Value}")
            .ToList();

        if (block || (who is not null && html && statusCode is 403 or 406 or 405 or 429))
            return new ObservedGatewayAnswer(KindBlocked, who ?? "Firewall",
                "Blocked before it reached the API",
                evidence, references,
                "The API never saw this call: a firewall (WAF) in front of it stopped it, often because something in the URL or body looks like an attack pattern to a rule (GraphQL query text, quotes, angle brackets, long ids). This is not an app bug. Give the platform team the time, the URL and the reference below; they can find the rule in the firewall log and add an exclusion.");
        if (statusCode is 502 or 503 or 504 && (who is not null || html))
            return new ObservedGatewayAnswer(KindGatewayError, who ?? "Gateway",
                "The gateway could not get an answer from the API",
                evidence, references,
                "Something in front of the API answered because the API did not (down, restarting, too slow or not reachable). Check whether the API is running; give the platform team the time and the reference below.");
        if (html && looksLikeApiCall)
            return new ObservedGatewayAnswer(KindNotTheApi, who ?? "Something in front of the API",
                "The answer did not come from the API",
                evidence, references,
                "An API call got a web page back instead of data. It was most likely answered by a firewall, gateway or proxy in front of the API. Give the platform team the time, the URL and the reference below.");
        return null;
    }
}
