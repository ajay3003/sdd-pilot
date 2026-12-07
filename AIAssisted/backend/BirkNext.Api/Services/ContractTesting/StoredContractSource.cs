using System.Globalization;
using System.Text.Json;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.SourceDomains;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.ContractTesting;

/// <summary>The contract store as API Quality Review's contract source: one store, one version identity.</summary>
public sealed class StoredContractSource(ContractRegistryService registry, Data.AppDbContext db) : IStoredContractSource
{
    public async Task<StoredContract?> GetAsync(string contractRef, CancellationToken ct)
    {
        if (BirkNext.ApiReview.ApiReviewSourceContractRef.TryParse(contractRef, out var snapshotId, out var path))
        {
            // The OpenAPI document of a Source Analysis snapshot (the binding AQR found for the target): the text the snapshot retained.
            var text = await db.SourceContractDocuments.AsNoTracking().Where(d => d.SnapshotId == snapshotId && d.Path == path).Select(d => d.Text).FirstOrDefaultAsync(ct);
            if (text is null) return null;
            return new(path, 0, "Rest", text, ToJson(text));
        }
        var at = contractRef.LastIndexOf("@v", StringComparison.Ordinal);
        var key = at < 0 ? contractRef : contractRef[..at];
        int? version = at < 0 ? await registry.LatestVersionAsync(key, ct) : int.TryParse(contractRef[(at + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        if (version is null || await registry.RawAsync(key, version.Value, ct) is not { } raw) return null;
        var protocol = await db.ApiContracts.AsNoTracking().Where(c => c.Key == key).Select(c => c.Protocol).FirstAsync(ct);
        return new(key, version.Value, protocol, raw.Text, raw.Document.Type == SourceContractType.OpenApi ? ToJson(raw.Text) : null);
    }

    /// <summary>The OpenAPI document as JSON (YAML converted); null when empty or unreadable.</summary>
    private static string? ToJson(string text)
    {
        if (text.Length == 0) return null;
        try { return text.TrimStart().StartsWith('{') ? text : OpenApiSchemaValidator.Parse(text)?.ToJsonString(); }
        catch (Exception ex) when (ex is JsonException or FormatException) { return null; }
    }
}
