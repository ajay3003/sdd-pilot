using BirkNext.Readiness;
using FluentAssertions;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-13 (user: «we should have a common engine to evaluate readiness»): the shared readiness engine (AIAssisted/shared/ReadinessEngine.cs).
/// The state comes only from the facts; the summary never says «Ready» while a limit exists and always names the limits; the shared builders
/// judge sign-in, scope, capabilities, captured evidence, freshness and related sources the same way for every tool.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ReadinessEngineTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 13, 14, 2, 0, TimeSpan.Zero);
    private const string Auth = "/admin/system-settings?section=target-environments&tab=auth&profile=qa";

    [Fact]
    public void The_state_comes_only_from_the_facts()
    {
        ReadinessEngine.Evaluate([]).State.Should().Be(ReadinessState.Ready);
        ReadinessEngine.Evaluate([ReadinessFact.Ok("target", "Target set"), ReadinessFact.Info("target", "QA")]).State.Should().Be(ReadinessState.Ready);
        ReadinessEngine.Evaluate([ReadinessFact.Limit("scope", "Partial")]).State.Should().Be(ReadinessState.ReadyWithLimits);
        ReadinessEngine.Evaluate([ReadinessFact.Limit("scope", "Partial"), ReadinessFact.Blocker("target", "No URL")]).State.Should().Be(ReadinessState.NotReady);
        ReadinessEngine.Evaluate([ReadinessFact.Blocker("target", "No URL")], loading: true).State.Should().Be(ReadinessState.Checking);
        ReadinessEngine.Checking().State.Should().Be(ReadinessState.Checking);
    }

    [Fact]
    public void Missing_lists_blockers_first_then_limits_and_drops_duplicates()
    {
        var e = ReadinessEngine.Evaluate([ReadinessFact.Limit("scope", "Partial"), ReadinessFact.Ok("x", "fine"), ReadinessFact.Blocker("target", "No URL"),
            ReadinessFact.Limit("scope", "Partial"), ReadinessFact.Blocker("engines", "No engine")], checkedAt: At);
        e.Missing.Select(f => f.Label).Should().Equal("No URL", "No engine", "Partial");
        e.CheckedAt.Should().Be(At);
        e.RunDisabledReason.Should().Be("No URL");
        e.CanRun.Should().BeFalse();
    }

    [Fact]
    public void The_summary_never_says_ready_while_a_limit_exists_and_names_every_limit()
    {
        var e = ReadinessEngine.Evaluate([ReadinessFact.Limit("scope", "Review scope is partial"), ReadinessFact.Limit("evidence", "No captured pages")],
            new ReadinessLines(Ready: "Ready to review M2LB; not reviewed yet."));
        e.Summary.Should().StartWith("Ready with limits");
        e.Summary.Should().Contain("Review scope is partial").And.Contain("No captured pages").And.Contain("2 limits");
        e.Tooltip.Should().Be(e.Summary);
        e.RunDisabledReason.Should().BeNull();
        ReadinessEngine.Evaluate([ReadinessFact.Limit("x", "One")], new ReadinessLines(Ready: "Ready: 3 pipelines.")).Summary.Should().Be("Ready with limits: 3 pipelines. Limit: One.");
        ReadinessEngine.Evaluate([], new ReadinessLines(Ready: "Ready to run")).Summary.Should().Be("Ready to run.");
        ReadinessEngine.Evaluate([ReadinessFact.Blocker("t", "No target URL")]).Summary.Should().Be("No target URL.");
        ReadinessEngine.Evaluate([ReadinessFact.Blocker("t", "A"), ReadinessFact.Blocker("t", "B")], new ReadinessLines(NotReady: "Cannot run yet: 2 things are missing")).Summary
            .Should().Be("Cannot run yet: 2 things are missing.");
    }

    [Fact]
    public void A_compact_limits_line_can_leave_the_facts_in_the_card_without_repeating_them_in_the_headline()
    {
        ReadinessEngine.Evaluate([ReadinessFact.Limit("scope", "Many findings to review"), ReadinessFact.Limit("source", "Source changed")],
            new ReadinessLines(Limits: "Ready with limits.", IncludeLimitFacts: false)).Summary.Should().Be("Ready with limits.");
    }

    // ── Shared builders ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Sign_in_is_ok_only_when_the_environment_is_really_public()
    {
        ReadinessFacts.SignIn(false, false, true, Auth).Kind.Should().Be(ReadinessFactKind.Ok);
        var unknown = ReadinessFacts.SignIn(null, false, true, Auth);
        unknown.Kind.Should().Be(ReadinessFactKind.Limit);
        unknown.Text.Should().Contain("may require sign-in").And.Contain("only public pages");
        unknown.Fix!.Href.Should().Be(Auth);
        ReadinessFacts.SignIn(true, false, true, Auth, "calls").Text.Should().Contain("Signed-in calls").And.Contain("requires sign-in");
        ReadinessFacts.SignIn(true, true, true, Auth).Kind.Should().Be(ReadinessFactKind.Limit, "sign-in is set up, but the scope leaves signed-in pages out");
        ReadinessFacts.SignIn(true, true, false, Auth).Kind.Should().Be(ReadinessFactKind.Ok);
    }

    [Fact]
    public void Each_shared_builder_gives_a_limit_or_a_blocker_in_its_area()
    {
        ReadinessFacts.PartialScope("3 optional engines unavailable").Should().Match<ReadinessFact>(f => f.Kind == ReadinessFactKind.Limit && f.Area == ReadinessAreas.Scope);
        ReadinessFacts.OptionalCapabilityUnavailable("Browser Quality", "No browser session").Should()
            .Match<ReadinessFact>(f => f.Kind == ReadinessFactKind.Limit && f.Area == ReadinessAreas.Engines && f.Text.Contains("Browser Quality is unavailable"));
        ReadinessFacts.NothingCaptured("calls", "the base URL").Should().Match<ReadinessFact>(f => f.Kind == ReadinessFactKind.Limit && f.Text == "No captured calls: only the base URL is reviewed");
        ReadinessFacts.Stale("The snapshot is older than the sources").Should().Match<ReadinessFact>(f => f.Kind == ReadinessFactKind.Limit && f.Area == ReadinessAreas.Freshness);
        ReadinessFacts.SourcesChanged().Should().Match<ReadinessFact>(f => f.Kind == ReadinessFactKind.Limit && f.Area == ReadinessAreas.Freshness);
        ReadinessFacts.RelatedSourceNotIncluded("M2LB.Common", "component", "dependencies it brings are not reviewed", new("+ M2LB.Common", ActionId: "add:m2lb.common"))
            .Should().Match<ReadinessFact>(f => f.Kind == ReadinessFactKind.Limit && f.Area == ReadinessAreas.Components
                && f.Text == "M2LB.Common component not included: dependencies it brings are not reviewed" && f.Fix!.ActionId == "add:m2lb.common");
        ReadinessFacts.RelatedSourceNotIncluded("infra-m2lb", "infrastructure source", "its pipelines are not reviewed").Area.Should().Be(ReadinessAreas.Infrastructure);
        ReadinessFacts.RequiredMissing(ReadinessAreas.Definition, "No target URL").Kind.Should().Be(ReadinessFactKind.Blocker);
    }

    // ── The two screenshot cases ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void FQR_screenshot_public_only_without_sign_in_three_optional_unavailable_partial_and_no_pages_is_ready_with_limits()
    {
        var e = ReadinessEngine.Evaluate(
        [
            ReadinessFacts.SignIn(null, signInConfigured: false, publicOnly: true, Auth),
            ReadinessFacts.PartialScope("3 optional capabilities are unavailable"),
            ReadinessFacts.OptionalCapabilityUnavailable("Passive Web Security"),
            ReadinessFacts.OptionalCapabilityUnavailable("Browser Quality"),
            ReadinessFacts.OptionalCapabilityUnavailable("Browser Performance Quality"),
            ReadinessFacts.NothingCaptured("pages", "the Frontend URL"),
        ], new ReadinessLines(Ready: "Ready to review https://m2lbqa.bufetat.no"), At);
        e.State.Should().Be(ReadinessState.ReadyWithLimits);
        e.Label.Should().Be("Ready with limits");
        e.Limits.Should().HaveCount(6);
        e.Summary.Should().StartWith("Ready with limits").And.Contain("Signed-in pages are not covered").And.Contain("Passive Web Security")
            .And.Contain("Browser Performance Quality").And.Contain("No captured pages");
    }

    [Fact]
    public void DR_screenshot_project_only_with_two_used_components_imported_is_ready_with_limits()
    {
        var e = ReadinessEngine.Evaluate(
        [
            ReadinessFacts.RelatedSourceNotIncluded("M2LB.Common", "component", "dependencies it brings are not reviewed", new("+ M2LB.Common component", ActionId: "include:m2lb.common")),
            ReadinessFacts.RelatedSourceNotIncluded("Buf.Meldingsutveksler", "component", "dependencies it brings are not reviewed", new("+ Buf.Meldingsutveksler component", ActionId: "include:buf")),
        ], new ReadinessLines(Ready: "Ready to review M2LB; not reviewed yet."), At);
        e.State.Should().Be(ReadinessState.ReadyWithLimits);
        e.Summary.Should().Be("Ready with limits: ready to review M2LB; not reviewed yet. 2 limits: M2LB.Common component not included: dependencies it brings are not reviewed; "
            + "Buf.Meldingsutveksler component not included: dependencies it brings are not reviewed.");
        e.Missing.Select(f => f.Fix!.ActionId).Should().Equal("include:m2lb.common", "include:buf");
    }
}
