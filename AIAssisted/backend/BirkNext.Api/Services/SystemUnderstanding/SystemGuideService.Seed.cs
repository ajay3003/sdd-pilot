using System.Text.Json;
using BirkNext.Api.Models;
using BirkNext.SystemUnderstanding;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.SystemUnderstanding;

/// <summary>A curated guide BirkNext ships, and whether a person changed it (a revision not written by the seed).</summary>
public sealed record CuratedGuideSeedState(string GuideKey, string Title, bool Present, bool Edited);

/// <summary>2026-12-09 (shared seed engine): the curated system guides as seeded content — mark, state and «Reset to default».</summary>
public sealed partial class SystemGuideService
{
    public async Task<IReadOnlyList<CuratedGuideSeedState>> CuratedSeedStatesAsync(CancellationToken ct)
    {
        var result = new List<CuratedGuideSeedState>();
        foreach (var entry in catalog.Where(e => !string.IsNullOrEmpty(e.SeedResource)))
        {
            var rows = await db.SystemGuideRevisions.AsNoTracking().Where(r => r.GuideKey == entry.GuideKey).ToListAsync(ct);
            var shipped = LoadSeed(entry.SeedResource);
            result.Add(new CuratedGuideSeedState(entry.GuideKey, shipped.Title, rows.Count > 0,
                rows.Any(r => r.CreatedBy != SeedAuthor || r.ContentFingerprint != Fingerprint(shipped))));
        }
        return result;
    }

    /// <summary>
    /// «Reset to default» for a curated guide: BirkNext's curated content becomes a new Draft revision (it needs review again; every earlier
    /// revision, published ones included, is kept). Refused while a person's draft or review is open. Returns false when nothing changed.
    /// </summary>
    public async Task<bool> ResetCuratedSeedAsync(string guideKey, string actor, CancellationToken ct)
    {
        var entry = catalog.FirstOrDefault(e => e.GuideKey == guideKey && !string.IsNullOrEmpty(e.SeedResource))
            ?? throw new SystemGuideException(404, "BirkNext ships no curated guide with this key.");
        await EnsureSeededAsync(entry, ct);
        var rows = await db.SystemGuideRevisions.Where(r => r.GuideKey == guideKey).ToListAsync(ct);
        var shipped = LoadSeed(entry.SeedResource);
        var fingerprint = Fingerprint(shipped);
        if (rows.All(r => r.CreatedBy == SeedAuthor && r.ContentFingerprint == fingerprint)) return false;
        if (rows.Any(r => r.CreatedBy != SeedAuthor && r.State is nameof(GuideRevisionState.Draft) or nameof(GuideRevisionState.InReview)))
            throw new SystemGuideException(409, "A draft or review is open. Finish or discard it first, then reset the guide to BirkNext's curated content.");
        db.SystemGuideRevisions.Add(new SystemGuideRevisionRecord
        {
            Id = Guid.NewGuid(), GuideKey = guideKey, Revision = rows.Max(r => r.Revision) + 1, State = nameof(GuideRevisionState.Draft),
            ContentJson = JsonSerializer.Serialize(shipped, Json), ContentFingerprint = fingerprint, SourceBasisJson = JsonSerializer.Serialize(SeedBasis(entry, shipped), Json),
            CreatedBy = actor, CreatedAt = Now, ChangeSummary = "Reset to BirkNext's curated content. Needs review again; earlier revisions are kept.",
        });
        await db.SaveChangesAsync(ct);
        return true;
    }
}
