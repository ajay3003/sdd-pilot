using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BirkNext.TestData;

/// <summary>
/// 2026-12-10 (user: «BirkNext should calculate it automatically when the BirkId changes»): M2LB's PersonAdapter makes a child's
/// barnRegistreringId from its BirkId — the first 16 bytes of SHA-256 over the BirkId's UTF-8 text, read as a Guid
/// (M2LB PersonAdapter, ChildRegistrationMapper.ToDeterministicGuid). The same BirkId gives the same id in every environment.
/// </summary>
/// <summary>
/// The one place Test Data fills calculated fields when it saves (the generic Test Data services name no domain). Today: an empty
/// <see cref="TestDataPrimitive.BarnRegistreringId"/> from the <see cref="TestDataPrimitive.BirkId"/> beside it.
/// </summary>
public static class TestDataDerivedValues
{
    public static TestDataResourceContent Fill(TestDataResourceContent content) => M2lbChildIds.Fill(content);
}

public static partial class M2lbChildIds
{
    [GeneratedRegex(@"^B\d{3}-\d{4}$")]
    private static partial Regex BirkIdPattern();

    public static bool IsBirkId(string? value) => value is not null && BirkIdPattern().IsMatch(value.Trim());

    /// <summary>The barnRegistreringId M2LB gives the child with <paramref name="birkId"/>; null when it is not a BirkId.</summary>
    public static string? BarnRegistreringId(string? birkId) =>
        IsBirkId(birkId) ? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(birkId!.Trim()))[..16]).ToString("D") : null;

    /// <summary>
    /// Fills every empty <see cref="TestDataPrimitive.BarnRegistreringId"/> value from the BirkId in the same dataset row, key-value record or
    /// dataset members (a value someone typed is kept). A dataset column of that type gets a value in every row that has a BirkId.
    /// </summary>
    public static TestDataResourceContent Fill(TestDataResourceContent content)
    {
        var rowsHaveColumn = content.Rows.SelectMany(r => r.Values).Any(v => v.Type == TestDataPrimitive.BarnRegistreringId);
        return content with
        {
            Entries = Fill(content.Entries, addMissingAs: null),
            Rows = [.. content.Rows.Select(r => r with { Values = Fill(r.Values, rowsHaveColumn ? ColumnName(content) : null) })],
            Members = FillMembers(content.Members),
        };
    }

    private static string? ColumnName(TestDataResourceContent content) =>
        content.Rows.SelectMany(r => r.Values).FirstOrDefault(v => v.Type == TestDataPrimitive.BarnRegistreringId)?.Name;

    private static List<TestDataTypedEntry> Fill(List<TestDataTypedEntry> entries, string? addMissingAs)
    {
        var birkId = entries.FirstOrDefault(e => e.Type == TestDataPrimitive.BirkId)?.Value;
        if (BarnRegistreringId(birkId) is not { } id) return entries;
        var filled = entries.Select(e => e.Type == TestDataPrimitive.BarnRegistreringId && string.IsNullOrWhiteSpace(e.Value) ? e with { Value = id } : e).ToList();
        if (addMissingAs is not null && !filled.Any(e => e.Type == TestDataPrimitive.BarnRegistreringId))
            filled.Add(new TestDataTypedEntry(addMissingAs, TestDataPrimitive.BarnRegistreringId, id, false));
        return filled;
    }

    private static List<TestDataDatasetMember> FillMembers(List<TestDataDatasetMember> members)
    {
        var birkId = members.Select(m => m.Inline).FirstOrDefault(e => e?.Type == TestDataPrimitive.BirkId)?.Value;
        if (BarnRegistreringId(birkId) is not { } id) return members;
        return [.. members.Select(m => m.Inline is { Type: TestDataPrimitive.BarnRegistreringId } e && string.IsNullOrWhiteSpace(e.Value) ? m with { Inline = e with { Value = id } } : m)];
    }
}
