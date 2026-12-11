using System.Text;
using System.Text.Json;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>Non-secret metadata derived from an observed Bearer token. Never contains the token or arbitrary claim values.</summary>
/// <param name="Identity">A one-way, non-reversible reference to the signed-in identity (SHA-256 of issuer + subject, 12 hex characters), so a renewed
/// session can be recognised as the same account. Never the subject itself; null when the token carries no subject.</param>
public sealed record BearerTokenMetadata(bool IsJwt, DateTimeOffset? ExpiresAt, DateTimeOffset? IssuedAt, string? IssuerHost, string? TenantId, bool HasAudience, string? Identity = null)
{
    public string Format => IsJwt ? "JWT" : "Opaque";
}

/// <summary>Role and scope names a token carries, and the number of group ids (never the ids). Safe to show a tester.</summary>
public sealed record BearerTokenPermissions(List<string> Roles, List<string> Scopes, int GroupCount)
{
    public static BearerTokenPermissions None { get; } = new([], [], 0);
}

/// <summary>
/// Decodes JWT payload metadata in backend memory only. This is unsigned inspection for expiry/tenant correlation; it is NOT
/// cryptographic validation and never establishes token validity. The raw token is never logged or returned.
/// </summary>
public static class BearerTokenInspector
{
    public static bool LooksLikeBearerToken(string? token) =>
        token is { Length: >= 20 and <= 8192 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '+' or '/' or '=');

    public static BearerTokenMetadata Inspect(string token)
    {
        var parts = token.Split('.');
        if (parts.Length is not (3 or 5) || !parts[0].StartsWith("eyJ", StringComparison.Ordinal)) return new(false, null, null, null, null, false);
        try
        {
            using var header = JsonDocument.Parse(Base64Url(parts[0]));
            if (header.RootElement.ValueKind != JsonValueKind.Object || !header.RootElement.TryGetProperty("alg", out _)) return new(false, null, null, null, null, false);
            if (parts.Length == 5) return new(true, null, null, null, null, false); // JWE: payload is encrypted, no metadata available.
            using var payload = JsonDocument.Parse(Base64Url(parts[1]));
            var root = payload.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new(true, null, null, null, null, false);
            DateTimeOffset? exp = root.TryGetProperty("exp", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var expSeconds) ? DateTimeOffset.FromUnixTimeSeconds(expSeconds) : null;
            DateTimeOffset? iat = root.TryGetProperty("iat", out var i) && i.ValueKind == JsonValueKind.Number && i.TryGetInt64(out var iatSeconds) ? DateTimeOffset.FromUnixTimeSeconds(iatSeconds) : null;
            string? issuerHost = null;
            string? tenant = null;
            if (root.TryGetProperty("iss", out var iss) && iss.ValueKind == JsonValueKind.String && Uri.TryCreate(iss.GetString(), UriKind.Absolute, out var issuer))
            {
                issuerHost = issuer.IdnHost.ToLowerInvariant();
                var first = issuer.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (first is not null && Guid.TryParse(first, out var tenantFromIssuer)) tenant = tenantFromIssuer.ToString("D");
            }
            if (root.TryGetProperty("tid", out var tid) && tid.ValueKind == JsonValueKind.String && Guid.TryParse(tid.GetString(), out var tidGuid)) tenant = tidGuid.ToString("D");
            var hasAudience = root.TryGetProperty("aud", out var aud) && aud.ValueKind is JsonValueKind.String or JsonValueKind.Array;
            string? identity = null;
            foreach (var claim in new[] { "sub", "oid" })
                if (root.TryGetProperty(claim, out var s) && s.ValueKind == JsonValueKind.String && s.GetString() is { Length: > 0 } subject)
                {
                    var issText = root.TryGetProperty("iss", out var i2) && i2.ValueKind == JsonValueKind.String ? i2.GetString() : "";
                    identity = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{issText}|{claim}|{subject}")))[..12].ToLowerInvariant();
                    break;
                }
            return new(true, exp, iat, issuerHost, tenant, hasAudience, identity);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
        {
            return new(false, null, null, null, null, false);
        }
    }

    /// <summary>
    /// 2026-12-11 («Kjør som»): whether a JWT is for the user with this object id (claim <c>oid</c>, else <c>sub</c>). Compared in memory only; the
    /// token and the claim are never returned, stored or logged. False for opaque or encrypted tokens.
    /// </summary>
    public static bool IsFor(string token, Guid objectId)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !parts[0].StartsWith("eyJ", StringComparison.Ordinal)) return false;
        try
        {
            using var payload = JsonDocument.Parse(Base64Url(parts[1]));
            foreach (var claim in new[] { "oid", "sub" })
                if (payload.RootElement.ValueKind == JsonValueKind.Object && payload.RootElement.TryGetProperty(claim, out var v) && v.ValueKind == JsonValueKind.String
                    && Guid.TryParse(v.GetString(), out var id))
                    return id == objectId;
            return false;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException) { return false; }
    }

    /// <summary>
    /// The permissions a JWT carries, for authorization testing: role and scope NAMES (claims <c>roles</c>/<c>role</c>, <c>scp</c>/<c>scope</c>),
    /// and how many group ids it carries (ids themselves are not returned). Only short, name-shaped values are kept; never the token or
    /// any other claim. Empty for opaque or encrypted tokens.
    /// </summary>
    public static BearerTokenPermissions Permissions(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || !parts[0].StartsWith("eyJ", StringComparison.Ordinal)) return BearerTokenPermissions.None;
        try
        {
            using var payload = JsonDocument.Parse(Base64Url(parts[1]));
            var root = payload.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return BearerTokenPermissions.None;
            static IEnumerable<string> Names(JsonElement element) => element.ValueKind switch
            {
                JsonValueKind.Array => element.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!),
                JsonValueKind.String => element.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                _ => [],
            };
            List<string> Collect(params string[] claims) => claims
                .SelectMany(c => root.TryGetProperty(c, out var v) ? Names(v) : [])
                .Where(n => n.Length is > 0 and <= 64 && n.All(ch => char.IsLetterOrDigit(ch) || ch is '_' or '.' or ':' or '-' or '/'))
                .Distinct(StringComparer.Ordinal).Take(30).ToList();
            var groups = root.TryGetProperty("groups", out var g) && g.ValueKind == JsonValueKind.Array ? g.GetArrayLength() : 0;
            return new BearerTokenPermissions(Collect("roles", "role"), Collect("scp", "scope"), groups);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException) { return BearerTokenPermissions.None; }
    }

    private static byte[] Base64Url(string segment)
    {
        var padded = segment.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4) { case 2: padded += "=="; break; case 3: padded += "="; break; case 1: throw new FormatException("Invalid base64url length."); }
        return Convert.FromBase64String(padded);
    }

    /// <summary>Test/diagnostic helper: a JWT-shaped token with the given payload. Unsigned; never a real credential.</summary>
    public static string BuildUnsignedJwt(object payload)
    {
        static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var header = Encode(Encoding.UTF8.GetBytes("""{"alg":"none","typ":"JWT"}"""));
        var body = Encode(JsonSerializer.SerializeToUtf8Bytes(payload));
        return $"{header}.{body}.{Encode(new byte[32])}";
    }
}
