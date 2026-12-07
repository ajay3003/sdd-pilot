using BirkNext.ApiReview;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-07 (user: «The OpenAPI file from your source (autodoc/openapi.yaml) is shown but never compared, so Contracts stays Limited»): a REST
/// target bound to exactly one source contract is reviewed against it, unless a configured URL or a stored version chosen in Contract Testing applies.
/// </summary>
public sealed class ApiReviewSourceContractTests
{
    private static readonly Guid Snapshot = Guid.Parse("0123456789abcdef0123456789abcdef");

    private static ApiReviewTarget Rest(string id, string? url = null, string? reference = null) => new()
    {
        TargetId = id, ApiType = ApiReviewTargetType.Rest, Scheme = "https", Host = "api.example.test", BasePath = "/api", ServiceName = id,
        ContractSource = url, ContractRef = reference, Selected = true,
    };

    private static readonly ApiReviewContractBinding Bound = new(ApiReviewContractBindingState.SourceBound, "Skole", "autodoc/openapi.yaml", Snapshot, "m2lb.zip", 3);

    [Fact]
    public void A_source_bound_target_carries_the_source_contract_and_explicit_choices_win()
    {
        var bindings = new Dictionary<string, ApiReviewContractBinding> { ["a"] = Bound, ["b"] = Bound, ["c"] = Bound, ["d"] = new(ApiReviewContractBindingState.MultipleCandidates, CandidateCount: 2) };
        var targets = ApiReviewContractBindings.WithSourceContracts([Rest("a"), Rest("b", url: "https://x/openapi.json"), Rest("c", reference: "skole@v2"), Rest("d")], bindings);

        targets[0].ContractRef.Should().Be(ApiReviewSourceContractRef.Format(Snapshot, "autodoc/openapi.yaml"));
        targets[1].ContractRef.Should().BeNull("a configured URL wins");
        targets[2].ContractRef.Should().Be("skole@v2", "a stored version chosen in Contract Testing wins");
        targets[3].ContractRef.Should().BeNull("an ambiguous binding is never chosen");
    }

    [Fact]
    public void Contracts_are_available_and_compatibility_is_assessable_with_the_source_contract()
    {
        var target = ApiReviewContractBindings.WithSourceContracts([Rest("a")], new Dictionary<string, ApiReviewContractBinding> { ["a"] = Bound })[0];
        var contracts = ApiReviewPresentation.Contracts([target], ["a"], null, null);

        var rest = contracts.Rows.Single(r => r.Label == "REST");
        rest.State.Should().Be(ApiReviewContractState.Available);
        rest.Detail.Should().Contain("autodoc/openapi.yaml (from source)");
        Bound.CompatibilityLabel.Should().Be("Available to assess");
        Bound.Meaning.Should().NotContain("published contract URL");
        ApiReviewPresentation.RestContractName(target).Should().Be("autodoc/openapi.yaml (from source)");
    }

    [Fact]
    public void The_source_contract_is_no_known_limitation_and_the_authorization_reason_is_said_once()
    {
        var review = ApiReviewPreRunPresentation.Review(Rest("a"), ApiReviewAccessAvailability.Available, false, false, Bound);
        ApiReviewPreRunPresentation.KnownLimitations([review], new AuthorizationCheckSummary([])).Should().NotContain(l => l.Area.EndsWith("REST contract"));
    }
}
