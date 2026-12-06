using System.Text.RegularExpressions;

namespace BirkNext.Web.Services;

/// <summary>A section (Markdown heading) of a document that was added, removed or changed between two versions.</summary>
public sealed record SectionChange(string Heading, string What, IReadOnlyList<string> Removed, IReadOnlyList<string> Added);

/// <summary>An identifier (FR-001, US-02, T014, SC-003 …) whose lines were added, removed or changed between two versions.</summary>
public sealed record IdChange(string Id, string What, string? Before, string? After);

/// <summary>What changed between two versions of a Markdown document: sections, identifiers and line counts.</summary>
public sealed record DocumentDiff(IReadOnlyList<SectionChange> Sections, IReadOnlyList<IdChange> Ids, int LinesAdded, int LinesRemoved)
{
    public bool IsEmpty => Sections.Count == 0 && Ids.Count == 0 && LinesAdded == 0 && LinesRemoved == 0;
}

/// <summary>
/// Change Review (2026-12-06): a pure comparison of two versions of a specification, plan, tasks, constitution or data model. It compares by
/// section (the Markdown headings) and by identifier (the ids the SDD documents use), never by position, so a moved paragraph is not a change.
/// Whitespace-only differences are ignored.
/// </summary>
public static partial class DocumentChangeDiff
{
    private const int MaxLinesShown = 12;

    public static DocumentDiff Compare(string? before, string? after)
    {
        var oldLines = Lines(before);
        var newLines = Lines(after);
        var (added, removed) = Counts(oldLines, newLines);
        return new DocumentDiff(SectionChanges(before, after), IdChanges(oldLines, newLines), added, removed);
    }

    private static List<string> Lines(string? text) =>
        [.. (text ?? "").Replace("\r\n", "\n").Split('\n').Select(Normal).Where(l => l.Length > 0)];

    private static string Normal(string line) => Spaces().Replace(line.Trim(), " ");

    private static (int Added, int Removed) Counts(List<string> oldLines, List<string> newLines)
    {
        var remaining = oldLines.GroupBy(l => l, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var added = 0;
        foreach (var l in newLines)
        {
            if (remaining.TryGetValue(l, out var n) && n > 0) remaining[l] = n - 1;
            else added++;
        }
        return (added, remaining.Values.Sum());
    }

    /// <summary>The document split at its headings; text before the first heading is «(Introduction)». A repeated heading gets « (2)».</summary>
    internal static List<(string Heading, List<string> Lines)> Sections(string? text)
    {
        var result = new List<(string, List<string>)>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var heading = "(Introduction)";
        var lines = new List<string>();
        var inFence = false;
        foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.TrimStart().StartsWith("```", StringComparison.Ordinal)) inFence = !inFence;
            var m = inFence ? Match.Empty : Heading().Match(raw);
            if (m.Success)
            {
                if (lines.Count > 0 || result.Count > 0 || heading != "(Introduction)") result.Add((heading, lines));
                var h = Normal(m.Groups[1].Value);
                seen[h] = seen.TryGetValue(h, out var n) ? n + 1 : 1;
                heading = seen[h] > 1 ? $"{h} ({seen[h]})" : h;
                lines = [];
                continue;
            }
            var l = Normal(raw);
            if (l.Length > 0) lines.Add(l);
        }
        if (lines.Count > 0 || heading != "(Introduction)") result.Add((heading, lines));
        return [.. result.Where(s => s.Item1 != "(Introduction)" || s.Item2.Count > 0)];
    }

    private static List<SectionChange> SectionChanges(string? before, string? after)
    {
        var oldSections = Sections(before);
        var newSections = Sections(after);
        var oldByHeading = oldSections.GroupBy(s => s.Heading, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Lines, StringComparer.OrdinalIgnoreCase);
        var newHeadings = newSections.Select(s => s.Heading).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<SectionChange>();
        foreach (var (heading, lines) in newSections)
        {
            if (!oldByHeading.TryGetValue(heading, out var old)) { list.Add(new(heading, "added", [], [.. lines.Take(MaxLinesShown)])); continue; }
            var removed = Except(old, lines);
            var added = Except(lines, old);
            if (removed.Count > 0 || added.Count > 0) list.Add(new(heading, "changed", [.. removed.Take(MaxLinesShown)], [.. added.Take(MaxLinesShown)]));
        }
        foreach (var (heading, lines) in oldSections.Where(s => !newHeadings.Contains(s.Heading)))
            list.Add(new(heading, "removed", [.. lines.Take(MaxLinesShown)], []));
        return list;
    }

    /// <summary>The lines of <paramref name="a"/> that are not in <paramref name="b"/>, counting repeats, in <paramref name="a"/>'s order.</summary>
    private static List<string> Except(List<string> a, List<string> b)
    {
        var remaining = b.GroupBy(l => l, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var l in a)
        {
            if (remaining.TryGetValue(l, out var n) && n > 0) remaining[l] = n - 1;
            else result.Add(l);
        }
        return result;
    }

    private static List<IdChange> IdChanges(List<string> oldLines, List<string> newLines)
    {
        var oldIds = IdLines(oldLines);
        var newIds = IdLines(newLines);
        var list = new List<IdChange>();
        foreach (var (id, lines) in newIds)
        {
            if (!oldIds.TryGetValue(id, out var old)) list.Add(new(id, "added", null, lines[0]));
            else if (!old.SequenceEqual(lines, StringComparer.Ordinal))
                list.Add(new(id, "changed", Except(old, lines).FirstOrDefault() ?? old[0], Except(lines, old).FirstOrDefault() ?? lines[0]));
        }
        foreach (var (id, lines) in oldIds.Where(o => !newIds.ContainsKey(o.Key))) list.Add(new(id, "removed", lines[0], null));
        return [.. list.OrderBy(c => c.Id, StringComparer.Ordinal)];
    }

    /// <summary>Every identifier and the lines that mention it.</summary>
    private static Dictionary<string, List<string>> IdLines(List<string> lines)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var l in lines)
            foreach (var id in Ids().Matches(l).Select(m => m.Value.ToUpperInvariant()).Distinct(StringComparer.Ordinal))
                (map.TryGetValue(id, out var list) ? list : map[id] = []).Add(l);
        return map;
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(.+?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>FR-001, NFR-002, US-01, SC-003, AC-1, PV-11, DP-05 and the task ids T001 … (not dates or version numbers).</summary>
    [GeneratedRegex(@"\b(?:(?:FR|NFR|US|SC|AC|PV|DP|SI|REQ|BR|EP|CR|TC|UC)-\d{1,4}[a-z]?|T\d{3,4})\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ids();
}
