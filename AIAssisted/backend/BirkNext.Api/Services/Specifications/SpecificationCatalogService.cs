using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Specifications;
using BirkNext.Web.Services;
using BirkNext.Web.Services.SampleProjects;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.Specifications;

/// <summary>
/// The server-held requirement catalog of each imported project. Captured once per specification content revision at Project Import, while the
/// archive's documents are still in memory, with the same role classifier and specification parser the browser uses (compiled into the API), so
/// a requirement the browser lists and one the server lists are the same requirement. Requirement links are checked against it instead of the
/// list the browser sends. Projects imported before the catalog existed have none: their links stay as recorded and are reported as such.
/// </summary>
public sealed class SpecificationCatalogService(AppDbContext db, TimeProvider? clock = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const int MaxRequirements = 5000;
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    public static string ProjectKeyOf(string importId) => $"import:{importId}";

    public sealed record Document(string Path, string Content);

    /// <summary>The requirements of every specification file among <paramref name="documents"/> (classified by the shared role classifier). The same
    /// requirement id in two files is two entries; within one file the parser's first reading wins (as in the browser).</summary>
    public static (List<SpecificationDocumentRef> Documents, List<SpecificationRequirementEntry> Entries) Read(IEnumerable<Document> documents)
    {
        var all = documents.Where(d => d.Path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).ToList();
        var roles = ArtifactDocumentDiscovery.Classify(all.Select(d => new ArtifactDocumentDiscovery.Candidate(d.Path, System.IO.Path.GetFileName(d.Path), d.Content)));
        var specs = roles.Where(r => r.Role == WorkspaceArtifactType.Specification).Select(r => r.RelativePath).ToHashSet(StringComparer.Ordinal);
        var refs = new List<SpecificationDocumentRef>();
        var entries = new List<SpecificationRequirementEntry>();
        foreach (var doc in all.Where(d => specs.Contains(d.Path)).OrderBy(d => d.Path, StringComparer.Ordinal))
        {
            var path = SpecificationCatalogRules.NormalizePath(doc.Path);
            refs.Add(new(path, Sha(doc.Content)));
            var model = SpecExplorerService.BuildSemanticModel(SpecExplorerService.Parse(doc.Content), doc.Content);
            foreach (var r in model.Requirements.Where(r => !string.IsNullOrWhiteSpace(r.Id)).GroupBy(r => SpecificationCatalogRules.NormalizeId(r.Id)).Select(g => g.First()))
            {
                if (entries.Count >= MaxRequirements) break;
                var title = r.Text.Trim();
                entries.Add(new(r.Id.Trim(), path, title.Length > 500 ? title[..500] : title, Sha(title)));
            }
        }
        return (refs, entries);
    }

    /// <summary>Captures the catalog of an import. Idempotent per content: the same specification content is the existing revision; changed content
    /// is the next revision; an archive with no specification writes nothing (the project keeps its previous catalog, if any).</summary>
    public async Task<SpecificationCatalogView?> CaptureAsync(string importId, string? archiveSha256, Guid? snapshotId, IEnumerable<Document> documents, CancellationToken ct)
    {
        var list = documents.ToList();
        var (refs, entries) = Read(list);
        if (refs.Count == 0) return null;
        // The parsed acceptance scenarios, stories and requirements of each specification file: discovery reads these (server-held) instead of
        // a browser copy that may belong to another import.
        var evidenceJson = JsonSerializer.Serialize(SpecificationEvidenceBuilder.BuildAll(list), Json);
        var key = ProjectKeyOf(importId);
        var fingerprint = Sha(string.Join("\n", refs.Select(r => $"{r.Path}\u001f{r.Sha256}")) + "\n#\n" + string.Join("\n", entries.Select(e => $"{e.Path}\u001f{e.RequirementId}\u001f{e.TextSha256}")));
        if (await db.SpecificationCatalogs.AsNoTracking().FirstOrDefaultAsync(c => c.ProjectKey == key && c.Fingerprint == fingerprint, ct) is { } same)
        {
            // A revision captured before the evidence was kept: catalog rows are append-only (a database rule), so its evidence is added beside it
            // once (specification_catalog_evidence), never by rewriting the row. A failure leaves the shared context clean for the rest of the import.
            if (same.EvidenceJson is null && !await db.SpecificationCatalogEvidence.AnyAsync(e => e.CatalogId == same.Id, ct))
            {
                var added = new SpecificationCatalogEvidenceRecord { Id = Guid.NewGuid(), CatalogId = same.Id, EvidenceJson = evidenceJson, CapturedAt = Now };
                db.SpecificationCatalogEvidence.Add(added);
                try { await db.SaveChangesAsync(ct); }
                catch (DbUpdateException) { db.Entry(added).State = EntityState.Detached; } // a concurrent capture added it first
            }
            return View(same);
        }
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var latest = await db.SpecificationCatalogs.Where(c => c.ProjectKey == key).MaxAsync(c => (int?)c.Revision, ct) ?? 0;
            var record = new SpecificationCatalogRecord
            {
                Id = Guid.NewGuid(), ProjectKey = key, Revision = latest + 1, Fingerprint = fingerprint, ArchiveSha256 = archiveSha256, SnapshotId = snapshotId,
                CapturedAt = Now, DocumentsJson = JsonSerializer.Serialize(refs, Json), EntriesJson = JsonSerializer.Serialize(entries, Json), EvidenceJson = evidenceJson,
            };
            db.SpecificationCatalogs.Add(record);
            try { await db.SaveChangesAsync(ct); return View(record); }
            catch (DbUpdateException)
            {
                // A concurrent capture won the revision number, or wrote the same content: read again and retry once more.
                db.Entry(record).State = EntityState.Detached;
                if (await db.SpecificationCatalogs.AsNoTracking().FirstOrDefaultAsync(c => c.ProjectKey == key && c.Fingerprint == fingerprint, ct) is { } won) return View(won);
            }
        }
        throw new InvalidOperationException("The specification catalog could not be saved.");
    }

    /// <summary>
    /// Captures a catalog another format route already read (2026-11-27, OpenSpec): the same append-only, idempotent-per-content revision rule as
    /// <see cref="CaptureAsync"/>, which stays the Spec Kit route unchanged. The route's fingerprint carries its marker
    /// (<see cref="SpecificationFormatMarker"/>), so the same archive captured by two routes is two revisions and no revision is reinterpreted.
    /// </summary>
    public async Task<SpecificationCatalogView?> CaptureRoutedAsync(string importId, string? archiveSha256, Guid? snapshotId, List<SpecificationDocumentRef> refs,
        List<SpecificationRequirementEntry> entries, List<StoredSpecificationEvidence> evidence, string fingerprint, CancellationToken ct)
    {
        if (refs.Count == 0) return null;
        if (fingerprint.Length is 0 or > 64) throw new ArgumentException("A catalog fingerprint is 1–64 characters.", nameof(fingerprint));
        var key = ProjectKeyOf(importId);
        if (await db.SpecificationCatalogs.AsNoTracking().FirstOrDefaultAsync(c => c.ProjectKey == key && c.Fingerprint == fingerprint, ct) is { } same) return View(same);
        var evidenceJson = JsonSerializer.Serialize(evidence, Json);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var latest = await db.SpecificationCatalogs.Where(c => c.ProjectKey == key).MaxAsync(c => (int?)c.Revision, ct) ?? 0;
            var record = new SpecificationCatalogRecord
            {
                Id = Guid.NewGuid(), ProjectKey = key, Revision = latest + 1, Fingerprint = fingerprint, ArchiveSha256 = archiveSha256, SnapshotId = snapshotId,
                CapturedAt = Now, DocumentsJson = JsonSerializer.Serialize(refs, Json), EntriesJson = JsonSerializer.Serialize(entries.Take(MaxRequirements).ToList(), Json),
                EvidenceJson = evidenceJson,
            };
            db.SpecificationCatalogs.Add(record);
            try { await db.SaveChangesAsync(ct); return View(record); }
            catch (DbUpdateException)
            {
                db.Entry(record).State = EntityState.Detached;
                if (await db.SpecificationCatalogs.AsNoTracking().FirstOrDefaultAsync(c => c.ProjectKey == key && c.Fingerprint == fingerprint, ct) is { } won) return View(won);
            }
        }
        throw new InvalidOperationException("The specification catalog could not be saved.");
    }

    /// <summary>Every catalog revision of a project, newest first (bounded), for comparing two OpenSpec baselines.</summary>
    public async Task<List<SpecificationCatalogView>> AllRevisionsAsync(string projectKey, int max, CancellationToken ct) =>
        [.. (await db.SpecificationCatalogs.AsNoTracking().Where(c => c.ProjectKey == projectKey).OrderByDescending(c => c.Revision).Take(Math.Clamp(max, 1, 200)).ToListAsync(ct)).Select(View)];

    /// <summary>The stored evidence of one catalog revision (null when none was kept).</summary>
    public async Task<List<StoredSpecificationEvidence>?> EvidenceOfAsync(Guid catalogId, CancellationToken ct)
    {
        var row = await db.SpecificationCatalogs.AsNoTracking().FirstOrDefaultAsync(c => c.Id == catalogId, ct);
        if (row is null) return null;
        var json = row.EvidenceJson ?? await db.SpecificationCatalogEvidence.AsNoTracking().Where(e => e.CatalogId == row.Id).Select(e => e.EvidenceJson).FirstOrDefaultAsync(ct);
        return json is null ? null : JsonSerializer.Deserialize<List<StoredSpecificationEvidence>>(json, Json) ?? [];
    }

    public async Task<SpecificationCatalogView?> CurrentAsync(string projectKey, CancellationToken ct) =>
        await db.SpecificationCatalogs.AsNoTracking().Where(c => c.ProjectKey == projectKey).OrderByDescending(c => c.Revision).FirstOrDefaultAsync(ct) is { } r ? View(r) : null;

    /// <summary>
    /// The imported specification that belongs to a source snapshot: the catalog captured from the same import (its snapshot id), else — for a
    /// project whose specification came in an import without source — the project's newest revision. Null when no specification evidence is held
    /// (older imports: their catalog has requirements only). Never another import's specification.
    /// </summary>
    /// <param name="importId">The import the snapshot came from (<c>IqrSourceSnapshot.ProjectImport</c>): a re-import of the same archive keeps the
    /// catalog of its first import (same content), so the snapshot id alone does not find it.</param>
    public async Task<(SpecificationCatalogView Catalog, List<StoredSpecificationEvidence> Evidence)?> EvidenceAsync(Guid? snapshotId, string? projectKey, CancellationToken ct,
        string? importId = null)
    {
        var candidates = new List<SpecificationCatalogRecord>();
        if (snapshotId is { } id)
            candidates.AddRange(await db.SpecificationCatalogs.AsNoTracking().Where(c => c.SnapshotId == id).OrderByDescending(c => c.Revision).ToListAsync(ct));
        if (!string.IsNullOrWhiteSpace(importId))
        {
            var key = ProjectKeyOf(importId);
            candidates.AddRange(await db.SpecificationCatalogs.AsNoTracking().Where(c => c.ProjectKey == key).OrderByDescending(c => c.Revision).ToListAsync(ct));
        }
        if (snapshotId is null && !string.IsNullOrWhiteSpace(projectKey))
            candidates.AddRange(await db.SpecificationCatalogs.AsNoTracking().Where(c => c.ProjectKey == projectKey).OrderByDescending(c => c.Revision).ToListAsync(ct));
        foreach (var row in candidates.DistinctBy(c => c.Id))
        {
            var json = row.EvidenceJson ?? await db.SpecificationCatalogEvidence.AsNoTracking().Where(e => e.CatalogId == row.Id).Select(e => e.EvidenceJson).FirstOrDefaultAsync(ct);
            if (json is null) continue;
            var evidence = JsonSerializer.Deserialize<List<StoredSpecificationEvidence>>(json, Json) ?? [];
            if (evidence.Count > 0) return (View(row), evidence);
        }
        return null;
    }

    /// <summary>One import whose specification a project reads (<see cref="ProjectEvidenceAsync"/>): its source snapshot and import, and its
    /// component name (null = the project's main application, whose paths are never changed).</summary>
    public sealed record ProjectSpecificationSource(Guid? SnapshotId, string? ImportId, string? Component);

    /// <summary>
    /// 2026-12-07 (component as module): the specification of EVERY import of a project — the main application's as stored, each component's under
    /// its component folder (<see cref="SpecificationEvidenceBuilder.UnderComponent"/>) — in the given order (main first). Before, a reader stopped at
    /// the first import holding a catalog, so a component's specifications were never read while the main application had one. The catalog view
    /// returned is the first one found (the main application's when it has one). Null when no import holds specification evidence.
    /// </summary>
    public async Task<(SpecificationCatalogView Catalog, List<StoredSpecificationEvidence> Evidence)?> ProjectEvidenceAsync(IReadOnlyList<ProjectSpecificationSource> sources,
        CancellationToken ct)
    {
        SpecificationCatalogView? first = null;
        var read = new HashSet<Guid>();
        var evidence = new List<StoredSpecificationEvidence>();
        foreach (var source in sources)
        {
            if (await EvidenceAsync(source.SnapshotId, null, ct, source.ImportId) is not { } held || !read.Add(held.Catalog.Id)) continue;
            first ??= held.Catalog;
            evidence.AddRange(held.Evidence.Select(e => SpecificationEvidenceBuilder.UnderComponent(e, source.Component)));
        }
        return first is null ? null : (first, [.. evidence.DistinctBy(e => SpecificationCatalogRules.NormalizePath(e.Path), StringComparer.Ordinal)]);
    }

    public async Task<List<SpecificationCatalogView>> RevisionsAsync(string projectKey, CancellationToken ct) =>
        [.. (await db.SpecificationCatalogs.AsNoTracking().Where(c => c.ProjectKey == projectKey).OrderByDescending(c => c.Revision).Take(50).ToListAsync(ct)).Select(View)];

    /// <summary>The outcome of resolving one requirement a caller wants to link.</summary>
    public sealed record Resolution(SpecificationRequirementEntry? Entry, SpecificationCatalogView? Catalog, string? Problem);

    /// <summary>
    /// Resolves a requirement against the project's current catalog. Null catalog = the project has none (the caller falls back to its legacy
    /// check and says so). Otherwise the id must exist; when the same id is defined in several specification files the path must say which.
    /// </summary>
    public static Resolution Resolve(SpecificationCatalogView? catalog, string requirementId, string? specificationPath)
    {
        if (catalog is null) return new(null, null, null);
        var id = SpecificationCatalogRules.NormalizeId(requirementId);
        var matches = catalog.Requirements.Where(e => SpecificationCatalogRules.NormalizeId(e.RequirementId) == id).ToList();
        if (matches.Count == 0)
            return new(null, catalog, $"{requirementId.Trim()} is not a requirement of this project's imported specification (revision {catalog.Revision}).");
        var inPath = string.IsNullOrWhiteSpace(specificationPath) ? matches : matches.Where(e => SpecificationCatalogRules.SamePath(e.Path, specificationPath)).ToList();
        return inPath.Count switch
        {
            1 => new(inPath[0], catalog, null),
            0 => new(null, catalog, $"{requirementId.Trim()} is not in {specificationPath}; this project's specification defines it in {string.Join(", ", matches.Select(m => m.Path))}."),
            _ => new(null, catalog, $"{requirementId.Trim()} is defined in {inPath.Count} specification files ({string.Join(", ", inPath.Select(m => m.Path))}); choose the file."),
        };
    }

    /// <summary>Checks recorded references against the current catalog (read-only: links are never changed or deleted by a check).</summary>
    public static RequirementReferenceCheckResult Check(string projectKey, SpecificationCatalogView? catalog, IEnumerable<RequirementReference> references)
    {
        var checks = new List<RequirementReferenceCheck>();
        foreach (var r in references.Take(MaxRequirements))
        {
            if (catalog is null)
            {
                checks.Add(new(r.RequirementId, r.SpecificationPath, RequirementSourceState.NoServerCatalog,
                    "This project was imported before BirkNext kept a server copy of the specification (or the import had none). Import the project again to verify its links.", null, null, null));
                continue;
            }
            var resolved = Resolve(catalog, r.RequirementId, r.SpecificationPath);
            if (resolved.Entry is not { } e)
            {
                checks.Add(new(r.RequirementId, r.SpecificationPath, RequirementSourceState.NotInCurrentSpecification, resolved.Problem ?? "Not found.", catalog.Revision, null, null));
                continue;
            }
            var changed = r.LinkedTextSha256 is null || !string.Equals(r.LinkedTextSha256, e.TextSha256, StringComparison.OrdinalIgnoreCase);
            checks.Add(new(r.RequirementId, r.SpecificationPath, changed ? RequirementSourceState.ChangedSinceLinked : RequirementSourceState.Current,
                changed ? (r.LinkedTextSha256 is null ? "In the current specification; the link does not record the wording it was made against, so compare it." : "In the current specification, but its wording changed since the link was made.")
                        : "In the current specification with the wording it was linked against.",
                catalog.Revision, e.Title, e.Path));
        }
        return new(projectKey, catalog?.Revision, catalog?.CapturedAt, checks);
    }

    private static SpecificationCatalogView View(SpecificationCatalogRecord r) => new(r.Id, r.ProjectKey, r.Revision, r.CapturedAt, r.Fingerprint, r.ArchiveSha256, r.SnapshotId,
        JsonSerializer.Deserialize<List<SpecificationDocumentRef>>(r.DocumentsJson, Json) ?? [], JsonSerializer.Deserialize<List<SpecificationRequirementEntry>>(r.EntriesJson, Json) ?? []);

    public static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
