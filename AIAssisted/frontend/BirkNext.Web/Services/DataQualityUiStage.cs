using BirkNext.DataQuality;
using BirkNext.TestPlanning;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;

namespace BirkNext.Web.Services;

/// <summary>
/// The browser stage of a Data Quality run (API → UI, 2026-11-27): the PRODUCTION dashboard calculation (<see cref="ManualTestingOverviewPresentation"/>,
/// the same code Testoversikt runs) over the same overview API response, for every figure the server's independent reference expects.
/// A figure the dashboard does not compute (for example E2E candidates, which live in Finn og forstå) is null: NOT VERIFIED, never PASS.
/// </summary>
public static class DataQualityUiStage
{
    public sealed record Comparison(DataQualityKpiExpectation Kpi, int? Actual, DataQualityStatus Status, string Note);

    public static int? Actual(ManualTestingOverview overview, string id)
    {
        // 2026-12-06: exactly what Testoversikt shows — its manual population first (ForManual), as ManualTesting.razor does.
        if (id == "technical.cases") return TechnicalTestingDashboard.TechnicalCases(overview.Cases, []).Count;
        var manual = O.ForManual(overview);
        var slice = O.Of(manual, O.Scope.Project);
        var figures = O.Compute(slice, manual.Plans);
        switch (id)
        {
            case "metric.scenarios": return figures.Scenarios;
            case "metric.testCases": return figures.Cases;
            case "metric.approved": return figures.Approved;
            case "metric.ready": return figures.Ready;
            case "metric.covered": return figures.Covered;
            case "e2e.documented": return O.TileCount(slice, new DashboardKpiTile(DashboardKpiTiles.DefaultId, null, KpiTileDimension.TestLevel, nameof(ScenarioTestLevel.EndToEnd)));
            case "plans": return figures.Plans;
        }
        if (id.StartsWith("gaps.", StringComparison.Ordinal))
        {
            var key = id["gaps.".Length..];
            return O.Gaps(slice).FirstOrDefault(b => b.Key == key)?.Value ?? 0;
        }
        if (id.StartsWith("module.scenarios.", StringComparison.Ordinal) || id.StartsWith("module.requirements.", StringComparison.Ordinal))
        {
            var requirements = id.StartsWith("module.requirements.", StringComparison.Ordinal);
            var module = id[(requirements ? "module.requirements." : "module.scenarios.").Length..];
            var row = O.Rows(slice, O.Level.Project).FirstOrDefault(r => r.Key == module);
            return row is null ? 0 : requirements ? row.Requirements : row.Scenarios;
        }
        return null;
    }

    public static List<Comparison> Compare(ManualTestingOverview overview, IEnumerable<DataQualityKpiExpectation> kpis) =>
    [.. kpis.Select(k =>
    {
        var actual = Actual(overview, k.Id);
        if (actual is null) return new Comparison(k, null, DataQualityStatus.NotVerified, "The dashboard does not calculate this figure (it is shown in «Finn og forstå»); not checked here.");
        if (k.Expected is null) return new Comparison(k, actual, DataQualityStatus.NotVerified, "The reference has no expected value.");
        return actual == k.Expected
            ? new Comparison(k, actual, DataQualityStatus.Pass, "The dashboard shows the reference value.")
            : new Comparison(k, actual, DataQualityStatus.Fail, $"The dashboard shows {actual}, the reference expects {k.Expected} (difference {actual - k.Expected:+0;-0}).");
    })];
}
