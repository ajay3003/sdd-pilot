using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-09 (user: «too much text»): the source basis of Finn og forstå is one line — the first source, how many more, and how many need
/// attention — and opens to one source per line.</summary>
public class PlanSourceBasisSummaryTests
{
    private static DiscoverySourceMember Member(string name, string zip, string state = "SINGLE_SNAPSHOT", string? newer = null, bool chosen = true) => new()
    {
        RepositoryKey = name, DisplayName = name, SnapshotId = chosen ? Guid.NewGuid() : null, ArchiveName = zip, StateCode = state, NewerArchiveName = newer,
    };

    [Fact]
    public void The_folded_line_names_the_first_source_counts_the_rest_and_says_what_needs_attention()
    {
        var basis = new DiscoverySourceBasis
        {
            Members = [Member("M2LB", "M2LB.zip"), Member("Tiltak 2", "Tiltak 2.zip"), Member("Terraform", "iac.zip", newer: "iac-2.zip"), Member("Common", "c.zip", chosen: false)],
        };
        PlanSourcePresentation.BasisSummary(basis).Should().Be("M2LB: M2LB.zip + 3 kilder til · 2 trenger oppmerksomhet");
        basis.Members.Select(PlanSourcePresentation.NeedsAttention).Should().Equal(false, false, true, true);
        PlanSourcePresentation.BasisSummary(new DiscoverySourceBasis { Members = [Member("M2LB", "M2LB.zip"), Member("Tiltak 2", "Tiltak 2.zip")] })
            .Should().Be("M2LB: M2LB.zip + 1 kilde til");
        PlanSourcePresentation.BasisSummary(new DiscoverySourceBasis()).Should().Be("Ingen kildeversjon.");
    }
}
