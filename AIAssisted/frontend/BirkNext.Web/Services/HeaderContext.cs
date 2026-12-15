using BirkNext.Ui;
using BirkNext.Web.Models;
using BirkNext.Web.Services.ProjectEvidence;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (user: «Testmiljø as a badge … in the header, common for all pages. Use BirkNext.ui»): what the header context bar shows — the
/// project and the test environment every page works on — computed from the SAME state the pages read (ProjectSelection, the active Target
/// Environment). Nothing here is stored; the bar only changes that state.
/// </summary>
public static class HeaderContext
{
    /// <summary>The Target Environment kinds the bar offers: development, test and QA (and Local, the tester's own machine). Production, RC and
    /// custom (unknown) kinds are never offered.</summary>
    public static readonly IReadOnlySet<FrontendEnvironmentType> OfferedKinds =
        new HashSet<FrontendEnvironmentType> { FrontendEnvironmentType.Local, FrontendEnvironmentType.Development, FrontendEnvironmentType.Test, FrontendEnvironmentType.QA };

    /// <summary>Where the bar is muted (shown, but these pages are the same for every project): System Settings and the other admin pages, the
    /// user guide and the UI kit.</summary>
    public static bool IsMuted(string relativePath) => FirstSegment(relativePath) is "admin" or "user-guide" or "ui-kit";

    /// <summary>The bar speaks the page's language: Norwegian on the testing workspaces, Headless E2E, Prosjektkilder, Skolenærvær and the guide;
    /// English elsewhere (tool pages, System Settings).</summary>
    public static bool IsNorwegian(string relativePath)
    {
        var path = Path(relativePath);
        return FirstSegment(path) is "manual-testing" or "technical-testing" or "headless-e2e" or "user-guide" or "project-import"
            || path.StartsWith("extensions/skolenaervaer", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Why the bar is muted here, in the page's language.</summary>
    public static string MutedReason(bool norwegian) => norwegian
        ? "Denne siden er lik for alle prosjekter og testmiljøer"
        : "This page is the same for every project and environment";

    /// <summary>
    /// The environments of the current project: the Target Environments whose application is this project (by name, or bound to one of its
    /// imports), plus those not bound to any application yet (they follow the current project); environments of another project are left out.
    /// Only <see cref="OfferedKinds"/> — never production, unknown hidden. One without a frontend address stays visible and says why it cannot
    /// be chosen (the same rule as «Set as Active» in Target Environments).
    /// </summary>
    public static IReadOnlyList<EnvironmentPicker.Option> Environments(IEnumerable<FrontendAnalysisProfile> profiles, string? projectName,
        IReadOnlyCollection<string> projectImportIds, bool norwegian)
    {
        var options = new List<EnvironmentPicker.Option>();
        foreach (var profile in profiles)
        {
            if (!OfferedKinds.Contains(profile.EnvironmentType)) continue;
            if (!OfProject(profile, projectName, projectImportIds)) continue;
            var noUrl = string.IsNullOrWhiteSpace(profile.TargetUrl);
            options.Add(new(profile.Id, profile.Name, profile.EnvironmentType.ToString(),
                Tip: noUrl ? null : profile.TargetUrl!.Trim(),
                Disabled: noUrl,
                DisabledReason: noUrl ? (norwegian ? "Mangler frontend-adresse i Target Environments" : "Has no frontend URL in Target Environments") : null));
        }
        return [.. options.OrderBy(o => KindOrder(o.Kind)).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>True when the environment is the project's own, or not bound to any application (it follows the current project).</summary>
    public static bool OfProject(FrontendAnalysisProfile profile, string? projectName, IReadOnlyCollection<string> projectImportIds)
    {
        var application = TargetApplications.Of(profile);
        if (application is null && profile.Project is null) return true;
        if (profile.Project?.ProjectImportId is { Length: > 0 } import && projectImportIds.Contains(import)) return true;
        if (application?.ImportId is { Length: > 0 } appImport && projectImportIds.Contains(appImport)) return true;
        return projectName is { Length: > 0 } && TargetApplications.SameApplication(application, projectName);
    }

    /// <summary>The active environment when the bar offers it; null otherwise (none active, production, another project): the bar then shows
    /// «ikke valgt» in the attention colour, never a production name.</summary>
    public static string? ActiveKey(FrontendAnalysisProfile? active, IReadOnlyList<EnvironmentPicker.Option> options) =>
        active is not null && options.Any(o => o.Key == active.Id) ? active.Id : null;

    private static int KindOrder(string kind) => kind switch { "Local" => 0, "Development" => 1, "Test" => 2, "QA" => 3, _ => 9 };

    private static string Path(string relativePath) => relativePath.Split('?', '#')[0].Trim('/');
    private static string FirstSegment(string relativePath) => Path(relativePath).Split('/')[0].ToLowerInvariant();
}
