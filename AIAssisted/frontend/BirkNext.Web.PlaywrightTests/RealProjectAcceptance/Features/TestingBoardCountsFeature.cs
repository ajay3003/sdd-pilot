using System.Text.RegularExpressions;
using BirkNext.RealProjectAcceptance;
using Microsoft.Playwright;

namespace BirkNext.Web.PlaywrightTests.RealProjectAcceptance.Features;

/// <summary>
/// 2026-12-06 (user: «We also need to fix real acceptance test so that it gives correct count. We also have feature in System Settings that checks
/// these counts shown in boards»): the imported project's Testoversikt counts, checked end to end with the Data Quality run of System Settings —
/// stored records → independent reference → overview API → the board's own calculation in this browser — and then against the numbers the
/// Manual Testing board actually renders. A FAIL anywhere is a defect; NOT VERIFIED is reported, never counted as a pass.
/// </summary>
public sealed partial class TestingBoardCountsFeature : AcceptanceFeature
{
    public override string FeatureId => "testing-board-counts";
    public override string DisplayName => "Testoversikt counts (Data Quality reference → board)";
    public override string Area => "Cross-feature";
    public override string Route => "/admin/system-settings?section=data-quality";
    public override AcceptanceType AcceptanceType => AcceptanceType.Diagnostics;

    /// <summary>The key figures the Manual Testing board renders as a plain number (data-widget → Data Quality KPI id).</summary>
    private static readonly string[] BoardFigures = ["metric.testCases", "metric.approved", "metric.ready"];

    [GeneratedRegex(@"[^\d\-]")] private static partial Regex NonDigits();

    private static int? Number(string text)
    {
        var digits = NonDigits().Replace(text, "");
        return int.TryParse(digits, out var n) ? n : null;
    }

    protected override async Task RunAsync(RealProjectAcceptanceContext context, PlaywrightAcceptanceSession session, FeatureResultBuilder result, CancellationToken ct)
    {
        await OpenAsync(session, result);
        var page = session.Page;
        if (await session.WaitAnyAsync(30_000, "[data-testid=dq-setup]", "[data-testid=dq-forbidden]", "[data-testid=dq-unavailable]") is not "[data-testid=dq-setup]")
        {
            result.Defect("data-quality-unavailable", "System Settings → Data Quality could not be opened for the acceptance user.");
            return;
        }

        // The imported project: the option whose text names it (the list holds every project of the workspace).
        var options = page.Locator("[data-testid=dq-project] option");
        string? projectKey = null;
        for (var i = 0; i < await options.CountAsync(); i++)
        {
            var text = (await options.Nth(i).InnerTextAsync()).Trim();
            var value = await options.Nth(i).GetAttributeAsync("value");
            if (value is { Length: > 0 } && context.Workspace.ProjectName is { Length: > 0 } name && text.Contains(name, StringComparison.OrdinalIgnoreCase)) { projectKey = value; break; }
        }
        if (projectKey is null)
        {
            result.Defect("project-not-listed", $"Data Quality does not list the imported project «{context.Workspace.ProjectName}».");
            return;
        }
        await page.Locator("[data-testid=dq-project]").SelectOptionAsync(projectKey);
        // Only the dashboard counts: the source-import and identity categories are their own diagnostics and much slower.
        var categories = page.Locator("[data-testid=dq-category]");
        for (var i = 0; i < await categories.CountAsync(); i++)
        {
            var box = categories.Nth(i);
            var dashboard = await box.GetAttributeAsync("data-category") == "Dashboard";
            if (await box.IsCheckedAsync() != dashboard) await box.ClickAsync();
        }
        await page.Locator("[data-testid=dq-start]").ClickAsync();
        if (await session.WaitAnyAsync(600_000, "[data-testid=dq-summary]", "[data-testid=dq-error]", "[data-testid=dq-run-error]") is not "[data-testid=dq-summary]")
        {
            result.Defect("data-quality-run", "The Data Quality run did not complete: " + await session.TextAsync("[data-testid=dq-error], [data-testid=dq-run-error]"));
            return;
        }

        // Stored → API checks.
        foreach (var check in await page.Locator("[data-testid=dq-check][data-status=Fail]").AllAsync())
            result.Defect("count-fail", $"{await check.GetAttributeAsync("data-id")}: {(await check.InnerTextAsync()).Replace('\n', ' ').Trim()}");
        // API → board (the board's own code in this browser).
        await page.Locator("[data-testid=dq-ui-row]").First.WaitForAsync(new() { Timeout = 120_000 });
        var rows = await page.Locator("[data-testid=dq-ui-row]").AllAsync();
        var expected = new Dictionary<string, int>(StringComparer.Ordinal);
        int pass = 0, notVerified = 0;
        foreach (var row in rows)
        {
            var id = await row.GetAttributeAsync("data-id") ?? "";
            var status = await row.GetAttributeAsync("data-status");
            var cells = await row.Locator("td").AllInnerTextsAsync();
            if (cells.Count > 2 && Number(cells[2]) is { } value) expected[id] = value;
            switch (status)
            {
                case "Fail": result.Defect("board-count-fail", $"{id}: expected {cells.ElementAtOrDefault(2)}, the board computes {cells.ElementAtOrDefault(3)}."); break;
                case "Pass": pass++; break;
                default: notVerified++; break;
            }
        }
        result.Observe("board figures checked", rows.Count).Observe("pass", pass).Observe("not verified", notVerified);

        // What the Manual Testing board renders, for the whole project («Alle moduler»).
        await session.NavigateAsync("/manual-testing");
        var picker = page.Locator("[data-testid=ssp-module]");
        if (await picker.CountAsync() > 0) await picker.SelectOptionAsync("(all-modules)");
        if (await session.WaitAnyAsync(300_000, "[data-testid=mto-kpi][data-widget='metric.testCases'] .mto-kpi-v", "[data-testid=mto-kpi][data-widget='metric.testCases']") is null)
        {
            result.Warn("board-not-rendered", "Testoversikt did not show its key figures within five minutes; the rendered numbers were not compared.");
        }
        else
        {
            foreach (var widget in BoardFigures)
            {
                var shown = Number(await session.TextAsync($"[data-testid=mto-kpi][data-widget='{widget}'] .mto-kpi-v"));
                if (shown is null || !expected.TryGetValue(widget, out var want)) { result.Observe($"rendered {widget}", shown?.ToString() ?? "not shown"); continue; }
                result.Observe($"rendered {widget}", shown);
                if (shown != want) result.Defect("rendered-count", $"Testoversikt shows {shown} for {widget}; the Data Quality reference expects {want}.");
            }
        }
        result.DataFromCount(rows.Count, DataState.NotAssessed);
        result.Provenance = result.Findings.Count == 0 ? ProvenanceState.Traced : ProvenanceState.PartiallyTraced;
    }
}
