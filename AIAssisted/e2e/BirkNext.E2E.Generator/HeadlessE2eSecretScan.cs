using System.Text.RegularExpressions;
using BirkNext.E2E.Runtime;

namespace BirkNext.E2E.Generator;

/// <summary>One finding of the output scan: the file, the line and what kind of value it looks like. Never the value itself.</summary>
public sealed record HeadlessE2eSecretFinding(string File, int Line, string Kind);

/// <summary>
/// The scan «Godkjenn og send» runs over every generated file before anything is written to the repository: no token (JWT, «Bearer …»), no
/// password or client secret assignment, no private key, no national identity number (11 digits), no e-mail other than the test accounts in
/// qa.json, and a BirkId or a GUID only in <c>testdata/qa.json</c> (Test Data's own values). A finding names the file, the line and the kind —
/// never the value — so the result can be shown and logged safely.
/// </summary>
public static class HeadlessE2eSecretScan
{
    private static readonly Regex Jwt = new(@"eyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant);
    private static readonly Regex Bearer = new(@"(?i)\bbearer\s+[A-Za-z0-9\-._~+/]{16,}=*", RegexOptions.CultureInvariant);
    private static readonly Regex Secret = new(@"(?i)\b(password|passord|client_?secret|secret|pwd)\b\s*[:=]\s*[""'`]?(?<v>[^\s""'`$(){};,]{6,})", RegexOptions.CultureInvariant);
    private static readonly Regex PrivateKey = new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----", RegexOptions.CultureInvariant);
    private static readonly Regex NationalId = new(@"(?<![0-9A-Za-z])\d{11}(?![0-9A-Za-z])", RegexOptions.CultureInvariant);
    private static readonly Regex BirkId = new(@"(?<![A-Za-z0-9])B\d{3}-\d{2,4}(?![0-9])", RegexOptions.CultureInvariant);
    private static readonly Regex Guid = new(@"(?i)(?<![0-9a-f])[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?![0-9a-f])", RegexOptions.CultureInvariant);
    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
    private static readonly Regex Email = new(E2eMasking.EmailPatternText, RegexOptions.CultureInvariant);

    /// <summary>The accounts qa.json names: each environment's test account and its named identities.</summary>
    public static IEnumerable<string> TestAccounts(E2eTestDataFile data) =>
        data.Environments.Values.SelectMany(e => new[] { e.TestAccount }.Concat((e.Identities ?? new SortedDictionary<string, E2eIdentityEntry>()).Values.Select(i => i.Account)));

    public static IReadOnlyList<HeadlessE2eSecretFinding> Scan(IReadOnlyDictionary<string, string> files, IEnumerable<string> testAccounts)
    {
        var accounts = testAccounts.Where(a => a.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var findings = new List<HeadlessE2eSecretFinding>();
        foreach (var (path, content) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            var testData = path == HeadlessE2eGenerator.TestDataFile;
            var lines = content.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                void Add(string kind) => findings.Add(new(path, i + 1, kind));
                if (Jwt.IsMatch(line)) Add("token (JWT)");
                if (Bearer.IsMatch(line)) Add("token (Bearer)");
                if (Secret.Match(line) is { Success: true } secret && !LooksLikeReference(secret.Groups["v"].Value)
                    && !(path.EndsWith(".cs", StringComparison.Ordinal) && Identifier.IsMatch(secret.Groups["v"].Value))) Add("passord eller hemmelighet");
                if (PrivateKey.IsMatch(line)) Add("privat nøkkel");
                if (NationalId.IsMatch(line)) Add("fødselsnummer (11 siffer)");
                foreach (Match email in Email.Matches(line))
                    if (!accounts.Contains(email.Value)) Add("e-postadresse som ikke er en testkonto");
                if (!testData && BirkId.IsMatch(line)) Add("BirkId utenfor testdata/qa.json");
                if (!testData && Guid.IsMatch(line)) Add("id (GUID) utenfor testdata/qa.json");
            }
        }
        return findings;
    }

    /// <summary>A pipeline variable or an environment name, not a value: «$(E2E_TEST_PASSWORD)», «E2E_TEST_PASSWORD_X», «PasswordVariable».</summary>
    private static bool LooksLikeReference(string value) =>
        value.StartsWith("E2E_", StringComparison.Ordinal) || value.StartsWith("IDPORTEN_", StringComparison.Ordinal) || value.All(c => char.IsUpper(c) || c == '_' || char.IsDigit(c))
        || value.Contains("Variable", StringComparison.Ordinal) || value.Contains("Environment", StringComparison.Ordinal) || value.Contains('.') || value.Contains('[');
}
