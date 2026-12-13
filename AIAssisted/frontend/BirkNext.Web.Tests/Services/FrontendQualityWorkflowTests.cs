using BirkNext.RuntimeAuthentication;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Frontend Quality Review guided steps and the screenshot's "Auto resolves to None while the scope is Public + authenticated": the configured
/// mode that is not used says why, the saved scope is not changed silently, unavailable checks are never passed, and running is not reviewing.
/// </summary>
public sealed class FrontendQualityWorkflowTests
{
    private static FrontendQualityCapabilityRow Row(FrontendQualityEngineId id, string name, FrontendQualityEngineRequirement policy, FrontendQualityCapabilityState state) =>
        new(id, name, policy, state, null, null);

    private static readonly FrontendQualityCapabilityRow[] AllAvailable =
    [
        Row(FrontendQualityEngineId.StaticSecurity, "HTTP Security", FrontendQualityEngineRequirement.Required, FrontendQualityCapabilityState.Enabled),
        Row(FrontendQualityEngineId.BrowserRuntime, "Browser Runtime", FrontendQualityEngineRequirement.Required, FrontendQualityCapabilityState.Ready),
    ];

    private static RuntimeAuthenticationResolution Auth(RuntimeAuthenticationMode effective, RuntimeAuthenticationMode requested = RuntimeAuthenticationMode.Auto) =>
        new() { Requested = requested, Effective = effective, Reason = "The environment does not require sign-in." };

    private static FrontendQualityReviewReadiness Ready => new(FrontendQualityReviewReadinessLevel.Ready, "Ready to review", "Every required check can run.", []);

    private static readonly FrontendQualityDimensionCard[] Areas =
    [
        new(FrontendQualityCategory.Security, "Security", "Headers.", FrontendQualityDimensionState.Included, null),
        new(FrontendQualityCategory.Accessibility, "Accessibility", "WCAG.", FrontendQualityDimensionState.Included, null),
        new(FrontendQualityCategory.Performance, "Performance", "Speed.", FrontendQualityDimensionState.NotIncluded, null),
    ];

    private static GuidedStep PagesStep => FrontendQualityWorkflow.Pages(false, true, null, null, false, null);

    private static IReadOnlyList<GuidedStep> Derive(FrontendReviewAccessScope scope, RuntimeAuthenticationResolution? auth, IReadOnlyList<FrontendQualityCapabilityRow>? rows = null,
        FrontendQualityReviewReadiness? readiness = null, GuidedStep? pages = null) =>
        FrontendQualityWorkflow.Derive("https://app.example.test/", scope, WcagProfiles.Norwegian, auth, rows ?? AllAvailable, Areas, readiness ?? Ready, pages ?? PagesStep);

    private static GuidedStep Step(IReadOnlyList<GuidedStep> steps, string id) => steps.Single(s => s.Id == id);

    private static FrontendBrowserEvidence Evidence(params (string Route, bool Live)[] pages) =>
        new([.. pages.Select(p => new BrowserEvidencePage("https://app.example.test" + p.Route, p.Route, p.Live, p.Live ? PageEvidenceFreshness.Live : PageEvidenceFreshness.Historical, null, true, true, true, "f", null, null, null))], null, 0, DateTimeOffset.UtcNow);

    [Fact]
    public void The_four_setup_steps_come_in_the_testers_order_and_run_is_not_one_of_them()
    {
        Derive(FrontendReviewAccessScope.PublicOnly, null).Select(s => s.Id).Should().Equal("target", "checks", "readiness", "pages");
        Derive(FrontendReviewAccessScope.PublicOnly, null).Select(s => s.Title).Should().Equal("Target and sign-in", "What to check", "Readiness", "Pages");
        FrontendQualityWorkflow.Derive(null, FrontendReviewAccessScope.PublicOnly, null, null, [], [], Ready, PagesStep, loading: true)
            .Should().OnlyContain(s => s.State == GuidedStepState.Waiting && s.StatusLabel == "Loading");
    }

    [Fact]
    public void Auto_resolving_to_None_under_Public_plus_authenticated_says_signed_in_pages_are_not_reviewed()
    {
        var steps = Derive(FrontendReviewAccessScope.PublicAndAuthenticated, Auth(RuntimeAuthenticationMode.None));
        var target = Step(steps, "target");
        target.State.Should().Be(GuidedStepState.Current);
        target.StatusLabel.Should().Be("Signed-in pages not reviewed");
        target.Explanation.Should().Contain("only public pages are reviewed").And.Contain("not assessed, never passed").And.Contain("Select Attended");
        // The full reason, shown beside the sign-in choice in the step's body.
        FrontendQualityWorkflow.ScopeAuthenticationMismatch(FrontendReviewAccessScope.PublicAndAuthenticated, Auth(RuntimeAuthenticationMode.None)).Should()
            .Contain("The default is None (The environment does not require sign-in)").And.Contain("only public pages are reviewed")
            .And.Contain("Authenticated API traffic captured by the proxy is not signed-in page content");
        steps.Count(s => s.State == GuidedStepState.Current).Should().Be(1, "one current step");
    }

    [Fact]
    public void Public_only_or_Attended_need_no_explanation()
    {
        FrontendQualityWorkflow.ScopeAuthenticationMismatch(FrontendReviewAccessScope.PublicOnly, Auth(RuntimeAuthenticationMode.None)).Should().BeNull();
        FrontendQualityWorkflow.ScopeAuthenticationMismatch(FrontendReviewAccessScope.PublicAndAuthenticated, Auth(RuntimeAuthenticationMode.Attended)).Should().BeNull();
        var attended = Step(Derive(FrontendReviewAccessScope.PublicAndAuthenticated, Auth(RuntimeAuthenticationMode.Attended)), "target");
        attended.State.Should().Be(GuidedStepState.Done);
        attended.Explanation.Should().Contain("Public + authenticated").And.Contain("signs in with");
    }

    [Fact]
    public void Target_step_states_the_scope_and_checks_state_the_48_criterion_profile()
    {
        var steps = Derive(FrontendReviewAccessScope.PublicOnly, null);
        var target = Step(steps, "target");
        target.State.Should().Be(GuidedStepState.Done);
        target.Explanation.Should().Contain("Public only").And.Contain("never widened");
        var checks = Step(steps, "checks");
        checks.State.Should().Be(GuidedStepState.Done);
        checks.Explanation.Should().Contain($"({WcagProfiles.Norwegian.CriterionIds.Count} criteria)").And.Contain("2 of 3 review areas").And.Contain("2 engines in this run");
        checks.StatusLabel.Should().Be("2 areas · 2 engines");
        WcagProfiles.Norwegian.CriterionIds.Should().HaveCount(48);
    }

    [Fact]
    public void A_missing_required_engine_is_the_current_step_and_never_passed()
    {
        var rows = new[]
        {
            Row(FrontendQualityEngineId.StaticSecurity, "HTTP Security", FrontendQualityEngineRequirement.Required, FrontendQualityCapabilityState.Enabled),
            Row(FrontendQualityEngineId.BrowserRuntime, "Browser Runtime", FrontendQualityEngineRequirement.Required, FrontendQualityCapabilityState.Unavailable),
        };
        var checks = Step(Derive(FrontendReviewAccessScope.PublicOnly, null, rows), "checks");
        checks.State.Should().Be(GuidedStepState.Current);
        checks.StatusLabel.Should().Be("1 required check unavailable");
        checks.Explanation.Should().Contain("Browser Runtime").And.Contain("never shown as passed").And.NotContain("Review details");
    }

    [Fact]
    public void A_missing_optional_engine_is_a_limitation_not_a_blocker()
    {
        var rows = AllAvailable.Append(Row(FrontendQualityEngineId.PassivePerformance, "Lighthouse", FrontendQualityEngineRequirement.Optional, FrontendQualityCapabilityState.Unavailable)).ToArray();
        var steps = Derive(FrontendReviewAccessScope.PublicOnly, null, rows, new(FrontendQualityReviewReadinessLevel.Limited, "Ready with limitations", "Optional checks unavailable.", []));
        Step(steps, "checks").State.Should().Be(GuidedStepState.Done);
        Step(steps, "checks").Explanation.Should().Contain("Lighthouse").And.Contain("never as passed");
        Step(steps, "readiness").StatusLabel.Should().Be("Ready with limitations");
        steps.Should().NotContain(s => s.State == GuidedStepState.Current);
    }

    [Fact]
    public void Blocked_readiness_is_a_blocked_step_and_the_run_note_says_a_run_is_not_a_review()
    {
        var steps = Derive(FrontendReviewAccessScope.PublicOnly, null, readiness: new(FrontendQualityReviewReadinessLevel.Blocked, "Cannot review", "No active engines.", []));
        Step(steps, "readiness").State.Should().Be(GuidedStepState.Blocked);
        Step(steps, "readiness").Explanation.Should().Be("No active engines.");
        FrontendQualityWorkflow.RunNote.Should().Contain("Nothing is changed on the site").And.Contain("A finished run is not a finished review");
    }

    [Fact]
    public void Pages_step_says_which_pages_the_run_reviews_or_what_stops_it()
    {
        FrontendQualityWorkflow.Pages(false, true, null, null, false, null).StatusLabel.Should().Be("Frontend URL");
        FrontendQualityWorkflow.Pages(true, false, null, null, false, null).State.Should().Be(GuidedStepState.Waiting);
        var all = FrontendQualityWorkflow.Pages(true, true, Evidence(("/a", true), ("/b", false), ("/c", false)), null, false, null);
        all.State.Should().Be(GuidedStepState.Done);
        all.StatusLabel.Should().Be("3 pages");
        all.Explanation.Should().Be("All 3 captured pages (1 live, 2 captured earlier).");
        FrontendQualityWorkflow.Pages(true, true, Evidence(("/a", true)), null, true, null).Explanation.Should().Contain("/a");
        FrontendQualityWorkflow.Pages(true, true, FrontendBrowserEvidence.Empty, null, false, null).StatusLabel.Should().Be("Frontend URL only");
        var blocked = FrontendQualityWorkflow.Pages(true, true, Evidence(("/a", false)), null, false, "Open them in the paired browser.");
        blocked.State.Should().Be(GuidedStepState.Blocked);
        blocked.Explanation.Should().Be("Open them in the paired browser.");
    }

    [Fact]
    public void Run_summary_is_one_line_of_pages_checks_engines_and_scope()
    {
        FrontendQualityWorkflow.RunSummary(true, Evidence(("/a", true), ("/b", false)), false, 6, 7, FrontendReviewAccessScope.PublicOnly, false)
            .Should().Be("Reviews 2 pages · 6 checks · 7 engines · Public only");
        FrontendQualityWorkflow.RunSummary(true, Evidence(("/a", true)), true, 1, 1, FrontendReviewAccessScope.PublicAndAuthenticated, true)
            .Should().Be("Reviews the current page (/a) · 1 check · 1 engine · Public + authenticated (partial)");
        FrontendQualityWorkflow.RunSummary(false, null, false, 5, 2, FrontendReviewAccessScope.PublicOnly, false).Should().StartWith("Reviews the Frontend URL · ");
    }
}
