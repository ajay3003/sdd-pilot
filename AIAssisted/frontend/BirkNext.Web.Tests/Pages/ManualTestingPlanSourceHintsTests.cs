using BirkNext.TestPlanning;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-07: on the plan page, a state the source calls test data («at brukeren er innlogget») is shown under Forutsetninger, real data under
/// Testdata; a step that needs work says so in plain words («Tips før testen kjøres»), never «konkretiseres» or «observerbart».
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static TestCaseDraft WithSourceData(TestCaseDraft c, string data) => c with { Generated = c.Generated with { RequiredTestData = data } };

    [Fact]
    public void A_login_state_from_the_source_is_shown_as_a_precondition_not_as_test_data()
    {
        Setup(Plan(WithSourceData(Case("c1", "Submit a valid report"), "at brukeren er innlogget")));
        var cut = Open();
        cut.Find("[data-testid=mtp-precondition-source]").TextContent.Should().Be("Kilden sier at dette må være på plass: at brukeren er innlogget");
        cut.FindAll("[data-testid=mtp-testdata-source]").Should().BeEmpty();
    }

    [Fact]
    public void Real_test_data_from_the_source_stays_under_testdata()
    {
        Setup(Plan(WithSourceData(Case("c1", "Submit a valid report"), "Et testbarn med aktiv plass")));
        var cut = Open();
        cut.Find("[data-testid=mtp-testdata-source]").TextContent.Should().Be("Kilden sier: Et testbarn med aktiv plass");
        cut.FindAll("[data-testid=mtp-precondition-source]").Should().BeEmpty();
    }

    [Fact]
    public void A_vague_step_gets_a_plain_tip_with_an_example()
    {
        var c = Case("c1", "Submit a valid report");
        Setup(Plan(c with { Generated = c.Generated with { Steps = ["Verify the result"], StepExpected = ["OK"] } }));
        var cut = Open();
        var tip = cut.Find("[data-testid=mtp-step-warning]").TextContent;
        tip.Should().StartWith("Tips før testen kjøres:").And.Contain("Eksempel:");
        tip.Should().NotContain("konkretiseres").And.NotContain("observerbart");
    }
}
