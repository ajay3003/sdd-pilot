using System.Text.RegularExpressions;

namespace BirkNext.E2E.Runtime;

/// <summary>Where the tests run: one environment of <c>testdata/qa.json</c>. Never a password or a token.</summary>
public sealed record E2eTarget(string Name, string Type, string FrontendUrl, string ApiBaseUrl, string TestAccount, bool IsProduction = false);

public sealed record E2eSafetyDecision(bool Allowed, string Reason);

/// <summary>
/// The production block (design section 7/8), written to the same rule as BirkNext's <c>ApiEnvironmentSafetyPolicy</c> (kept in step by the
/// shared contract test suite in BirkNext.Api.Tests): a production claim, a production marker on any host (prod, prd, production, live, or a
/// token starting with «prod»), an unknown type or a type outside Local/Development/QA/Test blocks the run. Unknown fails closed.
/// </summary>
public static class E2eProductionGuard
{
    /// <summary>The environment types a headless E2E run may target (the same list as BirkNext's active API testing).</summary>
    public static readonly IReadOnlyList<string> AllowedTypes = ["Local", "Development", "QA", "Test"];
    private static readonly string[] KnownTypes = ["Local", "Development", "QA", "Test", "RC", "Production", "Custom"];
    private static readonly string[] ProductionMarkers = ["prod", "prd", "production", "live"];

    public static bool LooksLikeProduction(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.ToLowerInvariant().Split(['-', '.', '_', '/', ':'], StringSplitOptions.RemoveEmptyEntries).Any(t => ProductionMarkers.Contains(t) || t.StartsWith("prod", StringComparison.Ordinal));

    public static E2eSafetyDecision Evaluate(E2eTarget? target) => target is null
        ? new(false, "Miljøet er ukjent: det står ikke i testdata/qa.json. Et ukjent miljø behandles som produksjon.")
        : Evaluate(target.Type, target.IsProduction, [target.FrontendUrl, target.ApiBaseUrl]);

    /// <param name="urls">Every address the run would call (frontend for sign-in, API base); a host with a production marker blocks.</param>
    public static E2eSafetyDecision Evaluate(string? type, bool isProduction, IEnumerable<string?> urls)
    {
        var claimed = string.IsNullOrWhiteSpace(type) ? null : type.Trim();
        var hosts = urls.Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : null).OfType<string>().Distinct().ToList();
        var marker = hosts.FirstOrDefault(h => !IsLoopback(h) && LooksLikeProduction(h));
        if (isProduction || string.Equals(claimed, "Production", StringComparison.OrdinalIgnoreCase))
            return new(false, "Produksjon er aldri tillatt for headless E2E.");
        if (marker is not null) return new(false, $"Adressen {marker} ser ut som produksjon; kjøringen er stoppet uansett hva miljøet heter.");
        if (claimed is null || !KnownTypes.Contains(claimed, StringComparer.OrdinalIgnoreCase))
            return new(false, "Miljøtypen er ukjent. Et ukjent miljø behandles som produksjon.");
        if (!AllowedTypes.Contains(claimed, StringComparer.OrdinalIgnoreCase))
            return new(false, $"Headless E2E kjører bare mot Local, Development, QA eller Test, ikke {claimed}.");
        return new(true, $"{claimed}: tillatt.");
    }

    private static bool IsLoopback(string host) =>
        host is "localhost" or "127.0.0.1" or "::1" or "[::1]" || host.EndsWith(".localhost", StringComparison.Ordinal) || host.StartsWith("127.", StringComparison.Ordinal);
}

/// <summary>
/// The read-only rule (design section 8): while a flow is <see cref="E2eClassification.ReadOnly"/>, a REST step must be GET (or HEAD) and a
/// GraphQL step may hold no mutation or subscription. The generator refuses such a flow; the runtime refuses to send it as well.
/// </summary>
public static class E2eReadOnlyRule
{
    private static readonly Regex ChangingOperation = new(@"(^|[\s}])(mutation|subscription)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Why the step changes data, or null when it only reads.</summary>
    public static string? Violation(E2eStep step)
    {
        if (step.Kind == E2eStepKind.Rest)
            return step.Method.Trim().ToUpperInvariant() is "GET" or "HEAD" ? null : $"Steg {step.Number} bruker {step.Method.Trim().ToUpperInvariant()}; en testflyt som bare leser, kan bare bruke GET.";
        if (!string.Equals(step.Method.Trim(), "POST", StringComparison.OrdinalIgnoreCase))
            return $"Steg {step.Number}: GraphQL sendes med POST.";
        var document = StripComments(step.Document ?? "");
        return ChangingOperation.IsMatch(document) ? $"Steg {step.Number} inneholder en GraphQL-mutation eller -subscription; en testflyt som bare leser, kan bare bruke query." : null;
    }

    /// <summary>
    /// Why the flow may not be sent. A read flow must be <see cref="E2eClassification.ReadOnly"/> with read steps only; an integration flow
    /// (<see cref="E2eFlow.Integration"/>) follows <see cref="E2eIntegrationRules"/>: only its Start stage changes data, every read stays a read.
    /// </summary>
    public static IReadOnlyList<string> Violations(E2eFlow flow) =>
        flow.Integration is not null ? E2eIntegrationRules.Violations(flow)
        : flow.Classification != E2eClassification.ReadOnly
            ? ["Testflyten endrer data. Bare testflyter som leser, er tillatt i første versjon."]
            : [.. flow.Steps.Select(Violation).OfType<string>()];

    private static string StripComments(string document) =>
        string.Join('\n', document.Split('\n').Select(l => l.IndexOf('#') is var i and >= 0 ? l[..i] : l));
}

/// <summary>
/// Masking (design section 7): every text the runtime writes (step lines, skip reasons, failure messages) goes through here. E-mail addresses
/// other than the test account become «a different account (@domain)» — the same rule and wording as BirkNext's MaskAccounts (contract test) —
/// and bearer tokens or JWTs become «[token]».
/// </summary>
public static class E2eMasking
{
    public const string EmailPatternText = @"[A-Za-z0-9._%+'-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}";
    private static readonly Regex Email = new(EmailPatternText, RegexOptions.CultureInvariant);
    private static readonly Regex Bearer = new(@"(?i)bearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.CultureInvariant);
    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant);

    public static string OtherAccountText(string domain) => $"a different account (@{domain})";

    public static string MaskAccounts(string text, string? testAccount) =>
        Email.Replace(text ?? "", m => E2eAccount.IsTestAccount(m.Value, testAccount) ? m.Value : OtherAccountText(m.Value[(m.Value.LastIndexOf('@') + 1)..]));

    public static string Mask(string text, string? testAccount) =>
        MaskAccounts(Jwt.Replace(Bearer.Replace(text ?? "", "Bearer [token]"), "[token]"), testAccount);

    /// <summary>A value a service masked instead of leaving out: only mask characters («***», «•••», «XXXX») or a masking word («Skjermet», «Sperret»).</summary>
    public static bool LooksMasked(string value)
    {
        var text = value.Trim();
        if (text.Length == 0) return true;
        if (text.All(c => c is '*' or '•' or 'X' or 'x' or '#' or '-' or ' ' or '.')) return true;
        return text.Equals("skjermet", StringComparison.OrdinalIgnoreCase) || text.Equals("sperret", StringComparison.OrdinalIgnoreCase)
            || text.Equals("hidden", StringComparison.OrdinalIgnoreCase) || text.Equals("masked", StringComparison.OrdinalIgnoreCase)
            || text.Equals("[skjermet]", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>The test account check after sign-in: the token's <c>preferred_username</c>, else <c>upn</c>, else <c>unique_name</c>.</summary>
public static class E2eAccount
{
    /// <summary>The account a JWT was issued for; null when none (or not a JWT). Read only to compare; the token is never trusted or logged.</summary>
    public static string? Of(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = System.Text.Json.JsonDocument.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            foreach (var claim in new[] { "preferred_username", "upn", "unique_name" })
                if (doc.RootElement.TryGetProperty(claim, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String && value.GetString() is { Length: > 0 } name) return name.Trim();
            return null;
        }
        catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or ArgumentException) { return null; }
    }

    /// <summary>Equal to the (trimmed) test account apart from the case of the ASCII letters a–z.</summary>
    public static bool IsTestAccount(string address, string? testAccount)
    {
        if (testAccount is not { Length: > 0 }) return false;
        var b = testAccount.Trim();
        if (address.Length != b.Length) return false;
        for (var i = 0; i < address.Length; i++)
            if (Upper(address[i]) != Upper(b[i])) return false;
        return true;
        static char Upper(char c) => c is >= 'a' and <= 'z' ? (char)(c - 32) : c;
    }
}
