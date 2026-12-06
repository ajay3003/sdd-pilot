using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// The DPIA risk engine (2026-12-06): checks each risk's measures against the source of the same import and recalculates the residual risk the
/// evidence supports. See <see cref="DpiaRiskEvidence"/> for the statuses. Evidence only:
/// <list type="bullet">
/// <item>a measure is checked only for the technical controls its own words name (Norwegian or English), and only against source files of the
/// import — production code, tests, deployable configuration;</item>
/// <item>local development files (appsettings.Local/Development, docker-compose, local.settings, tools/, scripts/) are neither evidence for a
/// measure nor against it;</item>
/// <item>organisational measures (decide, assess, describe, confirm, agree …) and points marked [AVKLARES …] are Not checkable;</item>
/// <item>values of keys, passwords and tokens are never kept — an evidence line shows the name and «(value hidden)».</item>
/// </list>
/// </summary>
public static partial class DpiaRiskEngine
{
    private const int MaxFiles = 8000, MaxFileBytes = 1024 * 1024, MaxRefs = 5;

    public enum FileKind { Production, Test, Local }

    public sealed record SourceFile(string Path, FileKind Kind, string[] Lines);

    /// <summary>A technical control: the words that name it in a measure, and the source patterns for it, its tests and its opposite.</summary>
    public sealed record Control(string Id, string Label, Regex Names, Regex? Code, Regex? Tests, Regex? Against, string AgainstLabel = "");

    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const RegexOptions C = RegexOptions.CultureInvariant;

    private static readonly Regex Identity = new(@"(Fodselsnummer|Fødselsnummer|Fnr\b|NationalIdentityNumber|NationalId\b|Personnummer|Ssn\b)", C);

    /// <summary>The controls the engine knows. A measure that names none of them is not checkable in source.</summary>
    public static readonly IReadOnlyList<Control> Controls =
    [
        new("screening", "Screening of protected persons (kode 6/7)",
            new(@"skjerm|kode\s*6|kode\s*7|gradert|fortrolig|protected address|address protection", I),
            new(@"Skjerm|Gradert|Gradering|Graded|Adressebeskyttelse|StrengtFortrolig|Fortrolig|ProtectedAddress", C),
            new(@"Skjerm|Gradert|Gradering|Graded|Adressebeskyttelse|Fortrolig|ProtectedAddress", C), null),
        new("access", "Access control",
            new(@"\btilgang|autoris|lesetilgang|særskilt tilgang|access control|authori[sz]", I),
            new(@"\[Authorize|RequireAuthorization\(|AddAuthorization\(|AuthorizationPolicy|RequireRole\(|IAuthorizationHandler|AuthorizationHandler<", C),
            new(@"Forbidden|Status403|HttpStatusCode\.Unauthorized|Status401|\b403\b|\b401\b", C),
            new(@"\[AllowAnonymous\]", C), "an endpoint open to anyone ([AllowAnonymous])"),
        new("log-identities", "No identity numbers in logs",
            new(@"logg\w*\s+(ingen|uten)|skjuler\b.*\blogg|i\s+loggene|står aldri i logg|logges ikke|logger ingen|fødselsnummer i (logg|klartekst)|loggingen av fødselsnummer|no (national )?id(entity)? numbers? in (the )?logs", I),
            new(@"Redact|Masked|Masking|MaskValue|SensitiveData|\[LogProperties|PersonalData|Scrub|Anonymi[sz]", C),
            new(@"(Fodselsnummer|Fnr|NationalId|Personnummer).*(Log|Telemetry|Trace)|(Log|Telemetry|Trace).*(Fodselsnummer|Fnr|NationalId|Personnummer)", C),
            new(@"Log(Information|Warning|Error|Debug|Critical|Trace)\([^;]*\{(Fodselsnummer|Fnr|NationalIdentityNumber|NationalId|Personnummer|Ssn)\}", C),
            "an identity number written to a log"),
        new("pii-leak-tests", "Tests that look for identity numbers in logs",
            new(@"test\w*\s+som\s+leter\s+etter\s+(\w+\s+)?fødselsnummer|tests? (that )?(look|search)\w* for (national )?id", I),
            null,
            new(@"(Fodselsnummer|Fnr|NationalId|Personnummer)\w*.*(Log|Telemetry|DeadLetter|Message)|(Log|Telemetry|DeadLetter)\w*.*(Fodselsnummer|Fnr|NationalId|Personnummer)", C), null),
        new("encryption", "Encryption and key vault",
            new(@"kryptert|krypter|nøkkellager|key vault|encrypt", I),
            new(@"KeyVault|SecretClient|CryptographyClient|KeyClient|IDataProtector|DataProtection|AesGcm|\bAes\.Create|Encrypt\(", C),
            new(@"Encrypt|Decrypt|KeyVault|Protect\(|Unprotect\(", C), null),
        new("secrets", "No keys or passwords in source",
            new(@"nøklene som ligger i kildekoden|nøkler i kildekoden|hemmelighet|ingen passord|uten delte passord|secrets? in (the )?source|no passwords?", I),
            new(@"gitleaks|detect-secrets|trufflehog|secret[-_ ]?scan|CredScan|AdvancedSecurity-Secret|CredentialScanner", I),
            null,
            new(@"(?i)[""']?(password|pwd|secret|apikey|api_key|sharedaccesskey|accountkey|clientsecret)[""']?\s*[=:]\s*[""']?[A-Za-z0-9+/=_\-]{12,}", C),
            "a key or password value in deployable configuration"),
        new("passwordless", "Sign-in without passwords (managed identity)",
            new(@"uten passord|ingen passord|sentral pålogging|managed identity|passwordless", I),
            new(@"DefaultAzureCredential|ManagedIdentityCredential|WorkloadIdentityCredential|ChainedTokenCredential|Authentication=Active Directory", C),
            null,
            new(@"(?i)\b(Password|Pwd)=[^;""'\s]{3,}", C), "a password in a deployable connection string"),
        new("deletion", "Deletion and retention",
            new(@"\bslett|lagringstid|lagres høyst|retention|delete[ds]? (after|when)", I),
            new(@"Retention|Purge|DeleteOlder|DeleteExpired|Sletting|Slette\w*|Lagringstid|RetentionDays|TimeToLive|ExpireAfter", C),
            new(@"Retention|Purge|Slett|Lagringstid|DeleteExpired|DeleteOlder", C), null),
        new("audit", "Audit trail of who did what",
            new(@"logges hvem|logg over hvem|det som gjøres[^.]*logges|teknisk spor|audit|who (has )?(seen|read|did)", I),
            new(@"Audit|Revisjon|Tilgangslogg|Leselogg|AccessLog", C),
            new(@"Audit|Revisjon|Tilgangslogg|Leselogg", C), null),
        new("schema", "Schema validation and version check",
            new(@"kontrollerer rapportene mot skjemaet|mot skjema|avviser ukjente versjoner|gjetter aldri på versjon|schema validation|unknown versions?", I),
            new(@"XmlSchemaSet|XmlSchema\b|JsonSchema|ValidateSchema|SchemaValidat|UnsupportedVersion|UnknownVersion", C),
            new(@"Schema|UnknownVersion|UnsupportedVersion", C), null),
        new("checksum", "Unchangeable deliveries with checksum",
            new(@"sjekksum|kan ikke endres|checksum|immutable", I),
            new(@"SHA256|Sha256|Checksum|ImmutabilityPolicy|Immutable\w*Storage|ContentHash", C),
            new(@"Sha256|SHA256|Checksum|Immutab", C), null),
        new("pseudonym", "Pseudonyms instead of identity numbers",
            new(@"pseudonym|kode som ikke kan føres tilbake|krypterte gjenkjenningen|blind index", I),
            new(@"Pseudonym|HMACSHA256|HmacSha256|BlindIndex|Tokeni[sz]", C),
            new(@"Pseudonym|Hmac|BlindIndex", C), null),
    ];

    // Measures that are decisions, documentation or routines — the document's owners do them, the source cannot show them.
    [GeneratedRegex(@"^\s*(avklare|vurdere|beskrive|bekrefte|avtale|bestemme|følge opp|følge med|gjennomføre|informere|oppdatere|avgjøre|lage en rutine|lage informasjon|personvernombudet|ansvarlig leder|bufdata beskriver|bufdir har|formålet|det ble besluttet|det er et krav|utgangspunkt|tiltakseier|decide|assess|describe|confirm|agree|document|inform|review|the dpo)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Organisational();

    [GeneratedRegex(@"\[AVKLARES[^\]]*\]", RegexOptions.IgnoreCase)]
    private static partial Regex Clarify();

    [GeneratedRegex(@"\s*Tiltakseier\s*:\s*(?<o>[^.\n]+)\.?", RegexOptions.IgnoreCase)]
    private static partial Regex OwnerPart();

    [GeneratedRegex(@"(?i)([""']?(?:password|pwd|secret|apikey|api_key|sharedaccesskey|accountkey|clientsecret|token|connectionstring)\w*[""']?\s*[=:]\s*)[""']?[^""';,\s]+[""']?")]
    private static partial Regex SecretValue();

    // ── Source ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly string[] SourceExtensions = [".cs", ".json", ".bicep", ".tf", ".yml", ".yaml", ".csproj", ".razor", ".config", ".xml", ".ps1", ".sh", ".ts", ".js", ".py", ".java", ".kt", ".go"];

    private static string Normal(string p) => p.Replace('\\', '/').Trim('/');

    /// <summary>Whether a path is source the engine reads (not documents, specifications, tool folders or the DPIA itself).</summary>
    public static bool IsSource(string path)
    {
        var lower = Normal(path).ToLowerInvariant();
        if (!SourceExtensions.Any(e => lower.EndsWith(e, StringComparison.Ordinal))) return false;
        if (lower.StartsWith(".claude/", StringComparison.Ordinal) || lower.Contains("/.claude/", StringComparison.Ordinal) || lower.Contains("node_modules/", StringComparison.Ordinal)
            || lower.Contains("/bin/", StringComparison.Ordinal) || lower.Contains("/obj/", StringComparison.Ordinal) || lower.StartsWith(".git/", StringComparison.Ordinal)
            || lower.StartsWith("docs/", StringComparison.Ordinal) || lower.Contains("/docs/", StringComparison.Ordinal)
            || lower.StartsWith("specs/", StringComparison.Ordinal) || lower.Contains("/specs/", StringComparison.Ordinal)) return false;
        return !lower.Split('/')[..^1].Any(f => f.Contains("dpia", StringComparison.Ordinal));
    }

    /// <summary>Production code, a test, or a local development file.</summary>
    public static FileKind KindOf(string path)
    {
        var lower = Normal(path).ToLowerInvariant();
        var name = lower[(lower.LastIndexOf('/') + 1)..];
        var folders = lower.Split('/')[..^1];
        if (folders.Any(f => f.Contains("test", StringComparison.Ordinal) || f is "fixtures" or "testdata") || name.Contains("test", StringComparison.Ordinal)) return FileKind.Test;
        if (name is "local.settings.json" or "launchsettings.json" || name.StartsWith("docker-compose", StringComparison.Ordinal)
            || Regex.IsMatch(name, @"^appsettings\.(local|development|dev|test)\b") || folders.Any(f => f is "tools" or "scripts" or "samples" or ".devcontainer")
            || name.EndsWith(".ps1", StringComparison.Ordinal) || name.EndsWith(".sh", StringComparison.Ordinal)) return FileKind.Local;
        return FileKind.Production;
    }

    /// <summary>The source files of an archive (none when it is unreadable).</summary>
    public static List<SourceFile> SourceOf(byte[] zip)
    {
        var files = new List<SourceFile>();
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read);
            foreach (var e in archive.Entries)
            {
                if (files.Count >= MaxFiles) break;
                if (e.FullName.EndsWith('/') || e.Length > MaxFileBytes || !IsSource(e.FullName)) continue;
                using var reader = new StreamReader(e.Open(), Encoding.UTF8);
                files.Add(new SourceFile(Normal(e.FullName), KindOf(e.FullName), reader.ReadToEnd().Replace("\r\n", "\n").Split('\n')));
            }
        }
        catch (Exception x) when (x is InvalidDataException or IOException or NotSupportedException) { return []; }
        return files;
    }

    /// <summary>The source files among (path, content) pairs.</summary>
    public static List<SourceFile> SourceOf(IEnumerable<(string Path, string Content)> files) =>
        [.. files.Where(f => IsSource(f.Path)).Take(MaxFiles).Select(f => new SourceFile(Normal(f.Path), KindOf(f.Path), f.Content.Replace("\r\n", "\n").Split('\n')))];

    // ── Measures ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The measures of a text: numbered items («1. …») when it has them, else sentences. «Tiltakseier: …» becomes the owner of the item
    /// it follows (or of every item without one, when it closes the text).</summary>
    public static List<(string Statement, string? Owner)> Measures(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var normal = text.Replace("\r\n", "\n");
        var items = new List<(string Statement, string? Owner)>();
        if (Regex.IsMatch(normal, @"(^|\n)\s*\d+\.\s"))
        {
            var current = new StringBuilder();
            string? trailingOwner = null;
            void Flush() { if (current.Length > 0) items.Add((current.ToString().Trim(), null)); current.Clear(); }
            foreach (var line in normal.Split('\n'))
            {
                if (Regex.Match(line, @"^\s*\d+\.\s+(?<t>.*)$") is { Success: true } m) { Flush(); current.Append(m.Groups["t"].Value); }
                else if (Regex.IsMatch(line, @"^\s*Tiltakseier\s*:", RegexOptions.IgnoreCase) && current.Length == 0) trailingOwner = OwnerPart().Match(line).Groups["o"].Value.Trim();
                else if (Regex.IsMatch(line, @"^\s*Tiltakseier\s*:", RegexOptions.IgnoreCase)) { Flush(); trailingOwner = OwnerPart().Match(line).Groups["o"].Value.Trim(); }
                else if (line.Trim().Length > 0) current.Append(' ').Append(line.Trim());
            }
            Flush();
            items = [.. items.Select(i => OwnerPart().Match(i.Statement) is { Success: true } o ? (OwnerPart().Replace(i.Statement, " ").Trim(), (string?)o.Groups["o"].Value.Trim()) : i)];
            if (trailingOwner is { Length: > 0 }) items = [.. items.Select(i => i.Owner is null ? (i.Statement, (string?)trailingOwner) : i)];
            return [.. items.Where(i => i.Statement.Length > 0)];
        }
        // Sentences, never split inside [AVKLARES …] or after a number («art. 6 nr. 4»).
        var sentence = new StringBuilder();
        var depth = 0;
        for (var i = 0; i < normal.Length; i++)
        {
            var ch = normal[i];
            if (ch == '[') depth++;
            else if (ch == ']' && depth > 0) depth--;
            sentence.Append(ch == '\n' ? ' ' : ch);
            var end = depth == 0 && (ch is '.' or '!' or '?' or ']' || ch == '\n') && (i + 1 >= normal.Length || char.IsWhiteSpace(normal[i + 1]))
                && !(ch == '.' && Regex.IsMatch(sentence.ToString(), @"(\b(nr|art|kap|jf|bl\.a|f\.eks|ca|pkt)|\d)\.$", RegexOptions.IgnoreCase));
            if (end && (i + 1 >= normal.Length || ch == '\n' || char.IsUpper(NextLetter(normal, i + 1)) || NextLetter(normal, i + 1) == '['))
            {
                AddSentence(items, sentence.ToString());
                sentence.Clear();
            }
        }
        AddSentence(items, sentence.ToString());
        return items;
    }

    private static char NextLetter(string s, int from)
    {
        for (var i = from; i < s.Length; i++) if (!char.IsWhiteSpace(s[i])) return s[i];
        return 'A';
    }

    private static void AddSentence(List<(string, string?)> items, string text)
    {
        var t = text.Trim();
        if (t.Length == 0) return;
        if (OwnerPart().Match(t) is { Success: true, Index: 0 } o && items.Count > 0) { items[^1] = (items[^1].Item1, o.Groups["o"].Value.Trim()); return; }
        items.Add((t, null));
    }

    // ── Checks ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    internal sealed record Hits(List<DpiaEvidenceRef> Refs, int Files);

    /// <summary>The source of one import, with each control's hits worked out once.</summary>
    public sealed class Index(IReadOnlyList<SourceFile> files)
    {
        private readonly Dictionary<(string, string), Hits> _cache = [];
        public int Count => files.Count;

        internal Hits Find(string control, string list, Regex? pattern, Func<FileKind, bool> kinds, bool hide = false)
        {
            if (pattern is null) return new([], 0);
            if (_cache.TryGetValue((control, list), out var cached)) return cached;
            var refs = new List<DpiaEvidenceRef>();
            var count = 0;
            foreach (var f in files.Where(f => kinds(f.Kind)))
                for (var i = 0; i < f.Lines.Length; i++)
                    if (f.Lines[i].Length < 2000 && pattern.IsMatch(f.Lines[i]))
                    {
                        count++;
                        if (refs.Count < MaxRefs) refs.Add(new(f.Path, i + 1, Shown(f.Lines[i], hide)));
                        break;
                    }
            return _cache[(control, list)] = new(refs, count);
        }
    }

    /// <summary>A source line as evidence: trimmed, and with every key, password or token value replaced by «(value hidden)».</summary>
    public static string Shown(string line, bool hideAll = false)
    {
        var t = SecretValue().Replace(line.Trim(), m => m.Groups[1].Value + "(value hidden)");
        if (hideAll && !t.Contains("(value hidden)", StringComparison.Ordinal)) t = "(value hidden)";
        return t.Length > 160 ? t[..160] + " …" : t;
    }

    public static DpiaControlCheck Check(Control c, Index source)
    {
        var code = source.Find(c.Id, "code", c.Code, k => k == FileKind.Production);
        var tests = source.Find(c.Id, "tests", c.Tests, k => k == FileKind.Test);
        var against = source.Find(c.Id, "against", c.Against, k => k == FileKind.Production, hide: c.Id is "secrets" or "passwordless");
        var (status, reason) = (code.Files, tests.Files, against.Files) switch
        {
            (_, _, > 0) => (DpiaEvidenceStatus.Contradicts, $"Deployable source has {c.AgainstLabel} in {Plural(against.Files, "file")}."),
            ( > 0, > 0, _) => (DpiaEvidenceStatus.Verified, $"In production code ({Plural(code.Files, "file")}) and in tests ({Plural(tests.Files, "file")})."),
            (0, > 0, _) when c.Code is null => (DpiaEvidenceStatus.Verified, $"Tests that do this: {Plural(tests.Files, "file")}."),
            ( > 0, 0, _) => (DpiaEvidenceStatus.Partial, $"In production code ({Plural(code.Files, "file")}); no test found."),
            (0, > 0, _) => (DpiaEvidenceStatus.Partial, $"Tests mention it ({Plural(tests.Files, "file")}); not found in production code."),
            _ => (DpiaEvidenceStatus.NotFound, "Not found in production code or tests."),
        };
        return new DpiaControlCheck
        {
            Control = c.Id, Label = c.Label, Status = status, Reason = reason, CodeFiles = code.Files, TestFiles = tests.Files, AgainstFiles = against.Files,
            Code = code.Refs, Tests = tests.Refs, Against = against.Refs,
        };
    }

    private static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";

    public static DpiaMeasureCheck CheckMeasure(string origin, string statement, string? owner, Index source)
    {
        var claimed = Regex.IsMatch(statement, @"^\s*Laget\s*:", RegexOptions.IgnoreCase);
        var text = Regex.Replace(statement, @"^\s*Laget\s*:\s*", "", RegexOptions.IgnoreCase);
        var open = Clarify().Replace(text, " ").Trim();
        var check = new DpiaMeasureCheck { Origin = origin, Statement = text, Owner = owner, ClaimedBuilt = claimed };
        if (open.Trim('.', ' ').Length == 0)
            return check with { Status = DpiaEvidenceStatus.NotCheckable, Reason = "A point the document marks [AVKLARES …]: still to decide." };
        if (Organisational().IsMatch(open))
            return check with { Status = DpiaEvidenceStatus.NotCheckable, Reason = "A decision, description or routine: the source cannot show it." };
        var controls = Controls.Where(c => c.Names.IsMatch(open)).Select(c => Check(c, source)).ToList();
        if (controls.Count == 0)
            return check with { Status = DpiaEvidenceStatus.NotCheckable, Reason = "Names no technical control the source can show." };
        var status = Combine(controls.Select(c => c.Status));
        var reason = status switch
        {
            DpiaEvidenceStatus.Verified => "Every control it names is in production code and tests.",
            DpiaEvidenceStatus.Contradicts => "Deployable source does the opposite of what it says.",
            DpiaEvidenceStatus.NotFound => "None of the controls it names is in the source.",
            _ => "Some of what it names is in the source; not all of it, or not tested.",
        };
        return check with { Status = status, Reason = reason, Controls = controls };
    }

    /// <summary>Several statuses as one: Contradicts wins, all Verified is Verified, all Not found is Not found, anything else is Partial.</summary>
    public static DpiaEvidenceStatus Combine(IEnumerable<DpiaEvidenceStatus> statuses)
    {
        var list = statuses.Where(s => s != DpiaEvidenceStatus.NotCheckable).ToList();
        if (list.Count == 0) return DpiaEvidenceStatus.NotCheckable;
        if (list.Contains(DpiaEvidenceStatus.Contradicts)) return DpiaEvidenceStatus.Contradicts;
        if (list.All(s => s == DpiaEvidenceStatus.Verified)) return DpiaEvidenceStatus.Verified;
        if (list.All(s => s == DpiaEvidenceStatus.NotFound)) return DpiaEvidenceStatus.NotFound;
        return DpiaEvidenceStatus.Partial;
    }

    public static DpiaRiskEvidence Assess(DpiaRisk risk, Index source)
    {
        var measures = Measures(risk.ExistingMeasures).Select(m => CheckMeasure("existing", m.Statement, m.Owner, source))
            .Concat(Measures(risk.NewMeasures).Select(m => CheckMeasure("new", m.Statement, m.Owner, source))).ToList();
        var fresh = Combine(measures.Where(m => m.Origin == "new").Select(m => m.Status));
        var claimsContradicted = measures.Any(m => m.Origin == "existing" && m.Status == DpiaEvidenceStatus.Contradicts);
        var status = claimsContradicted ? DpiaEvidenceStatus.Contradicts : fresh;
        var s = DpiaRiskLevels.Adjusted(risk.S, risk.S2, status);
        var documented = $"S{risk.S2}×K{risk.K2}";
        var reason = status switch
        {
            DpiaEvidenceStatus.NotCheckable => $"No new measure can be checked in source; the documented {documented} is kept.",
            DpiaEvidenceStatus.Verified => $"The new measures are in code and tests; the documented {documented} is supported.",
            DpiaEvidenceStatus.Partial => $"The new measures are partly in the source; half the documented reduction is credited.",
            DpiaEvidenceStatus.Contradicts when claimsContradicted => "The source contradicts a measure the document counts as in place; no reduction is credited.",
            DpiaEvidenceStatus.Contradicts => "The source contradicts a new measure; no reduction is credited.",
            _ => "The new measures are not in the source yet; no reduction is credited.",
        };
        return new DpiaRiskEvidence { Status = status, S = s, K = risk.K2 > 0 ? risk.K2 : risk.K, Reason = reason, Measures = measures };
    }

    /// <summary>The documents with every risk checked against the source (unchanged when there is no source or no risk).</summary>
    public static List<DpiaDocument> Assess(List<DpiaDocument> documents, IReadOnlyList<SourceFile> source)
    {
        if (source.Count == 0 || documents.All(d => d.Risks.Count == 0)) return documents;
        var index = new Index(source);
        return [.. documents.Select(d => d.Risks.Count == 0 ? d : d with
        {
            SourceFiles = source.Count,
            Risks = [.. d.Risks.Select(r => r with { Evidence = Assess(r, index) })],
        })];
    }
}
