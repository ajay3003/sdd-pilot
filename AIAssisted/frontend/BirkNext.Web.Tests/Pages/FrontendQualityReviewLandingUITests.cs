using AngleSharp.Dom;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Redesigned Frontend Quality Review landing view: a tester sees target, readiness, the six quality dimensions, coverage and
/// review capabilities first; every technical detail is behind a collapsed, accessible disclosure; unavailable optional
/// capabilities and deployment-policy limitations are never presented as application failures; results appear only after a run.
/// </summary>
public sealed class FrontendQualityReviewLandingUITests : BunitContext
{
    private const string Url = "https://m2lbdev.example.test/";

    private static FrontendAnalysisContext Context(
        Action<FrontendAnalysisFeatureToggles>? toggles = null,
        bool requiresAuth = false,
        AuthenticatedTestingMethod method = AuthenticatedTestingMethod.ManagedEdgeCdp,
        string? url = Url)
    {
        var profile = new FrontendAnalysisProfile { Id = "dev", Name = "M2LB DEV", EnvironmentType = FrontendEnvironmentType.Development, TargetUrl = url };
        profile.Authentication.RequiresAuthentication = requiresAuth;
        profile.Authentication.AuthenticationType = requiresAuth ? FrontendAuthenticationType.MicrosoftEntraId : FrontendAuthenticationType.None;
        profile.Authentication.AuthenticatedTestingMethod = method;
        // These scenarios model a saved profile with Passive Web Security (ZAP) selected; new profiles start with it off.
        profile.Features.EnablePassiveSecurityEngine = true;
        toggles?.Invoke(profile.Features);
        return new FrontendAnalysisContext
        {
            ActiveProfile = profile, TargetUrl = url ?? "", FeatureToggles = profile.Features,
            EngineRequirements = profile.EngineRequirements, ReviewEngineSelection = profile.ReviewEngineSelection,
            RequiresAuthentication = requiresAuth, AuthenticationType = profile.Authentication.AuthenticationType,
        };
    }

    /// <summary>A scope the person chose for this Target Environment (saved on the profile), as opposed to the recommended default.</summary>
    private static FrontendAnalysisContext Explicit(FrontendAnalysisContext context, FrontendReviewAccessScope scope)
    {
        context.ActiveProfile.FrontendReviewScope = scope;
        return context;
    }

    /// <summary>Only the two HTTP engines enabled: no backend status probe, Run enabled immediately.</summary>
    private static FrontendAnalysisContext HttpOnlyContext(bool requiresAuth = false, AuthenticatedTestingMethod method = AuthenticatedTestingMethod.ManagedEdgeCdp, string? url = Url) =>
        Context(t =>
        {
            t.EnableBrowserRuntimeEngine = false; t.EnableAccessibilityEngine = false; t.EnableLighthouseEngine = false;
            t.EnablePassiveSecurityEngine = false; t.EnableBrowserQualityEngine = false; t.EnablePerformanceQualityEngine = false;
        }, requiresAuth, method, url);

    private static FrontendQualityEngineStatusDto Engine(FrontendQualityEngineIdDto id, bool layer1 = true, bool layer2 = true, bool? ready = true, string? reason = null, bool authSupported = true) => new()
    {
        EngineId = id, DisplayName = id.ToString(), Layer1Allowed = layer1, Layer2Enabled = layer2, AuthModeSupported = authSupported,
        Available = layer1 && layer2 && ready != false,
        Layer3Readiness = ready is null ? null : new FrontendQualityEngineReadinessDto { EngineId = id, IsAvailable = ready.Value, StatusReason = reason },
    };

    private Mock<IFrontendQualityReviewOrchestrator> Register(
        FrontendAnalysisContext context,
        IReadOnlyList<FrontendQualityEngineStatusDto>? engines = null,
        FrontendQualityTargetAccessContext? access = null,
        Mock<IReportExportService>? export = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var status = new Mock<IFrontendQualityEngineStatusApiService>();
        status.Setup(s => s.GetStatusAsync(It.IsAny<ReviewAuthenticationModeDto>(), It.IsAny<ReviewEngineSelectionDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FrontendQualityEngineStatusReportDto { Engines = (engines ?? []).ToList() });
        var factory = new Mock<IFrontendAnalysisContextFactory>();
        factory.Setup(f => f.GetActiveContextAsync()).ReturnsAsync(context);
        var orchestrator = new Mock<IFrontendQualityReviewOrchestrator>();
        orchestrator.Setup(o => o.RunAsync(It.IsAny<string>(), It.IsAny<FrontendAnalysisContext>(), It.IsAny<FrontendQualityEngineExecutionSnapshot?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string url, FrontendAnalysisContext _, FrontendQualityEngineExecutionSnapshot? _, CancellationToken _) =>
                new FrontendQualityReviewOrchestrationResult(QualityReport: new FrontendQualityReviewReport { TargetUrl = url, GeneratedAt = DateTime.UtcNow, Completeness = AssessmentCompleteness.Full }));
        if (access is not null)
        {
            var resolver = new Mock<IFrontendQualityTargetAccessResolver>();
            resolver.Setup(r => r.ResolveAsync(It.IsAny<FrontendAnalysisContext>(), It.IsAny<CancellationToken>())).ReturnsAsync(access);
            Services.AddSingleton(resolver.Object);
        }
        Services.AddSingleton(status.Object);
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(orchestrator.Object);
        Services.AddSingleton<RuntimeReviewSessionService>();
        Services.AddSingleton(Mock.Of<IWorkspaceSessionService>());
        Services.AddSingleton((export ?? new Mock<IReportExportService>()).Object);
        Services.AddSingleton(Mock.Of<IAuthenticatedBrowserSessionService>());
        return orchestrator;
    }

    private static IElement RunButton(IRenderedComponent<FrontendQualityReview> page) => page.Find("[data-testid=fqr-run]");

    private static IElement Capability(IRenderedComponent<FrontendQualityReview> page, FrontendQualityEngineId id) =>
        page.Find($"[data-testid=fqr-capability][data-engine-id='{id}']");

    [Fact]
    public void The_default_view_uses_the_shared_review_template_and_a_short_purpose()
    {
        Register(HttpOnlyContext());
        var page = Render<FrontendQualityReview>();
        page.WaitForAssertion(() => page.FindAll("[data-ui-review-page]").Should().ContainSingle());
        ReadinessPage.Words(page.Find("[data-testid=fqr-lead]").TextContent).Should().BeLessThanOrEqualTo(15);
        page.FindAll("[data-ui-readiness-pill]").Should().ContainSingle();
        page.FindAll("[data-testid=fqr-readiness-card]").Should().ContainSingle();
        RunButton(page).HasAttribute("disabled").Should().BeFalse("a finding does not prevent the tester from checking the fix");
        RunButton(page).HasAttribute("data-disabled-reason").Should().BeFalse();
    }

    // 1. Ready target renders a concise "Ready to review" state.
    [Fact]
    public void ReadyTarget_RendersConciseReadyToReview()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        var readiness = page.Find("[data-testid=fqr-readiness]");
        readiness.GetAttribute("data-readiness").Should().Be("Ready");
        readiness.GetAttribute("role").Should().Be("status");
        page.Find("[data-testid=fqr-readiness-title]").TextContent.Should().Be("Ready to review");
        page.Find("[data-testid=fqr-readiness-message]").TextContent.Should().Contain("valid");
        page.Find("[data-testid=fqr-target-environment]").TextContent.Should().Contain("M2LB DEV").And.Contain("Dev");
        page.Find("[data-testid=fqr-target-url]").TextContent.Should().Be(Url);
        // The review's scope, never "Authentication: Not required" — that read as a fact about the application.
        page.Find("[data-testid=fqr-target-scope]").TextContent.Should().Be("Public only");
        page.Find("[data-testid=fqr-target-authenticated-access]").TextContent.Should().Be("Not included in this review");
        page.FindAll("[data-testid=fqr-target-authentication]").Should().BeEmpty();
        page.Find("[data-testid=fqr-target-status]").TextContent.Should().Be("Ready");
        // Whole-review readiness is stated once, by the readiness panel — the Target card no longer repeats it.
        page.FindAll("[data-testid=fqr-target-review-status]").Should().BeEmpty();
        page.FindAll("[data-testid=fqr-readiness]").Should().ContainSingle();
        RunButton(page).HasAttribute("disabled").Should().BeFalse();
        RunButton(page).TextContent.Trim().Should().Be("Run review");
        page.FindAll("[data-testid=fqr-run-disabled-reason]").Should().BeEmpty();
        page.Find("h1").TextContent.Should().Be("Frontend Quality Review");
        page.Find(".ui-readiness-page-lead").TextContent.Should().StartWith("Review frontend evidence");
        // Old dense presentation is gone from the first screen.
        page.Markup.Should().NotContain("Audit Target").And.NotContain("Checks Include").And.NotContain("OWASP");
    }

    // 2. Blocking configuration renders the blocking reason (and Run is disabled with a human-readable reason).
    [Fact]
    public void MissingTargetUrl_RendersBlockingReason_AndDisabledRunReason()
    {
        Register(HttpOnlyContext(url: ""));

        var page = Render<FrontendQualityReview>();

        var readiness = page.Find("[data-testid=fqr-readiness]");
        readiness.GetAttribute("data-readiness").Should().Be("Blocked");
        readiness.GetAttribute("role").Should().Be("alert");
        page.Find("[data-testid=fqr-readiness-title]").TextContent.Should().Be("Review cannot start");
        page.Find("[data-testid=fqr-readiness-details]").TextContent.Should().Contain("Frontend target URL");
        page.Find("[data-testid=fqr-readiness-action]").TextContent.Should().Be("Configure Target Environment");
        page.Find("[data-testid=fqr-target-status]").TextContent.Should().Be("Frontend URL missing");
        RunButton(page).HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=fqr-run-disabled-reason]").TextContent.Should().Contain("no Frontend URL");
        // A blocked review keeps its reasons visible — they are why the user cannot proceed.
        page.FindAll("[data-testid=fqr-readiness-limitations]").Should().BeEmpty();
        page.Find("[data-testid=fqr-readiness]").ClassList.Should().Contain("fqr-readiness-blocked", "a blocked review must not look green");
    }

    [Fact]
    public void NoActiveTarget_RendersBlockingReason_WithTargetEnvironmentsAction()
    {
        Register(new FrontendAnalysisContext { ActiveTargetError = "No active Target Environment" });

        var page = Render<FrontendQualityReview>();

        page.Find("[data-testid=fqr-readiness]").GetAttribute("data-readiness").Should().Be("Blocked");
        page.Find("[data-testid=fqr-readiness-title]").TextContent.Should().Be("No active Target Environment");
        page.Find("[data-testid=fqr-readiness-action]").TextContent.Should().Be("Open Target Environments");
        RunButton(page).HasAttribute("disabled").Should().BeTrue();
        page.FindAll("[data-testid=fqr-coverage]").Should().BeEmpty();
        page.FindAll("[data-testid=fqr-authenticated-review]").Should().BeEmpty();
    }

    // 3. Six quality-dimension cards render.
    [Fact]
    public void SixQualityDimensionCardsRender_WithPurposeAndState()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        var cards = page.FindAll("[data-testid=fqr-dimension]");
        cards.Should().HaveCount(6);
        cards.Select(c => c.QuerySelector("h3")!.TextContent).Should().Equal("Performance", "Security", "Accessibility", "Standards Compliance", "Blazor / WASM", "QA Readiness");
        cards.Should().OnlyContain(c => c.QuerySelector(".fqr-dimension-purpose")!.TextContent.Length > 0);
        cards.Should().OnlyContain(c => c.QuerySelector("[data-testid=fqr-dimension-state]")!.TextContent.Length > 0, "state must be a text label, not colour only");
        // Domain scope vocabulary, not engine vocabulary: an HTTP-only target still includes every domain.
        page.Find("[data-testid=fqr-dimension][data-category='Security'] [data-testid=fqr-dimension-state]").TextContent.Should().Be("Included");
        page.Find("[data-testid=fqr-dimension][data-category='Accessibility'] [data-testid=fqr-dimension-state]").TextContent.Should().Be("Partial evidence");
        page.Find("[data-testid=fqr-dimension][data-category='Readiness'] [data-testid=fqr-dimension-state]").TextContent.Should().Be("Included");
        page.Find("h2#fqr-dimensions-heading").TextContent.Should().Be("What will be reviewed");
    }

    [Fact]
    public void AccessibilityCard_CarriesManualTestingLimitation_WhenEnabled()
    {
        Register(Context(), [Engine(FrontendQualityEngineIdDto.Accessibility), Engine(FrontendQualityEngineIdDto.Lighthouse), Engine(FrontendQualityEngineIdDto.PassiveSecurity)]);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => RunButton(page).HasAttribute("disabled").Should().BeFalse());
        var card = page.Find("[data-testid=fqr-dimension][data-category='Accessibility']");
        card.QuerySelector("[data-testid=fqr-dimension-state]")!.TextContent.Should().Be("Included");
        card.QuerySelector("[data-testid=fqr-dimension-manual]")!.TextContent.Should().Be("Manual assessment required");
        card.QuerySelector("[data-testid=fqr-dimension-scope]")!.TextContent.Should().Be("Norwegian public-sector requirements — WCAG 2.1");
        card.QuerySelector("[data-testid=fqr-manual-assessment-reason]")!.TextContent.Should().Be("The selected WCAG profile still requires manual assessment.");
    }

    // 4. Review scope is collapsed by default and names its areas rather than counting checks.
    [Fact]
    public void ReviewScope_CollapsedByDefault_NamesAreasInsteadOfCountingChecks()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        var toggle = page.Find("[data-testid=fqr-checks-disclosure-toggle]");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        // 2026-12-13: «All checks» (step 2) — «Review scope» is the Public / authenticated choice in step 1.
        toggle.TextContent.Should().Contain("All checks")
            .And.Contain(FrontendQualityLandingPresentation.ReviewScopeSummary)
            .And.NotContain("checks included");
        page.Find("[data-testid=fqr-checks-disclosure-body]").HasAttribute("hidden").Should().BeTrue();
    }

    // 5. Expanded checks are grouped correctly.
    [Fact]
    public void Checks_Expanded_AreGroupedLogically()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();
        page.Find("[data-testid=fqr-checks-disclosure-toggle]").Click();

        page.Find("[data-testid=fqr-checks-disclosure-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        page.Find("[data-testid=fqr-checks-disclosure-body]").HasAttribute("hidden").Should().BeFalse();
        var groups = page.FindAll("[data-testid=fqr-check-group]");
        groups.Select(g => g.GetAttribute("data-group")).Should().Equal("Security", "Performance", "Accessibility", "Blazor / WASM", "Standards / QA readiness");
        page.Find("[data-testid=fqr-check-group][data-group='Security']").TextContent.Should().Contain("Security headers").And.Contain("CORS").And.Contain("Content Security Policy");
        page.Find("[data-testid=fqr-check-group][data-group='Performance']").TextContent.Should().Contain("Bundle size").And.Contain("Compression").And.Contain("Cache headers").And.Contain("Lazy loading");
        // 14, 25. One accessibility disclaimer, stating both halves: no conformance claim, and manual assessment is
        // required whatever the automation finds.
        page.Find("[data-testid=fqr-check-group][data-group='Accessibility']").TextContent.Should().Contain("axe-core")
            .And.Contain(FrontendQualityLandingPresentation.AccessibilityDisclaimer);
        page.Find("[data-testid=fqr-check-group][data-group='Blazor / WASM']").TextContent.Should().Contain("boot resources").And.Contain("Service worker");
        page.Markup.Should().NotContain("OWASP");
        // Not assessed items are informational, not failures.
        var notAssessed = page.FindAll("[data-testid=fqr-not-assessed-item]");
        notAssessed.Select(i => i.QuerySelector("strong")!.TextContent).Should().Equal("Core Web Vitals", "Testability", "Observability");
        // 22, 35. A separate measurement path, not coverage this review owes.
        notAssessed[0].TextContent.Should().Contain("Measured separately").And.Contain("field data");
        page.Find("[data-testid=fqr-not-assessed]").QuerySelectorAll(".fqr-pill-attention, .fqr-pill-warning").Should().BeEmpty();
    }

    // 6. Coverage summary renders public/authenticated/browser states correctly.
    [Fact]
    public void Coverage_PublicTarget_RendersStates()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-coverage]"));
        Row(page, "Public frontend").Should().Be("Available");
        Row(page, "Authenticated frontend").Should().Be("Not included in this review");
        Row(page, "Browser-rendered DOM").Should().Be("Available");
        page.Find("[data-testid=fqr-coverage-row][data-coverage='Browser-rendered DOM'] .fqr-coverage-detail").TextContent
            .Should().Be($"Via {FrontendQualityCapabilityResolver.PlaywrightProvider}. Public pages, rendered in an anonymous browser.");
        page.FindAll("[data-testid=fqr-coverage-row][data-coverage='Authenticated API traffic']").Should().BeEmpty("no engine in a public review reads it");
        page.FindAll("[data-testid=fqr-coverage-row][data-coverage='Automatic engines']").Should().BeEmpty("engines are not access capabilities");
        // Scope-relative throughout: nothing claims the target has no signed-in areas, or that the whole application is reached.
        var coverage = page.Find("[data-testid=fqr-coverage]").TextContent;
        coverage.Should().NotContain("This target does not require sign-in").And.NotContain("All required access paths available");
        page.Find("[data-testid=fqr-coverage-disclosure-toggle] .disclosure-hint").TextContent.Should().Be("Public review access available");
    }

    [Fact]
    public void Coverage_ProtectedTargetWithoutSession_RendersNotAvailableWithNextStep()
    {
        // An explicitly chosen Public + authenticated scope keeps the unavailable authenticated path visible with its next step.
        Register(Explicit(HttpOnlyContext(requiresAuth: true), FrontendReviewAccessScope.PublicAndAuthenticated));

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-coverage]"));
        Row(page, "Public frontend").Should().Be("Available");
        Row(page, "Authenticated frontend").Should().Be("Not available");
        Row(page, "Browser-rendered DOM").Should().Be("Not available");
        page.Find("[data-testid=fqr-coverage-row][data-coverage='Browser-rendered DOM'] .fqr-coverage-detail").TextContent.Should().Contain("Sign in for review");
        page.Find("[data-testid=fqr-coverage-disclosure-toggle] .disclosure-hint").TextContent.Should().Be("Not available: Authenticated frontend and Browser-rendered DOM");
    }

    [Fact]
    public void Coverage_ProxyWithAuthenticatedContext_RendersApiAvailableAndDomNotAvailable()
    {
        var context = HttpOnlyContext(requiresAuth: true, method: AuthenticatedTestingMethod.LocalHttpsProxy);
        var access = FrontendQualityTargetAccess.Build(context, new AuthenticatedReviewCapabilities
        {
            Method = AuthenticatedTestingMethod.LocalHttpsProxy, ContextStatus = AuthenticatedApiContextStatus.Available, AuthenticatedApi = true, AuthenticatedRest = true,
        }, false, null, LocalHttpsProxyState.Ready);
        Register(context, access: access);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-coverage]"));
        // An authenticated API context is not an authenticated frontend: the proxy renders no signed-in page.
        Row(page, "Authenticated frontend").Should().Be("Not available");
        page.Find("[data-testid=fqr-coverage-row][data-coverage='Authenticated frontend'] .fqr-coverage-detail").TextContent
            .Should().Be(FrontendQualityReviewScopes.ProxyApiOnlyDetail);
        // No live browser provider here (no Companion page): DOM is unavailable for a semantic reason, never "because of the proxy".
        Row(page, "Browser-rendered DOM").Should().Be("Not available");
        page.Find("[data-testid=fqr-coverage-row][data-coverage='Browser-rendered DOM'] .fqr-coverage-detail").TextContent
            .Should().StartWith(FrontendQualityCapabilityResolver.NoRenderedBrowserContext).And.NotContain("Not available with the Local HTTPS proxy method");
        Row(page, "Authenticated API traffic").Should().Be("Available", "API traffic and rendered DOM are independent capabilities");
    }

    private static string Row(IRenderedComponent<FrontendQualityReview> page, string label) =>
        page.Find($"[data-testid=fqr-coverage-row][data-coverage='{label}'] [data-testid=fqr-coverage-state]").TextContent.Replace("✓", "").Replace("○", "").Trim();

    // 7. Technical coverage details are collapsed by default (and still carry the exact values).
    [Fact]
    public void TechnicalCoverageDetails_CollapsedByDefault_StillContainExactAccessValues()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-coverage-technical-toggle]"));
        var toggle = page.Find("[data-testid=fqr-coverage-technical-toggle]");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.TextContent.Should().Contain("View technical coverage details");
        var body = page.Find("[data-testid=fqr-coverage-technical-body]");
        body.HasAttribute("hidden").Should().BeTrue();
        body.QuerySelector("[data-testid=fqr-target-access]").Should().NotBeNull("the exact access panel is moved, not removed");
        body.QuerySelector("[data-testid=fqr-access-mode]")!.TextContent.Should().Be("Public (direct)");

        toggle.Click();
        page.Find("[data-testid=fqr-coverage-technical-toggle]").GetAttribute("aria-expanded").Should().Be("true");
        page.Find("[data-testid=fqr-coverage-technical-body]").HasAttribute("hidden").Should().BeFalse();

        // 11, 22. Target access and testing access are two groups, not one eleven-row table.
        var access = page.Find("[data-testid=fqr-target-access]");
        access.QuerySelector("[data-testid=fqr-access-group-target]")!.TextContent.Should().Contain("Target access").And.Contain("Access mode");
        access.QuerySelector("[data-testid=fqr-access-group-testing]")!.TextContent.Should().Contain("Testing access").And.Contain("Browser DOM");

        // 44, 52, 56. The exact source values are in the ONE Technical details disclosure, collapsed, and the target
        // card no longer carries a second technical surface of its own.
        page.FindAll("[data-testid=fqr-target-technical-toggle]").Should().BeEmpty();
        page.Find("[data-testid=fqr-technical-disclosure-toggle]").GetAttribute("aria-expanded").Should().Be("false");
        var technical = page.Find("[data-testid=fqr-technical-disclosure-body]");
        technical.HasAttribute("hidden").Should().BeTrue();
        technical.QuerySelector("[data-testid=fqr-technical-target]")!.TextContent.Should().Contain("Environment type").And.Contain("Development");
        // 57. Diagnostics only — never a token, secret or credential.
        technical.TextContent.Should().NotContainAny("token", "secret", "password", "Bearer ");
    }

    // 8. Authenticated workflow appears only when relevant.
    [Fact]
    public void AuthenticatedWorkflow_HiddenForPublicTarget()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        page.FindAll("[data-testid=fqr-authenticated-review]").Should().BeEmpty();
        page.FindAll("h2").Should().NotContain(h => h.TextContent.Contains("Authenticat"), "no authentication section for a public target");
        page.Markup.Should().NotContain("Sign in for review");
    }

    [Fact]
    public void AuthenticatedWorkflow_ManagedEdge_ShowsStepsEvidenceAndSignIn()
    {
        Register(HttpOnlyContext(requiresAuth: true));

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-authenticated-review]"));
        page.Find("[data-testid=fqr-auth-status]").TextContent.Should().Be("Status: Not connected");
        page.FindAll("[data-testid=fqr-auth-steps] li").Should().HaveCount(3);
        page.Find("[data-testid=fqr-auth-evidence]").TextContent.Should().Contain("Browser session").And.Contain("Authenticated DOM").And.Contain("Not connected");
        page.Find("[data-testid=fqr-auth-sign-in]").TextContent.Should().Be("Sign in for review");
        // Nothing chosen and no session: the recommended scope is Public only (authenticated access is not ready), while the
        // sign-in route that would make it ready stays offered. The scope is never widened before access is ready.
        page.Find("[data-testid=fqr-target-scope]").TextContent.Should().Be("Public only");
        page.Find("[data-testid=fqr-target-authenticated-access]").TextContent.Should().Be("Not included in this review");
        page.Find("[data-testid=fqr-target-status]").TextContent.Should().Be("Ready");
        // Raw capability rows are behind a collapsed disclosure.
        page.Find("[data-testid=fqr-auth-technical-toggle]").GetAttribute("aria-expanded").Should().Be("false");
    }

    [Fact]
    public void AuthenticatedWorkflow_Proxy_ShowsProxyStepsAndNoBrowserSignIn()
    {
        var context = HttpOnlyContext(requiresAuth: true, method: AuthenticatedTestingMethod.LocalHttpsProxy);
        Register(context, access: FrontendQualityTargetAccess.Build(context, new AuthenticatedReviewCapabilities
        {
            Method = AuthenticatedTestingMethod.LocalHttpsProxy, ContextStatus = AuthenticatedApiContextStatus.WaitingForAuthenticatedTraffic, Reason = "Start the local proxy.",
        }, false, null, LocalHttpsProxyState.Listening));

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-authenticated-review]"));
        page.Find("[data-testid=fqr-auth-status]").TextContent.Should().Be("Status: Not connected");
        page.FindAll("[data-testid=fqr-auth-steps] li").Should().HaveCount(4);
        page.Find("[data-testid=fqr-auth-steps]").TextContent.Should().Contain("start the Local HTTPS proxy");
        page.Find("[data-testid=fqr-auth-evidence]").TextContent.Should().Contain("REST traffic").And.Contain("GraphQL traffic").And.Contain("Not available with this method");
        page.Find("[data-testid=fqr-auth-open-target]").TextContent.Should().Be("Open Target Environment");
        page.FindAll("[data-testid=fqr-auth-sign-in]").Should().BeEmpty();
        page.FindAll("[data-testid=fqr-proxy-method-note]").Should().ContainSingle();
    }

    // 9. Unavailable optional engine is not presented as an application failure.
    [Fact]
    public void UnavailableOptionalEngine_IsALimitation_NotAFailure()
    {
        Register(Context(),
        [
            Engine(FrontendQualityEngineIdDto.Accessibility),
            Engine(FrontendQualityEngineIdDto.Lighthouse, ready: false, reason: "Lighthouse CLI not installed on this host."),
            Engine(FrontendQualityEngineIdDto.PassiveSecurity),
        ]);

        var page = Render<FrontendQualityReview>();

        // 2026-12-13 (readiness engine, user: «Readiness: Ready» next to «partial» is contradictory): Limited («Ready with limits»), never Ready
        // and never Blocked — the run starts, the result is partial.
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-readiness]").GetAttribute("data-readiness").Should().Be("Limited"));
        page.Find("[data-testid=fqr-readiness]").GetAttribute("role").Should().Be("status", "a limitation is not an alert");
        page.Find("[data-testid=fqr-readiness-title]").TextContent.Should().Be(FrontendQualityLandingPresentation.PartialScopeTitle);
        // 2. The unavailable capability is NAMED in the message itself. "1 enabled optional capability is currently
        // unavailable" is true and useless: the reader still has to expand and scroll to learn which one.
        var message = page.Find("[data-testid=fqr-readiness-message]").TextContent;
        message.Should().StartWith("Lighthouse is currently unavailable.");
        message.Should().NotContain("1 enabled optional capability");
        // 5, 34, 35. Optional depth, never a blocked review.
        message.Should().NotContainAny("cannot run", "cannot start", "Failed");
        page.Find("[data-testid=fqr-readiness-details]").TextContent.Should().Contain("Lighthouse: Unavailable");
        RunButton(page).HasAttribute("disabled").Should().BeFalse("an unavailable optional engine never blocks the review");

        var lighthouse = Capability(page, FrontendQualityEngineId.Lighthouse);
        lighthouse.QuerySelector("[data-testid=fqr-capability-state]")!.TextContent.Should().Be("Unavailable");
        lighthouse.QuerySelector("[data-testid=fqr-capability-summary]")!.TextContent.Should().Be("The Lighthouse engine is not available in this environment.");
        lighthouse.TextContent.Should().NotContainAny("Failed", "Error", "error");
        // The domain reports the impact in evidence words; the engine name stays in Review capabilities above.
        page.Find("[data-testid=fqr-dimension][data-category='Performance'] [data-testid=fqr-dimension-state]").TextContent.Should().Be("Limited");
        page.Find("[data-testid=fqr-dimension][data-category='Performance'] [data-testid=fqr-dimension-limitation]").TextContent
            .Should().Be("HTTP Performance is included. Lighthouse is unavailable.");
        // The domain card names what is missing. It still carries no engine inventory: engines that are available
        // are never listed there.
        page.Find("[data-testid=fqr-dimensions]").TextContent.Should().Contain("HTTP Performance is included. Lighthouse is unavailable.")
            .And.NotContain("HTTP Security").And.NotContain("Browser Quality");
    }

    // 10. Passive security deployment limitation is presented correctly (technical reason collapsed).
    [Fact]
    public void PassiveSecurity_DeploymentPolicyLimitation_PlainSummary_TechnicalReasonCollapsed()
    {
        Register(Context(),
        [
            Engine(FrontendQualityEngineIdDto.Accessibility),
            Engine(FrontendQualityEngineIdDto.Lighthouse),
            Engine(FrontendQualityEngineIdDto.PassiveSecurity, layer1: false, ready: false, reason: "Container runtime is unavailable."),
        ]);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => Capability(page, FrontendQualityEngineId.PassiveSecurity).QuerySelector("[data-testid=fqr-capability-state]")!.TextContent.Should().Be("Unavailable"));
        var row = Capability(page, FrontendQualityEngineId.PassiveSecurity);
        row.QuerySelector("[data-testid=fqr-capability-summary]")!.TextContent.Should().Be("The Passive Web Security engine is not available in this environment.");
        var toggle = row.QuerySelector("[data-testid='fqr-capability-technical-PassiveSecurity-toggle']")!;
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.TextContent.Should().Contain("Technical reason");
        var body = row.QuerySelector("[data-testid='fqr-capability-technical-PassiveSecurity-body']")!;
        body.HasAttribute("hidden").Should().BeTrue();
        body.TextContent.Should().Contain("Blocked by deployment policy.");
        // No "Runtime: Unavailable" style implementation line in the primary presentation.
        row.QuerySelector(".fqr-capability-main")!.TextContent.Should().NotContain("Runtime");
    }

    // 11. Typed engine states retain their distinct labels.
    [Fact]
    public void TypedCapabilityStates_RetainDistinctLabels_OnTheLandingView()
    {
        var context = Context(t => t.EnableBrowserRuntimeEngine = false);
        context.ReviewEngineSelection.AccessibilitySelected = false;
        Register(context,
        [
            Engine(FrontendQualityEngineIdDto.Lighthouse, ready: false, reason: "Runtime unavailable."),
            Engine(FrontendQualityEngineIdDto.PassiveSecurity, layer2: false),
        ]);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => Capability(page, FrontendQualityEngineId.Lighthouse).QuerySelector("[data-testid=fqr-capability-state]")!.TextContent.Should().Be("Unavailable"));
        // 17. RUNTIME vocabulary: an HTTP engine whose readiness is never probed is "Available", not "Enabled".
        // "Enabled" is the CONFIGURATION word and is carried by its own chip, so the two can be read apart.
        State(page, FrontendQualityEngineId.StaticSecurity).Should().Be("Available");
        State(page, FrontendQualityEngineId.PassivePerformance).Should().Be("Available");
        Capability(page, FrontendQualityEngineId.StaticSecurity).QuerySelector("[data-testid=fqr-capability-enabled]")!
            .TextContent.Should().Be("Enabled", "the saved configuration is stated separately from the runtime state");
        State(page, FrontendQualityEngineId.BrowserRuntime).Should().Be("Disabled");
        State(page, FrontendQualityEngineId.Accessibility).Should().Be("Not selected");
        State(page, FrontendQualityEngineId.Lighthouse).Should().Be("Unavailable");
        State(page, FrontendQualityEngineId.PassiveSecurity).Should().Be("Disabled in System Settings");
        page.FindAll("[data-testid=fqr-capability-state]").Select(e => e.TextContent).Should().NotContain(t => t.Contains("inactive", StringComparison.OrdinalIgnoreCase), "no vague inactive label on the landing view");
        page.FindAll("[data-testid=fqr-capability-group]").Select(g => g.GetAttribute("data-policy")).Should().Equal("Required", "Optional");
        page.Find("[data-testid=fqr-capability-group][data-policy='Required']").QuerySelectorAll("[data-testid=fqr-capability]").Should().HaveCount(2);
    }

    private static string State(IRenderedComponent<FrontendQualityReview> page, FrontendQualityEngineId id) =>
        Capability(page, id).QuerySelector("[data-testid=fqr-capability-state]")!.TextContent;

    [Fact]
    public void BothScopesWithoutSession_PublicEnginesStayReady_AuthenticatedAccessRemainsUnavailable()
    {
        Register(Explicit(Context(requiresAuth: true), FrontendReviewAccessScope.PublicAndAuthenticated),
            [Engine(FrontendQualityEngineIdDto.Accessibility), Engine(FrontendQualityEngineIdDto.Lighthouse), Engine(FrontendQualityEngineIdDto.PassiveSecurity)]);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => State(page, FrontendQualityEngineId.Accessibility).Should().Be("Available"));
        page.Find("[data-testid=fqr-target-authenticated-access]").TextContent.Should().Be("Requested but unavailable");
        State(page, FrontendQualityEngineId.StaticSecurity).Should().Be("Available");
        Capability(page, FrontendQualityEngineId.StaticSecurity).QuerySelector("[data-testid=fqr-capability-summary]")!.TextContent.Should().Contain("public frontend");
        State(page, FrontendQualityEngineId.Lighthouse).Should().Be("Available");
    }

    // 12. Review results are not shown as successful before execution.
    [Fact]
    public void BeforeExecution_NoReviewResults_NoSuccessLanguage()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        page.FindAll("[data-testid=fqr-result-summary]").Should().BeEmpty();
        page.FindAll("[data-testid=fqr-coverage-label]").Should().BeEmpty("engine outcome table belongs to results");
        page.FindAll("[data-testid=fqr-domain-results]").Should().BeEmpty();
        page.Markup.Should().NotContain("Review results").And.NotContain("Completed — no findings").And.NotContain("Passed").And.NotContain("Assessed");
    }

    // 13. Run button still invokes the existing production orchestration; results appear afterwards.
    [Fact]
    public async Task RunButton_InvokesOrchestrator_ThenShowsReviewResults()
    {
        var orchestrator = Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();
        await page.InvokeAsync(() => RunButton(page).Click());

        orchestrator.Verify(o => o.RunAsync(Url, It.IsAny<FrontendAnalysisContext>(), It.IsAny<FrontendQualityEngineExecutionSnapshot?>(), It.IsAny<CancellationToken>()), Times.Once);
        page.WaitForAssertion(() => page.Find("#fqr-result-heading").TextContent.Should().Be("Review result"));
        page.Find("[data-testid=fqr-result-meta]").TextContent.Should().Contain("M2LB DEV").And.Contain(Url);
        page.FindAll("[data-testid=fqr-landing]").Should().BeEmpty("capability readiness is landing-only");
        // Engines/access at review start remain available behind a collapsed disclosure when the report carries them.
        page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Back to Frontend Quality Review");
    }

    [Fact]
    public void IncludeCheckbox_TogglesPerReviewSelection_WithoutEnablingDisabledEngines()
    {
        var context = Context();
        Register(context, [Engine(FrontendQualityEngineIdDto.Accessibility), Engine(FrontendQualityEngineIdDto.Lighthouse), Engine(FrontendQualityEngineIdDto.PassiveSecurity)]);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => RunButton(page).HasAttribute("disabled").Should().BeFalse());
        var include = Capability(page, FrontendQualityEngineId.Lighthouse).QuerySelector("[data-testid=fqr-capability-include]")!;
        // 18. Per-RUN inclusion, named so it cannot be confused with the saved Enabled toggle beside it.
        include.GetAttribute("aria-label").Should().Be("Include Lighthouse in this review run");
        include.Change(false);
        context.ReviewEngineSelection.LighthouseSelected.Should().BeTrue("per-run changes use a detached context");
        State(page, FrontendQualityEngineId.Lighthouse).Should().Be("Not selected");
        Capability(page, FrontendQualityEngineId.Lighthouse).QuerySelector("[data-testid=fqr-capability-include]").Should().NotBeNull("a deselected engine can be re-included");
        Capability(page, FrontendQualityEngineId.BrowserRuntime).QuerySelector("[data-testid=fqr-capability-include]").Should().BeNull("a disabled engine cannot be selected into the review");
    }

    // 14. Open Target Environment still works.
    [Fact]
    public void TargetEnvironmentIsReachedThroughOneAction_NotTwoLeadingToTheSamePlace()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        // "Change target" on the Target card is the single primary way there; the duplicate header button is gone.
        page.Find("[data-testid=fqr-change-target]").GetAttribute("href").Should().Be(FrontendQualityTargetAccess.TargetEnvironmentsHref);
        page.FindAll("[data-testid=fqr-open-target-environment]").Should().BeEmpty();
        page.Find("[data-testid=fqr-decide]").QuerySelectorAll($"a[href='{FrontendQualityTargetAccess.TargetEnvironmentsHref}']")
            .Where(a => a.Closest(".disclosure-body") is null)
            .Should().ContainSingle("the decision area offers one way to the Target Environment, not two (technical details aside)");
    }

    // 15. Existing report/export paths are unaffected.
    [Fact]
    public async Task ExportHtml_StillUsesReportExportService()
    {
        var export = new Mock<IReportExportService>();
        export.Setup(e => e.ExportFrontendQualityReview(It.IsAny<FrontendQualityReviewReport>(), It.IsAny<string>())).Returns("<html></html>");
        Register(HttpOnlyContext(), export: export);

        var page = Render<FrontendQualityReview>();
        await page.InvokeAsync(() => RunButton(page).Click());
        page.WaitForAssertion(() => page.Find("[data-testid=fqr-result-summary]"));
        // One Export menu; HTML is one of its formats.
        await page.InvokeAsync(() => page.Find("[data-testid=fqr-export-toggle]").Click());
        await page.InvokeAsync(() => page.Find("[data-testid=fqr-export-html]").Click());

        export.Verify(e => e.ExportFrontendQualityReview(It.Is<FrontendQualityReviewReport>(r => r.TargetUrl == Url), It.IsAny<string>()), Times.Once);
        JSInterop.VerifyInvoke("downloadHtmlFile");
    }

    // 16. Keyboard/semantic markup for expanders and buttons is correct.
    [Fact]
    public void Disclosures_AreRealButtonsWithAriaControls_AndHeadingsAreSemantic()
    {
        Register(HttpOnlyContext());

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.Find("[data-testid=fqr-coverage-technical-toggle]"));
        var toggles = page.FindAll(".disclosure-toggle");
        toggles.Should().NotBeEmpty();
        foreach (var toggle in toggles)
        {
            toggle.TagName.Should().Be("BUTTON");
            toggle.GetAttribute("type").Should().Be("button");
            toggle.GetAttribute("aria-expanded").Should().BeOneOf("true", "false");
            var controls = toggle.GetAttribute("aria-controls");
            controls.Should().NotBeNullOrWhiteSpace();
            page.Find($"#{controls}").Should().NotBeNull("aria-controls must reference the disclosure body");
            toggle.TextContent.Trim().Should().NotBeEmpty("every disclosure button needs an accessible name");
        }
        page.FindAll("h1").Should().ContainSingle();
        page.FindAll("h2").Select(h => h.TextContent.Trim()).Should().Contain(["Target", "Accessibility profile", "What will be reviewed", "Review details"]);
        page.FindAll("button").Should().OnlyContain(b => b.TextContent.Trim().Length > 0 || b.HasAttribute("aria-label"));
        page.FindAll(".fqr-pill").Should().OnlyContain(p => p.TextContent.Trim().Length > 0, "badges carry text labels");
        page.FindAll("table").Should().BeEmpty("the landing view has no tabular data");
    }

    // 19, 20, 32, 33, 53, 54. The per-engine diagnostics moved out of the engine list into Technical details, where
    // they are collapsed by default. Nothing was lost: engine ids, layer state and the runtime reason are all still there.
    [Fact]
    public void EngineDiagnosticsLiveUnderTechnicalDetails_NotInTheEngineList()
    {
        Register(Context(), [Engine(FrontendQualityEngineIdDto.Accessibility), Engine(FrontendQualityEngineIdDto.Lighthouse),
            Engine(FrontendQualityEngineIdDto.PassiveSecurity, ready: false, reason: "Container runtime unavailable.")]);

        var page = Render<FrontendQualityReview>();

        page.WaitForAssertion(() => page.FindAll(".fqr-engine-card").Should().HaveCount(3));
        page.Find("[data-testid=fqr-technical-disclosure-toggle]").GetAttribute("aria-expanded").Should().Be("false");
        var body = page.Find("[data-testid=fqr-technical-disclosure-body]");
        body.HasAttribute("hidden").Should().BeTrue();
        body.QuerySelectorAll(".fqr-engine-card").Should().HaveCount(3);
        body.TextContent.Should().Contain("Engine ID").And.Contain("Deployment policy").And.Contain("System Settings");
        // 33. The runtime reason is still reachable.
        body.TextContent.Should().Contain("Container runtime unavailable.");

        // 45. The duplicate "Active review engines" strip is gone from the pre-run page entirely.
        page.FindAll("[data-testid=fqr-active-engines]").Should().BeEmpty();
        page.FindAll("[data-testid=fqr-active-count]").Should().BeEmpty();

        // Implementation vocabulary does not leak into the engine list a normal reader sees.
        var list = page.Find("[data-testid=fqr-capabilities] .fqr-capability-groups").TextContent;
        list.Should().NotContain("Layer").And.NotContain("Engine ID").And.NotContain("Deployment policy");
    }
}
