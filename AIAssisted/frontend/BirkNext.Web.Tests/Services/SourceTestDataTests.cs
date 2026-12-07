using FluentAssertions;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-07 (open item: «Kilden sier: at brukeren er innlogget» under Testdata): a state is a precondition, data stays test data.</summary>
public sealed class SourceTestDataTests
{
    [Fact]
    public void A_login_state_is_a_precondition_not_test_data()
    {
        P.SourceTestData("at brukeren er innlogget", "").Should().Be(((string?)null, "at brukeren er innlogget"));
        P.SourceTestData("The user is logged in", null).Precondition.Should().Be("The user is logged in");
    }

    [Fact]
    public void A_state_the_preconditions_already_say_is_not_repeated()
    {
        P.SourceTestData("at brukeren er innlogget", "Brukeren er innlogget som rapportør").Should().Be(((string?)null, (string?)null));
    }

    [Fact]
    public void Real_test_data_stays_under_testdata()
    {
        P.SourceTestData("Et testbarn med aktiv plass og en rapportør", "").Should().Be(("Et testbarn med aktiv plass og en rapportør", (string?)null));
        P.SourceTestData("  ", "").Should().Be(((string?)null, (string?)null));
    }
}
