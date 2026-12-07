using BirkNext.Web.Models;
using BirkNext.Web.Services.ProjectImport;

namespace BirkNext.Web.Services;

/// <summary>
/// SRC-001 (M2LB (9) source analysis, 2026-11-27): Testoversikt says which import its numbers come from — the archive, when it was imported and its
/// SHA-256 — and warns when a NEWER VERSION of it exists. Never switches the project by itself: the tester chooses the newer import.
/// <para>
/// Per component (2026-12-01): a project is made of components (source lines — M2LB, Tiltak 2, …), each with its own versions. A newer version is
/// a later import of the SAME source line by the tester's explicit «new version» choice (<see cref="ImportVersioning.VersionLine"/>). Before, every
/// later import of the same PROJECT counted (<see cref="SddProjectImportRecord.ApplicationId"/> is the project): adding Tiltak 2 to the M2LB project
/// reported «a newer import of the same application» and called M2LB's figures old. Now each component in use — the project's main import and the
/// components bound to its roles — is named with its own version and warned about only for a newer version of itself. An import whose relation is
/// unknown (imported without an explicit choice) is never read as a newer version.
/// </para>
/// </summary>
public static class ManualTestingSourceBaseline
{
    /// <summary>One component in use and the newer versions of it (newest first).</summary>
    public sealed record Component(SddProjectImportRecord InUse, IReadOnlyList<SddProjectImportRecord> Newer)
    {
        /// <summary>The short form for the one-line source (2026-12-07): the archive and the import date.</summary>
        public string Text => $"{InUse.ArchiveFileName} · importert {InUse.ImportedAt.ToLocalTime():dd.MM.yyyy}";

        /// <summary>The detail under «Vis kilder»: the archive, the import time and the start of its fingerprint.</summary>
        public string Detail => $"{InUse.ArchiveFileName} · importert {InUse.ImportedAt.ToLocalTime():dd.MM.yyyy HH:mm}" +
            (InUse.ArchiveSha256.Length >= 12 ? $" · SHA-256 {InUse.ArchiveSha256[..12]}" : "");

        public string? Fingerprint => InUse.ArchiveSha256.Length > 0 ? $"SHA-256 {InUse.ArchiveSha256}" : null;

        public string? Warning => Newer.Count == 0 ? null
            : $"En nyere versjon av {InUse.ArchiveFileName} finnes: {Newer[0].ArchiveFileName} (importert {Newer[0].ImportedAt.ToLocalTime():dd.MM.yyyy HH:mm})" +
              (Newer.Count > 1 ? $" og {Newer.Count - 1} til" : "") + ". Tallene her bygger på den eldre versjonen. Velg den nyere importen for å se gjeldende kilde.";
    }

    /// <summary>The project's main import (<see cref="Current"/>) and its other components in use (<see cref="Components"/>).</summary>
    public sealed record Baseline(Component Main, IReadOnlyList<Component> Components)
    {
        public SddProjectImportRecord Current => Main.InUse;
        public IReadOnlyList<SddProjectImportRecord> Newer => Main.Newer;
        public string Text => Main.Text;
        public string? Warning => Main.Warning;
    }

    /// <summary>
    /// The import behind <paramref name="projectKey"/> («import:{id}») and the other components in use (<paramref name="inUse"/>: import ids of the
    /// project's bound sources), each with the newer versions of its own source line. Null when the project is not an import (no source version
    /// is known to show).
    /// </summary>
    public static Baseline? Of(string? projectKey, SddLifecycleState lifecycle, IEnumerable<string>? inUse = null)
    {
        if (projectKey is not { } key || !key.StartsWith("import:", StringComparison.Ordinal)) return null;
        var id = key["import:".Length..];
        var imports = lifecycle.ProjectImports;
        if (imports.FirstOrDefault(i => string.Equals(i.ImportId, id, StringComparison.Ordinal)) is not { } current) return null;
        var used = new HashSet<string>(StringComparer.Ordinal) { current.ImportId };
        var others = new List<SddProjectImportRecord>();
        // Another version of the main import is never a separate component: when the Target Environment binds V2 and the tester shows V1, V2 is
        // the NEWER version of what is shown (and must be warned about), not a component in use beside it (fc6 LARGE_5000, 2026-12-01).
        var mainLine = ImportVersioning.VersionLine(lifecycle, current.ImportId);
        foreach (var other in inUse ?? [])
            if (!mainLine.Contains(other) && used.Add(other) && imports.FirstOrDefault(i => string.Equals(i.ImportId, other, StringComparison.Ordinal)) is { } record) others.Add(record);
        Component Of(SddProjectImportRecord r) => new(r, [.. ImportVersioning.VersionLine(lifecycle, r.ImportId)
            .Where(v => !used.Contains(v))
            .Select(v => imports.FirstOrDefault(i => string.Equals(i.ImportId, v, StringComparison.Ordinal)))
            .OfType<SddProjectImportRecord>()
            .Where(v => v.ImportedAt > r.ImportedAt)
            .OrderByDescending(v => v.ImportedAt)]);
        // Documents only (2026-12-02, STALE-01): an import without a source line can never be given an explicit «Ny versjon» (the choice is offered
        // only for archives with source), so its later imports into the same project keep the rule from before per-component versioning (ee2d908d:
        // «unknown relations keep today's behaviour»): a later import of the same application without a source line and without a recorded
        // relation is a newer version. A source component (Tiltak 2 beside M2LB) has a source line and is never matched here.
        var main = Of(current);
        if (current.SourceLineKey is null && current.ApplicationId is { Length: > 0 } app)
        {
            var documentsOnly = imports.Where(i => i.ImportId != current.ImportId && !used.Contains(i.ImportId) && i.SourceLineKey is null && i.Relation is null
                && string.Equals(i.ApplicationId, app, StringComparison.Ordinal) && i.ImportedAt > current.ImportedAt);
            main = main with { Newer = [.. main.Newer.Concat(documentsOnly).DistinctBy(i => i.ImportId).OrderByDescending(i => i.ImportedAt)] };
        }
        return new Baseline(main, [.. others.Select(Of)]);
    }
}
