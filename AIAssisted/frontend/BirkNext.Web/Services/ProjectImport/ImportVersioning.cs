using BirkNext.ProjectImport;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>
/// V4 round 6 (2026-11-29) — explicit import versioning per SOURCE LINE (approved design). An import records its relation to the other imports of
/// its application only from the tester's explicit choice:
/// <list type="bullet">
/// <item>«Ny versjon av eksisterende applikasjon» of source line K → <see cref="ImportRelation.NewVersion"/>, replacing the newest earlier import of
/// line K the workspace knows (none known → nothing is replaced).</item>
/// <item>«Ny applikasjon» joining an existing project → <see cref="ImportRelation.Supplementary"/> (another source line, shown with the others).</item>
/// <item>No explicit choice (the first import of a line, documents only, an older client) → the relation stays unknown; the source line the
/// server states is recorded, so a later explicit «Ny versjon» of that line can name the version it replaces. An import without a known line
/// (imported before this change) is never replaced.</item>
/// </list>
/// A «historical version» is derived: an import of the CURRENT import's version line other than the current one. Unknown relations are never read as
/// «new version»; nothing is deleted; plans, scenario identities, method choices and execution history are not touched.
/// </summary>
public static class ImportVersioning
{
    /// <summary>Records the relation of <paramref name="record"/> from the import's application outcome. Leaves a known relation alone when the same
    /// bytes are imported again without a new explicit choice.</summary>
    public static void Record(SddLifecycleState lifecycle, SddProjectImportRecord record, ProjectImportApplicationOutcome? outcome, bool joinedExistingProject)
    {
        if (outcome is not { } o || string.IsNullOrWhiteSpace(o.ApplicationKey)) return;
        // The source line is a FACT the server states for every import with a snapshot (the snapshot's application identity, which an explicit
        // choice declares). Recording it decides nothing: the first import of a line (no choice is asked) keeps an unknown relation and replaces
        // nothing; it only lets a later EXPLICIT «Ny versjon» of that line find the version it replaces.
        record.SourceLineKey = o.ApplicationKey.Trim();
        if (!string.IsNullOrWhiteSpace(o.ApplicationName)) record.SourceLineName = o.ApplicationName.Trim();
        if (!o.Explicit) return;
        if (o.Mode == ProjectImportApplicationMode.NewVersion)
        {
            record.Relation = ImportRelation.NewVersion;
            record.SupersedesImportId = lifecycle.ProjectImports
                .Where(i => i.ImportId != record.ImportId && string.Equals(i.SourceLineKey, record.SourceLineKey, StringComparison.Ordinal) && i.ImportedAt <= record.ImportedAt)
                .OrderByDescending(i => i.ImportedAt).ThenBy(i => i.ImportId, StringComparer.Ordinal).FirstOrDefault()?.ImportId;
        }
        else
        {
            record.Relation = joinedExistingProject ? ImportRelation.Supplementary : null;
            record.SupersedesImportId = null;
        }
    }

    /// <summary>
    /// The version line of <paramref name="currentImportId"/>: every import connected to it through «new version» links, in either direction (its
    /// earlier versions and, when an earlier version is the one shown, the newer ones). Supplementary and unknown imports are never in it.
    /// </summary>
    public static IReadOnlySet<string> VersionLine(SddLifecycleState lifecycle, string currentImportId)
    {
        var byId = lifecycle.ProjectImports.ToDictionary(i => i.ImportId, StringComparer.Ordinal);
        var line = new HashSet<string>(StringComparer.Ordinal) { currentImportId };
        var queue = new Queue<string>([currentImportId]);
        while (queue.TryDequeue(out var id))
        {
            // Earlier: the version this one replaces. Later: versions that replace this one.
            if (byId.TryGetValue(id, out var r) && r.Relation == ImportRelation.NewVersion && r.SupersedesImportId is { } earlier && byId.ContainsKey(earlier) && line.Add(earlier))
                queue.Enqueue(earlier);
            foreach (var later in lifecycle.ProjectImports.Where(i => i.Relation == ImportRelation.NewVersion && i.SupersedesImportId == id))
                if (line.Add(later.ImportId)) queue.Enqueue(later.ImportId);
        }
        return line;
    }

    /// <summary>Whether <paramref name="importId"/> is another version (earlier or later) of the source line the current import belongs to.</summary>
    public static bool IsOtherVersion(SddLifecycleState lifecycle, string currentImportId, string importId) =>
        importId != currentImportId && VersionLine(lifecycle, currentImportId).Contains(importId);
}
