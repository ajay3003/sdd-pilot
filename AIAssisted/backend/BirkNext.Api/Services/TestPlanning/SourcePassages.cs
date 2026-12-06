using System.Text.Json;
using System.Text.RegularExpressions;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>One passage of a project document: a success criterion («SC-010») or a section («DP-19 …»), with its text as written.</summary>
public sealed record SourcePassage(string Id, string Text)
{
    /// <summary>The fingerprint of the WHOLE passage (<see cref="BirkNext.TestPlanning.CaseDocumentLink.FingerprintOf"/>), taken before the text is bounded.</summary>
    public string? Fingerprint { get; init; }
    public string FingerprintOrText => Fingerprint ?? BirkNext.TestPlanning.CaseDocumentLink.FingerprintOf(Text);
}

/// <summary>The passages BirkNext keeps of one document: its success criteria (a spec.md) and, for a document a seeded plan follows, its sections.</summary>
public sealed record DocumentPassages(string Path, string Sha256, List<SourcePassage> Criteria, List<SourcePassage> Sections);

/// <summary>The passages of a project's latest import (2026-12-06).</summary>
public sealed record ProjectPassages(string ProjectKey, DateTimeOffset CapturedAt, List<DocumentPassages> Documents)
{
    public DocumentPassages? Document(string path)
    {
        var wanted = SourcePassageReader.NormalPath(path);
        return Documents.FirstOrDefault(d => SourcePassageReader.NormalPath(d.Path) == wanted)
            ?? Documents.FirstOrDefault(d => SourcePassageReader.NormalPath(d.Path).EndsWith("/" + wanted, StringComparison.Ordinal)
                || wanted.EndsWith("/" + SourcePassageReader.NormalPath(d.Path), StringComparison.Ordinal));
    }
}

/// <summary>
/// Reads the passages a case can rest on besides acceptance scenarios (2026-12-06): a specification's success criteria — where M2LB states its
/// performance, security, privacy and accessibility targets — and the sections of another document (a DPIA review's findings). Pure: the text
/// as written, never interpreted. A struck-through criterion («~~**SC-003** …~~», withdrawn by the source) is not a passage.
/// </summary>
public static partial class SourcePassageReader
{
    /// <summary>The most text kept of one passage (its fingerprint is over the whole passage).</summary>
    public const int MaxText = 1500;

    [GeneratedRegex(@"^\s*(?:[-*+]\s+)?\*\*\s*(?<id>SC-\d{1,4}[a-z]?)\s*\*\*\s*:?\s*(?<text>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex CriterionLine();

    [GeneratedRegex(@"^(?<hashes>#{1,6})\s+(?<title>.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(?<id>[A-Z]{1,6}-\d{1,4}[a-z]?)\b")]
    private static partial Regex HeadingId();

    public static string NormalPath(string? p) => (p ?? "").Replace('\\', '/').Trim().Trim('/').ToLowerInvariant();

    /// <summary>The success criteria of a specification, in order (the first definition of an id wins).</summary>
    public static List<SourcePassage> Criteria(string? markdown)
    {
        var result = new List<SourcePassage>();
        if (string.IsNullOrWhiteSpace(markdown)) return result;
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var inFence = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { inFence = !inFence; continue; }
            if (inFence || lines[i].TrimStart().StartsWith("~~", StringComparison.Ordinal)) continue;
            if (CriterionLine().Match(lines[i]) is not { Success: true } m) continue;
            var text = new List<string> { m.Groups["text"].Value.Trim() };
            // Continuation lines: until a blank line, the next list item, the next bold definition or a heading.
            for (var j = i + 1; j < lines.Length; j++)
            {
                var next = lines[j];
                var t = next.Trim();
                if (t.Length == 0 || Heading().IsMatch(next) || CriterionLine().IsMatch(next) || Regex.IsMatch(t, @"^[-*+]\s") || t.StartsWith("**", StringComparison.Ordinal)
                    || t.StartsWith("~~", StringComparison.Ordinal) || t.StartsWith("```", StringComparison.Ordinal)) break;
                text.Add(t);
            }
            var id = m.Groups["id"].Value.ToUpperInvariant();
            if (result.Any(r => r.Id == id)) continue;
            var joined = string.Join(" ", text.Where(x => x.Length > 0)).Trim();
            if (joined.Length > 0) result.Add(new(id, joined));
        }
        return result;
    }

    /// <summary>
    /// The sections of a document (headings of level 2–4): a section is identified by the id its heading starts with («DP-19: …» → DP-19),
    /// otherwise by its heading. Its text runs to the next heading of the same or a higher level.
    /// </summary>
    public static List<SourcePassage> Sections(string? markdown)
    {
        var result = new List<SourcePassage>();
        if (string.IsNullOrWhiteSpace(markdown)) return result;
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var inFence = false;
        var headings = new List<(int Line, int Level, string Title)>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { inFence = !inFence; continue; }
            if (!inFence && Heading().Match(lines[i]) is { Success: true } h && h.Groups["hashes"].Value.Length is >= 2 and <= 4)
                headings.Add((i, h.Groups["hashes"].Value.Length, h.Groups["title"].Value.Trim()));
        }
        for (var k = 0; k < headings.Count; k++)
        {
            var (line, level, title) = headings[k];
            var end = headings.Skip(k + 1).FirstOrDefault(x => x.Level <= level) is { Title: not null } stop ? stop.Line : lines.Length;
            var body = string.Join("\n", lines[(line + 1)..end]).Trim();
            var id = HeadingId().Match(title) is { Success: true } m ? m.Groups["id"].Value : title;
            if (result.Any(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(new(id, $"{title}\n{body}".Trim()));
        }
        return result;
    }

    /// <summary>The documents (other than specifications) whose sections the seeded plans follow.</summary>
    public static IReadOnlySet<string> TrackedDocuments(IEnumerable<PermanentTestPlanDefinition> definitions) =>
        definitions.SelectMany(d => d.Cases).SelectMany(c => c.Sources).Where(s => s.Section is { Length: > 0 })
            .Select(s => NormalPath(s.Specification)).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The passages of an import's documents: every spec.md's success criteria, and the sections of the documents <paramref name="tracked"/> names
    /// (matched at the end of the path: an archive may wrap everything in one folder). A document with neither is not kept.
    /// </summary>
    public static List<DocumentPassages> Capture(IEnumerable<(string Path, string Content)> documents, IReadOnlySet<string> tracked)
    {
        var result = new List<DocumentPassages>();
        foreach (var (path, content) in documents)
        {
            if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
            var normal = NormalPath(path);
            var criteria = normal.EndsWith("/spec.md", StringComparison.Ordinal) || normal == "spec.md" ? Criteria(content) : [];
            var follow = tracked.Any(t => normal == t || normal.EndsWith("/" + t, StringComparison.Ordinal));
            var sections = follow ? Sections(content) : [];
            if (criteria.Count == 0 && sections.Count == 0) continue;
            result.Add(new(path.Replace('\\', '/'), Specifications.SpecificationCatalogService.Sha(content),
                [.. criteria.Select(Trimmed)], [.. sections.Select(Trimmed)]));
        }
        return result;
    }

    /// <summary>The fingerprint is over the whole passage; the stored text is bounded (the fingerprint is taken before trimming).</summary>
    private static SourcePassage Trimmed(SourcePassage p) => (p.Text.Length <= MaxText ? p : p with { Text = p.Text[..MaxText] + " …" })
        with { Fingerprint = BirkNext.TestPlanning.CaseDocumentLink.FingerprintOf(p.Text) };
}

/// <summary>
/// The passages of each project's latest import (App_Data, one file per project), captured while the import's documents are in memory — the
/// document text itself is not kept, only these passages. Read when plans are read, to compare a case's success criteria and document sections
/// with the version it was written against. A project imported before 2026-12-06 has no file: its passages are «not compared» until the next import.
/// </summary>
public sealed class SourcePassageStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    private readonly object _gate = new();

    public static string DefaultDirectory(IHostEnvironment environment) => System.IO.Path.Combine(ManualTestingDashboardSettingsStore.DefaultDirectory(environment), "passages");

    private string FileOf(string projectKey)
    {
        var safe = new string(projectKey.Trim().ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray()).Trim('.');
        if (safe.Length == 0) throw new ArgumentException("Prosjektet mangler.");
        return System.IO.Path.Combine(directory, safe + ".json");
    }

    public ProjectPassages? Read(string projectKey)
    {
        lock (_gate)
        {
            try
            {
                var file = FileOf(projectKey);
                return File.Exists(file) ? JsonSerializer.Deserialize<ProjectPassages>(File.ReadAllText(file), Json) : null;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or ArgumentException) { return null; }
        }
    }

    public void Save(ProjectPassages passages)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            var file = FileOf(passages.ProjectKey);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(passages, Json));
            File.Move(temp, file, overwrite: true);
        }
    }
}
