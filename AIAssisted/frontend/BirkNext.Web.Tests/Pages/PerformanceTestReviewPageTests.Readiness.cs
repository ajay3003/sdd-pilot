using BirkNext.PerformanceTests;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-13 (tool readiness): Performance Test Review shows the kit readiness per load test — definition complete, target URL, engine,
/// sign-in and the stored readiness, plus the last run — read-only on open. «Check readiness» and «Check network» contact the target and
/// stay buttons: opening the page never calls them.
/// </summary>
public sealed partial class PerformanceTestReviewPageTests
{
    [Fact]
    public void Readiness_a_ready_load_test_shows_Ready_with_its_last_run_above_the_next_step_and_the_pill_agrees()
    {
        Register();
        _api.Runs = [Run(PerformanceRunState.Completed, PerformanceQualityVerdict.Pass)];
        var cut = Page();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "pt-readiness-card").Should().Be("Ready"));
        ToolReadinessAssert.PillAndCardAgree(cut, "pt-readiness-pill", "pt-readiness-card");
        ToolReadinessAssert.CardIsAbove(cut, "pt-readiness-card", "data-testid=\"pt-next-step\"");
        cut.Find("[data-testid=pt-readiness-card-latest]").TextContent.Should().Contain("Completed · Pass").And.Contain("v2");
        cut.Find("[data-testid=pt-readiness-card-line]").TextContent.Should().Contain("Lookup baseline").And.Contain("https://paymenthub-qa.example.test");
        _api.Calls.Should().NotContain(["readiness-check", "network-check"], "opening the page never contacts the target");
    }

    [Fact]
    public void Readiness_a_missing_engine_is_Not_ready_with_its_fix()
    {
        Register(availability: ProviderAvailability.Unavailable, readiness: new PerformanceTestReadiness { Ready = false, Blockers = ["k6 is not installed or configured on this BirkNext host."] });
        var cut = Page();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "pt-readiness-card").Should().Be("NotReady"));
        cut.Find("[data-testid=pt-readiness-card-items]").TextContent.Should().Contain("The load engine (k6) is not available");
        ToolReadinessAssert.PillAndCardAgree(cut, "pt-readiness-pill", "pt-readiness-card");
        cut.Find("[data-testid=pt-readiness-pill]").TextContent.Should().Contain("Not ready · ");
    }

    [Fact]
    public void Readiness_the_load_test_list_shows_the_shared_readiness_and_one_per_load_test()
    {
        Register();
        var cut = Page(home: true);
        cut.WaitForAssertion(() => cut.Find("[data-testid=pt-home-list]"));
        ToolReadinessAssert.State(cut, "pt-readiness-card").Should().Be("Ready");
        ToolReadinessAssert.PillAndCardAgree(cut, "pt-readiness-pill", "pt-readiness-card");
        cut.Find("[data-testid=pt-home-readiness]").GetAttribute("data-state").Should().Be("Ready", "the stored definition is complete and k6 is available");
        _api.Calls.Should().NotContain(["readiness-check", "network-check"]);
    }

    [Fact]
    public void Readiness_check_again_reads_the_stored_readiness_and_never_contacts_the_target()
    {
        Register();
        var cut = Page();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pt-readiness-card-check-again]"));
        cut.Find("[data-testid=pt-readiness-card-check-again]").Click();
        cut.WaitForAssertion(() => ToolReadinessAssert.State(cut, "pt-readiness-card").Should().Be("Ready"));
        _api.Calls.Should().NotContain(["readiness-check", "network-check"], "«Check again» is read-only; Check readiness / Check network stay buttons");
    }
}
