using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07 (user: «Planlegg og klargjør page flimmer»; «Fix Avanserte verktøy in Technical Testing too»): a workspace change for the same project
/// (documents loaded in the background, the review context rebuilt) never reloads the page; another project does. Technical Testing's
/// «Avanserte verktøy» opens the advanced tools under its own address and header.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    [Fact]
    public void A_workspace_change_for_the_same_project_does_not_reload_the_page()
    {
        Setup();
        var snapshot = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library");
        var projection = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(snapshot);
        projection.Setup(p => p.GetAsync()).ReturnsAsync(() => snapshot);
        Services.AddSingleton(projection.Object);
        var cut = Open();
        cut.WaitForAssertion(() => _api.Verify(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once()));

        snapshot = snapshot with { Version = snapshot.Version + 1 };
        projection.Raise(p => p.Changed += null);
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        _api.Verify(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once(), "the same project: nothing is read again, nothing blanks");

        snapshot = BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "other", "Other");
        projection.Raise(p => p.Changed += null);
        cut.WaitForAssertion(() => _api.Verify(x => x.ProjectAsync("other", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once()), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Avanserte_verktoy_in_Technical_Testing_stays_in_Technical_Testing()
    {
        var plan = Plan(Case("c1", "Tilgang")) with { Kind = ScenarioTestKind.Technical };
        Setup(plan);
        var summary = new TestPlanDraftSummary(PlanId, "project:library", plan.PlanName, null, plan.Revision, 1, 0, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Kind = ScenarioTestKind.Technical };
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [summary] }, (string?)null));
        var cut = Open($"technical-testing/plan?draft={PlanId}");
        cut.Find("[data-testid=mtp-advanced]").GetAttribute("href").Should().Be($"technical-testing/advanced?draft={PlanId}&advanced=1");
        ManualTestingPresentation.AdvancedRoute(false, PlanId).Should().Be($"test-plan-suggestions?draft={PlanId}&advanced=1");
        var page = File.ReadAllText(Path.Combine(Repo(), "frontend", "BirkNext.Web", "Pages", "TestPlanSuggestions.razor"));
        page.Should().Contain("@page \"/technical-testing/advanced\"").And.Contain("Technical ? TechnicalTestingPresentation.Stages");
    }

    [Fact]
    public void Plan_and_prepare_links_to_the_guide_on_spec_and_application_disagreeing()
    {
        var page = File.ReadAllText(Path.Combine(Repo(), "frontend", "BirkNext.Web", "Pages", "ManualTestingPlan.razor"));
        page.Should().Contain("data-testid=\"mtp-spec-vs-ui-guide\"").And.Contain("UserGuideContent.Href(\"spec-vs-ui\")");
        UserGuideContent.Topics.SelectMany(t => t.Anchors).Should().Contain("spec-vs-ui", "the link lands on a registered section");
    }

    private static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "frontend", "BirkNext.Web"))) return dir.FullName;
        throw new DirectoryNotFoundException();
    }
}
