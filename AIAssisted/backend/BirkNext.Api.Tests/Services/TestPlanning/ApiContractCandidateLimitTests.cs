using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// V4 round 7 (2026-11-29) — the API/contract provider had a silent cap (Take(600), 2026-11-15, older than the discovery window): operations
/// beyond 600 were missing from the population AND from the capability's count. Every documented operation is now a candidate; the page window
/// and the complete server counts bound what a page holds.
/// </summary>
public sealed class ApiContractCandidateLimitTests
{
    private static SourceContract Rest(int operations) => new()
    {
        Id = "openapi:big", Type = SourceContractType.OpenApi, Name = "Big API", Version = "1.0", File = "Api/autodoc/openapi.yaml", Line = 1,
        Operations = [.. Enumerable.Range(0, operations).Select(i => new ContractOperation($"GET /items/{i}", "GET", $"/items/{i}", []) { Detailed = true, ResponseCodes = ["200"] })],
    };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(599)]
    [InlineData(600)]
    [InlineData(601)]
    [InlineData(2500)]
    public async Task Every_documented_operation_is_a_candidate_and_counted(int operations)
    {
        var snapshot = new IqrSourceSnapshot
        {
            Id = Guid.NewGuid(),
            EvidenceDomains = new SourceEvidenceDomainsSnapshot { Contracts = new ContractEvidence { Domain = SourceEvidenceDomain.Contracts, Contracts = [Rest(operations)] } },
        };
        var output = await new ApiContractScenarioProvider().DiscoverAsync(new ScenarioDiscoveryContext("import:big", "Big", snapshot, null, null), default);

        output.Candidates.Should().HaveCount(operations, "the oracle: operations the contract documents");
        output.Candidates.Select(c => c.CandidateId).Should().OnlyHaveUniqueItems();
        output.Capability.Candidates.Should().Be(operations, "the capability's count is the complete count");
    }
}
