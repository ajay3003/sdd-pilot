using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-11 (user: «Needs spinner on Analysing ---- see bottom page screenshot»): while the review runs, the run step, the Run button and the
/// progress line show a spinner with the stage and the elapsed time; the review details below are one left-aligned group, not separate bars.
/// </summary>
public sealed class FrontendQualityRunProgressTests : BunitContext
{
    private readonly TaskCompletionSource<FrontendQualityReviewOrchestrationResult> _run = new();

    private IRenderedComponent<FrontendQualityReview> Page()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var profile = new FrontendAnalysisProfile { Id = "qa", Name = "M2LB QA", EnvironmentType = FrontendEnvironmentType.Test, TargetUrl = "https://m2lbqa.example.test/" };
        var t = profile.Features;
        t.EnableBrowserRuntimeEngine = false; t.EnableAccessibilityEngine = false; t.EnableLighthouseEngine = false;
        t.EnablePassiveSecurityEngine = false; t.EnableBrowserQualityEngine = false; t.EnablePerformanceQualityEngine = false;
        var context = new FrontendAnalysisContext
        {
            ActiveProfile = profile, TargetUrl = profile.TargetUrl!, FeatureToggles = profile.Features,
            EngineRequirements = profile.EngineRequirements, ReviewEngineSelection = profile.ReviewEngineSelection,
        };
        var status = new Mock<IFrontendQualityEngineStatusApiService>();
        status.Setup(s => s.GetStatusAsync(It.IsAny<ReviewAuthenticationModeDto>(), It.IsAny<ReviewEngineSelectionDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FrontendQualityEngineStatusReportDto { Engines = [] });
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(context);
        var orchestrator = new Mock<IFrontendQualityReviewOrchestrator>();
        orchestrator.Setup(o => o.RunAsync(It.IsAny<string>(), It.IsAny<FrontendAnalysisContext>(), It.IsAny<FrontendQualityEngineExecutionSnapshot?>(), It.IsAny<CancellationToken>()))
            .Returns(_run.Task);
        Services.AddSingleton(status.Object);
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(orchestrator.Object);
        Services.AddSingleton<RuntimeReviewSessionService>();
        Services.AddSingleton(Mock.Of<IWorkspaceSessionService>());
        Services.AddSingleton(Mock.Of<IReportExportService>());
        Services.AddSingleton(Mock.Of<IAuthenticatedBrowserSessionService>());
        Services.AddSingleton<IEndpointDiscoveryService, EndpointDiscoveryService>();
        var page = Render<FrontendQualityReview>();
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse());
        return page;
    }

    [Fact]
    public void A_running_review_shows_a_spinner_on_the_run_step_the_button_and_the_progress_line()
    {
        var page = Page();
        page.FindAll("[data-testid=fqr-step-running]").Should().BeEmpty("nothing runs yet");

        page.Find("[data-testid=fqr-run]").Click();

        page.WaitForAssertion(() =>
        {
            var run = page.Find("[data-testid=fqr-run]");
            run.GetAttribute("aria-busy").Should().Be("true");
            run.QuerySelector(".ui-spinner").Should().NotBeNull("the kit Button shows its spinner while busy");
            // 2026-12-13: the progress sits in the Run bar, next to the button (Run is no longer a step of the setup list).
            page.Find("[data-testid=fqr-run-bar] [data-testid=fqr-step-running]").ClassList.Should().Contain("ui-spinner-wrap");
            page.Find("[data-testid=fqr-run-bar] [data-testid=fqr-run-progress]").TextContent.Should().MatchRegex(@"\d+ s");
        });
        _run.TrySetCanceled();
    }

    [Fact]
    public void Before_a_run_the_header_holds_Run_review_and_Export_and_the_setup_says_Before_you_run()
    {
        var page = Page();
        page.Find("[data-testid=fqr-info]").Should().NotBeNull();
        page.Find("[data-testid=fqr-header-run]").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=fqr-export-unavailable]").GetAttribute("title").Should().Contain("once a review has completed");
        page.Find("#fqr-before-heading").TextContent.Should().Contain("Before you run");
        page.Find("[data-testid=fqr-decide]").GetAttribute("aria-labelledby").Should().Be("fqr-before-heading");
    }

    [Fact]
    public void The_review_details_are_one_group_with_the_bottom_disclosures_inside()
    {
        var page = Page();
        var group = page.Find("[data-testid=fqr-details] [data-testid=fqr-detail-group]");
        foreach (var id in new[] { "fqr-not-assessed-disclosure", "fqr-delivery-gates", "fqr-technical-disclosure" })
            group.QuerySelector($"[data-testid={id}]").Should().NotBeNull($"{id} belongs to the one details group");
        group.QuerySelector("[data-testid=fqr-technical-disclosure-toggle]")!.ClassList.Should().Contain("disclosure-toggle");
    }
}
