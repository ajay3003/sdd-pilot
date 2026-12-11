using BirkNext.ApiReview;
using BirkNext.ContractTesting;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>Stored contract versions for API Quality Review: chosen only in Contract Testing (the picker, per service, only contracts of its
/// protocol, every version, nothing chosen automatically) and shown read-only in API Quality Review (the summary, with version and provenance).</summary>
public sealed class ApiReviewStoredContractPickerTests : BunitContext
{
    private readonly ApiReviewContractChoices _choices = new();

    public ApiReviewStoredContractPickerTests()
    {
        var api = new Mock<IContractTestingApiService>();
        api.Setup(a => a.ContractsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((IReadOnlyList<ApiContractSummary>?)[
            new(Guid.NewGuid(), "children-api", "Children API", ApiContractProtocol.Rest, 2, 3, 0, DateTimeOffset.UtcNow),
            new(Guid.NewGuid(), "children-graphql", "Children GraphQL", ApiContractProtocol.GraphQl, 1, 2, 0, DateTimeOffset.UtcNow)], (string?)null));
        var summary = new ApiContractSummary(Guid.NewGuid(), "children-api", "Children API", ApiContractProtocol.Rest, 2, 3, 0, DateTimeOffset.UtcNow);
        api.Setup(a => a.ContractAsync("children-api", 2, It.IsAny<CancellationToken>())).ReturnsAsync(((ApiContractDetail?)new ApiContractDetail(summary,
            [new(2, new string('b', 64), ContractVersionSource.Url, "http://localhost:5288/openapi.json", "json", new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), 3, "2.0",
                BirkNext.SourceDomains.DomainSupport.Supported, [])], 2, new()), (string?)null));
        Services.AddSingleton(api.Object);
        Services.AddSingleton(_choices);
        _choices.PublishTargets([
            new ApiReviewTarget { TargetId = "rest-1", ApiType = ApiReviewTargetType.Rest, ServiceName = "Children REST", ContractSource = "https://api.example.test/swagger.json" },
            new ApiReviewTarget { TargetId = "gql-1", ApiType = ApiReviewTargetType.GraphQl, ServiceName = "Children GraphQL" },
        ]);
    }

    [Fact]
    public void Contract_Testing_offers_each_services_protocol_versions_and_a_choice_sets_the_contract_reference()
    {
        var cut = Render<ApiReviewStoredContractPicker>();
        var selects = cut.FindAll("[data-testid=ct-review-select]");
        selects[0].QuerySelectorAll("option").Select(o => o.GetAttribute("value")).Should().Equal("", "children-api@v2", "children-api@v1");
        selects[0].QuerySelector("option")!.TextContent.Should().Be("Published OpenAPI URL", "the default keeps the configured URL; nothing is chosen automatically");
        selects[1].QuerySelectorAll("option").Select(o => o.GetAttribute("value")).Should().Equal("", "children-graphql@v1");
        _choices.References.Should().BeEmpty();
        selects[0].Change("children-api@v1");
        _choices.References.Should().Equal(new Dictionary<string, string> { ["rest-1"] = "children-api@v1" });
        cut.FindAll("[data-testid=ct-review-select]")[0].GetAttribute("value").Should().Be("children-api@v1");
        cut.FindAll("[data-testid=ct-review-select]")[0].Change("");
        _choices.References.Should().BeEmpty();
    }

    [Fact]
    public void API_Quality_Review_shows_the_choice_read_only_with_version_provenance_and_the_link_to_choose()
    {
        _choices.Choose("rest-1", "children-api@v2");
        var cut = Render<ApiReviewStoredContractSummary>(p => p.Add(x => x.Targets, _choices.Targets));
        cut.FindAll("select").Should().BeEmpty("choosing happens in Contract Testing only");
        cut.WaitForAssertion(() => cut.Find("[data-target-id=rest-1] [data-testid=aqr-stored-provenance]").TextContent.Should().Contain("From URL · http://localhost:5288/openapi.json · imported 2026-12-01"));
        cut.Find("[data-target-id=rest-1]").GetAttribute("data-contract-ref").Should().Be("children-api@v2");
        cut.Find("[data-target-id=rest-1] [data-testid=aqr-stored-value] strong").TextContent.Should().Be("Children API");
        cut.Find("[data-target-id=rest-1] [data-testid=aqr-stored-version]").TextContent.Should().Be("v2");
        cut.Find("[data-target-id=gql-1] [data-testid=aqr-stored-value]").TextContent.Trim().Should().Be("Runtime introspection / fallback schema");
        cut.Find("[data-testid=aqr-stored-choose]").GetAttribute("href").Should().Be(ApiReviewStoredContractSummary.ChooseHref).And.Be("api-quality-review?view=contracts&mode=review");

        _choices.Choose("rest-1", null); // cleared in Contract Testing
        cut.WaitForAssertion(() => cut.Find("[data-target-id=rest-1] [data-testid=aqr-stored-value]").TextContent.Trim().Should().Be("Published OpenAPI URL"));
    }

    [Theory]
    [InlineData("children-api@v2", "children-api", 2)]
    [InlineData("svc@v1@v12", "svc@v1", 12)]
    public void A_contract_reference_parses_to_key_and_version(string reference, string key, int version) =>
        ApiReviewStoredContractSummary.Parse(reference).Should().Be((key, version));

    [Fact]
    public void Local_data_reset_forgets_choices_and_services()
    {
        _choices.Choose("rest-1", "children-api@v1");
        _choices.ResetForLocalDataReset();
        _choices.References.Should().BeEmpty();
        _choices.Targets.Should().BeEmpty();
    }
}
