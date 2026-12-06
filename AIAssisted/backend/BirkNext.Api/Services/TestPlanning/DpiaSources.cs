using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Reads the DPIA and risk documents of an import (2026-12-06) for the DPIA explorer:
/// <list type="bullet">
/// <item>a DPIA from its source JSON — every <c>.json</c> in a folder whose name contains «dpia» (the bufdir-dpia skill writes
/// <c>dpia-kilder/del1.json</c>, <c>del2.json</c>, <c>vedlegg1.json</c>) is one document;</item>
/// <item>a DPIA review or a ROS/risk analysis in Markdown — a file whose name has «dpia», «ros», «risiko», «risk» or «pvk» as a word.</item>
/// </list>
/// Skill templates and tool folders (<c>.claude/</c>, <c>node_modules/</c>, <c>bin/</c>, <c>obj/</c>) are not documents of the project. What the
/// documents say is kept as written; nothing is inferred.
/// </summary>
public static partial class DpiaSourceReader
{
    public const int MaxDocuments = 40;
    private const int MaxJsonBytes = 4 * 1024 * 1024, MaxMarkdownBytes = 2 * 1024 * 1024, MaxFindingText = 8000;

    [GeneratedRegex(@"(^|[-_. ])(dpia|ros|risiko|risikoanalyse|risk|risks|pvk|personvernkonsekvensvurdering)([-_.]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RiskName();

    [GeneratedRegex(@"^(?<hashes>#{1,6})\s+(?<title>.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(?<id>[A-ZÆØÅ]{1,5}-\d{1,4}[a-z]?)\s*[:.–—-]?\s*(?<title>.*)$")]
    private static partial Regex IdHeading();

    [GeneratedRegex(@"\b[A-ZÆØÅ]{2,5}-\d{1,4}\b")]
    private static partial Regex AnyId();

    private static string Normal(string p) => p.Replace('\\', '/').Trim('/');

    private static bool Excluded(string lower) =>
        lower.StartsWith(".claude/", StringComparison.Ordinal) || lower.Contains("/.claude/", StringComparison.Ordinal) || lower.Contains("node_modules/", StringComparison.Ordinal)
        || lower.Contains("/bin/", StringComparison.Ordinal) || lower.Contains("/obj/", StringComparison.Ordinal) || lower.StartsWith(".git/", StringComparison.Ordinal);

    /// <summary>Whether a path is a DPIA source JSON (in a «dpia» folder).</summary>
    public static bool IsDpiaJson(string path)
    {
        var lower = Normal(path).ToLowerInvariant();
        if (Excluded(lower) || !lower.EndsWith(".json", StringComparison.Ordinal)) return false;
        var folders = lower.Split('/')[..^1];
        return folders.Any(f => f.Contains("dpia", StringComparison.Ordinal));
    }

    /// <summary>Whether a path is a DPIA review or a ROS/risk analysis in Markdown (by its file name).</summary>
    public static bool IsRiskMarkdown(string path)
    {
        var lower = Normal(path).ToLowerInvariant();
        if (Excluded(lower) || !(lower.EndsWith(".md", StringComparison.Ordinal) || lower.EndsWith(".markdown", StringComparison.Ordinal))) return false;
        return RiskName().IsMatch(System.IO.Path.GetFileNameWithoutExtension(lower));
    }

    /// <summary>The DPIA and risk documents of a ZIP archive (unreadable archives give none). 2026-12-06 (archive ownership rule): the archive is
    /// read by the canonical bounded reader (paths, symlinks, sizes validated), never opened here.</summary>
    public static List<DpiaDocument> FromArchive(byte[] zip) =>
        BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceArchiveReader.ReadDetailed("import.zip", zip, captureDocuments: true) is { Workspace: { } ws }
            ? FromWorkspace(ws) : [];

    /// <summary>The DPIA and risk documents of an import the canonical reader has read (its JSON, Markdown and source files).</summary>
    public static List<DpiaDocument> FromWorkspace(BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceArchiveReader.Workspace ws)
    {
        var all = FilesOf(ws);
        var files = all.Where(f => IsDpiaJson(f.Path) ? f.Content.Length <= MaxJsonBytes : IsRiskMarkdown(f.Path) && f.Content.Length <= MaxMarkdownBytes).ToList();
        var documents = Read(files);
        // The risk engine (2026-12-06): the risks' measures checked against the same import's source.
        return documents.Any(d => d.Risks.Count > 0) ? DpiaRiskEngine.Assess(documents, DpiaRiskEngine.SourceOf(all)) : documents;
    }

    /// <summary>Every text file the canonical reader kept (documents, JSON/YAML, source, evidence and UI files), once per path.</summary>
    public static List<(string Path, string Content)> FilesOf(BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceArchiveReader.Workspace ws) =>
        [.. new[] { ws.DocumentFiles, ws.ConfigurationFiles, ws.Files, ws.EvidenceFiles, ws.UiFiles }
            .SelectMany(list => list ?? []).Select(f => (Path: Normal(f.Path), f.Content)).DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The DPIA and risk documents among the given files: the JSON parts of one folder make one DPIA; each Markdown file is one document.</summary>
    public static List<DpiaDocument> Read(IEnumerable<(string Path, string Content)> files)
    {
        var list = files.Select(f => (Path: Normal(f.Path), f.Content)).ToList();
        var result = new List<DpiaDocument>();
        foreach (var folder in list.Where(f => IsDpiaJson(f.Path)).GroupBy(f => f.Path.Contains('/') ? f.Path[..f.Path.LastIndexOf('/')] : "").OrderBy(g => g.Key, StringComparer.Ordinal))
            if (Assessment(folder.Key, [.. folder.OrderBy(f => f.Path, StringComparer.Ordinal)]) is { } doc) result.Add(doc);
        foreach (var md in list.Where(f => IsRiskMarkdown(f.Path)).OrderBy(f => f.Path, StringComparer.Ordinal))
            if (Markdown(md.Path, md.Content) is { } doc) result.Add(doc);
        return [.. result.Take(MaxDocuments)];
    }

    // ── DPIA from source JSON ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.Number when v.TryGetInt32(out var i) => i,
            JsonValueKind.String when int.TryParse(v.GetString(), out var j) => j,
            _ => 0,
        } : 0;

    private static IEnumerable<JsonElement> Array(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private static string Text(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString() ?? "",
        JsonValueKind.Array => string.Join("\n", e.EnumerateArray().Select(Text)),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => e.ToString(),
        _ => "",
    };

    private static DpiaDocument? Assessment(string folder, List<(string Path, string Content)> parts)
    {
        string? title = null;
        var meta = new List<KeyValuePair<string, string>>();
        var intro = new List<string>();
        var sections = new List<DpiaSection>();
        var questions = new List<DpiaQuestion>();
        var risks = new List<DpiaRisk>();
        string? residual = null;
        var clarifications = 0;
        var used = new List<string>();
        foreach (var (path, content) in parts)
        {
            JsonDocument json;
            try { json = JsonDocument.Parse(content); } catch (JsonException) { continue; }
            using (json)
            {
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                var part = Str(root, "part") is { Length: > 0 } p ? p : Str(root, "title") ?? System.IO.Path.GetFileNameWithoutExtension(path);
                var hasSections = root.TryGetProperty("sections", out _);
                var hasRisks = root.TryGetProperty("risks", out _);
                if (!hasSections && !hasRisks) continue;
                used.Add(path);
                clarifications += Regex.Matches(content, @"\[AVKLARES", RegexOptions.IgnoreCase).Count;
                if (title is null && hasSections && Str(root, "title") is { Length: > 0 } t) title = t;
                if (meta.Count == 0 && root.TryGetProperty("meta", out var m) && m.ValueKind == JsonValueKind.Object)
                    meta.AddRange(m.EnumerateObject().Select(x => new KeyValuePair<string, string>(x.Name, Text(x.Value))).Where(kv => kv.Value.Length > 0));
                if (intro.Count == 0) intro.AddRange(Array(root, "intro").Select(Text).Where(s => s.Length > 0));
                foreach (var s in Array(root, "sections"))
                    sections.Add(new DpiaSection(part, Str(s, "heading") ?? "", Math.Max(1, Int(s, "level")), [.. Array(s, "blocks").Select(Block)]));
                questions.AddRange(Array(root, "open_questions").Select(Text).Where(q => q.Length > 0).Select(q => new DpiaQuestion(part, q)));
                foreach (var r in Array(root, "risks"))
                {
                    var detail = Str(r, "utdyp");
                    risks.Add(new DpiaRisk
                    {
                        Id = Str(r, "id") ?? $"R{risks.Count + 1}", Scenario = Str(r, "scenario") ?? "", Area = Str(r, "omrade") ?? "Uten område", Detail = detail,
                        Activities = Str(r, "aktiviteter"), Affected = Str(r, "berorte"), Principles = Str(r, "prinsipper"), Consequences = Str(r, "konsekvenser"),
                        ExistingMeasures = Str(r, "eksisterende_tiltak"), NewMeasures = Str(r, "nye_tiltak"),
                        S = Int(r, "s"), K = Int(r, "k"), S2 = Int(r, "s2"), K2 = Int(r, "k2"),
                        References = [.. AnyId().Matches(detail ?? "").Select(x => x.Value).Distinct(StringComparer.Ordinal)],
                    });
                }
                if (Str(root, "restrisiko") is { Length: > 0 } rest) residual = rest;
            }
        }
        if (used.Count == 0) return null;
        return new DpiaDocument
        {
            Id = "dpia:" + folder.ToLowerInvariant(), Title = title ?? $"DPIA ({(folder.Length > 0 ? folder : "rot")})", Kind = DpiaDocumentKind.Assessment, Paths = used,
            Meta = meta, Intro = intro, Sections = sections, OpenQuestions = questions, Risks = risks, ResidualRisk = residual, Clarifications = clarifications,
        };
    }

    private static DpiaBlock Block(JsonElement b)
    {
        if (b.ValueKind == JsonValueKind.String) return new DpiaBlock { Type = "p", Text = b.GetString() };
        var type = Str(b, "type") ?? "p";
        List<List<string>>? rows = b.TryGetProperty("rows", out var r) && r.ValueKind == JsonValueKind.Array
            ? [.. r.EnumerateArray().Select(row => row.ValueKind == JsonValueKind.Array ? row.EnumerateArray().Select(Text).ToList() : [Text(row)])]
            : null;
        List<string>? columns = b.TryGetProperty("columns", out var c) && c.ValueKind == JsonValueKind.Array ? [.. c.EnumerateArray().Select(Text)] : null;
        return new DpiaBlock { Type = type, Text = Str(b, "text"), Columns = columns, Rows = rows };
    }

    // ── Markdown: a DPIA review or a ROS/risk analysis ─────────────────────────────────────────────────────────────────────────────────

    private sealed record MdSection(int Level, string Title, string Body);

    private static List<MdSection> Sections(string[] lines)
    {
        var heads = new List<(int Line, int Level, string Title)>();
        var fence = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal)) { fence = !fence; continue; }
            if (!fence && Heading().Match(lines[i]) is { Success: true } h) heads.Add((i, h.Groups["hashes"].Value.Length, h.Groups["title"].Value.Trim()));
        }
        return [.. heads.Select((h, k) =>
        {
            var end = heads.Skip(k + 1).FirstOrDefault(x => x.Level <= h.Level) is { Title: not null } stop ? stop.Line : lines.Length;
            return new MdSection(h.Level, h.Title, string.Join("\n", lines[(h.Line + 1)..end]).Trim());
        })];
    }

    /// <summary>The rows of every Markdown table: header cells (lower case) and data rows.</summary>
    private static List<(List<string> Header, List<List<string>> Rows)> Tables(string[] lines)
    {
        static List<string> Cells(string l) => [.. l.Trim().Trim('|').Split('|').Select(c => c.Trim())];
        var result = new List<(List<string>, List<List<string>>)>();
        for (var i = 0; i + 1 < lines.Length; i++)
        {
            if (!lines[i].TrimStart().StartsWith('|') || !Regex.IsMatch(lines[i + 1], @"^\s*\|?\s*:?-{2,}")) continue;
            var header = Cells(lines[i]).Select(c => c.ToLowerInvariant()).ToList();
            var rows = new List<List<string>>();
            var j = i + 2;
            for (; j < lines.Length && lines[j].TrimStart().StartsWith('|'); j++) rows.Add(Cells(lines[j]));
            result.Add((header, rows));
            i = j - 1;
        }
        return result;
    }

    private static int Column(List<string> header, params string[] names) =>
        header.FindIndex(h => names.Any(n => h == n || h.StartsWith(n + " ", StringComparison.Ordinal) || h.StartsWith(n + "(", StringComparison.Ordinal)));

    private static string Plain(string s) => Regex.Replace(s, @"\*\*|`", "").Trim();

    private static DpiaDocument? Markdown(string path, string content)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var sections = Sections(lines);
        var tables = Tables(lines);
        var title = sections.FirstOrDefault(s => s.Level == 1)?.Title ?? System.IO.Path.GetFileNameWithoutExtension(path);
        var meta = lines.Take(30).Select(l => Regex.Match(l, @"^\*\*(?<k>[^*]{1,40})\*\*\s*:\s*(?<v>.+)$")).Where(m => m.Success)
            .Select(m => new KeyValuePair<string, string>(m.Groups["k"].Value.Trim(), Plain(m.Groups["v"].Value))).ToList();
        // The overview table: severity, status and action per finding id.
        var overview = new Dictionary<string, (string? Severity, string? Status, string? Action)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (header, rows) in tables)
        {
            var id = Column(header, "id");
            if (id < 0) continue;
            var sev = Column(header, "severity", "alvorlighet", "alvorlighetsgrad", "risikonivå");
            var status = Column(header, "status");
            var action = Column(header, "action", "tiltak", "anbefaling");
            if (sev < 0 && status < 0) continue;
            foreach (var row in rows)
                if (row.ElementAtOrDefault(id) is { Length: > 0 } rid && IdHeading().IsMatch(rid))
                    overview[rid.Trim()] = (sev >= 0 ? row.ElementAtOrDefault(sev) : null, status >= 0 ? row.ElementAtOrDefault(status) : null, action >= 0 ? row.ElementAtOrDefault(action) : null);
        }
        var findings = new List<DpiaFinding>();
        foreach (var s in sections.Where(s => s.Level is >= 2 and <= 4))
        {
            if (IdHeading().Match(s.Title) is not { Success: true } m || m.Groups["title"].Value.Length == 0) continue;
            var id = m.Groups["id"].Value;
            if (findings.Any(f => f.Id == id)) continue;
            var prefix = id[..id.IndexOf('-')];
            var summary = Regex.Match(s.Body, @"\*\*(In short|Kort sagt|Kort)\*\*\s*:\s*(?<t>.+)") is { Success: true } sm ? Plain(sm.Groups["t"].Value)
                : s.Body.Split("\n\n").Select(Plain).FirstOrDefault(p => p.Length > 0 && !p.StartsWith('|'));
            var status = Regex.Match(s.Body, @"^\*\*(?<s>Verified|Reported|Partly verified|Verifisert|Rapportert)\*\*", RegexOptions.Multiline) is { Success: true } st ? st.Groups["s"].Value : null;
            var o = overview.GetValueOrDefault(id);
            findings.Add(new DpiaFinding
            {
                Id = id, Title = Plain(m.Groups["title"].Value), Summary = summary, Severity = o.Severity is { Length: > 0 } sev ? sev : null,
                Status = o.Status is { Length: > 0 } os ? os : status, Action = o.Action is { Length: > 0 } a ? a : null,
                Text = s.Body.Length > MaxFindingText ? s.Body[..MaxFindingText] + " …" : s.Body,
                Risks = [.. AnyId().Matches(s.Body).Select(x => x.Value).Where(x => !x.StartsWith(prefix + "-", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)],
            });
        }
        // Risks of a ROS/risk analysis: a table with an id column and S and K (probability and consequence).
        var risks = new List<DpiaRisk>();
        foreach (var (header, rows) in tables)
        {
            var id = Column(header, "id", "nr");
            var s = Column(header, "s", "sannsynlighet");
            var k = Column(header, "k", "konsekvens");
            if (id < 0 || s < 0 || k < 0) continue;
            var s2 = Column(header, "s2", "s etter", "sannsynlighet etter");
            var k2 = Column(header, "k2", "k etter", "konsekvens etter");
            var scenario = Column(header, "scenario", "risiko", "hendelse", "beskrivelse", "uønsket hendelse");
            var area = Column(header, "område", "omrade", "kategori", "area");
            var measures = Column(header, "tiltak", "measures", "nye tiltak");
            static int N(List<string> row, int i) => i >= 0 && int.TryParse(Regex.Match(row.ElementAtOrDefault(i) ?? "", @"\d").Value, out var n) ? n : 0;
            foreach (var row in rows)
                if (row.ElementAtOrDefault(id) is { Length: > 0 } rid && risks.All(r => r.Id != rid))
                    risks.Add(new DpiaRisk
                    {
                        Id = Plain(rid), Scenario = scenario >= 0 ? Plain(row.ElementAtOrDefault(scenario) ?? "") : "", Area = area >= 0 && row.ElementAtOrDefault(area) is { Length: > 0 } ar ? Plain(ar) : "Uten område",
                        NewMeasures = measures >= 0 ? row.ElementAtOrDefault(measures) : null, S = N(row, s), K = N(row, k), S2 = N(row, s2), K2 = N(row, k2),
                    });
        }
        if (findings.Count == 0 && risks.Count == 0) return null;
        var name = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        var kind = risks.Count > 0 && findings.Count == 0 || Regex.IsMatch(name, @"(^|[-_. ])(ros|risiko|risikoanalyse|risk|risks)([-_.]|$)") && !name.Contains("review", StringComparison.Ordinal)
            ? DpiaDocumentKind.RiskAnalysis : DpiaDocumentKind.Review;
        return new DpiaDocument
        {
            Id = "md:" + path.ToLowerInvariant(), Title = Plain(title), Kind = kind, Paths = [path], Meta = meta, Findings = findings, Risks = risks,
            Clarifications = Regex.Matches(content, @"\[AVKLARES", RegexOptions.IgnoreCase).Count,
        };
    }

    /// <summary>The testplan cases that verify a review's findings: the plan definitions' document-section sources in the same document.</summary>
    public static List<DpiaCaseLink> CasesFor(DpiaDocument doc, IEnumerable<PermanentTestPlanDefinition> definitions)
    {
        if (doc.Findings.Count == 0) return [];
        var ids = doc.Findings.Select(f => f.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = doc.Paths.Select(p => p.ToLowerInvariant()).ToList();
        bool Same(string spec) { var s = Normal(spec).ToLowerInvariant(); return paths.Any(p => p == s || p.EndsWith("/" + s, StringComparison.Ordinal)); }
        return [.. definitions.SelectMany(d => d.Cases.SelectMany(c => c.Sources
                .Where(s => s.Section is { Length: > 0 } sec && ids.Contains(sec) && Same(s.Specification))
                .Select(s => new DpiaCaseLink(s.Section!.ToUpperInvariant(), d.Key, d.PlanName, c.Id, c.Title))))
            .DistinctBy(l => (l.FindingId, l.PlanKey, l.CaseId))];
    }
}

/// <summary>The DPIA and risk documents of each project's latest import (App_Data, one file per project), kept for the DPIA explorer.</summary>
public sealed class DpiaSourceStore(string directory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };
    private readonly object _gate = new();

    public static string DefaultDirectory(IHostEnvironment environment) => System.IO.Path.Combine(ManualTestingDashboardSettingsStore.DefaultDirectory(environment), "dpia");

    private string FileOf(string projectKey, string suffix = "")
    {
        var safe = new string(projectKey.Trim().ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray()).Trim('.');
        if (safe.Length == 0) throw new ArgumentException("Prosjektet mangler.");
        return System.IO.Path.Combine(directory, safe + suffix + ".json");
    }

    public DpiaProjectSources? Read(string projectKey) => ReadFile(projectKey, "");

    /// <summary>Change Review (2026-12-06): the versions a reader accepted as reviewed (the first import's documents until someone accepts one).</summary>
    public DpiaProjectSources? ReadReviewed(string projectKey) => ReadFile(projectKey, ".reviewed");

    private DpiaProjectSources? ReadFile(string projectKey, string suffix)
    {
        lock (_gate)
        {
            try
            {
                var file = FileOf(projectKey, suffix);
                return File.Exists(file) ? JsonSerializer.Deserialize<DpiaProjectSources>(File.ReadAllText(file), Json) : null;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or ArgumentException) { return null; }
        }
    }

    /// <summary>Keeps the latest import's documents. The first time, they are also the reviewed baseline: nothing is reported as changed until a
    /// later import differs (Change Review appears only when a change is detected).</summary>
    public void Save(DpiaProjectSources sources)
    {
        lock (_gate)
        {
            WriteFile(sources, "");
            if (!File.Exists(FileOf(sources.ProjectKey, ".reviewed"))) WriteFile(sources, ".reviewed");
        }
    }

    /// <summary>The documents whose current version differs from the reviewed one (a document removed since is one «removed» change).</summary>
    public List<DpiaDocumentChanges> Changes(string projectKey)
    {
        if (Read(projectKey) is not { } current || ReadReviewed(projectKey) is not { } reviewed) return [];
        var result = new List<DpiaDocumentChanges>();
        foreach (var doc in current.Documents)
        {
            var before = reviewed.Documents.FirstOrDefault(d => d.Id == doc.Id);
            var changes = DpiaChanges.Compare(before, doc);
            if (changes.Count > 0) result.Add(new(doc.Id, doc.Title, doc.Kind, reviewed.CapturedAt, DpiaChanges.Fingerprint(doc), changes));
        }
        foreach (var gone in reviewed.Documents.Where(r => current.Documents.All(d => d.Id != r.Id)))
            result.Add(new(gone.Id, gone.Title, gone.Kind, reviewed.CapturedAt, "", [new("document", gone.Id, "removed", $"Document no longer in the import: {gone.Title}")]));
        return result;
    }

    /// <summary>Accepts the current version of one document as reviewed (a removed document leaves the baseline). False when there is nothing to accept.</summary>
    public bool AcceptReviewed(string projectKey, string id)
    {
        lock (_gate)
        {
            if (Read(projectKey) is not { } current) return false;
            var reviewed = ReadReviewed(projectKey) ?? new DpiaProjectSources(current.ProjectKey, DateTimeOffset.UtcNow, []);
            var docs = reviewed.Documents.Where(d => d.Id != id).ToList();
            var now = current.Documents.FirstOrDefault(d => d.Id == id);
            if (now is null && docs.Count == reviewed.Documents.Count) return false;
            if (now is not null) docs.Add(now);
            WriteFile(new DpiaProjectSources(current.ProjectKey, DateTimeOffset.UtcNow, docs), ".reviewed");
            return true;
        }
    }

    private void WriteFile(DpiaProjectSources sources, string suffix)
    {
        Directory.CreateDirectory(directory);
        var file = FileOf(sources.ProjectKey, suffix);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(sources, Json));
        File.Move(temp, file, overwrite: true);
    }
}
