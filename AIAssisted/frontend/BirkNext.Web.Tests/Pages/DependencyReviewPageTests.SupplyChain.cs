using BirkNext.Dependencies;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Pages;

/// <summary>2026-12-14: «Build &amp; supply chain» is its own section of the source review; the Summary links to it with the engine's count.</summary>
public sealed partial class DependencyReviewPageTests
{
    [Fact]
    public void Build_and_supply_chain_is_a_tab_with_the_engines_count()
    {
        var two = Fixture();
        _api.Result = two with
        {
            Repositories =
            [
                two.Repositories[0] with
                {
                    InSourceVersionDifferences = [new("M2LB", "nuget", "M2LB.Common", [new("6.6.0", 3, [new("Api", ["Api/A.csproj"])]), new("6.2.0", 1, [new("Mu", ["Mu/M.csproj"])])])],
                    IndirectCoverage = new(IndirectCheckState.NotChecked, [], 0, 4, 0), IndirectPackages = [], PrivatePackages = [], Overrides = [],
                    BuildSettings = [], BuildSettingFindings = [], IgnoreFiles = new([], []),
                },
                .. two.Repositories.Skip(1),
            ],
        };
        var cut = RunReview();
        var limits = DependencySupplyChainFacts.Evaluate(_api.Result).Limits.Count;

        // 2026-12-15 (ReviewPage): the section is an extra tab with the engine's count.
        var tab = cut.Find("[data-testid='dr-extra-supply-chain']");
        tab.TextContent.Should().StartWith("Build & supply chain");
        tab.QuerySelector(".ui-badge")!.TextContent.Should().Be(limits.ToString());

        tab.Click();
        cut.Find("[data-testid='dr-extra-supply-chain']").GetAttribute("aria-selected").Should().Be("true");
        cut.Find("[data-testid='dr-supply-chain']");
        cut.FindAll("[data-testid='dr-sc-repository']").Should().HaveCount(_api.Result.Repositories.Count);
        cut.Find("[data-testid='dr-sc-in-source-row']").TextContent.Should().Contain("M2LB.Common: 6.6.0 in 3 projects · 6.2.0 in Mu (1)");
    }
}
