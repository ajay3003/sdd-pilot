using BirkNext.DataQuality;
using BirkNext.Ui;
using BirkNext.Web.Components.DataQuality;
using FluentAssertions;

namespace BirkNext.Web.Tests.StatusHonesty;

/// <summary>
/// 2026-12-13 status-honesty audit (System Settings → Data Quality): the result pill, the group tag and the line under the result are computed
/// from the same counts as the rows, so none of them is greener than the checks they summarise.
/// </summary>
public sealed class DataQualityStatusHonestyTests
{
    [Fact]
    public void A_pass_with_not_verified_checks_is_not_a_green_pass()
    {
        var outcome = DataQualityCenter.Outcome(DataQualityRunState.Completed, pass: 10, fail: 0, warning: 0, inconclusive: 0, notVerified: 3);

        outcome.Color.Should().NotBe(UiColor.Success, "not verified never counts as passed");
        outcome.Color.Should().Be(UiColor.Warning);
        outcome.Text.Should().Be("Passed with 3 not verified");
    }

    [Fact]
    public void Only_a_clean_run_is_a_green_pass()
    {
        DataQualityCenter.Outcome(DataQualityRunState.Completed, 10, 0, 0, 0, 0).Should().Be(new DataQualityCenter.RunOutcome("Passed", UiColor.Success));
    }

    [Fact]
    public void A_group_whose_checks_were_not_verified_does_not_say_no_differences()
    {
        var tag = DataQualityCenter.GroupTag([DataQualityStatus.NotVerified, DataQualityStatus.NotVerified, DataQualityStatus.Pass]);

        tag.Color.Should().NotBe(UiColor.Success);
        tag.Text.Should().Be("2 not verified");
    }

    [Fact]
    public void A_group_with_only_warnings_is_amber_not_red()
    {
        var tag = DataQualityCenter.GroupTag([DataQualityStatus.Warning, DataQualityStatus.Pass]);

        tag.Color.Should().Be(UiColor.Warning, "nothing failed");
        DataQualityCenter.GroupTag([DataQualityStatus.Fail, DataQualityStatus.Warning]).Color.Should().Be(UiColor.Danger);
        DataQualityCenter.GroupTag([DataQualityStatus.Pass]).Should().Be(new DataQualityCenter.GroupOutcome("No differences", UiColor.Success, "Every check in this group matched."));
    }

    [Theory]
    [InlineData(5, 0, 1, 0, 0)]
    [InlineData(5, 0, 0, 1, 0)]
    [InlineData(5, 0, 0, 0, 2)]
    [InlineData(0, 0, 0, 0, 0)]
    public void Nothing_to_do_is_said_only_when_every_check_passed(int pass, int fail, int warning, int inconclusive, int notVerified)
    {
        DataQualityCenter.NextLine(pass, fail, warning, inconclusive, notVerified).Should().NotStartWith("Nothing to do");
        DataQualityCenter.NextLine(5, 0, 0, 0, 0).Should().StartWith("Nothing to do");
    }
}
