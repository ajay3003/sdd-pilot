using BirkNext.TestData;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-10 (user: «yes add history with restore»): what an earlier version of added data held, as short readable lines, and which of
/// them differ from the current version — so a tester can choose the version to restore without opening JSON.
/// </summary>
public static class TestDataHistoryPresentation
{
    public sealed record Line(string Text, bool Changed);

    public static IReadOnlyList<string> Lines(TestDataResourceContent content)
    {
        static string Entry(TestDataTypedEntry e) => $"{e.Name} = {(string.IsNullOrEmpty(e.Value) ? "(empty)" : e.Value)}";
        var lines = new List<string>();
        if (content.Value is { } value) lines.Add(Entry(value));
        lines.AddRange(content.Entries.Select(Entry));
        foreach (var m in content.Members)
            lines.Add(m.Inline is { } inline ? Entry(inline with { Name = m.Name }) : $"{m.Name} → {m.Reference}");
        lines.AddRange(content.Rows.Select(r => $"{r.Id}: {(r.Values.Count == 0 ? "(no values)" : string.Join(" · ", r.Values.Select(Entry)))}"));
        if (content.Method is { Length: > 0 } || content.Path is { Length: > 0 }) lines.Add($"{content.Method} {content.Path}".Trim());
        lines.AddRange(content.Parameters.Select(p => $"{p.In} {p.Name} = {(string.IsNullOrEmpty(p.Value) ? "(empty)" : p.Value)}"));
        if (content.Body is { Length: > 0 } body) lines.Add($"Body: {Short(body)}");
        if (content.Json is { Length: > 0 } json) lines.Add(Short(json));
        return lines.Count > 0 ? lines : ["(no values)"];
    }

    /// <summary>The version's lines, each marked when the current version does not have it word for word.</summary>
    public static IReadOnlyList<Line> Compared(TestDataResourceContent version, TestDataResourceContent current)
    {
        var now = Lines(current).ToHashSet(StringComparer.Ordinal);
        return [.. Lines(version).Select(l => new Line(l, !now.Contains(l)))];
    }

    /// <summary>«Saved», «Seeded by BirkNext», «Restored version 2» …: the version's note, or what made it.</summary>
    public static string Note(TestDataResourceVersionInfo v) => v.ChangeNote is { Length: > 0 } note ? note : v.Version == 1 ? "Created" : "Saved";

    private static string Short(string text)
    {
        var flat = string.Join(' ', text.Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
        return flat.Length > 300 ? flat[..300] + " …" : flat;
    }
}
