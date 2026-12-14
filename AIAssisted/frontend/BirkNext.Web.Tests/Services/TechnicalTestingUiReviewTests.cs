using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using D = BirkNext.Web.Services.TechnicalTestingDashboard;
using T = BirkNext.Web.Services.TechnicalTestingPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Technical Testing UI review and final sidebar (2026-11-30, approved): the two testing workspaces list only their primary pages plus All Modules and
/// System Settings; Critical E2E is a specialist module (All Modules), not a Technical Testing area or next step; the one next step follows the
/// tester's actual status.
/// </summary>
public sealed class TechnicalTestingUiReviewTests
{
    private static D.Dashboard Dash(int prepared = 0, int ready = 0, int executed = 0, int failed = 0, int blocked = 0)
    {
        D.Figure F(string key, int value) => new(key, key, value, "", [], []);
        return new([], [F(D.Prepared, prepared), F(D.Ready, ready)], [F(D.Executed, executed), F(D.Failed, failed), F(D.Blocked, blocked)], [], []);
    }

    [Fact]
    public void The_next_step_follows_the_testers_status_and_never_recommends_Critical_E2E()
    {
        D.Next(Dash(), discovered: false, suggestions: 0).Key.Should().Be("coverage");
        D.Next(Dash(), discovered: true, suggestions: 0).Key.Should().Be("coverage");
        var assess = D.Next(Dash(), discovered: true, suggestions: 502);
        (assess.Key, assess.Href).Should().Be(("assess", T.AssessRoute));
        // 2026-12-06 (workflow correction): never «analyse 502 suggestions» — the area with work without a known test, or the coverage.
        assess.Label.Should().StartWith("Se dekningen");
        assess.Why.Should().NotContain("502 tekniske scenarioforslag");
        D.Next(Dash(prepared: 4), true, 502).Key.Should().Be("configure");
        D.Next(Dash(prepared: 4, ready: 3), true, 502).Key.Should().Be("verify");
        D.Next(Dash(prepared: 4, ready: 3, executed: 3), true, 502).Key.Should().Be("plans");
        D.Next(Dash(prepared: 4, ready: 3, executed: 3, failed: 1), true, 502).Key.Should().Be("investigate", "a failed result needs attention first");
        foreach (var n in new[] { D.Next(Dash(), false, 0), assess, D.Next(Dash(prepared: 4), true, 1) })
            n.Href.Should().NotContain("critical-e2e");
    }

    [Fact]
    public void Critical_E2E_is_not_a_Technical_Testing_area_but_stays_a_module_reachable_through_All_Modules()
    {
        T.Areas.Should().NotContain(TechnicalArea.CriticalE2E);
        NavigationCatalog.Sections.SelectMany(s => s.Items).Should().Contain(i => i.Route == "ui-test-automation", "the module, its route and deep links stay");
    }

    [Theory]
    [InlineData(WorkspaceView.TechnicalTester, new[] { "technical-testing", "technical-testing/discover", "technical-testing/plan", "technical-testing/plans" })]
    [InlineData(WorkspaceView.ManualTesting, new[] { "manual-testing", "manual-testing/discover", "manual-testing/plan", "manual-testing/plans" })]
    public void Both_testing_workspaces_list_their_primary_pages_then_All_Modules_and_System_Settings(WorkspaceView view, string[] primary)
    {
        var definition = WorkspaceViews.Of(view);
        definition.Focused.Should().BeTrue("only the workspace's own pages are listed");
        // 2026-12-01: Technical Testing has a third group, Prosjektutvidelser, between them (rows only when an extension applies to the project).
        // 2026-12-04 (Technical Testing audit): and a fourth, «Verktøy», with API Quality Review first, so the tools are visible.
        // 2026-12-14: and «Headless E2E» (tt-headless-e2e), the generated API tests, between Verktøy and Felles.
        var groups = definition.Groups!.Where(g => g.Id is not "tt-extensions" and not "tt-tools" and not "tt-headless-e2e").ToList();
        groups.Should().HaveCount(2);
        groups[0].Routes.Should().Equal(primary);
        // 2026-12-06: Technical Testing → Testplaner is the third stage, one row like the others (Manual Testing's is unchanged).
        string[] rows = primary;
        groups[0].Links!.Select(l => l.Route).Should().Equal(rows, "every primary page has its own row");
        groups[1].Routes.Should().Equal(NavigationCatalog.AllModulesRoute, "admin/system-settings"); // 2026-12-13: Logging is a System Settings section, no row
        definition.Groups!.Last().Should().BeSameAs(groups[1], "Felles stays last");
        definition.Modules.Should().NotContain("ui-test-automation", "UI test automation is reached through All Modules");
        if (view == WorkspaceView.TechnicalTester) definition.Modules.Should().Contain("api-quality-review", "the tools are visible in Technical Testing");
        else definition.Modules.Should().NotContain("api-quality-review", "a technical tool");
        if (view == WorkspaceView.ManualTesting) definition.Modules.Should().NotContain(ProjectExtensionState.Routes, "M01 is technical only");
    }

    [Fact]
    public void Project_extensions_stay_registered_for_All_Modules()
    {
        NavigationCatalog.Sections.SelectMany(s => s.Items).Select(i => i.Route).Should().NotContain("extensions/skolenaervaer", "2026-12-11: Skolenærvær is a tab of Integration Quality Review");
    }
}
