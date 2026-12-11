using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// «Verktøy» on a test case (2026-12-07, user: «use the names of the menu items in Verktøy as a list where one or more can be selected, plus an other
/// option with a text field»): Manuell, the Technical Testing «Verktøy» menu (API Quality Review, Contract Testing, Integration Quality Review,
/// Frontend Quality Review, Performance Test Review), Endpoint Discovery (the call inspector API cases run on) and the project extensions
/// (Skolenærvær, Kode 6/7). Names are the menu's own labels; any other tool is written under «Annet» and kept as written.
/// </summary>
public static class CaseToolOptions
{
    public const string Other = "Annet";

    private static IReadOnlyList<string>? _all;

    public static IReadOnlyList<string> All => _all ??= Build();

    private static IReadOnlyList<string> Build()
    {
        var technical = WorkspaceViews.Of(WorkspaceView.TechnicalTester);
        var routes = (technical.Groups ?? []).Where(g => g.Id is "tt-tools" or "tt-extensions").SelectMany(g => g.Routes).ToList();
        var labels = routes.Select(Label).OfType<string>().ToList();
        var list = new List<string> { CaseTools.Manual };
        list.AddRange(labels);
        // Kept in the catalogue's spelling: the API cases and their tools (CaseTools) read these names.
        foreach (var known in new[] { CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery, CaseTools.ContractTesting, CaseTools.Skolenaervaer })
            if (!list.Contains(known, StringComparer.OrdinalIgnoreCase)) list.Add(known);
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>2026-12-09: the tools a testplan can be «Automatisert» with — every «Verktøy» except Manuell.</summary>
    public static IReadOnlyList<string> AutomationTools => [.. All.Where(t => !string.Equals(t, CaseTools.Manual, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The page of a tool (its menu route), or null for a tool written under «Annet».</summary>
    public static string? Route(string tool) =>
        string.Equals(tool, CaseTools.Skolenaervaer, StringComparison.OrdinalIgnoreCase) ? ProjectExtensionState.SkolenaervaerRoute
        // 2026-12-11: «Kode 6/7» is API Quality Review now (its cases run in Automated testplans).
        : string.Equals(tool, CaseTools.Kode67, StringComparison.OrdinalIgnoreCase) ? ApiTestPlansPresentation.Kode67Href
        : string.Equals(tool, CaseTools.EndpointDiscovery, StringComparison.OrdinalIgnoreCase) ? $"{ApiReviewPresentation.TargetEnvironmentsHref}&tab=endpoint"
        : NavigationCatalog.Sections.SelectMany(s => s.Items).FirstOrDefault(i => string.Equals(i.Label, tool, StringComparison.OrdinalIgnoreCase))?.Route is { } r ? "/" + r.TrimStart('/') : null;

    /// <summary>
    /// «Kjør automatisk» for a plan with one of its tools: API Quality Review opens with the plan selected and runs its API cases at once; any other
    /// tool opens its own page, where its automatic run is started. Null when the tool has no page.
    /// </summary>
    public static string? RunHref(string tool, string planKeyOrId) =>
        string.Equals(tool, CaseTools.ApiQualityReview, StringComparison.OrdinalIgnoreCase) || string.Equals(tool, CaseTools.Kode67, StringComparison.OrdinalIgnoreCase) ? ApiTestPlansPresentation.RunHref(planKeyOrId)
        : string.Equals(tool, DependencyReviewTool, StringComparison.OrdinalIgnoreCase) ? $"/dependency-review?section=automation&plan={Uri.EscapeDataString(planKeyOrId)}"
        : Route(tool);

    /// <summary>The «Verktøy» name of Dependency Review (its menu label): its Automation tab answers the Renovate testplans from files.</summary>
    public const string DependencyReviewTool = "Dependency Review";

    /// <summary>The button text for <see cref="RunHref"/>.</summary>
    public static string RunLabel(string tool) =>
        string.Equals(tool, CaseTools.ApiQualityReview, StringComparison.OrdinalIgnoreCase) || string.Equals(tool, CaseTools.Kode67, StringComparison.OrdinalIgnoreCase)
            ? "Kjør automatisk i API Quality Review" : $"Kjør i {tool}";

    private static string? Label(string route) =>
        route == ProjectExtensionState.SkolenaervaerRoute ? CaseTools.Skolenaervaer
        : NavigationCatalog.Sections.SelectMany(s => s.Items).FirstOrDefault(i => string.Equals(i.Route, route, StringComparison.OrdinalIgnoreCase))?.Label;
}
