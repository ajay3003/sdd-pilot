using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.Specifications;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// 2026-12-12 (Testoversikt «Brukerhistorier» → «Siden forrige import»): each import's user story status is stored once
/// (<see cref="UserStoryStatusRecord"/>; key = project key + source snapshot + story key) and compared with the previous import of the SAME
/// application.
/// <para>«Previous import» is the previous import of the same project or application — the previous M2LB ZIP — never a reporting period:
/// among the other imports whose specification catalog was captured earlier and whose source snapshot has the same repository identity as this
/// import's (<see cref="SourceBaselineService.KeyOf"/>, the identity <c>ImportedApplicationAsync</c> and <c>ApplicationDraftsAsync</c> chain plans
/// by), the one captured last. An earlier revision of this same import (a re-import that changed its content) counts too, when its status was
/// stored. Delivery Reporting's movement engine is not reused: it compares its own Delivery imports (another schema, another import), per feature,
/// and a project import never writes a Delivery snapshot.</para>
/// <para>Deterministic: the rows are written the first time an import's status is computed and never changed, so the same two imports always
/// give the same changes, whatever later confirmations or rule changes do to the live status.</para>
/// </summary>
public sealed class UserStoryStatusHistory(AppDbContext db, UserStoryStatusService stories, SpecificationCatalogService? catalogs = null,
    SourceBaselineService? baselines = null, TimeProvider? clock = null)
{
    public const string NoSnapshot = "none";
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    private sealed record ImportRef(string ProjectKey, string SnapshotKey, Guid? SnapshotId, DateTimeOffset CapturedAt);

    /// <summary>The stories of <paramref name="current"/> (this import's status, just computed) compared with the previous import of the same application.</summary>
    public async Task<OverviewStoryComparison> CompareAsync(string projectKey, UserStoryStatusView current, CancellationToken ct)
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        if (catalogs is null || await catalogs.CurrentAsync(key, ct) is not { } catalog)
            return new() { Reason = "Spesifikasjonen i denne importen er ikke lest, så endringen siden forrige import kan ikke beregnes." };
        var snapshots = baselines is null ? [] : await baselines.SnapshotsAsync(ct);
        var identities = snapshots.ToDictionary(s => s.Id, s => ReviewSourceEvidenceProvider.Identity(s));
        var application = catalog.SnapshotId is { } sid && identities.TryGetValue(sid, out var own) ? own : null;
        var me = new ImportRef(key, SnapshotKeyOf(catalog.SnapshotId), catalog.SnapshotId, catalog.CapturedAt);
        await RecordAsync(me, application?.Key, current, ct);
        var result = new OverviewStoryComparison { Application = application?.DisplayName, ImportedAt = catalog.CapturedAt };
        if (!current.TasksAvailable)
            return result with { Reason = "Oppgavene i tasks.md er ikke lest for denne importen, så endringen siden forrige import kan ikke beregnes." };
        if (application is null)
            return result with { Reason = "Importen har ingen kildeanalyse, så forrige import av samme applikasjon kan ikke finnes." };

        var previous = await PreviousAsync(me, application.Key, identities, ct);
        if (previous is null)
            return result with { Reason = $"Første import av {application.DisplayName}: ingenting å sammenligne med ennå." };
        var before = await RowsAsync(previous, ct);
        if (before.Count == 0 && previous.ProjectKey != key)
        {
            var view = await stories.StatusAsync(previous.ProjectKey, null, ct);
            if (!view.TasksAvailable)
                return result with { Reason = "Oppgavene i tasks.md ble ikke lest i forrige import, så endringen kan ikke beregnes." };
            await RecordAsync(previous, application.Key, view, ct);
            before = await RowsAsync(previous, ct);
        }
        if (before.Count == 0)
            return result with { Reason = "Statusen i forrige import er ikke lagret, så endringen kan ikke beregnes." };
        var after = await RowsAsync(me, ct);
        return result with
        {
            Available = true, PreviousProjectKey = previous.ProjectKey, PreviousImportedAt = previous.CapturedAt,
            Changes = Compare(before, after),
        };
    }

    /// <summary>Every story of both imports with its change, in a stable order (specification path, then story key).</summary>
    public static List<OverviewStoryChange> Compare(IReadOnlyList<UserStoryStatusRecord> before, IReadOnlyList<UserStoryStatusRecord> after)
    {
        var old = before.GroupBy(r => r.StoryKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var now = after.GroupBy(r => r.StoryKey, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        return [.. old.Keys.Union(now.Keys, StringComparer.Ordinal).Select(k =>
            {
                var b = old.GetValueOrDefault(k);
                var a = now.GetValueOrDefault(k);
                var shown = a ?? b!;
                UserStoryTaskStatus? Status(UserStoryStatusRecord? r) => r is not null && Enum.TryParse<UserStoryTaskStatus>(r.Status, out var s) ? s : null;
                return new OverviewStoryChange(k, shown.StoryId, shown.Title, shown.SpecificationPath,
                    StoryChangeText.Of(Status(b), b?.Completed, Status(a), a?.Completed), Status(b), Status(a), b?.Completed, a?.Completed, a?.Eligible ?? b?.Eligible);
            })
            .OrderBy(c => c.SpecificationPath, StringComparer.Ordinal).ThenBy(c => c.StoryKey, StringComparer.Ordinal)];
    }

    public static string SnapshotKeyOf(Guid? snapshotId) => snapshotId?.ToString("N") ?? NoSnapshot;

    /// <summary>The import captured last before <paramref name="me"/> with the same application: another import (its current catalog), or an earlier
    /// revision of this one whose status is stored.</summary>
    private async Task<ImportRef?> PreviousAsync(ImportRef me, string applicationKey, IReadOnlyDictionary<Guid, BirkNext.SourceEvidence.SourceRepositoryIdentity> identities,
        CancellationToken ct)
    {
        var rows = await db.SpecificationCatalogs.AsNoTracking().Where(c => c.SnapshotId != null && c.CapturedAt < me.CapturedAt)
            .Select(c => new { c.ProjectKey, c.Revision, c.SnapshotId, c.CapturedAt }).ToListAsync(ct);
        var others = rows.Where(r => r.ProjectKey != me.ProjectKey).GroupBy(r => r.ProjectKey, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(r => r.Revision).First());
        var stored = (await db.UserStoryStatusRecords.AsNoTracking().Where(r => r.ProjectKey == me.ProjectKey && r.SnapshotKey != me.SnapshotKey)
            .Select(r => r.SnapshotKey).Distinct().ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var mine = rows.Where(r => r.ProjectKey == me.ProjectKey && stored.Contains(SnapshotKeyOf(r.SnapshotId)));
        return others.Concat(mine)
            .Where(r => r.SnapshotId is { } id && id != me.SnapshotId && identities.TryGetValue(id, out var identity) && identity.Key == applicationKey)
            .OrderByDescending(r => r.CapturedAt).ThenBy(r => r.ProjectKey, StringComparer.Ordinal)
            .Select(r => new ImportRef(r.ProjectKey, SnapshotKeyOf(r.SnapshotId), r.SnapshotId, r.CapturedAt)).FirstOrDefault();
    }

    private Task<List<UserStoryStatusRecord>> RowsAsync(ImportRef import, CancellationToken ct) =>
        db.UserStoryStatusRecords.AsNoTracking().Where(r => r.ProjectKey == import.ProjectKey && r.SnapshotKey == import.SnapshotKey).ToListAsync(ct);

    /// <summary>Stores an import's story status once (nothing when it is already stored, or when its task lines were not read).</summary>
    private async Task RecordAsync(ImportRef import, string? applicationKey, UserStoryStatusView view, CancellationToken ct)
    {
        if (!view.TasksAvailable || view.Stories.Count == 0) return;
        if (await db.UserStoryStatusRecords.AsNoTracking().AnyAsync(r => r.ProjectKey == import.ProjectKey && r.SnapshotKey == import.SnapshotKey, ct)) return;
        var now = Now;
        var rows = view.Stories.GroupBy(s => s.StoryKey, StringComparer.Ordinal).Select(g => g.First()).Select(s => new UserStoryStatusRecord
        {
            Id = Guid.NewGuid(), ProjectKey = import.ProjectKey, SnapshotKey = import.SnapshotKey, ApplicationKey = applicationKey, StoryKey = Clip(s.StoryKey, 600),
            StoryId = Clip(s.StoryId, 40), Title = Clip(s.Title, 500), SpecificationPath = Clip(s.SpecificationPath, 500), Status = s.Status.ToString(),
            Completed = s.Completed, Eligible = s.Eligible, RuleVersion = view.RuleVersion, ImportedAt = import.CapturedAt, RecordedAt = now,
        }).ToList();
        db.UserStoryStatusRecords.AddRange(rows);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // A concurrent read stored the same import first: its rows stand (they are the same status).
            foreach (var r in rows) db.Entry(r).State = EntityState.Detached;
        }
    }

    private static string Clip(string? s, int max) => (s ?? "").Length > max ? s![..max] : s ?? "";
}
