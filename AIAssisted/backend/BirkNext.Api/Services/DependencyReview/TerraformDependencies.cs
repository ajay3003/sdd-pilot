using BirkNext.Dependencies;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.DependencyReview;

/// <summary>
/// 2026-12-08 (gap #1, user «go ahead»): what Renovate's terraform manager updates, as declared dependencies of manager «terraform» — read from the
/// snapshot's Source Analysis Infrastructure evidence, never parsed here (only Source Analysis parses Terraform). Providers: the version a lock file
/// selected (exact, so it can be checked), else the required_providers constraint as written (a range such as «~&gt; 3.0» is shown as not checkable,
/// never guessed — R1). Modules: a registry module's version; a git module's tag is not kept by Source Analysis, so it has no version (R2). Local
/// modules are not dependencies. Kept apart from NuGet package health: it is an IaC layer (R3).
/// </summary>
public static class TerraformDependencies
{
    public const string Manager = "terraform";

    public static List<DeclaredDependency> From(string repository, InfrastructureEvidence? infrastructure)
    {
        if (infrastructure is null) return [];
        var result = new List<DeclaredDependency>();
        var locked = new HashSet<(string Dir, string Provider)>();
        foreach (var p in infrastructure.LockedProviders.DistinctBy(p => (p.Directory, p.Address)))
        {
            var name = ProviderName(p.Address);
            locked.Add((p.Directory, name.ToLowerInvariant()));
            result.Add(Dep(repository, name, "terraform-provider", "provider", p.Version, p.File, p.Line));
        }
        foreach (var p in infrastructure.Providers.Where(p => p.Version is not null || p.Source is not null))
        {
            var name = ProviderName(p.Source ?? $"hashicorp/{p.Name}");
            if (locked.Contains((Dir(p.File), name.ToLowerInvariant()))) continue;
            if (result.Any(d => d.PackageName.Equals(name, StringComparison.OrdinalIgnoreCase) && d.OwnerFile == p.File)) continue;
            result.Add(Dep(repository, name, "terraform-provider", "required_provider", p.Version, p.File, p.Line));
        }
        foreach (var m in infrastructure.Modules.Where(m => !m.Local && m.Source is { Length: > 0 } s && s != "(computed)"))
        {
            var git = m.Source.StartsWith("git::", StringComparison.OrdinalIgnoreCase) || m.Source.Contains(".git", StringComparison.OrdinalIgnoreCase)
                || m.Source.Contains("_git/", StringComparison.OrdinalIgnoreCase);
            result.Add(Dep(repository, git && m.Source.StartsWith("git::", StringComparison.OrdinalIgnoreCase) ? m.Source[5..] : m.Source,
                git ? "git-tags" : "terraform-module", "module", git ? null : m.Version, m.File, m.Line));
        }
        return result;
    }

    /// <summary>The files the terraform manager would read here (for the manager coverage line).</summary>
    public static List<string> Files(IReadOnlyList<DeclaredDependency> dependencies) => [.. dependencies.Select(d => d.OwnerFile).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The snapshot's dependency evidence with its Terraform dependencies added (nothing else changes).</summary>
    public static SourceDependencyEvidence With(SourceDependencyEvidence evidence, string repository, InfrastructureEvidence? infrastructure)
    {
        var terraform = From(repository, infrastructure);
        if (terraform.Count == 0) return evidence;
        return evidence with
        {
            Dependencies = [.. evidence.Dependencies.Where(d => d.Manager != Manager), .. terraform],
            Managers = [.. evidence.Managers.Where(m => m.Manager != Manager), new SourceManagerFiles(Manager, Files(terraform))],
        };
    }

    private static DeclaredDependency Dep(string repository, string name, string datasource, string depType, string? version, string file, int line) => new()
    {
        Repository = repository, Manager = Manager, Datasource = datasource, DepType = depType, PackageName = name, CurrentValue = string.IsNullOrWhiteSpace(version) ? null : version.Trim(),
        IsRange = version is not null && version.IndexOfAny(['~', '<', '>', '=', '!', ',', '*']) >= 0, OwnerFile = file, Line = line, ReferencedBy = [file],
    };

    /// <summary>«registry.terraform.io/hashicorp/azurerm» → «hashicorp/azurerm» (the default registry host is not part of the name).</summary>
    public static string ProviderName(string address)
    {
        var a = address.Trim();
        return a.StartsWith("registry.terraform.io/", StringComparison.OrdinalIgnoreCase) ? a["registry.terraform.io/".Length..] : a;
    }

    private static string Dir(string file) => file.Contains('/') ? file[..file.LastIndexOf('/')] : "";
}
