using BirkNext.ApiReview;
using BirkNext.Integrations;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Integration;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-13 (tool readiness): every Verktøy page shows the same kit readiness — a ReadinessPill in the title row and a ReadinessCard above
/// Run — computed read-only on open. These checks are shared by the page tests: the pill and the card agree, and the card sits above Run.
/// </summary>
internal static class ToolReadinessAssert
{
    /// <summary>The title pill and the card show the same state; the pill's text names it and its tooltip is the card's line.</summary>
    public static void PillAndCardAgree<T>(IRenderedComponent<T> cut, string pillTestId, string cardTestId) where T : IComponent
    {
        var pill = cut.Find($"[data-testid={pillTestId}]");
        var card = cut.Find($"[data-testid={cardTestId}]");
        pill.GetAttribute("data-state").Should().Be(card.GetAttribute("data-state"), "the title pill and the readiness card never disagree");
        pill.GetAttribute("title").Should().Be(cut.Find($"[data-testid={cardTestId}-line]").TextContent, "the pill's tooltip is the readiness line");
        pill.TextContent.Should().StartWith("Readiness: ").And.Contain(cut.Find($"[data-testid={cardTestId}-state]").TextContent);
        pill.Closest("[data-ui-page-status]").Should().NotBeNull("the pill is in the page's title row");
    }

    /// <summary>The card comes before the run action in the rendered page.</summary>
    public static void CardIsAbove<T>(IRenderedComponent<T> cut, string cardTestId, string runSelector) where T : IComponent
    {
        var markup = cut.Markup;
        var card = markup.IndexOf($"data-testid=\"{cardTestId}\"", StringComparison.Ordinal);
        var run = markup.IndexOf(runSelector, StringComparison.Ordinal);
        card.Should().BeGreaterThan(0);
        run.Should().BeGreaterThan(card, "the readiness card is directly above Run");
    }

    public static string State<T>(IRenderedComponent<T> cut, string cardTestId) where T : IComponent =>
        cut.Find($"[data-testid={cardTestId}]").GetAttribute("data-state")!;
}

/// <summary>API Quality Review: the read-only assessment on open fills the card and the pill; a missing target is Not ready.</summary>
public sealed class ApiQualityReviewToolReadinessTests : BunitContext
{
    private const string Origin = "https://app.example.test";
    private readonly Mock<IApiReviewService> _review = new();
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static ObservedNetworkEndpoint Ep(string path) => new()
    {
        Provenance = RequestProvenance.ApplicationTraffic, Category = ObservedTrafficCategory.Rest, Scheme = "https", Host = "app.example.test", Port = 443, Path = path,
        Method = "GET", AuthObserved = true, LastStatus = 200, Count = 3, FirstObservedAt = DateTimeOffset.UtcNow, LastObservedAt = DateTimeOffset.UtcNow,
        Confidence = ObservedEndpointConfidence.Verified, PageOrigin = Origin, PagePath = "/",
    };

    private IRenderedComponent<ApiQualityReview> Open(FrontendAnalysisContext context, Task<LocalHttpsProxyStatus>? runtime = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(context);
        var caps = new Mock<IAuthenticatedReviewCapabilitiesService>();
        caps.Setup(c => c.ResolveAsync(It.IsAny<AuthenticatedReviewIdentity>(), It.IsAny<CancellationToken>())).ReturnsAsync(new AuthenticatedReviewCapabilities
        {
            Method = AuthenticatedTestingMethod.LocalHttpsProxy, PublicApi = true, AuthenticatedApi = true, AuthenticatedRest = true, AuthenticatedGraphQlQuery = true,
            ContextStatus = AuthenticatedApiContextStatus.Available,
        });
        var proxy = new Mock<ILocalHttpsProxyApiService>();
        proxy.Setup(p => p.GetRuntimeAsync()).Returns(runtime ?? Task.FromResult(new LocalHttpsProxyStatus
        {
            RuntimeId = "rt", ProfileId = "dev", ContextFingerprint = "FP", State = LocalHttpsProxyState.Ready, ObservedNetworkEndpoints = [Ep("/api/children")],
        }));
        Services.AddSingleton(factory.Object);
        Services.AddSingleton<IEndpointDiscoveryService>(new EndpointDiscoveryService());
        Services.AddSingleton<IApiReviewHistoryService>(new ApiReviewHistoryService());
        Services.AddSingleton(caps.Object);
        Services.AddSingleton(proxy.Object);
        Services.AddSingleton<IGraphQlSchemaArtifactApiService>(new FakeGraphQlSchemaArtifactApi());
        Services.AddSingleton(_review.Object);
        Services.AddSingleton<RuntimeReviewSessionService>();
        Services.AddSingleton(Mock.Of<IWorkspaceSessionService>());
        Services.AddSingleton(Mock.Of<IReportExportService>());
        return Render<ApiQualityReview>();
    }

    private static FrontendAnalysisContext Context()
    {
        var profile = new FrontendAnalysisProfile { Id = "dev", Name = "Dev", EnvironmentType = FrontendEnvironmentType.Development, TargetUrl = Origin + "/" };
        profile.Authentication.AuthenticatedTestingMethod = AuthenticatedTestingMethod.LocalHttpsProxy;
        return new FrontendAnalysisContext
        {
            ActiveProfile = profile, TargetUrl = Origin + "/", AuthenticationType = FrontendAuthenticationType.None,
            ReviewIdentity = new AuthenticatedReviewIdentity(AuthenticatedTestingMethod.LocalHttpsProxy, "dev", "FP"),
        };
    }

    [Fact]
    public void On_open_the_read_only_assessment_fills_the_card_above_Run_and_the_pill_agrees()
    {
        var cut = Open(Context());
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=aqr-decide]").Should().NotBeEmpty(), Wait);
        ToolReadinessAssert.State(cut, "aqr-readiness-card").Should().BeOneOf("Ready", "ReadyWithLimits");
        ToolReadinessAssert.PillAndCardAgree(cut, "aqr-readiness-pill", "aqr-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "aqr-readiness-card", "data-testid=\"aqr-run-row\"");
        cut.Find("[data-testid=aqr-readiness-card-checked]").TextContent.Should().StartWith("checked ");
        _review.Invocations.Where(i => i.Method.Name == nameof(IApiReviewService.RunAsync)).Should().BeEmpty("opening the page never runs a review against the target");
    }

    [Fact]
    public void While_the_assessment_runs_the_card_and_the_pill_say_Checking()
    {
        var pending = new TaskCompletionSource<LocalHttpsProxyStatus>();
        var cut = Open(Context(), pending.Task);
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "aqr-readiness-card").Should().Be("Checking"), Wait);
        cut.Find("[data-testid=aqr-readiness-pill]").TextContent.Should().Contain("Readiness: Checking…");
        pending.SetResult(new LocalHttpsProxyStatus { RuntimeId = "rt", ProfileId = "dev", ContextFingerprint = "FP", State = LocalHttpsProxyState.Ready, ObservedNetworkEndpoints = [Ep("/api/children")] });
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "aqr-readiness-card").Should().NotBe("Checking"), Wait);
    }

    [Fact]
    public void Without_an_active_target_the_card_is_Not_ready_and_the_pill_counts_what_is_missing()
    {
        var cut = Open(new FrontendAnalysisContext { ActiveTargetError = "No active Target Environment." });
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "aqr-readiness-card").Should().Be("NotReady"), Wait);
        cut.Find("[data-testid=aqr-readiness-pill]").TextContent.Should().Contain("Not ready · 1 missing");
        ToolReadinessAssert.PillAndCardAgree(cut, "aqr-readiness-pill", "aqr-readiness-card");
    }
}

/// <summary>Frontend Quality Review: step 3's readiness is the card above the Run bar, with the latest saved run.</summary>
public sealed class FrontendQualityReviewToolReadinessTests : BunitContext
{
    private const string Url = "https://m2lbdev.example.test/";

    /// <param name="confirmedPublic">A person saved «Sign-in required: No» (an override): the environment is really public. Otherwise the
    /// requirement is not determined, and Public only covers less than the full review.</param>
    private static FrontendAnalysisContext HttpOnly(string url = Url, bool confirmedPublic = true)
    {
        var profile = new FrontendAnalysisProfile { Id = "dev", Name = "M2LB DEV", EnvironmentType = FrontendEnvironmentType.Development, TargetUrl = url };
        profile.Authentication.RequiresAuthentication = false;
        profile.Authentication.AuthenticationType = FrontendAuthenticationType.None;
        if (confirmedPublic) profile.Authentication.ConfiguredOverrides = [EffectiveAuthentication.SignInRequiredKey];
        var t = profile.Features;
        t.EnableBrowserRuntimeEngine = false; t.EnableAccessibilityEngine = false; t.EnableLighthouseEngine = false;
        t.EnablePassiveSecurityEngine = false; t.EnableBrowserQualityEngine = false; t.EnablePerformanceQualityEngine = false;
        return new FrontendAnalysisContext
        {
            ActiveProfile = profile, TargetUrl = url, FeatureToggles = profile.Features,
            EngineRequirements = profile.EngineRequirements, ReviewEngineSelection = profile.ReviewEngineSelection,
            RequiresAuthentication = false, AuthenticationType = profile.Authentication.AuthenticationType,
        };
    }

    private readonly Mock<IFrontendQualityReviewOrchestrator> _orchestrator = new();

    private IRenderedComponent<FrontendQualityReview> Open(FrontendAnalysisContext context)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var status = new Mock<IFrontendQualityEngineStatusApiService>();
        status.Setup(s => s.GetStatusAsync(It.IsAny<ReviewAuthenticationModeDto>(), It.IsAny<ReviewEngineSelectionDto>(), It.IsAny<CancellationToken>()))
              .ReturnsAsync(new FrontendQualityEngineStatusReportDto { Engines = [] });
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(context);
        Services.AddSingleton(status.Object);
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(_orchestrator.Object);
        Services.AddSingleton<RuntimeReviewSessionService>();
        Services.AddSingleton(Mock.Of<IWorkspaceSessionService>());
        Services.AddSingleton(Mock.Of<IReportExportService>());
        Services.AddSingleton(Mock.Of<IAuthenticatedBrowserSessionService>());
        Services.AddSingleton<IEndpointDiscoveryService, EndpointDiscoveryService>();
        return Render<FrontendQualityReview>();
    }

    [Fact]
    public void A_ready_target_shows_Ready_above_the_Run_bar_and_the_pill_agrees()
    {
        var cut = Open(HttpOnly());
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "fqr-readiness-card").Should().Be("Ready"));
        ToolReadinessAssert.PillAndCardAgree(cut, "fqr-readiness-pill", "fqr-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "fqr-readiness-card", "data-testid=\"fqr-run-bar\"");
        cut.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse();
        _orchestrator.Invocations.Should().BeEmpty("opening the page never runs the review against the site");
    }

    /// <summary>2026-12-13 (user's screenshot): Public only on an environment whose sign-in requirement is not determined and no sign-in set up —
    /// the pill, the card, the «Before you run» Readiness step and the Run bar all say the run has limits; Run stays enabled.</summary>
    [Fact]
    public void Public_only_without_a_known_public_environment_is_Ready_with_limits_everywhere_on_the_page()
    {
        var cut = Open(HttpOnly(confirmedPublic: false));
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "fqr-readiness-card").Should().Be("ReadyWithLimits"));
        ToolReadinessAssert.PillAndCardAgree(cut, "fqr-readiness-pill", "fqr-readiness-card");
        cut.Find("[data-testid=fqr-readiness-pill]").TextContent.Should().Contain("Readiness: Ready with limits");
        cut.Find("[data-testid=fqr-readiness-card-line]").TextContent.Should().StartWith("Ready with limits").And.Contain("Signed-in pages are not covered");
        var limit = cut.FindAll("[data-testid=fqr-readiness-card-items] li").Single(li => li.TextContent.Contains("Signed-in pages are not covered"));
        limit.QuerySelector("[data-testid=fqr-readiness-card-fix]")!.GetAttribute("href").Should().Contain("tab=auth", "the fix is Target Environments › Authentication");
        cut.Find("[data-testid=fqr-step][data-step=readiness]").TextContent.Should().Contain("Ready with limits");
        cut.Find("[data-testid=fqr-step][data-step=target]").TextContent.Should().Contain("signed-in pages not covered").And.NotContain("no sign-in needed");
        cut.Find("[data-testid=fqr-run-summary]").TextContent.Should().Contain("Public only (partial)");
        cut.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse("limits never block the run");
    }

    [Fact]
    public void Without_a_frontend_URL_the_card_is_Not_ready_with_the_fix_and_Run_is_disabled()
    {
        var cut = Open(HttpOnly(url: ""));
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "fqr-readiness-card").Should().Be("NotReady"));
        ToolReadinessAssert.PillAndCardAgree(cut, "fqr-readiness-pill", "fqr-readiness-card");
        cut.Find("[data-testid=fqr-readiness-card-fix]").GetAttribute("href").Should().Contain("target-environments");
        cut.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeTrue();
    }
}

/// <summary>Integration Quality Review: the backend's read-only readiness is the card above Run review, with the latest run.</summary>
public sealed class IntegrationQualityReviewToolReadinessTests : BunitContext
{
    private readonly FakeIntegrationCatalogApi _api = new() { Catalog = M2lbFixture.Catalog(), Readiness = M2lbFixture.Readiness(), Result = M2lbFixture.Result() };

    public IntegrationQualityReviewToolReadinessTests()
    {
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext
        {
            ActiveProfile = new FrontendAnalysisProfile { Id = "dev", Name = "Dev", EnvironmentType = FrontendEnvironmentType.Development, TargetUrl = "https://app.example.test/" },
        });
        Services.AddSingleton<IIntegrationCatalogApiService>(_api);
        Services.AddSingleton(new IntegrationMappingEvidenceSession());
        Services.AddSingleton(context.Object);
        Services.AddSingleton(Mock.Of<IWorkspaceSessionService>());
        Services.AddSingleton<IReportExportService, ReportExportService>();
        Services.AddSingleton<RuntimeReviewSessionService>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Limited_readiness_is_Ready_with_limits_above_Run_review_and_the_pill_agrees()
    {
        var cut = Render<IntegrationQualityReview>();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "iqr-readiness-card").Should().Be("ReadyWithLimits"));
        ToolReadinessAssert.PillAndCardAgree(cut, "iqr-readiness-pill", "iqr-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "iqr-readiness-card", "data-testid=\"iqr-run\"");
        _api.RunScopes.Should().BeEmpty("opening the page never runs the review");
    }

    [Fact]
    public void Ready_readiness_is_Ready()
    {
        _api.Readiness = M2lbFixture.Readiness() with { Headline = "Ready", Reasons = [] };
        var cut = Render<IntegrationQualityReview>();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "iqr-readiness-card").Should().Be("Ready"));
        cut.Find("[data-testid=iqr-readiness-pill]").TextContent.Should().Contain("Readiness: Ready");
    }

    [Fact]
    public void A_review_that_cannot_run_is_Not_ready_with_the_reason_as_its_line()
    {
        _api.Readiness = M2lbFixture.Readiness() with { CanRun = false, Headline = "Cannot run", Reasons = ["No contract reference is configured."] };
        var cut = Render<IntegrationQualityReview>();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "iqr-readiness-card").Should().Be("NotReady"));
        cut.Find("[data-testid=iqr-readiness-card-line]").TextContent.Should().Contain("No contract reference is configured");
        ToolReadinessAssert.PillAndCardAgree(cut, "iqr-readiness-pill", "iqr-readiness-card");
    }
}
