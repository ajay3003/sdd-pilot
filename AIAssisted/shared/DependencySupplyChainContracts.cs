using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using BirkNext.Readiness;

namespace BirkNext.Dependencies;

// ── 2026-12-14 Dependency Review gaps (test-lead audit of an M2LB story) ─────────────────────────────────────────────────────────
// Four things a test lead found by hand that Dependency Review did not say:
//   1. the same package at different exact versions INSIDE one source (M2LB.Common 6.6.0 / 6.3.0 / 6.2.0 across modules),
//   2. indirect (transitive) packages: read from committed lock files when there are any, otherwise said plainly as «not checked»,
//      plus direct references whose only purpose is to raise an indirect version (an override),
//   3. build settings that hide problems (NoWarn NU1608, NU1901–NU1904, NuGetAudit off …) per project,
//   4. vulnerability ignore files (.vulnerable-packages-ignore, .trivyignore, .snyk, NuGetAuditSuppress …).
// Every summary is built from facts by the shared readiness engine (DependencySupplyChainFacts), so it is never greener or redder than the
// details, and «not known» is never «none». The Story closure check reads the same contract fields and facts.

// ── 1. Version differences inside one source ─────────────────────────────────────────────────────────────────────────────────

/// <summary>One module (top folder) of a source that declares a package version, with the project files as evidence.</summary>
public sealed record InSourceModuleUse(string Module, List<string> Projects);

/// <summary>One exact version of a package inside one source: how many projects declare it and in which modules.</summary>
public sealed record InSourceVersionUse(string Version, int Projects, List<InSourceModuleUse> Modules);

/// <summary>
/// The same package declared at different EXACT versions inside one source (ranges, variables and floating versions are not compared).
/// An observation, never a failure: version lag is not proof of a vulnerability — but older modules may still carry what the newer version
/// fixed. <see cref="Versions"/> is newest first.
/// </summary>
public sealed record InSourceVersionDifference(string Repository, string Manager, string PackageName, List<InSourceVersionUse> Versions)
{
    /// <summary>«M2LB.Common: 6.6.0 in 16 projects · 6.3.0 in PersonService (2) · 6.2.0 in MeldingsutvekslerReceiver (2)».</summary>
    public string Text => DependencySupplyChainText.InSourceVersions(this);
}

// ── 2. Indirect (transitive) packages ────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Whether the indirect packages of a source were read. NotKnown = the source was analysed before lock files were read.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IndirectCheckState { Checked, Partial, NotChecked, NotKnown }

/// <summary>How much of a source's indirect packages the review could read (from committed packages.lock.json files).</summary>
public sealed record IndirectPackageCoverage(IndirectCheckState State, List<string> LockFiles, int ProjectsWithLockFile, int Projects, int IndirectPackages)
{
    /// <summary>The line the result and the readiness facts say. «Indirect packages not checked: no lock file in source» — never «no advisories».</summary>
    public string Text => State switch
    {
        IndirectCheckState.Checked => $"Indirect packages read from {LockFiles.Count} lock file{(LockFiles.Count == 1 ? "" : "s")}: {IndirectPackages} package{(IndirectPackages == 1 ? "" : "s")}",
        IndirectCheckState.Partial => $"Indirect packages read for {ProjectsWithLockFile} of {Projects} projects: the other projects have no lock file",
        IndirectCheckState.NotChecked => DependencySupplyChainText.IndirectNotChecked,
        _ => "Indirect packages not known: the source was analysed before lock files were read",
    };
}

/// <summary>A package a committed lock file resolved through another package (not referenced directly). <see cref="Private"/> = an own
/// package family, never looked up publicly.</summary>
public sealed record IndirectPackage(string PackageId, string Version, List<string> LockFiles, bool Private);

/// <summary>What a direct reference is for, when it looks like it only raises an indirect version.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DirectReferenceRole { OverrideOfIndirect, MayOverrideIndirect }

/// <summary>A direct reference whose purpose seems to be to raise a version another package brings in (e.g. Microsoft.Bcl.Cryptography 11.0.1
/// to lift what Aspire.Hosting.SqlServer pulls in). Neutral: an override is a normal fix, not a finding.</summary>
public sealed record OverrideReference(string PackageName, string? Version, string File, int Line, DirectReferenceRole Role, string Reason)
{
    public string Label => Role == DirectReferenceRole.OverrideOfIndirect ? DependencySupplyChainText.OverrideLabel : DependencySupplyChainText.MayOverrideLabel;
}

/// <summary>A private (own family) package the source declares. Never looked up publicly; <see cref="DependenciesChecked"/> = its own
/// dependencies are still read through the lock files.</summary>
public sealed record PrivatePackageNote(string PackageName, bool DependenciesChecked)
{
    public string Text => DependenciesChecked
        ? $"{PackageName} itself is not looked up publicly (private package); its own dependencies are read from the lock files"
        : $"{PackageName}'s own dependencies are not checked";
}

// ── 3. Build settings that hide problems ─────────────────────────────────────────────────────────────────────────────────────

/// <summary>Whether a build setting needs attention (hides vulnerability warnings, audit off) or is context only.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuildSettingConcern { Info, Attention }

/// <summary>The warning and NuGet audit settings one project ends up with, read from the csproj, the nearest Directory.Build.props /
/// .targets and Directory.Packages.props (conditions are not evaluated). Null values = not set (the SDK default applies).</summary>
public sealed record ProjectBuildSettings
{
    public string Project { get; init; } = "";
    public string Name { get; init; } = "";
    public string Module { get; init; } = "";
    public bool TestProject { get; init; }
    public List<string> NoWarn { get; init; } = [];
    public List<string> WarningsNotAsErrors { get; init; } = [];
    public bool? TreatWarningsAsErrors { get; init; }
    public bool? NuGetAudit { get; init; }
    public string? NuGetAuditLevel { get; init; }
    public string? NuGetAuditMode { get; init; }
    /// <summary>The files the settings were read from (csproj first).</summary>
    public List<string> Files { get; init; } = [];

    /// <summary>«NU1608 suppressed in M2LB.Proxy.Integration (test project) · TreatWarningsAsErrors on».</summary>
    public string Text
    {
        get
        {
            var parts = new List<string>();
            var nu = NoWarn.Where(c => c.StartsWith("NU", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nu.Count > 0) parts.Add($"{string.Join(", ", nu)} suppressed in {Name}{(TestProject ? " (test project)" : "")}");
            else parts.Add($"{Name}{(TestProject ? " (test project)" : "")}");
            if (WarningsNotAsErrors.Count > 0) parts.Add($"not as errors: {string.Join(", ", WarningsNotAsErrors)}");
            parts.Add(TreatWarningsAsErrors switch { true => "TreatWarningsAsErrors on", false => "TreatWarningsAsErrors off", _ => "TreatWarningsAsErrors not set" });
            if (NuGetAudit == false) parts.Add("NuGet audit off");
            if (NuGetAuditMode is { Length: > 0 } m) parts.Add($"audit mode {m}");
            if (NuGetAuditLevel is { Length: > 0 } l) parts.Add($"audit level {l}");
            return string.Join(" · ", parts);
        }
    }

    /// <summary>True when the project sets anything worth showing (a suppressed code, a warning or audit setting).</summary>
    public bool HasSettings => NoWarn.Count > 0 || WarningsNotAsErrors.Count > 0 || TreatWarningsAsErrors is not null || NuGetAudit is not null || NuGetAuditLevel is not null || NuGetAuditMode is not null;
}

/// <summary>One build setting worth saying: a suppressed NuGet code, a vulnerability warning not treated as an error, NuGet audit off or
/// narrowed. <see cref="Meaning"/> explains the code in plain words (the tooltip).</summary>
public sealed record BuildSettingFinding(string Project, string ProjectName, bool TestProject, string Code, string Setting, BuildSettingConcern Concern, string Meaning, string File,
    string? Value = null)
{
    /// <summary>«NU1608 suppressed in M2LB.Proxy.Integration (test project)».</summary>
    public string Text => Setting switch
    {
        "NoWarn" => $"{Code} suppressed in {ProjectName}{Test}",
        "WarningsNotAsErrors" => $"{Code} not treated as an error in {ProjectName}{Test}",
        "NuGetAudit" => $"NuGet audit off in {ProjectName}{Test}",
        "NuGetAuditMode" => $"NuGet audit of direct packages only in {ProjectName}{Test}",
        "NuGetAuditLevel" => $"NuGet audit reports «{Value}» and above only in {ProjectName}{Test}",
        _ => $"{Code} in {ProjectName}{Test}",
    };

    private string Test => TestProject ? " (test project)" : "";
}

// ── 4. Vulnerability ignore files ────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A vulnerability ignore file or allow-list found in source, with how many active entries it has (comments are not entries).</summary>
public sealed record VulnerabilityIgnoreFile(string Path, string Kind, int ActiveEntries);

/// <summary>One active exception: an advisory id (GHSA, CVE, SNYK …) or, for Renovate ignoreDeps, a package. <see cref="Until"/> is the
/// re-evaluate date when the file states one.</summary>
public sealed record VulnerabilityIgnoreEntry(string File, int Line, string Id, string? PackageId, string? Until, string? Reason, string Kind);

/// <summary>Every ignore file and active exception of one source.</summary>
public sealed record VulnerabilityIgnoreReport(List<VulnerabilityIgnoreFile> Files, List<VulnerabilityIgnoreEntry> Entries)
{
    /// <summary>«No active exceptions», «No vulnerability ignore file in source» or the advisory ids.</summary>
    public string Text => Files.Count == 0 ? "No vulnerability ignore file in source"
        : Entries.Count == 0 ? DependencySupplyChainText.NoActiveExceptions
        : $"{Entries.Count} active exception{(Entries.Count == 1 ? "" : "s")}: {string.Join(", ", Entries.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Take(8))}{(Entries.Select(e => e.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 8 ? " …" : "")}";

    /// <summary>The entry that ignores <paramref name="advisoryIds"/> (an id or one of its aliases) for <paramref name="packageId"/>, if any.</summary>
    public VulnerabilityIgnoreEntry? Ignoring(IEnumerable<string> advisoryIds, string? packageId)
    {
        var ids = advisoryIds.Where(i => !string.IsNullOrWhiteSpace(i)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Entries.FirstOrDefault(e => ids.Contains(e.Id) && (e.PackageId is null || packageId is null || e.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase)));
    }
}

// ── Snapshot evidence (Source Analysis reads it once; Dependency Review interprets it) ──────────────────────────────────────────

/// <summary>What a source snapshot says about build settings, ignore files and override references. Captured at import.</summary>
public sealed record SourceSupplyChainEvidence
{
    /// <summary>Every project file (csproj) in the source.</summary>
    public List<string> Projects { get; init; } = [];
    public List<ProjectBuildSettings> BuildSettings { get; init; } = [];
    public List<BuildSettingFinding> BuildSettingFindings { get; init; } = [];
    /// <summary>Ignore files found in source (Renovate ignoreDeps / vulnerabilityAlerts are added by the review from the parsed config).</summary>
    public VulnerabilityIgnoreReport IgnoreFiles { get; init; } = new([], []);
    public List<OverrideReference> Overrides { get; init; } = [];
}

// ── Plain words ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

public static class DependencySupplyChainText
{
    public const string IndirectNotChecked = "Indirect packages not checked: no lock file in source";
    public const string NoActiveExceptions = "No active exceptions";
    public const string OverrideLabel = "Override of an indirect version";
    public const string MayOverrideLabel = "Direct reference (may override an indirect version)";
    public const string IgnoredByProject = "Ignored by the project's ignore file";
    public const string WhyInSourceVersions = "Older modules may still carry what the newer version fixed.";
    public const string VersionLagIsNotVulnerability = "A version difference is an observation, not a failure: version lag is not proof of a vulnerability.";

    public static string InSourceVersions(InSourceVersionDifference d)
    {
        var most = d.Versions.OrderByDescending(v => v.Projects).ThenBy(v => d.Versions.IndexOf(v)).First();
        var parts = d.Versions.Select(v => ReferenceEquals(v, most)
            ? $"{v.Version} in {v.Projects} project{(v.Projects == 1 ? "" : "s")}"
            : $"{v.Version} in {string.Join(", ", v.Modules.Select(m => $"{m.Module} ({m.Projects.Count})"))}");
        return $"{d.PackageName}: {string.Join(" · ", parts)}";
    }

    /// <summary>Plain words for a NuGet / audit code (the tooltip). Unknown codes get a neutral line, never a guess.</summary>
    public static string CodeMeaning(string code) => code.ToUpperInvariant() switch
    {
        "NU1608" => "Dependency version outside the declared range: a package was resolved to a version above what another package says it supports.",
        "NU1603" => "A dependency was resolved to a higher version than requested, because the requested version was not found.",
        "NU1605" => "Package downgrade: a lower version was chosen than one a dependency asks for.",
        "NU1107" or "NU1106" => "Version conflict between dependencies that restore could not resolve.",
        "NU1701" => "A package was restored for a different target framework (compatibility fallback); it may not work.",
        "NU1702" => "A project reference targets a different framework.",
        "NU1510" => "A direct reference that restore would prune (likely not needed).",
        "NU1900" => "Vulnerability data could not be read (the audit source failed): vulnerabilities may be missed.",
        "NU1901" => "Vulnerability warning (low severity) for a package.",
        "NU1902" => "Vulnerability warning (moderate severity) for a package.",
        "NU1903" => "Vulnerability warning (high severity) for a package.",
        "NU1904" => "Vulnerability warning (critical severity) for a package.",
        "NU1905" => "An audit source does not provide vulnerability data.",
        "NUGETAUDIT" => "NuGet audit off: restore does not check packages against known vulnerabilities.",
        "NUGETAUDITLEVEL" => "Only vulnerabilities at or above this severity are reported by restore.",
        "NUGETAUDITMODE" => "Which packages restore audits: «direct» checks only direct references, «all» also indirect ones.",
        "NUGETAUDITSUPPRESS" => "A specific advisory is suppressed in NuGet audit.",
        var c when c.StartsWith("NU", StringComparison.Ordinal) => "A NuGet restore warning.",
        _ => "A compiler or analyzer warning.",
    };

    /// <summary>NU1900–NU1905: warnings about vulnerabilities or the audit itself. Suppressing them hides vulnerability evidence.</summary>
    public static bool IsAuditCode(string code) => Regex.IsMatch(code, "^NU190[0-5]$", RegexOptions.IgnoreCase);
}

// ── Facts for the shared readiness engine (also read by the Story closure check) ────────────────────────────────────────────

/// <summary>
/// The supply-chain facts of a source dependency review, judged once: Ok when checked and fine, Info for context (an override, a suppressed
/// non-audit code), Limit for attention or anything not checked or not known. Never a Blocker: these are observations about a finished review.
/// Pages and the Story closure check evaluate them with <see cref="ReadinessEngine"/> — the summary is never greener or redder than the facts.
/// </summary>
public static class DependencySupplyChainFacts
{
    /// <summary>Fact areas (free text in the engine; named here so other tools can filter).</summary>
    public static class Areas
    {
        public const string InSourceVersions = "in-source-versions", IndirectPackages = "indirect-packages", BuildSettings = "build-settings", IgnoreFiles = "ignore-files";
    }

    /// <summary>Gap 1: one Limit per source with in-source version differences (an observation to look at), else Ok.</summary>
    public static IEnumerable<ReadinessFact> InSourceVersions(RepositoryDependencyReview repo)
    {
        if (repo.InSourceVersionDifferences is not { } diffs)
        {
            yield return ReadinessFact.Limit(Areas.InSourceVersions, $"Version differences inside {repo.Repository} not known", "the review was stored before they were compared; run it again");
            yield break;
        }
        if (diffs.Count == 0)
        {
            yield return ReadinessFact.Ok(Areas.InSourceVersions, $"One version per package inside {repo.Repository}");
            yield break;
        }
        yield return ReadinessFact.Limit(Areas.InSourceVersions, $"{diffs.Count} package{(diffs.Count == 1 ? "" : "s")} at different versions inside {repo.Repository}",
            $"{string.Join("; ", diffs.Take(3).Select(d => d.Text))}{(diffs.Count > 3 ? " …" : "")}. {DependencySupplyChainText.WhyInSourceVersions}");
    }

    /// <summary>Gap 2: indirect coverage (Ok only when every project has a lock file), private packages and overrides (Info).</summary>
    public static IEnumerable<ReadinessFact> IndirectPackages(RepositoryDependencyReview repo)
    {
        var coverage = repo.IndirectCoverage;
        if (coverage is null)
            yield return ReadinessFact.Limit(Areas.IndirectPackages, $"Indirect packages of {repo.Repository} not known", "the review was stored before indirect packages were read; run it again");
        else if (coverage.State == IndirectCheckState.Checked)
            yield return ReadinessFact.Ok(Areas.IndirectPackages, $"{repo.Repository}: {coverage.Text}");
        else
            yield return ReadinessFact.Limit(Areas.IndirectPackages, $"{repo.Repository}: {coverage.Text}", "vulnerable indirect packages are not seen here; no lock file does not mean no advisories");
        foreach (var note in repo.PrivatePackages ?? [])
            yield return note.DependenciesChecked
                ? ReadinessFact.Info(Areas.IndirectPackages, note.Text)
                : ReadinessFact.Limit(Areas.IndirectPackages, note.Text, "private packages are never looked up publicly, and no lock file shows what they bring in");
        foreach (var o in repo.Overrides ?? [])
            yield return ReadinessFact.Info(Areas.IndirectPackages, $"{o.Label}: {o.PackageName}{(o.Version is null ? "" : " " + o.Version)}", o.Reason);
    }

    /// <summary>Gap 3: Attention findings → Limit, Info findings → Info, nothing hidden → Ok, not read → Limit.</summary>
    public static IEnumerable<ReadinessFact> BuildSettings(RepositoryDependencyReview repo)
    {
        if (repo.BuildSettings is null || repo.BuildSettingFindings is not { } findings)
        {
            yield return ReadinessFact.Limit(Areas.BuildSettings, $"Build settings of {repo.Repository} not known", "the source was analysed before build settings were read; import it again");
            yield break;
        }
        if (findings.Count == 0)
        {
            yield return ReadinessFact.Ok(Areas.BuildSettings, $"{repo.Repository}: no build setting hides NuGet warnings or turns the audit off");
            yield break;
        }
        foreach (var f in findings)
            yield return f.Concern == BuildSettingConcern.Attention
                ? ReadinessFact.Limit(Areas.BuildSettings, f.Text, f.Meaning)
                : ReadinessFact.Info(Areas.BuildSettings, f.Text, f.Meaning);
    }

    /// <summary>Gap 4: active exceptions → Limit (a deliberate risk decision to look at), none → Ok, no file → Info, not read → Limit.</summary>
    public static IEnumerable<ReadinessFact> IgnoreFiles(RepositoryDependencyReview repo)
    {
        if (repo.IgnoreFiles is not { } report)
        {
            yield return ReadinessFact.Limit(Areas.IgnoreFiles, $"Vulnerability ignore files of {repo.Repository} not known", "the source was analysed before ignore files were read; import it again");
            yield break;
        }
        if (report.Files.Count == 0) yield return ReadinessFact.Info(Areas.IgnoreFiles, $"{repo.Repository}: {report.Text}");
        else if (report.Entries.Count == 0) yield return ReadinessFact.Ok(Areas.IgnoreFiles, $"{repo.Repository}: {report.Text}", string.Join(", ", report.Files.Select(f => f.Path)));
        else yield return ReadinessFact.Limit(Areas.IgnoreFiles, $"{repo.Repository}: {report.Text}", "advisories listed here are accepted by the project and do not fail its checks");
    }

    public static IReadOnlyList<ReadinessFact> For(RepositoryDependencyReview repo) =>
        [.. InSourceVersions(repo), .. IndirectPackages(repo), .. BuildSettings(repo), .. IgnoreFiles(repo)];

    public static IReadOnlyList<ReadinessFact> For(DependencyReviewResult result) => [.. result.Repositories.SelectMany(For)];

    /// <summary>The one summary of the supply-chain checks: the engine decides, so it names every limit and never says «Ready» over one.</summary>
    public static ReadinessEvaluation Evaluate(DependencyReviewResult result) =>
        ReadinessEngine.Evaluate(For(result), new ReadinessLines(Ready: "Supply-chain checks found nothing to look at", Limits: "the supply-chain checks name what to look at"), result.CompletedAt);
}
