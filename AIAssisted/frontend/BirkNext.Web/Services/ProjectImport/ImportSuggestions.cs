using BirkNext.ProjectImport;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>
/// 2026-12-08 Project Sources redesign (ZIP first, then confirm suggestions; user «go ahead»). Once BirkNext knows the ZIP it can suggest:
/// <list type="bullet">
/// <item>a <b>known component</b>: only on the server's EXACT identity match (<see cref="ProjectImportApplicationOptions.SameIdentityAs"/>: the same
/// root solution file or archive name), never on a prefix — «M2LB.zip» is not «M2LB.Common.zip» (R1) — and only when exactly one imported
/// component has that identity (R2). Its project and roles come from that component's last import (R3/R8), each with the reason shown;</item>
/// <item>roles <b>from the content</b> (Terraform files → Infrastructure …), offered with «Use», never ticked;</item>
/// <item>at most a <b>hint from the name</b>, never a suggestion (R4).</item>
/// </list>
/// Everything stays editable, and the import still checks every role against the content (<see cref="ImportRoleChoice.Apply"/>). Pure.
/// </summary>
public static class ImportSuggestions
{
    /// <param name="Key">The component's source line key (the server's identity).</param>
    /// <param name="Reason">Why it is suggested («same root solution file M2LB.Common.slnx»).</param>
    /// <param name="ProjectId">The project its last import belongs to; null when no import of that component is recorded in this workspace.</param>
    /// <param name="Roles">The roles a person confirmed on its last import; empty = none confirmed (nothing is prefilled then).</param>
    public sealed record KnownComponent(string Key, string Name, string Reason, string? ProjectId, string? ProjectName, IReadOnlyList<PackageEvidenceRole> Roles,
        DateTimeOffset? LastImportedAt);

    /// <summary>A role the content shows, offered with «Use» and the evidence it rests on.</summary>
    public sealed record ContentSuggestion(PackageEvidenceRole Role, string Why);

    /// <summary>The known component this ZIP is a new version of, or null (no exact identity match, or not exactly one).</summary>
    public static KnownComponent? Known(ProjectImportApplicationOptions? options, SddLifecycleState lifecycle)
    {
        if (options?.SameIdentityAs is not { Length: > 0 } key) return null;
        var matches = options.Applications.Where(a => string.Equals(a.Key, key, StringComparison.Ordinal)).ToList();
        if (matches.Count != 1) return null;
        var component = matches[0];
        var last = lifecycle.ProjectImports.Where(i => string.Equals(i.SourceLineKey, key, StringComparison.Ordinal)).OrderByDescending(i => i.ImportedAt).FirstOrDefault();
        var project = last?.ApplicationId is { } projectId ? ApplicationContexts.Find(lifecycle, projectId) : null;
        return new(key, component.Name, Reason(options), project?.Id, project?.Name, last is null ? [] : RolesOf(last), last?.ImportedAt ?? component.LatestImportedAt);
    }

    /// <summary>«same root solution file M2LB.Common.slnx» / «same archive name «M2LB»».</summary>
    public static string Reason(ProjectImportApplicationOptions options)
    {
        const string root = "Root solution file ";
        return options.ArchiveBasis.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            ? $"samme løsningsfil (solution) i roten: {options.ArchiveBasis[root.Length..]}"
            : $"samme arkivnavn «{options.ArchiveName}»";
    }

    /// <summary>The roles a person confirmed on an import that a tester can tick again (unknown or retired values are skipped).</summary>
    public static IReadOnlyList<PackageEvidenceRole> RolesOf(SddProjectImportRecord record) =>
        [.. record.ConfirmedRoles.Select(r => Enum.TryParse<PackageEvidenceRole>(r, out var role) ? role : (PackageEvidenceRole?)null)
            .OfType<PackageEvidenceRole>().Where(r => ImportRoleChoice.Choices.Contains(r)).Distinct()];

    /// <summary>Roles the archive's content shows (from the preview's detection, never from its name), each once, in the vocabulary's order.</summary>
    public static IReadOnlyList<ContentSuggestion> FromContent(ProjectImportPreview preview)
    {
        var result = new List<ContentSuggestion>();
        var technologies = preview.Source.Technologies;
        // 2026-12-08 (real-data check): every application ZIP was offered «Infrastructure evidence» — helper scripts (.ps1/.sh/.py) and Azure SDK
        // use count as «Cloud». Offered only when infrastructure declarations (Terraform, Bicep/ARM, Kubernetes) are found and outnumber the code files.
        var declarations = technologies.Where(t => t.Area == "Cloud" && IsDeclaration(t.TechnologyId)).ToList();
        var codeFiles = technologies.Where(t => t.Area == "Language").Sum(t => t.Files);
        if (declarations.Count > 0 && declarations.Sum(t => t.Files) >= codeFiles)
            result.Add(new(PackageEvidenceRole.Infrastructure, $"{string.Join(", ", declarations.Select(t => t.DisplayName).Distinct())}-filer funnet"));
        if (technologies.Where(t => t.Area == "Contract" && t.TechnologyId.StartsWith("contract.", StringComparison.Ordinal)).Select(t => t.DisplayName).Distinct().ToList() is { Count: > 0 } contracts)
            result.Add(new(PackageEvidenceRole.Contracts, $"{string.Join(", ", contracts)} found"));
        if (!preview.Source.Detected && preview.Documents.Count > 0)
            result.Add(new(PackageEvidenceRole.Documentation, $"bare dokumenter ({preview.Documents.Count}), ingen kildekode"));
        return [.. result.OrderBy(s => ImportRoleChoice.Choices.ToList().IndexOf(s.Role))];
    }

    private static bool IsDeclaration(string technologyId) =>
        technologyId.StartsWith("iac.", StringComparison.Ordinal) && !technologyId.StartsWith("iac.scripts", StringComparison.Ordinal)
        || technologyId is "cloud.kubernetes" || technologyId.Contains("bicep", StringComparison.OrdinalIgnoreCase);

    /// <summary>A weak hint from the archive name only (R4): never a suggestion with «Use», never ticked. Null when the name says nothing.</summary>
    public static string? NameHint(string archiveName)
    {
        var name = archiveName.ToLowerInvariant();
        return name.Contains("terraform", StringComparison.Ordinal) || name.Contains("-iac", StringComparison.Ordinal) || name.StartsWith("iac", StringComparison.Ordinal)
            ? $"Navnet «{archiveName}» tyder på infrastruktur. Innholdet avgjør."
            : null;
    }
}
