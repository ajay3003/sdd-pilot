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
        assess.Why.Should().Contain("502 tekniske scenarioforslag");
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
        NavigationCatalog.Sections.SelectMany(s => s.Items).Should().Contain(i => i.Route == "critical-e2e-regression", "the module, its route and deep links stay");
    }

    [Theory]
    [InlineData(WorkspaceView.TechnicalTester, new[] { "technical-testing", "technical-testing/assess", "technical-testing/configure", "technical-testing/plans", "technical-testing/verify", "technical-testing/integrations" })]
    [InlineData(WorkspaceView.ManualTesting, new[] { "manual-testing", "manual-testing/discover", "manual-testing/plan", "manual-testing/plans" })]
    public void Both_testing_workspaces_list_their_primary_pages_then_All_Modules_and_System_Settings(WorkspaceView view, string[] primary)
    {
        var definition = WorkspaceViews.Of(view);
        definition.Focused.Should().BeTrue("only the workspace's own pages are listed");
        definition.Groups!.Should().HaveCount(2);
        definition.Groups![0].Routes.Should().Equal(primary);
        definition.Groups![0].Links!.Select(l => l.Route).Should().Equal(primary, "every primary page has its own row");
        definition.Groups![1].Routes.Should().Equal(NavigationCatalog.AllModulesRoute, "admin/system-settings");
        definition.Modules.Should().NotContain(["extensions/skolenaervaer", "critical-e2e-regression", "api-quality-review"], "specialist modules and Project Extensions are reached through All Modules");
    }

    [Fact]
    public void Project_extensions_stay_registered_for_All_Modules()
    {
        NavigationCatalog.Sections.Single(s => s.Id == "extensions").Items.Select(i => i.Route).Should().Contain("extensions/skolenaervaer");
    }
}
