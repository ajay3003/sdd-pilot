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
        foreach (var known in new[] { CaseTools.ApiQualityReview, CaseTools.EndpointDiscovery, CaseTools.ContractTesting, CaseTools.Skolenaervaer, CaseTools.Kode67 })
            if (!list.Contains(known, StringComparer.OrdinalIgnoreCase)) list.Add(known);
        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static string? Label(string route) =>
        route == ProjectExtensionState.SkolenaervaerRoute ? CaseTools.Skolenaervaer
        : route == ProjectExtensionState.M01Route ? CaseTools.Kode67
        : NavigationCatalog.Sections.SelectMany(s => s.Items).FirstOrDefault(i => string.Equals(i.Route, route, StringComparison.OrdinalIgnoreCase))?.Label;
}
