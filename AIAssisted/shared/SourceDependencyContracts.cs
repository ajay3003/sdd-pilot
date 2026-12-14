using System.Text.Json.Serialization;

namespace BirkNext.Dependencies;

// ── Source Analysis → Dependency Review bridge ────────────────────────────────────────────────────────────────────────────────
// Source Analysis owns ingestion: it reads the uploaded archive once and keeps a small, secret-safe dependency evidence set on the
// immutable source snapshot. Dependency Review owns the interpretation (inventory, Renovate policy, registry, advisories, licenses).

/// <summary>A Renovate configuration candidate as found in the snapshot. Content is redacted (secret-looking keys/values replaced);
/// <see cref="Sha256"/> is the hash of the original file so policy drift is still detected exactly.</summary>
public sealed record SourceRenovateFile(string Path, string Sha256, string Content);

public sealed record SourceManagerFiles(string Manager, List<string> Files);

/// <summary>A package the snapshot itself declares it produces (csproj PackageId, literal or $(MSBuildProjectName)).</summary>
public sealed record SourcePublishedPackage(string PackageId, string Project, string? Version);

/// <summary>A ProjectReference whose path leaves the archive root: explicit evidence of source outside this repository.</summary>
public sealed record SourceExternalProjectReference(string FromProject, string Reference, string ProjectFileName);

/// <summary>Dependency-relevant evidence of one source snapshot. Captured once at analysis time; not a review result.</summary>
public sealed record SourceDependencyEvidence
{
    public int Version { get; init; } = 1;
    public List<DeclaredDependency> Dependencies { get; init; } = [];
    public List<SourceManagerFiles> Managers { get; init; } = [];
    public List<SourceRenovateFile> RenovateFiles { get; init; } = [];
    /// <summary>Renovate pipeline definitions found in source (text summaries; never runtime success).</summary>
    public List<string> Automation { get; init; } = [];
    public List<SourcePublishedPackage> PublishedPackages { get; init; } = [];
    public List<SourceExternalProjectReference> ExternalProjectReferences { get; init; } = [];
    /// <summary>Manifests of ecosystems BirkNext does not read natively ("Maven: pom.xml"). A tool limitation, never a missing dependency
    /// policy; an SBOM import covers them. Empty in snapshots captured before this was recorded.</summary>
    public List<string> UnsupportedManifests { get; init; } = [];
    /// <summary>2026-12-08 (gap #6): committed NuGet packages.lock.json files. Null = the snapshot was analysed before lock files were read
    /// («not known», never «none»); empty = the source commits no lock file.</summary>
    public List<string>? LockFiles { get; init; }
    /// <summary>What those lock files say restore resolved (Direct and Transitive packages; project entries are not packages). Usage only.</summary>
    public List<SourceResolvedPackage> ResolvedPackages { get; init; } = [];
    /// <summary>2026-12-08 (gap #7): the public API of each published package. Null = analysed before this was read («not known»).</summary>
    public List<SourcePublicApi>? PublicApi { get; init; }
    /// <summary>2026-12-08: where each NuGet package is used in the C# (by namespace). Null = analysed before this was read («not known»).</summary>
    public List<PackageCodeUse>? CodeUse { get; init; }
    /// <summary>2026-12-14: build settings, vulnerability ignore files and override references (DependencySupplyChainContracts.cs). Null = analysed
    /// before these were read («not known»).</summary>
    public SourceSupplyChainEvidence? SupplyChain { get; init; }
}

/// <summary>2026-12-08 (gap #7): the public API surface of one published package, as written in its C# (syntax only). Lines are «type Ns.Name …»,
/// «Ns.Type: signature» or «delegate …». <see cref="Complete"/> false = a bound was hit (<see cref="Limit"/> says which).</summary>
public sealed record SourcePublicApi(string PackageId, string? Version, List<string> Members, bool Complete, string? Limit)
{
    public int Files { get; init; }
}

/// <summary>A type or member whose signature changed between two imports: every line of it before and now (overloads included).</summary>
public sealed record PublicApiChangedMember(string Key, List<string> Before, List<string> Now);

/// <summary>Gap #7: one package's public API difference between the previous import of its source and the reviewed one. Removed and changed are
/// «possible breaking» — whether a consumer uses them is not analysed.</summary>
public sealed record PublicApiChange
{
    public string Repository { get; init; } = "";
    public string PackageId { get; init; } = "";
    public string? FromVersion { get; init; }
    public string? ToVersion { get; init; }
    public DateTimeOffset FromAt { get; init; }
    public DateTimeOffset ToAt { get; init; }
    public List<string> Removed { get; init; } = [];
    public List<string> Added { get; init; } = [];
    public List<PublicApiChangedMember> Changed { get; init; } = [];
    public bool Complete { get; init; } = true;
    public List<string> Limits { get; init; } = [];
    public bool PossiblyBreaking => Removed.Count > 0 || Changed.Count > 0;
}

/// <summary>Why one source's (or package's) API change is not known — never shown as «no change».</summary>
public sealed record PublicApiNotKnown(string Repository, string? PackageId, string Reason);

public sealed record PublicApiChangeReport
{
    public List<PublicApiChange> Changes { get; init; } = [];
    public List<PublicApiNotKnown> NotKnown { get; init; } = [];
}

/// <summary>A package a committed packages.lock.json resolved: <see cref="Transitive"/> = pulled in through another package.</summary>
public sealed record SourceResolvedPackage(string LockFile, string PackageId, string Resolved, bool Transitive);

// ── Dependency Review source scope ────────────────────────────────────────────────────────────────────────────────────────────

public sealed record SourceConfigOverride(string Repository, string FileName, string Content);

public sealed record SourceDependencyReviewRequest
{
    public string EnvironmentId { get; init; } = "";
    public Guid PrimarySnapshotId { get; init; }
    public List<Guid> RelatedSnapshotIds { get; init; } = [];
    /// <summary>Suggested related sources the user chose to leave out; recorded as a scope limitation.</summary>
    public List<string> ExcludedSuggestions { get; init; } = [];
    public List<SourceConfigOverride> ConfigOverrides { get; init; } = [];
    public string? Label { get; init; }
}

public sealed record CrossSourceValue(string Repository, string? Value, List<string> Files);

/// <summary>The same dependency declared differently across the selected sources. An observation to review — not a defect.</summary>
public sealed record CrossSourceObservation(string Kind, string Manager, string PackageName, List<CrossSourceValue> Values);

/// <summary>A selected source references a package that another selected source produces.</summary>
public sealed record SourceRelationship(string FromRepository, string PackageName, List<string> ReferencedValues, int Projects, string ToRepository, string? PublishedVersion);

/// <summary>2026-12-08: a package a reviewed source declares it publishes (packable project), kept with the run so the page can say which of a
/// shared library's packages no other selected source uses.</summary>
public sealed record ReviewedPublishedPackage(string Repository, string PackageId, string? Version, string Project);

// ── SBOM candidates in source snapshots ───────────────────────────────────────────────────────────────────────────────────────

/// <summary>A file in a source snapshot whose name marks a supported SBOM or lock file. Found by path only: snapshots keep paths, not file
/// content, so a candidate is validated when the file itself is uploaded — never assumed valid and never imported automatically.</summary>
public sealed record SbomCandidate(Guid SnapshotId, string Repository, string Path, SbomFormat Format, DateTimeOffset AnalyzedAt);

/// <summary>One snapshot that was checked for SBOM candidates, and whether its file inventory was complete.</summary>
public sealed record SbomCheckedSnapshot(Guid SnapshotId, string Repository, bool FileInventoryComplete, int Files);

public sealed record SbomCandidateScan
{
    public List<SbomCheckedSnapshot> Checked { get; init; } = [];
    public List<SbomCandidate> Candidates { get; init; } = [];
    public List<string> Limitations { get; init; } = [];
}

/// <summary>
/// Which file names are supported SBOM inputs. Source dependency declarations (.csproj, Directory.Packages.props, package.json, renovate.json)
/// are never SBOMs — they belong to the Source snapshot review.
/// </summary>
public static class SbomCandidates
{
    public static SbomFormat? Classify(string path)
    {
        var name = System.IO.Path.GetFileName(path.Replace('\\', '/')).ToLowerInvariant();
        if (name == "packages.lock.json") return SbomFormat.NuGetLockFile;
        if (name.EndsWith(".spdx.json", StringComparison.Ordinal) || name is "sbom.spdx.json" or "spdx.json") return SbomFormat.SpdxJson;
        if (name.EndsWith(".cdx.json", StringComparison.Ordinal) || name is "bom.json" or "sbom.json" || name.EndsWith(".bom.json", StringComparison.Ordinal)
            || (name.Contains("cyclonedx", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal))) return SbomFormat.CycloneDxJson;
        if (name.EndsWith(".cdx.xml", StringComparison.Ordinal) || name is "bom.xml" or "sbom.xml" || name.EndsWith(".bom.xml", StringComparison.Ordinal)
            || (name.Contains("cyclonedx", StringComparison.Ordinal) && name.EndsWith(".xml", StringComparison.Ordinal))) return SbomFormat.CycloneDxXml;
        return null;
    }
}
