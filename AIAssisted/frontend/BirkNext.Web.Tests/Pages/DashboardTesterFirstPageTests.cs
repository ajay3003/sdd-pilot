using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// The Dashboard right after a project import: project, what was found, what needs attention, the
/// selected test environment, and an honest statement that nothing has been reviewed — in that order, with no bare dash as a state.
/// </summary>
public class DashboardTesterFirstPageTests : BunitContext
{
    private IRenderedComponent<Dashboard> Render(CurrentWorkspaceSnapshot workspace, WorkflowReadiness readiness)
    {
        var service = new Mock<IWorkflowReadinessService>();
        service.Setup(s => s.GetReadinessAsync()).ReturnsAsync(readiness);
        Services.AddSingleton(service.Object);
        Services.AddSingleton(WorkspaceSnapshots.Projection(workspace).Object);
        Services.AddSingleton(new Mock<IReportExportService>().Object);
        Services.AddSingleton(new Mock<IWorkspaceSessionService>().Object);
        Services.AddSingleton(new Mock<IDashboardSnapshotService>().Object);
        Services.AddSingleton(new RuntimeReviewSessionService());
        Services.AddSingleton(new QualityReviewSessionService());
        return Render<Dashboard>();
    }

    private static WorkflowReadiness Imported(CurrentWorkspaceSnapshot workspace, FrontendAnalysisProfile? environment)
    {
        var gate = ReviewDecisionSemanticsTests.Gate("SpecificationExplorer", "Specification Explorer", "Specification", WorkflowStepStatus.Available);
        gate.IsCurrent = true;
        return ReviewDecisionSemanticsTests.Readiness(workspace, [gate]) with
        {
            Inputs = ProjectInputPresentation.Build(workspace, environment, null),
        };
    }

    [Fact]
    public void AfterImport_TheTesterSeesProjectFoundAttentionNextStepAndEnvironment()
    {
        var workspace = WorkspaceSnapshots.Loaded("M2LB", "import:abc", "M2LB", [.. CurrentWorkspaceSnapshot.WorkflowRoles]);
        var cut = Render(workspace, Imported(workspace, new FrontendAnalysisProfile { Name = "Development", TargetUrl = "https://dev.birk.example.no" }));

        cut.WaitForAssertion(() => cut.Find("[data-testid=db-quality-summary]"));
        cut.Find("[data-testid=db-import-success]").TextContent.Should().Contain("Project imported").And.Contain("Nothing has been reviewed or tested yet").And.Contain("importing is not a quality result");
        cut.Find("[data-testid=db-workspace-name]").TextContent.Trim().Should().Be("M2LB");
        cut.FindAll("[data-testid=db-test-environment]").Should().BeEmpty("the header ContextBar shows the Target Environment (DashboardPage, 2026-12-15)");

        // No global "Next recommended action" (2026-11-22): "Your next steps" is the per-view next-step block.
        cut.FindAll("[data-testid=db-next-step]").Should().BeEmpty();
        cut.FindAll("[data-testid=db-found-fact]").Should().NotBeEmpty();
        cut.FindAll("[data-testid=db-attention-item][data-key=dqr-not-run]").Should().BeEmpty("not run is not a problem");
        cut.FindAll("[data-testid=db-next-review][data-key=dqr-not-run]").Should().ContainSingle();

        // Summary first, then found/attention, readiness and activity; the next recommended action closes the overview, before the
        // collapsed detailed analysis (SDD Quality & Readiness layout).
        var markup = cut.Markup;
        markup.IndexOf("db-quality-summary", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("db-found", StringComparison.Ordinal));
        markup.IndexOf("db-workspace-panel", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("db-quality-summary", StringComparison.Ordinal));
        markup.IndexOf("db-quality-summary", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("db-detailed-analysis", StringComparison.Ordinal));
        cut.FindAll("[data-testid=db-kpi]").Select(k => k.GetAttribute("data-key")).Should().Equal("evidence", "specification", "traceability", "readiness", "execution", "attention");
        cut.Find("[data-testid=db-kpi][data-key=specification] [data-testid=db-kpi-value]").TextContent.Should().Be("Not assessed", "nothing was reviewed after the import");
        cut.Find("[data-testid=db-kpi][data-key=execution] [data-testid=db-kpi-value]").TextContent.Should().Be("Not read", "this host has no execution evidence client: not read, never zero");
        markup.Should().NotContain("Quality status for assessed areas", "no composite score in the header");
        cut.Find("[data-testid=db-detailed-analysis]").HasAttribute("open").Should().BeFalse("the detailed analysis is collapsed by default");
        markup.IndexOf("db-attention", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("db-health", StringComparison.Ordinal));

        cut.Find("[data-testid=db-readiness-row][data-key=runtime]").TextContent.Should().Contain("Not assessed");
        cut.Find("[data-testid=db-risks-message]").TextContent.Should().Contain("No review findings are available yet");
        cut.Markup.Should().NotContain("No risks detected");
        cut.FindAll("[data-testid=db-health-status]").Should().OnlyContain(s => s.TextContent.Trim().Length > 2, "never a bare dash");
        cut.FindAll("h2").Select(h => h.TextContent.Trim()).Should().Contain(["Quality summary", "Recent activity", "Evidence inventory", "Review availability", "Assessment status", "Project Artifacts"]);
        cut.Find("[data-testid=db-attention] h2").TextContent.Trim().Should().StartWith("Needs attention", "the template's heading carries the item count badge");
    }

    [Fact]
    public void WithNothingImported_ImportProjectIsOfferedOnce_AndThereIsNoRecommendedAction()
    {
        var workspace = new CurrentWorkspaceSnapshot(CurrentWorkspaceState.NoWorkspace, null, "", null, null, false, [], "", null, 1);
        var cut = Render(workspace, ReviewDecisionSemanticsTests.Readiness(workspace, []));

        cut.WaitForAssertion(() => cut.Find("[data-testid=db-workspace-empty]"));
        cut.Find("[data-testid=db-workspace-empty] a[href=user-guide]");
        cut.FindAll("a[href=project-import]").Select(a => a.OuterHtml)
            .Should().ContainSingle("one visible Import Project prompt, not a banner, a selector link, a next-steps link and a card");
        cut.FindAll("[data-testid=onboarding-card]").Should().BeEmpty();
        cut.FindAll("[data-testid=db-next-step]").Should().BeEmpty("a recommendation before anything is imported is wrong for every kind of user");
    }

    [Fact]
    public void WithoutEnvironment_TheTesterSeesNotSelected()
    {
        var workspace = WorkspaceSnapshots.AllRoles();
        var cut = Render(workspace, Imported(workspace, null));

        cut.WaitForAssertion(() => cut.Find("[data-testid=db-workspace-name]"));
        cut.FindAll("[data-testid=db-test-environment]").Should().BeEmpty("the header ContextBar says «Not configured», not the dashboard");
        cut.FindAll("[data-testid=db-import-success]").Should().BeEmpty("only an imported project is confirmed as imported");
        cut.FindAll("[data-testid=db-attention-item][data-key=target-missing]").Should().BeEmpty("an absent Target Environment is not a problem");
    }
}
