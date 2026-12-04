using BirkNext.CriticalE2E;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>Manual Testing's automation badge (2026-12-04): read from UI Test Automation, one badge per scenario or test case over all environments.</summary>
public sealed class PlanAutomationPresentationTests
{
    private static PlanAutomationStatus S(AutomationTargetKind kind, string id, AutomationLinkState state, string env = "dev") => new(kind, id, state, "reason", env, "Søk", 2);

    [Fact]
    public void No_link_means_no_badge()
    {
        PlanAutomationPresentation.Of([S(AutomationTargetKind.TestCase, "c1", AutomationLinkState.Automated)], AutomationTargetKind.Scenario, "c1").Should().BeNull("a scenario and a case with the same id are different targets");
        PlanAutomationPresentation.Of([], AutomationTargetKind.TestCase, "c1").Should().BeNull();
        PlanAutomationPresentation.Of([S(AutomationTargetKind.TestCase, "c1", AutomationLinkState.Automated)], AutomationTargetKind.TestCase, null).Should().BeNull();
    }

    [Fact]
    public void A_problem_in_any_environment_wins_then_automated()
    {
        var statuses = new List<PlanAutomationStatus>
        {
            S(AutomationTargetKind.TestCase, "c1", AutomationLinkState.Automated, "dev"),
            S(AutomationTargetKind.TestCase, "c1", AutomationLinkState.NeedsCheck, "qa"),
            S(AutomationTargetKind.TestCase, "c2", AutomationLinkState.Planned, "dev"),
            S(AutomationTargetKind.TestCase, "c2", AutomationLinkState.Automated, "qa"),
        };
        PlanAutomationPresentation.Of(statuses, AutomationTargetKind.TestCase, "c1")!.State.Should().Be(AutomationLinkState.NeedsCheck);
        PlanAutomationPresentation.Of(statuses, AutomationTargetKind.TestCase, "c2")!.State.Should().Be(AutomationLinkState.Automated);
    }

    [Fact]
    public void The_badge_speaks_norwegian_and_names_where_it_is_changed()
    {
        var s = S(AutomationTargetKind.Scenario, "s1", AutomationLinkState.InProgress);
        PlanAutomationPresentation.Label(s).Should().Be("Automatisering pågår");
        PlanAutomationPresentation.Tone(s).Should().Be("info");
        PlanAutomationPresentation.Title([s], AutomationTargetKind.Scenario, "s1").Should().Contain("flyt «Søk» v2").And.Contain("UI Test Automation");
    }
}
