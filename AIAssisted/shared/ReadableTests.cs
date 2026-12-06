using System.Text.RegularExpressions;

namespace BirkNext.TestPlanning;

// ── Readable tests (2026-12-06) ────────────────────────────────────────────────────────────────────────────────────────────────────────────
// A deterministic engine that writes a test case the way a tester reads it, from the case as stored. It never invents a step, an expected
// result or a value: it reorders and splits what is there, explains the technical words it meets, and moves code-like details (file names,
// configuration keys, identifiers) out of the sentence into a «Teknisk detalj» note. The stored testplan is never changed. Norwegian, like
// Manual Testing.

/// <summary>A technical word found in the case and what it means in plain Norwegian.</summary>
public sealed record ReadableTerm(string Term, string Meaning);

/// <summary>How readable a text is: words per sentence and technical words per 100 words.</summary>
/// <param name="Level">0 = Lettlest, 1 = Middels, 2 = Teknisk.</param>
public sealed record ReadabilityScore(int Level, double WordsPerSentence, int TechnicalWords, int Words)
{
    public string Label => Level switch { 0 => "Lettlest", 1 => "Middels", _ => "Teknisk" };
}

/// <summary>One step as a tester reads it.</summary>
/// <param name="Where">Where to go first (a navigation path such as «Endpoint Discovery › API calls»), when the step starts with one.</param>
/// <param name="Do">What to do, in one plain sentence.</param>
/// <param name="Checks">What to check, one sentence each.</param>
/// <param name="Details">Code-like details moved out of the sentences (file names, keys, identifiers in parentheses).</param>
/// <param name="IsEvidence">The step collects evidence in BirkNext («Bevis i BirkNext»).</param>
public sealed record ReadableStep(int Number, IReadOnlyList<string> Where, string Do, IReadOnlyList<string> Checks, IReadOnlyList<string> Details, bool IsEvidence);

/// <summary>A test case as a tester reads it.</summary>
public sealed record ReadableTestCase(
    string Title, string? Goal, IReadOnlyList<string> Prepare, IReadOnlyList<string> Background, IReadOnlyList<ReadableStep> Steps,
    IReadOnlyList<ReadableTerm> Terms, ReadabilityScore Before, ReadabilityScore After);

/// <summary>Writes a test case the way a tester reads it. Pure and deterministic.</summary>
public static partial class ReadableTestWriter
{
    /// <summary>The readable form of a saved test case (its effective title, purpose, preconditions, steps and expected results).</summary>
    public static ReadableTestCase Write(TestCaseDraft c) =>
        Write(c.EffectiveTitle, c.EffectivePurpose, c.EffectivePreconditions, c.EffectiveEnvironment,
            [.. c.EffectiveSteps.Select((s, i) => (s, c.EffectiveStepExpected.ElementAtOrDefault(i)))]);

    /// <summary>The readable form of the steps of a run (the steps exactly as the run stored them).</summary>
    public static ReadableTestCase Write(string title, string? purpose, string? preconditions, string? environment, IReadOnlyList<(string Action, string? Expected)> steps)
    {
        var explained = new HashSet<string>(StringComparer.Ordinal);
        var readableSteps = steps.Select((s, i) => Step(i + 1, s.Action, s.Expected, explained)).ToList();
        var (prepare, background) = Preparation(preconditions, environment);
        var original = string.Join(" ", new[] { title, purpose, preconditions, environment }.Concat(steps.SelectMany(s => new[] { s.Action, s.Expected })).OfType<string>());
        var after = string.Join(" ", new[] { title, Goal(purpose) }.Concat(prepare).Concat(readableSteps.SelectMany(s => s.Checks.Prepend(s.Do))).OfType<string>());
        return new ReadableTestCase(title.Trim(), Goal(purpose), prepare, background, readableSteps, Terms(original), Score(original), Score(after, explainedTerms: true));
    }

    /// <summary>One step: «Bevis i BirkNext:» marks evidence; a leading «A → B → C» path becomes <see cref="ReadableStep.Where"/>; the expected
    /// result is split into one check per sentence; code-like parentheses move to <see cref="ReadableStep.Details"/>; HTTP status codes are
    /// explained the first time they appear in the case.</summary>
    public static ReadableStep Step(int number, string action, string? expected) => Step(number, action, expected, new HashSet<string>(StringComparer.Ordinal));

    private static ReadableStep Step(int number, string action, string? expected, HashSet<string> explained)
    {
        var text = Clean(action);
        var isEvidence = false;
        if (EvidencePrefix().Match(text) is { Success: true } ev) { isEvidence = true; text = text[ev.Length..].TrimStart(); }
        var details = new List<string>();
        var where = new List<string>();
        if (NavigationPath().Match(text) is { Success: true } nav)
        {
            where.AddRange(nav.Groups["path"].Value.Split('→').Select(p => p.Trim().Trim('«', '»', '"').Trim()).Where(p => p.Length > 0));
            var rest = text[nav.Length..].TrimStart(' ', ',', ':', '.', '–', '-');
            // «… → åpne SearchBarn og velg …»: a last segment that starts with a verb (lower case) is the action, not a place.
            if (where.Count > 1 && char.IsLower(where[^1][0])) { rest = where[^1] + " " + rest; where.RemoveAt(where.Count - 1); }
            text = Capitalise(rest.Trim());
            if (text.Length == 0) text = "Åpne siden over.";
        }
        text = Explain(MoveDetails(text, details), explained);
        var checks = Sentences(expected).Select(s => Explain(MoveDetails(s, details), explained)).Where(s => s.Length > 0).ToList();
        return new ReadableStep(number, where, text, checks, details.Distinct(StringComparer.Ordinal).ToList(), isEvidence);
    }

    /// <summary>«Verifisere at X» reads «Testen viser at X».</summary>
    public static string? Goal(string? purpose)
    {
        var p = Clean(purpose);
        if (p.Length == 0) return null;
        if (VerifyPrefix().Match(p) is { Success: true } m)
            p = (m.Groups["at"].Success ? "Testen viser at " : "Testen sjekker ") + p[m.Length..].TrimStart();
        return Capitalise(p);
    }

    /// <summary>The preconditions as a list (bullets split), with «Avhengigheter:» moved to <c>Background</c>.</summary>
    private static (List<string> Prepare, List<string> Background) Preparation(string? preconditions, string? environment)
    {
        var prepare = new List<string>();
        var background = new List<string>();
        foreach (var raw in (preconditions ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var line = Clean(raw.TrimStart('•', '-', '*', ' '));
            if (line.Length == 0) continue;
            if (line.StartsWith("Avhengigheter:", StringComparison.OrdinalIgnoreCase)) background.Add(line);
            else prepare.Add(line);
        }
        if (Clean(environment) is { Length: > 0 } env && !prepare.Contains(env, StringComparer.Ordinal)) prepare.Add("Miljø: " + env);
        return (prepare, background);
    }

    /// <summary>Splits text into sentences (abbreviations such as «kl.», «f.eks.», «nr.» do not end one; «;» does).</summary>
    public static List<string> Sentences(string? text)
    {
        var t = Clean(text);
        if (t.Length == 0) return [];
        var masked = Abbreviation().Replace(t, m => m.Value.Replace('.', '․'));
        return [.. SentenceEnd().Split(masked).Select(s => s.Replace('․', '.').Trim().TrimEnd(';').Trim()).Where(s => s.Length > 0).Select(Capitalise)];
    }

    /// <summary>A parenthesis that is mostly code (a file name, a key, a glob, a quoted setting) leaves the sentence and becomes a detail.</summary>
    private static string MoveDetails(string text, List<string> details) =>
        Spaces().Replace(Parenthesis().Replace(text, m =>
        {
            var inner = m.Groups[1].Value.Trim();
            if (CodeTokens().Matches(inner).Count == 0 || inner.Length < 6) return m.Value;
            details.Add(inner);
            return "";
        }), " ").Replace(" .", ".").Replace(" ,", ",").Trim();

    /// <summary>Adds the meaning after an HTTP status code the first time the case mentions it.</summary>
    private static string Explain(string text, HashSet<string> explained) =>
        HttpStatus().Replace(text, m =>
        {
            var code = m.Groups["code"].Value;
            if (!StatusMeaning.TryGetValue(code, out var meaning) || !explained.Add(code)) return m.Value;
            var next = m.Index + m.Length < text.Length ? text[m.Index + m.Length] : ' ';
            return next == '(' || text.AsSpan(m.Index + m.Length).TrimStart().StartsWith("(") ? m.Value : $"{m.Value} ({meaning})";
        });

    private static readonly Dictionary<string, string> StatusMeaning = new(StringComparer.Ordinal)
    {
        ["200"] = "OK", ["201"] = "opprettet", ["204"] = "OK, uten innhold", ["400"] = "ugyldig forespørsel", ["401"] = "ikke logget inn",
        ["403"] = "ingen tilgang", ["404"] = "finnes ikke", ["409"] = "konflikt", ["429"] = "for mange forespørsler", ["500"] = "feil i tjenesten",
        ["502"] = "feil i mellomleddet", ["503"] = "tjenesten er utilgjengelig",
    };

    /// <summary>The technical words of the case, each with a plain meaning, in the order they first appear.</summary>
    public static List<ReadableTerm> Terms(string text) =>
        [.. Glossary.Select(g => (g, at: g.Pattern.Match(text)))
            .Where(x => x.at.Success)
            .OrderBy(x => x.at.Index)
            .Select(x => new ReadableTerm(x.g.Term, x.g.Meaning))
            .DistinctBy(t => t.Term)];

    /// <summary>Words per sentence and technical words (glossary terms, code tokens, status codes) per 100 words.</summary>
    public static ReadabilityScore Score(string text, bool explainedTerms = false)
    {
        var t = Clean(text);
        var words = Word().Matches(t).Count;
        if (words == 0) return new ReadabilityScore(0, 0, 0, 0);
        var sentences = Math.Max(1, Sentences(t).Count);
        var technical = CodeTokens().Matches(t).Count + HttpStatus().Matches(t).Count + (explainedTerms ? 0 : Glossary.Sum(g => g.Pattern.Matches(t).Count));
        var wps = Math.Round((double)words / sentences, 1);
        var per100 = technical * 100.0 / words;
        var level = per100 > 6 || wps > 24 ? 2 : per100 > 2.5 || wps > 17 ? 1 : 0;
        return new ReadabilityScore(level, wps, technical, words);
    }

    private static string Clean(string? s) => Spaces().Replace((s ?? "").Replace(' ', ' ').Trim(), " ");
    private static string Capitalise(string s) => s.Length == 0 ? s : char.ToUpper(s[0], System.Globalization.CultureInfo.GetCultureInfo("nb-NO")) + s[1..];

    private sealed record Entry(string Term, string Meaning, Regex Pattern);
    private static Entry E(string term, string meaning, string pattern) => new(term, meaning, new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

    /// <summary>Words the seeded technical and developer testplans use, explained for a tester. Matched as whole words, any inflection.</summary>
    private static readonly Entry[] Glossary =
    [
        E("Pull request (PR)", "Et forslag til en kodeendring som må godkjennes før det flettes inn.", @"\b(PR(-en|-er|-ene)?|pull requests?)\b"),
        E("Pipeline", "En automatisk kjøring som bygger, tester eller publiserer koden.", @"\bpipelin(e|en|es|ene)\b"),
        E("Branch", "En egen arbeidsgren av koden, for eksempel main.", @"\bbranch(es|en|er|ene)?\b"),
        E("Flette (merge)", "Å ta en godkjent endring inn i hovedgrenen.", @"\b(flett(e|es|et|ing|ingen)|merge[ds]?)\b"),
        E("Renovate", "Et verktøy som automatisk foreslår oppdateringer av pakker og avhengigheter.", @"\brenovate\b"),
        E("NuGet", "Pakkesystemet for .NET-biblioteker.", @"\bnuget\b"),
        E("Docker-image", "En ferdigpakket versjon av en tjeneste som kan kjøres i en container.", @"\bdocker\b"),
        E("Container", "Et isolert miljø en tjeneste kjører i.", @"\bcontainer(e|en|ne)?\b"),
        E("Major / minor / patch", "Delene av et versjonsnummer: major = store endringer som kan bryte noe, minor = ny funksjonalitet, patch = feilrettinger.", @"\b(major|minor|patch)\b"),
        E("Etikett (label)", "En merkelapp på en PR eller sak, brukt til sortering.", @"\b(label|labels|etikett(en|er|ene)?)\b"),
        E("Work item", "En sak i Azure DevOps, for eksempel en brukerhistorie eller en feil.", @"\bwork items?\b"),
        E("Branch policy", "Regler en PR må oppfylle før den kan flettes.", @"\b(branch polic(y|ies)|policyen)\b"),
        E("Repo", "Stedet der koden og historikken ligger.", @"\brepo(et|er|ene|sitory)?\b"),
        E("Commit", "En lagret endring i koden.", @"\bcommits?\b"),
        E("UTC", "Verdenstid. Norsk vintertid er UTC + 1 time, sommertid UTC + 2 timer.", @"\bUTC\b"),
        E("API", "Grensesnittet andre systemer og nettsiden bruker for å hente og sende data.", @"\bAPI(-et|-er|-ene|et)?\b"),
        E("Endepunkt", "En bestemt adresse i et API.", @"\bendepunkt(et|er|ene)?\b"),
        E("GraphQL", "En type API der klienten sier nøyaktig hvilke felt den vil ha.", @"\bgraphql\b"),
        E("Token", "En digital adgangsbillett som viser hvem som er logget inn.", @"\btoken(et|s|er|ene)?\b"),
        E("HTTP-statuskode", "Et tall tjenesten svarer med: 2xx = OK, 4xx = feil i forespørselen eller manglende tilgang, 5xx = feil i tjenesten.", @"\b(HTTP|statuskode)\b"),
        E("Proxy", "Et mellomledd som kallene går gjennom, slik at de kan ses og lagres.", @"\bprox(y|yen)\b"),
        E(".har-fil", "En fil med et lagret nettverkskall (det som ble sendt og svart), brukt som bevis.", @"\.har\b"),
        E("p95", "95 % av forespørslene er raskere enn dette.", @"\bp95\b"),
        E("JSON", "Et tekstformat for data.", @"\bjson\b"),
        E("YAML", "Et tekstformat for oppsett, brukt av pipelines.", @"\b(ya?ml)\b"),
        E("README", "Beskrivelsen som ligger øverst i koden.", @"\breadme\b"),
        E("Logg", "Tekst tjenesten skriver om hva den gjør, til feilsøking.", @"\blogg(en|er|ene|ing|post|poster)?\b"),
        E("Metrikk", "Tall som måles automatisk, for eksempel antall kall.", @"\bmetrikk(er|ene)?\b"),
        E("Helsesjekk", "Et endepunkt som svarer om tjenesten lever.", @"\bhelsesjekk(en)?\b"),
        E("Revisjonslogg", "En logg over hvem som gjorde hva og når, som ikke kan endres.", @"\brevisjons(logg|post|poster|tjenesten)\w*\b"),
        E("Bufre (cache)", "Å huske et svar en stund i stedet for å spørre på nytt.", @"\b(bufr\w*|cache\w*)\b"),
        E("Kode 6/7", "Barn med strengt fortrolig (6) eller fortrolig (7) adresse. De skal ikke avsløres for brukere uten tilgang.", @"\bkode\s*6\s*/\s*7\b|\bkode\s*[67]\b"),
        E("BirkId", "Barnets identifikator i BiRK, for eksempel B025-0123.", @"\bbirk-?id\b"),
        E("SCIM", "En standard for å synkronisere brukere og roller fra Entra ID.", @"\bscim\b"),
        E("Brannmur / WAF", "En sperre foran tjenesten som kan blokkere kall.", @"\b(brannmur\w*|WAF)\b"),
        E("WCAG", "Retningslinjene for universell utforming av nettsider.", @"\bwcag\b"),
        E("Skjermleser", "Programvare som leser opp skjermen for blinde og svaksynte.", @"\bskjermleser\w*\b"),
        E("Kodedekning", "Hvor stor del av koden testene kjører.", @"\bkodedekning\w*\b"),
    ];

    [GeneratedRegex(@"^\s*Bevis i BirkNext\s*[:\-–]\s*", RegexOptions.IgnoreCase)]
    private static partial Regex EvidencePrefix();

    /// <summary>A leading navigation path «A → B (→ C …)» up to the first sentence break («:», «.», «,» or « og »).</summary>
    [GeneratedRegex(@"^(?<path>[^.:,→]{1,60}(?:\s*→\s*[^.:,→]{1,60})+?)(?=\s*(?:[:.,]|\s+(?:og|så|og så)\s|$))")]
    private static partial Regex NavigationPath();

    [GeneratedRegex(@"^(?:Verifisere|Bekrefte|Kontrollere|Sjekke)(?<at>\s+at)?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex VerifyPrefix();

    [GeneratedRegex(@"\b(?:kl|f\.eks|bl\.a|ca|nr|osv|dvs|evt|jf|inkl|ekskl|mht|o\.l|pkt|s|e\.l)\.", RegexOptions.IgnoreCase)]
    private static partial Regex Abbreviation();

    [GeneratedRegex(@"(?<=[.!?;])\s+(?=[\p{Lu}«""(0-9])")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\s*\(([^()]{1,200})\)")]
    private static partial Regex Parenthesis();

    /// <summary>Code-like tokens: `code`, file names with an extension, dotted identifiers (criteria.birkId), globs, key: value settings.</summary>
    [GeneratedRegex(@"`[^`]+`|\b[\w\-]+\.(?:ya?ml|json|props|cs|csproj|md|xml|ps1|sh|config)\b|\b[a-z]\w+\.[a-z]\w+(?:\.\w+)*\b|\w+/\*\*|\b\w+:\s*(?:true|false)\b")]
    private static partial Regex CodeTokens();

    /// <summary>An HTTP status code standing alone (not part of an id like B025-0401 or a number like 1 401).</summary>
    [GeneratedRegex(@"(?<![\w\-/.,])(?<code>[2-5]0[0-9]|429)(?![\w\-/]|[.,]\d|\s?(?:ms|millisekund|sekund|minutt|rapport|barn|kall|brukere|per))")]
    private static partial Regex HttpStatus();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Word();
}
