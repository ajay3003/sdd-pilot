using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using BirkNext.Web.Tests.Services;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// While the saved project selection is still being read, the shared testing-workspace header says so instead of "No project selected"
/// (measured: about 0.6 s on every fresh start); once read, a missing project is stated as before.
/// </summary>
public sealed class TestingWorkspaceHeaderTests : BunitContext
{
    private IRenderedComponent<TestingWorkspaceHeader> Header(string? project) => Render<TestingWorkspaceHeader>(p => p
        .Add(x => x.Workspace, "Manual Testing").Add(x => x.HomeRoute, "manual-testing").Add(x => x.Stages, [])
        .Add(x => x.Title, "Manual Testing").Add(x => x.ProjectName, project));

    /// <summary>2026-12-09 (user): the number of active testplans of the workspace beside «Testplaner»; none when the page does not know it.</summary>
    [Fact]
    public void The_testplaner_stage_shows_the_workspaces_active_testplans()
    {
        BirkNext.TestPlanning.TestPlanDraftSummary Plan(BirkNext.TestPlanning.ScenarioTestKind kind, BirkNext.TestPlanning.TestPlanLifecycle life = BirkNext.TestPlanning.TestPlanLifecycle.Active) =>
            new(Guid.NewGuid(), "project:x", "p", null, 1, 0, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Kind = kind, Lifecycle = life };
        var drafts = new[] { Plan(BirkNext.TestPlanning.ScenarioTestKind.Manual), Plan(BirkNext.TestPlanning.ScenarioTestKind.Manual, BirkNext.TestPlanning.TestPlanLifecycle.Archived),
            Plan(BirkNext.TestPlanning.ScenarioTestKind.Technical), Plan(BirkNext.TestPlanning.ScenarioTestKind.Both) };
        TestingWorkspaceHeader.CountPlans(drafts, technical: false).Should().Be(1);
        TestingWorkspaceHeader.CountPlans(drafts, technical: true).Should().Be(2);
        TestingWorkspaceHeader.CountPlans(null, technical: true).Should().BeNull();

        var cut = Render<TestingWorkspaceHeader>(p => p
            .Add(x => x.Workspace, "Technical Testing").Add(x => x.HomeRoute, "technical-testing").Add(x => x.Stages, TechnicalTestingPresentation.Stages)
            .Add(x => x.Title, "Testplaner").Add(x => x.ShowProject, false).Add(x => x.PlanCount, 2));
        cut.Find("[data-testid=twh-stage][data-stage=plans] [data-testid=twh-plan-count]").TextContent.Should().Be("2");
        cut.FindAll("[data-testid=twh-plan-count]").Should().HaveCount(1, "only on «Testplaner»");
    }

    /// <summary>2026-12-15 (header context bar): the project and the test environment are in the app header's context bar; the workspace header
    /// no longer repeats them (no project select, no «Testmiljø: …» text) and keeps the rest of its context.</summary>
    [Fact]
    public void The_header_leaves_project_and_environment_to_the_context_bar()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var cut = Render<TestingWorkspaceHeader>(p => p
            .Add(x => x.Workspace, "Technical Testing").Add(x => x.HomeRoute, "technical-testing").Add(x => x.Stages, [])
            .Add(x => x.Title, "Teknisk testoversikt").Add(x => x.ProjectName, "M2LB").Add(x => x.Context, "Testmiljø: QA · Kildebilde 14.12.2026"));

        cut.FindAll("[data-testid=twh-project]").Should().BeEmpty("the context bar is the one project control");
        cut.FindAll("[data-testid=project-selector]").Should().BeEmpty();
        cut.Find("[data-testid=twh-context]").TextContent.Should().Be("Kildebilde 14.12.2026").And.NotContain("Testmiljø");
    }

    [Fact]
    public void Without_other_context_the_header_says_nothing_about_project_or_environment()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var cut = Render<TestingWorkspaceHeader>(p => p
            .Add(x => x.Workspace, "Technical Testing").Add(x => x.HomeRoute, "technical-testing").Add(x => x.Stages, [])
            .Add(x => x.Title, "Teknisk testoversikt").Add(x => x.ProjectName, "M2LB").Add(x => x.Context, "Ingen testmiljø · Importert pakke M2LB"));
        cut.FindAll("[data-testid=twh-context]").Should().BeEmpty();
        Header(null).Markup.Should().NotContain("Ingen prosjekt valgt");
    }

    [Fact]
    public void An_active_environment_of_another_application_is_named_with_the_way_to_rebind_it()
    {
        // Regression (task 7): the workspaces follow the application the tester chose; an environment still bound to another application is stated.
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var explorers = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorers.SetupGet(e => e.EnvironmentBoundElsewhere).Returns(new BirkNext.Web.Services.Explorers.EnvironmentBindingElsewhere("M2LB DEV", "ScopesAcceptance"));
        Services.AddSingleton(explorers.Object);

        var notice = Header("PwSpecProbe").Find("[data-testid=twh-environment-elsewhere]");

        notice.TextContent.Should().Contain("M2LB DEV").And.Contain("ScopesAcceptance").And.Contain("not to this project");
        notice.GetAttribute("role").Should().Be("status");
        notice.QuerySelector("[data-testid=twh-environment-elsewhere-link]")!.GetAttribute("href").Should().Be("admin/system-settings?section=target-environments");
    }

    [Fact]
    public void No_notice_without_an_explorer_context()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        Header("LendoPlus").FindAll("[data-testid=twh-environment-elsewhere]").Should().BeEmpty();
    }

    [Fact]
    public void No_notice_when_the_environment_belongs_to_the_project()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var explorers = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorers.SetupGet(e => e.EnvironmentBoundElsewhere).Returns((BirkNext.Web.Services.Explorers.EnvironmentBindingElsewhere?)null);
        Services.AddSingleton(explorers.Object);
        Header("LendoPlus").FindAll("[data-testid=twh-environment-elsewhere]").Should().BeEmpty();
    }

    private static BirkNext.Web.Services.Explorers.EnvironmentVersionConflict Conflict(bool shown) =>
        new("QA", shown ? "import-v1" : "import-v2", shown ? "Vela, importert 01.11.2026 09:00 (import-v1)" : "Vela, importert 02.11.2026 09:00 (import-v2)",
            "import-v2", "Vela, importert 02.11.2026 09:00 (import-v2)", "import-v1", "Vela, importert 01.11.2026 09:00 (import-v1)", shown);

    [Fact]
    public void V4_R8_an_explicitly_chosen_version_the_environment_does_not_run_is_stated_in_Norwegian_with_both_versions_and_both_ways_out()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var explorers = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorers.SetupGet(e => e.EnvironmentVersionConflict).Returns(Conflict(shown: true));
        Services.AddSingleton(explorers.Object);

        var notice = Header("Vela").Find("[data-testid=twh-version-conflict]");

        notice.TextContent.Should().Contain("Du ser versjonen du valgte").And.Contain("(import-v1)").And.Contain("QA").And.Contain("(import-v2)")
            .And.Contain("Tester kan ikke kjøres i dette miljøet før versjonene stemmer");
        (notice.GetAttribute("data-shown-import"), notice.GetAttribute("data-environment-import")).Should().Be(("import-v1", "import-v2"));
        notice.GetAttribute("role").Should().Be("alert");
        notice.QuerySelector("[data-testid=twh-version-conflict-environment]")!.GetAttribute("href").Should().Be("admin/system-settings?section=target-environments");
        Header("Vela").FindAll("[data-testid=twh-version-unknown]").Should().BeEmpty();
    }

    [Fact]
    public void V4_R8_a_chosen_package_of_unknown_relation_is_never_overridden_silently()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var explorers = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorers.SetupGet(e => e.EnvironmentVersionConflict).Returns(Conflict(shown: false));
        Services.AddSingleton(explorers.Object);

        var notice = Header("Vela").Find("[data-testid=twh-version-unknown]");

        notice.TextContent.Should().Contain("Du valgte").And.Contain("(import-v1)").And.Contain("vet ikke om den er en ny versjon eller en tilleggskilde")
            .And.Contain("(import-v2)");
        (notice.GetAttribute("data-shown-import"), notice.GetAttribute("data-chosen-import")).Should().Be(("import-v2", "import-v1"));
    }

    [Fact]
    public void V4_R8_no_version_notice_when_the_versions_agree()
    {
        Services.AddSingleton(WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        var explorers = new Mock<BirkNext.Web.Services.Explorers.IArtifactExplorerContext>();
        explorers.SetupGet(e => e.EnvironmentVersionConflict).Returns((BirkNext.Web.Services.Explorers.EnvironmentVersionConflict?)null);
        Services.AddSingleton(explorers.Object);
        var header = Header("Vela");
        header.FindAll("[data-testid=twh-version-conflict]").Should().BeEmpty();
        header.FindAll("[data-testid=twh-version-unknown]").Should().BeEmpty();
    }
}
