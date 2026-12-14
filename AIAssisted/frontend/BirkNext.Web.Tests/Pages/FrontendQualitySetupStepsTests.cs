using AngleSharp.Dom;
using BirkNext.BrowserCompanion;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-13 (user: «Should all UI part below "Run Frontend Quality Review" be above the button? Audit and fix to make it user friendly»):
/// everything that sets up or explains a run is ABOVE Run, as four guided steps — Target and sign-in, What to check, Readiness, Pages — then
/// the Run bar; only history and results come after it. A step that is fine folds to its one-line answer with Change; one that needs the
/// tester is open; Done folds it again. Nothing was lost: every control is still on the page.
/// </summary>
public sealed class FrontendQualitySetupStepsTests : BunitContext
{
    private const string Url = "https://m2lbdev.example.test/";

    private static FrontendAnalysisContext Context(Action<FrontendAnalysisFeatureToggles>? toggles = null, string? url = Url)
    {
        var profile = new FrontendAnalysisProfile { Id = "dev", Name = "M2LB DEV", EnvironmentType = FrontendEnvironmentType.Development, TargetUrl = url };
        profile.Authentication.RequiresAuthentication = false;
        profile.Authentication.AuthenticationType = FrontendAuthenticationType.None;
        toggles?.Invoke(profile.Features);
        return new FrontendAnalysisContext
        {
            ActiveProfile = profile, TargetUrl = url ?? "", FeatureToggles = profile.Features,
            EngineRequirements = profile.EngineRequirements, ReviewEngineSelection = profile.ReviewEngineSelection,
            RequiresAuthentication = false, AuthenticationType = profile.Authentication.AuthenticationType,
        };
    }

    /// <summary>Only the two HTTP engines enabled: no backend status probe, so Run is enabled immediately.</summary>
    private static FrontendAnalysisContext HttpOnly(string? url = Url) =>
        Context(t =>
        {
            t.EnableBrowserRuntimeEngine = false; t.EnableAccessibilityEngine = false; t.EnableLighthouseEngine = false;
            t.EnablePassiveSecurityEngine = false; t.EnableBrowserQualityEngine = false; t.EnablePerformanceQualityEngine = false;
        }, url);

    private static FrontendQualityEngineStatusDto Engine(FrontendQualityEngineIdDto id) => new()
    {
        EngineId = id, DisplayName = id.ToString(), Layer1Allowed = true, Layer2Enabled = true, AuthModeSupported = true, Available = true,
        Layer3Readiness = new FrontendQualityEngineReadinessDto { EngineId = id, IsAvailable = true },
    };

    private void Register(FrontendAnalysisContext context, IReadOnlyList<FrontendQualityEngineStatusDto>? engines = null, IEndpointDiscoveryService? discovery = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var status = new Mock<IFrontendQualityEngineStatusApiService>();
        status.Setup(s => s.GetStatusAsync(It.IsAny<ReviewAuthenticationModeDto>(), It.IsAny<ReviewEngineSelectionDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FrontendQualityEngineStatusReportDto { Engines = (engines ?? []).ToList() });
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(context);
        Services.AddSingleton(status.Object);
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(Mock.Of<IFrontendQualityReviewOrchestrator>());
        Services.AddSingleton<RuntimeReviewSessionService>();
        Services.AddSingleton(Mock.Of<IWorkspaceSessionService>());
        Services.AddSingleton(Mock.Of<IReportExportService>());
        Services.AddSingleton(Mock.Of<IAuthenticatedBrowserSessionService>());
        if (discovery is null) Services.AddSingleton<IEndpointDiscoveryService, EndpointDiscoveryService>();
        else Services.AddSingleton(discovery);
    }

    private IRenderedComponent<FrontendQualityReview> Page(FrontendAnalysisContext? context = null, IReadOnlyList<FrontendQualityEngineStatusDto>? engines = null)
    {
        Register(context ?? HttpOnly(), engines);
        return Render<FrontendQualityReview>();
    }

    /// <summary>The Browser Quality engine on (it reads captured pages), so the Pages step has its page choice.</summary>
    private async Task<IRenderedComponent<FrontendQualityReview>> BrowserPageAsync()
    {
        var context = Context(t =>
        {
            t.EnableBrowserRuntimeEngine = false; t.EnableAccessibilityEngine = false; t.EnableLighthouseEngine = false;
            t.EnablePassiveSecurityEngine = false; t.EnableBrowserQualityEngine = true; t.EnablePerformanceQualityEngine = false;
        });
        var discovery = new EndpointDiscoveryService();
        Register(context, discovery: discovery);
        var api = new Mock<IBrowserCompanionApiService>();
        api.Setup(a => a.StatusAsync("dev", It.IsAny<CancellationToken>())).ReturnsAsync(new BrowserCompanionStatus { ProfileId = "dev", State = BrowserCompanionState.NotPaired });
        var runtime = new BrowserCompanionRuntime(api.Object, discovery, JSInterop.JSRuntime);
        Services.AddSingleton(runtime);
        _runtimes.Add(runtime);
        await runtime.FollowAsync(context.ActiveProfile);
        var page = Render<FrontendQualityReview>();
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-companion-toggle]"));
        return page;
    }

    private readonly List<BrowserCompanionRuntime> _runtimes = [];

    /// <summary>Document position of the first element with this test id (one snapshot, so positions compare).</summary>
    private static int Position(IReadOnlyList<IElement> all, string testId)
    {
        var index = all.ToList().FindIndex(e => e.GetAttribute("data-testid") == testId);
        index.Should().BeGreaterThanOrEqualTo(0, $"{testId} is on the page");
        return index;
    }
    private static IElement Step(IRenderedComponent<FrontendQualityReview> page, string id) => page.Find($"[data-testid=fqr-steps] [data-testid=fqr-step][data-step={id}]");
    private static IElement Body(IRenderedComponent<FrontendQualityReview> page, string id) => page.Find($"[data-testid=fqr-step-body][data-step={id}]");

    [Fact]
    public void The_steps_are_target_checks_readiness_pages_and_every_setup_section_comes_before_Run()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse());

        page.FindAll("[data-testid=fqr-steps] [data-testid=fqr-step]").Select(s => s.GetAttribute("data-step")).Should().Equal("target", "checks", "readiness", "pages");
        var all = page.FindAll("[data-testid]");
        var run = Position(all, "fqr-run");
        foreach (var id in new[] { "fqr-target-summary", "rta", "fqr-change-scope", "fqr-dimensions", "fqr-profile", "fqr-capabilities", "fqr-checks-disclosure",
                     "fqr-readiness", "fqr-coverage", "fqr-not-assessed-disclosure", "fqr-delivery-gates", "fqr-technical-disclosure" })
            Position(all, id).Should().BeLessThan(run, $"{id} sets up or explains the run, so it is above Run");
        // Each setup section is inside its own step.
        Body(page, "target").QuerySelector("[data-testid=fqr-target-summary]").Should().NotBeNull();
        Body(page, "checks").QuerySelector("[data-testid=fqr-capabilities]").Should().NotBeNull();
        Body(page, "checks").QuerySelector("[data-testid=fqr-profile]").Should().NotBeNull();
        Body(page, "readiness").QuerySelector("[data-testid=fqr-readiness]").Should().NotBeNull();
        Body(page, "readiness").QuerySelector("[data-testid=fqr-details]").Should().NotBeNull();
    }

    [Fact]
    public async Task Pages_and_their_evidence_are_a_step_before_Run()
    {
        var page = await BrowserPageAsync();

        Body(page, "pages").QuerySelector("[data-testid=fqr-evidence-summary]").Should().NotBeNull();
        Body(page, "pages").QuerySelector("[data-testid=fqr-companion]").Should().NotBeNull();
        var all = page.FindAll("[data-testid]");
        Position(all, "fqr-evidence-summary").Should().BeLessThan(Position(all, "fqr-run"));
        Position(all, "fqr-companion").Should().BeLessThan(Position(all, "fqr-run"));
    }

    [Fact]
    public void Steps_that_are_fine_fold_to_a_summary_with_Change_and_Done_folds_them_again()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse());

        var target = Step(page, "target");
        target.GetAttribute("data-state").Should().Be("Done");
        target.TextContent.Should().Contain(Url).And.Contain("Public only");
        Body(page, "target").HasAttribute("hidden").Should().BeTrue("a step that is fine shows its one-line answer");
        Step(page, "checks").TextContent.Should().Contain("review areas").And.Contain("engines in this run");

        var change = target.QuerySelector("[data-testid=fqr-step-change]")!;
        change.TextContent.Trim().Should().Be("Change");
        change.GetAttribute("aria-expanded").Should().Be("false");
        change.GetAttribute("aria-controls").Should().Be(Body(page, "target").Id);
        change.GetAttribute("title").Should().NotBeNullOrWhiteSpace("a non-obvious control has a tooltip");
        change.Click();

        Body(page, "target").HasAttribute("hidden").Should().BeFalse();
        var done = Step(page, "target").QuerySelector("[data-testid=fqr-step-done]")!;
        done.GetAttribute("aria-expanded").Should().Be("true");
        done.Click();
        Body(page, "target").HasAttribute("hidden").Should().BeTrue();
        Step(page, "target").QuerySelector("[data-testid=fqr-step-change]").Should().NotBeNull();
    }

    [Fact]
    public void A_step_that_needs_the_tester_is_open_and_Run_says_why_it_is_disabled()
    {
        var page = Page(HttpOnly(url: ""));
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-run-bar] [data-testid=fqr-run-disabled-reason]"));

        var target = Step(page, "target");
        target.GetAttribute("data-state").Should().Be("Current");
        target.TextContent.Should().Contain("No Frontend URL");
        Body(page, "target").HasAttribute("hidden").Should().BeFalse("a step that needs the tester is open");
        Step(page, "readiness").GetAttribute("data-state").Should().Be("Blocked");
        Body(page, "readiness").HasAttribute("hidden").Should().BeFalse();

        var run = page.Find("[data-testid=fqr-run-bar] [data-testid=fqr-run]");
        run.HasAttribute("disabled").Should().BeTrue();
        run.GetAttribute("title").Should().Contain("no Frontend URL");
        page.Find("[data-testid=fqr-run-bar] [data-testid=fqr-run-disabled-reason]").TextContent.Should().Contain("no Frontend URL");
    }

    [Fact]
    public void The_Run_bar_says_in_one_line_what_Run_will_do()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse());

        var summary = page.Find("[data-testid=fqr-run-bar] [data-testid=fqr-run-summary]").TextContent;
        // 2026-12-13 (readiness engine): the fixture's environment has no observed or overridden sign-in requirement, so «Public only» may miss
        // signed-in pages: a limit, and the Run bar says «(partial)» exactly as the readiness card says «Ready with limits».
        summary.Should().MatchRegex(@"^Reviews the Frontend URL · \d+ checks? · 2 engines · Public only \(partial\)$");
        page.Find("[data-testid=fqr-run]").GetAttribute("title").Should().Be(FrontendQualityWorkflow.RunNote);
        page.Find("[data-testid=fqr-run-bar]").GetAttribute("role").Should().Be("region");
    }

    [Fact]
    public void No_control_was_lost_engines_include_standard_change_scope_and_sign_in()
    {
        var page = Page(Context(), [Engine(FrontendQualityEngineIdDto.Accessibility), Engine(FrontendQualityEngineIdDto.Lighthouse), Engine(FrontendQualityEngineIdDto.PassiveSecurity)]);
        page.WaitForAssertion(() => page.FindAll("[data-testid=fqr-capability-include]").Should().NotBeEmpty());

        var checks = Body(page, "checks");
        checks.QuerySelectorAll("[data-testid=fqr-capability-include]").Should().NotBeEmpty("the per-run include toggles are in What to check");
        checks.QuerySelector("[data-testid=fqr-profile-change]").Should().NotBeNull("the standard can be changed");
        checks.QuerySelector("[data-testid=fqr-edit-engines]").Should().NotBeNull();
        // The engine legend and the availability explanation are under Advanced, collapsed.
        var advanced = checks.QuerySelector("[data-testid=fqr-engines-advanced]")!;
        advanced.QuerySelector("[data-testid=fqr-engines-advanced-toggle]")!.GetAttribute("aria-expanded").Should().Be("false");
        advanced.QuerySelector("[data-testid=fqr-engine-state-definitions]").Should().NotBeNull();
        advanced.QuerySelector("[data-testid=fqr-availability-help]").Should().NotBeNull();

        var target = Body(page, "target");
        target.QuerySelector("[data-testid=fqr-change-scope]").Should().NotBeNull();
        target.QuerySelector("[data-testid=fqr-change-target]").Should().NotBeNull();
        target.QuerySelector("[data-testid=fqr-signin] [data-testid=rta]").Should().NotBeNull();

        // Excluding an engine still works from the step.
        var include = "[data-engine-id=Accessibility] [data-testid=fqr-capability-include]";
        page.Find(include).Change(false);
        page.Find("[data-testid=fqr-capability][data-engine-id=Accessibility]").GetAttribute("data-state").Should().Be("NotSelected");
    }

    [Fact]
    public async Task Without_captured_pages_the_Pages_step_says_so_in_plain_words()
    {
        var page = await BrowserPageAsync();
        page.WaitForAssertion(() => Step(page, "pages").GetAttribute("data-state").Should().Be("Done"));

        // The page choice itself (all / current page only) is covered with captured pages in FrontendQualityCurrentPageTests; it renders inside
        // fqr-evidence-summary, which is in this step.
        Body(page, "pages").QuerySelector("[data-testid=fqr-browser-evidence-none]").Should().NotBeNull();
        Step(page, "pages").TextContent.Should().Contain("Frontend URL only").And.Contain("Capture pages in Browser Discovery");
        page.Find("[data-testid=fqr-run-summary]").TextContent.Should().StartWith("Reviews the Frontend URL");
    }

    [Fact]
    public void History_comes_after_Run_and_results_replace_the_setup()
    {
        var page = Page();
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-run]").HasAttribute("disabled").Should().BeFalse());

        // Nothing in the setup is a result; the result views appear only after a run.
        page.FindAll("[data-testid=fqr-result-tabs]").Should().BeEmpty();
        page.Find("[data-testid=fqr-run-bar]").NextElementSibling.Should().BeNull("only history follows the Run bar, and there is none yet");
        page.Find("[data-testid=fqr-landing]").LastElementChild!.GetAttribute("data-testid").Should().Be("fqr-decide");
    }

    [Fact]
    public void Authentication_selector_compact_mode_keeps_the_explanation_as_a_tooltip()
    {
        var page = Page();
        page.WaitForAssertion(() => page.FindAll("[data-testid=fqr-signin] [data-testid=rta-option]").Should().NotBeEmpty());

        // 2026-12-14: the modes are the kit's SignInModeChoice; compact is a property of the whole choice (is-compact), the detail keeps its hook.
        page.Find("[data-testid=fqr-signin] .ui-signin-choice").ClassList.Should().Contain("is-compact");
        foreach (var option in page.FindAll("[data-testid=fqr-signin] [data-testid=rta-option]"))
        {
            var detail = option.QuerySelector("[data-testid=rta-option-detail]")!;
            detail.ClassList.Should().Contain("visually-hidden", "the long explanation is not printed on the page");
            option.GetAttribute("title").Should().Be(detail.TextContent, "it is the option's tooltip instead");
        }
    }
}
