using System.Text.RegularExpressions;

namespace BirkNext.TestPlanning;

// ── Project terminology (2026-12-02) ─────────────────────────────────────────────────────────────────────────────────────────────────────
// What an imported application's own sources say about its words, used to keep them intact in machine translation (provider-independent):
// the application's glossary document (read at Source Analysis and stored on the source snapshot, like the documented tests) and the names its
// sources already define (modules, functional areas, journeys, systems, test groups). Nothing is hardcoded per application: M2LB's
// docs/glossary.md is read because it IS a glossary, and «Rapportmottak» is kept because the test pack names that journey.

/// <summary>What kind of term an entry is (decides how it is matched and what it becomes in the translated text).</summary>
public enum TerminologyKind
{
    /// <summary>A Norwegian domain noun the application keeps (glossary «Norwegian» column): never translated.</summary>
    DomainNoun,
    /// <summary>The code form of a kept noun (glossary «Code form» column, «Foedselsnummer»): in readable text shown as the Norwegian term;
    /// inside an identifier («Skolenaervaer.Submit») it is never touched (identifiers are protected first).</summary>
    CodeForm,
    /// <summary>A name owned outside the application or by infrastructure (glossary «pinned» section): kept exactly.</summary>
    PinnedName,
    /// <summary>A service name the glossary lists: kept exactly.</summary>
    ServiceName,
    /// <summary>A name the application's sources define (module, functional area, journey, system, test group): kept exactly.</summary>
    SourceName,
}

/// <param name="Term">The text as it appears in source text.</param>
/// <param name="Display">What the protected span becomes after translation (the term itself, or the Norwegian term for a code form).</param>
/// <param name="Source">Where it was read (document path, or the kind of source name).</param>
/// <param name="Section">The document section it was read from.</param>
/// <param name="Decided">False when the source marks it as not yet decided (M2LB: ⚠).</param>
public sealed record TerminologyEntry(string Term, string Display, TerminologyKind Kind, string Source, string? Section = null, bool Decided = true);

/// <summary>The terminology read from one source snapshot's documents (stored with the snapshot: per application, per source version).</summary>
public sealed record TerminologySnapshot
{
    public string RuleVersion { get; init; } = TerminologyReader.RuleVersion;
    /// <summary>The documents the terms were read from.</summary>
    public List<string> Documents { get; init; } = [];
    public List<TerminologyEntry> Entries { get; init; } = [];
    /// <summary>What could not be read (malformed tables, conflicts, size).</summary>
    public List<string> Limitations { get; init; } = [];
}

/// <summary>
/// Reads an application's glossary documents: markdown files named glossary / ordliste / terminologi / terminology / begrepsliste (any folder).
/// Tables are read by their headers, not by a fixed layout: a «Norwegian»/«Norsk» column gives kept domain nouns, a «Code»/«Kode» column their
/// code forms, and backticked names under a «pinned» / «owned outside» / «infrastructure» section or a «service names» section are kept exactly.
/// A row marked ⚠ is kept but recorded as not decided. A missing, empty or malformed glossary gives no terms (never an error).
/// </summary>
public static partial class TerminologyReader
{
    public const string RuleVersion = "terminology/1";
    private const int MaxTerms = 5_000;

    private static readonly HashSet<string> GlossaryNames = new(StringComparer.OrdinalIgnoreCase)
        { "glossary", "ordliste", "terminologi", "terminology", "begrepsliste", "begreper", "domain-glossary" };

    /// <summary>A glossary document by its file name (not a spec's «glossary-…-items.md» work list).</summary>
    public static bool IsGlossary(string path)
    {
        var name = path.Replace('\\', '/').Split('/')[^1];
        return name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && GlossaryNames.Contains(name[..^3]);
    }

    public static TerminologySnapshot Read(IEnumerable<(string Path, string Content)> documents)
    {
        var docs = documents.Where(d => IsGlossary(d.Path)).OrderBy(d => d.Path.Count(c => c == '/')).ThenBy(d => d.Path, StringComparer.Ordinal).ToList();
        var entries = new List<TerminologyEntry>();
        var limitations = new List<string>();
        foreach (var (path, content) in docs)
        {
            try { entries.AddRange(ReadOne(path, content)); }
            catch (Exception e) when (e is RegexMatchTimeoutException or ArgumentException or IndexOutOfRangeException) { limitations.Add($"{path}: could not be read ({e.GetType().Name})."); }
        }
        // The shallowest glossary is the authoritative one (M2LB: docs/glossary.md); a deeper one only adds terms it does not have.
        var kept = new List<TerminologyEntry>();
        foreach (var e in entries)
        {
            var same = kept.FirstOrDefault(k => string.Equals(k.Term, e.Term, StringComparison.OrdinalIgnoreCase) && k.Kind == e.Kind);
            if (same is null) { kept.Add(e); continue; }
            if (!string.Equals(same.Display, e.Display, StringComparison.Ordinal))
                limitations.Add($"«{e.Term}»: {same.Source} says «{same.Display}», {e.Source} says «{e.Display}»; the first is used.");
        }
        if (kept.Count > MaxTerms) { limitations.Add($"{kept.Count:N0} terms; the first {MaxTerms:N0} are used."); kept = kept.Take(MaxTerms).ToList(); }
        return new TerminologySnapshot { Documents = [.. docs.Select(d => d.Path)], Entries = kept, Limitations = limitations };
    }

    [GeneratedRegex(@"`([^`]{1,80})`")] private static partial Regex Ticked();
    [GeneratedRegex(@"\s*\([^)]*\)")] private static partial Regex Parenthesis();

    private static IEnumerable<TerminologyEntry> ReadOne(string path, string content)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        string? section = null;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.StartsWith('#')) { section = line.TrimStart('#').Trim(); continue; }
            if (!line.StartsWith('|') || i + 1 >= lines.Length || !Regex.IsMatch(lines[i + 1].Trim(), @"^\|[\s:\-|]+\|?$")) continue;
            var header = Cells(line).Select(h => h.ToLowerInvariant()).ToList();
            var norwegian = header.FindIndex(h => h.Contains("norwegian") || h.Contains("norsk"));
            var code = header.FindIndex(h => h.Contains("code") || h.Contains("kode"));
            var pinned = section is not null && Regex.IsMatch(section, "pinned|owned outside|infrastructure|låst|eksternt eid", RegexOptions.IgnoreCase);
            var services = section is not null && Regex.IsMatch(section, "service names|tjenestenavn", RegexOptions.IgnoreCase);
            for (i += 2; i < lines.Length && lines[i].Trim().StartsWith('|'); i++)
            {
                var row = lines[i].Trim();
                var cells = Cells(row);
                var decided = !row.Contains('⚠');
                if (norwegian >= 0 && norwegian < cells.Count)
                {
                    var terms = Parenthesis().Replace(cells[norwegian].Replace("`", ""), "").Split([" / ", ",", ";"], StringSplitOptions.RemoveEmptyEntries)
                        .Select(t => t.Trim().Trim('*').Trim()).Where(t => t.Length >= 3 && t.Any(char.IsLetter)).ToList();
                    foreach (var t in terms) yield return new(t, t, TerminologyKind.DomainNoun, path, section, decided);
                    if (code >= 0 && code < cells.Count && terms.Count > 0)
                    {
                        var codes = Ticked().Matches(cells[code]).Select(m => m.Groups[1].Value.Trim()).Where(c => Regex.IsMatch(c, @"^[A-Za-z][A-Za-z0-9]{2,}$")).ToList();
                        for (var k = 0; k < codes.Count; k++)
                        {
                            var display = terms[Math.Min(k, terms.Count - 1)];
                            if (!string.Equals(codes[k], display, StringComparison.OrdinalIgnoreCase))
                                yield return new(codes[k], display, TerminologyKind.CodeForm, path, section, decided);
                        }
                    }
                }
                else if (pinned || services)
                {
                    foreach (var m in Ticked().Matches(row).Cast<Match>())
                    {
                        var name = m.Groups[1].Value.Trim().Trim('"');
                        if (name.Length >= 3 && name.Any(char.IsLetter) && !name.Contains(' ') || services && name.Length >= 3)
                            yield return new(name, name, services ? TerminologyKind.ServiceName : TerminologyKind.PinnedName, path, section, decided);
                    }
                    if (services && cells.Count > 0 && Parenthesis().Replace(cells[0].Replace("`", "").Replace("*", ""), "").Trim() is { Length: >= 3 } plain && !plain.Contains(' '))
                        yield return new(plain, plain, TerminologyKind.ServiceName, path, section, decided);
                }
            }
            i--;
        }
    }

    private static List<string> Cells(string row) => [.. row.Trim().Trim('|').Split('|').Select(c => c.Trim())];
}

/// <summary>
/// The terms one translation keeps intact: the application's glossary (from its source snapshot) and the names its sources define. Matching is
/// boundary-aware and longest first; a protected span is never sent to a translator as ordinary text, and comes back as <see cref="TerminologyEntry.Display"/>.
/// Precedence (highest first): technical identifiers (<see cref="ScenarioPlanning.Protect(string)"/>, untouched) → pinned and service names and
/// source names (exactly as written) → glossary domain nouns and code forms (the Norwegian term) → words with Norwegian letters → everything else
/// is translated.
/// </summary>
public sealed class ProjectTerminology
{
    public static readonly ProjectTerminology Empty = new([]);

    private readonly List<(Regex Pattern, TerminologyEntry Entry)> _patterns;

    public IReadOnlyList<TerminologyEntry> Entries { get; }

    public ProjectTerminology(IEnumerable<TerminologyEntry> entries)
    {
        Entries = [.. entries.Where(e => e.Term.Trim().Length >= 3).GroupBy(e => (e.Term.Trim(), e.Kind)).Select(g => g.First())];
        _patterns = [.. Entries.OrderByDescending(e => e.Term.Length).Select(e =>
        {
            var exact = e.Kind is TerminologyKind.PinnedName or TerminologyKind.ServiceName or TerminologyKind.SourceName;
            var pattern = $@"(?<![\p{{L}}\p{{N}}_⟦.\-/]){Regex.Escape(e.Term.Trim())}(?![\p{{L}}\p{{N}}_⟧\-/]|\.\p{{L}})";
            return (new Regex(pattern, (exact ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)), e);
        })];
    }

    /// <summary>The names the application's sources define, as terms kept exactly (functional areas, modules, journeys, systems, test groups).</summary>
    public static IEnumerable<TerminologyEntry> SourceNames(IEnumerable<string?> names, string source) =>
        names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Where(n => n.Length >= 3 && n.Length <= 80 && n.Any(char.IsLetter) && !n.Contains('/') && !n.Contains('\\'))
            .Distinct(StringComparer.Ordinal).Select(n => new TerminologyEntry(n, n, TerminologyKind.SourceName, source));

    /// <summary>Every protected span of <paramref name="text"/> (placeholders already in it are skipped), with what it becomes after translation.</summary>
    public string Mask(string text, List<string> tokens)
    {
        // A BirkNext composite title «<name> · <rest>» (a journey or area name before the middle dot) keeps its name.
        var composite = Regex.Match(text, @"^(?<name>[^·⟦\n]{2,60}?) · (?=\S)");
        if (composite.Success && composite.Groups["name"].Value.Any(char.IsLetter))
        {
            tokens.Add(composite.Groups["name"].Value);
            text = $"⟦{tokens.Count - 1}⟧ · " + text[composite.Length..];
        }
        foreach (var (pattern, entry) in _patterns)
        {
            text = pattern.Replace(text, m =>
            {
                var value = entry.Kind == TerminologyKind.CodeForm || entry.Kind == TerminologyKind.DomainNoun && !string.Equals(m.Value, entry.Display, StringComparison.Ordinal)
                    ? MatchCase(entry.Display, m.Value) : m.Value;
                tokens.Add(value);
                return $"⟦{tokens.Count - 1}⟧";
            });
        }
        // A word with Norwegian letters is Norwegian: never sent to an English → Norwegian model.
        return Regex.Replace(text, @"(?<![\p{L}⟦])[\p{L}]*[æøåÆØÅ][\p{L}]*", m => { tokens.Add(m.Value); return $"⟦{tokens.Count - 1}⟧"; });
    }

    /// <summary>The Norwegian term with the case of where it stood («Foedselsnummer» → «Fødselsnummer», «foedselsnummer» → «fødselsnummer»).</summary>
    private static string MatchCase(string display, string matched) =>
        matched.Length > 0 && char.IsUpper(matched[0]) && display.Length > 0 ? char.ToUpper(display[0]) + display[1..]
        : matched.Length > 0 && char.IsLower(matched[0]) && display.Length > 0 && !display.All(c => !char.IsLetter(c) || char.IsUpper(c)) ? char.ToLower(display[0]) + display[1..]
        : display;
}
