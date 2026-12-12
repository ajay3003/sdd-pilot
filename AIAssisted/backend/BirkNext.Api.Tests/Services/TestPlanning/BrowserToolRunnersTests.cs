using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>D4 (2026-12-12, ToolTabsStandInTests): a testplan result Performance Test Review records is «kjørt av Performance Test Review», like the
/// results API Quality Review, Frontend Quality Review and Pipeline Review record; it was stored under the signed-in user («local-user»).</summary>
public sealed class BrowserToolRunnersTests
{
    [Fact]
    public void A_result_sent_by_Performance_Test_Review_is_recorded_as_run_by_the_tool() =>
        BrowserToolRunners.Actor("Performance Test Review", "local-user").Should().Be("Performance Test Review");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("API Quality Review")]
    [InlineData("performance test review")]
    [InlineData("Kari Nordmann")]
    public void Any_other_name_is_ignored_and_the_signed_in_user_is_recorded(string? runBy) =>
        BrowserToolRunners.Actor(runBy, "local-user").Should().Be("local-user", "only a known browser tool may name itself; nobody can record as someone else");
}
