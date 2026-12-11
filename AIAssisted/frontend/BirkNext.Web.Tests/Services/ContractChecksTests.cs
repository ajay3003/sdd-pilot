using BirkNext.ContractTesting;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-11: Contract Testing became API Quality Review's «Contract checks» tab: old links redirect, client copies are hidden by
/// default, and the static «From the source — no calls» compares a frontend schema copy with the service schema it mirrors.</summary>
public sealed class ContractChecksTests
{
    private static readonly Guid Snapshot = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static SourceContractCandidate File(string path, string type = "GraphQlSchema", string project = "m2lb", params string[] ops) =>
        new(Snapshot, DateTimeOffset.UtcNow, "src.zip", null, $"x:{path}", path, type, path, ops.Length, null) { ProjectKey = project, Operations = [.. ops] };

    [Theory]
    [InlineData(null, "api-quality-review?view=contracts")]
    [InlineData("", "api-quality-review?view=contracts")]
    [InlineData("?mode=coverage&project=m2lb", "api-quality-review?view=contracts&mode=coverage&project=m2lb")]
    [InlineData("?contract=children-api&view=tests&test=abc", "api-quality-review?view=contracts&contract=children-api&cview=tests&test=abc")]
    public void Old_links_redirect_to_the_tab_with_every_parameter_and_view_becomes_cview(string? oldQuery, string expected) =>
        ContractChecks.Redirect(oldQuery).Should().Be(expected);

    [Theory]
    [InlineData("Children/specs/openapi.yaml", true)]
    [InlineData("Children/autodoc/openapi.yaml", true)]
    [InlineData("Children/schema.graphql", true)]
    [InlineData("frontend/src/schema.graphql", false)]
    [InlineData("Children/schema-extension.graphql", false)]
    [InlineData("Children.Tests/snapshot.graphql", false)]
    public void Only_the_services_own_contracts_are_listed_by_default(string path, bool own) =>
        ContractChecks.IsServiceOwn(File(path)).Should().Be(own);

    [Fact]
    public void A_client_copy_is_compared_with_the_service_schema_sharing_most_operations()
    {
        var files = new[]
        {
            File("Children/schema.graphql", ops: ["query child", "query children", "mutation activate"]),
            File("Other/schema.graphql", ops: ["query child"]),
            File("frontend/src/schema.graphql", ops: ["query child", "query children", "query oldSearch"]),
            File("frontend/web/schema.graphql", ops: ["query child", "query children", "mutation activate"]),
        };
        var results = ContractDrift.Compare(files);
        results.Should().HaveCount(2);
        var drifted = results[0];
        drifted.Client.File.Should().Be("frontend/src/schema.graphql", "drifted copies come first");
        drifted.Service.File.Should().Be("Children/schema.graphql");
        drifted.InSync.Should().BeFalse();
        drifted.MissingInService.Should().Equal("query oldSearch");
        drifted.NotInClient.Should().Equal("mutation activate");
        results[1].InSync.Should().BeTrue();
    }

    [Fact]
    public void Copies_are_never_compared_across_projects_or_protocols_and_need_shared_operations()
    {
        var files = new[]
        {
            File("Children/schema.graphql", project: "other", ops: ["query child"]),
            File("Children/openapi.yaml", type: "OpenApi", ops: ["query child"]),
            File("Unrelated/schema.graphql", ops: ["query school"]),
            File("frontend/src/schema.graphql", ops: ["query child"]),
        };
        ContractDrift.Compare(files).Should().BeEmpty();
    }

    private static ContractTestView View(string op, BirkNext.ExecutionEvidence.ExecutionState? last, params ContractReadinessItem[] items) =>
        new(new ContractTestDefinition { Id = Guid.NewGuid(), ContractKey = "c", Operation = op, Name = op, Template = new() { Method = "GET", Path = "/" } },
            new(items.Any(i => i.State != ReadinessItemState.Ok) ? ContractTestReadinessState.NotReady : ContractTestReadinessState.Ready, [.. items], []), null,
            last is { } state ? new(Guid.NewGuid(), Guid.NewGuid(), state, state == BirkNext.ExecutionEvidence.ExecutionState.Passed ? 200 : 500, DateTimeOffset.UtcNow, null, null, []) : null);

    [Fact]
    public void Results_are_rows_per_test_grouped_per_API_area_failures_first()
    {
        var barn = new ContractReadinessItem("API area", ReadinessItemState.Ok, "Barn (barn): signed-in user.");
        var tests = new[]
        {
            View("GET /a", BirkNext.ExecutionEvidence.ExecutionState.Passed, barn),
            View("GET /b", BirkNext.ExecutionEvidence.ExecutionState.Failed, barn),
            View("GET /c", null, new ContractReadinessItem("Test Data", ReadinessItemState.Missing, "Select a dataset.")),
        };
        var groups = ContractRunPresentation.Results(tests);
        groups.Select(g => g.Area).Should().Equal("Barn (barn)", ContractRunPresentation.NoArea);
        groups[0].Rows.Select(r => r.Outcome).Should().Equal(ContractRunPresentation.Outcome.Failed, ContractRunPresentation.Outcome.Passed);
        groups[0].Rows[0].Why.Should().Contain("did not match the contract").And.Contain("HTTP 500");
        groups[0].Rows[0].Href.Should().StartWith("execution-results?run=");
        groups[1].Rows.Single().Should().Match<ContractRunPresentation.Row>(r => r.Outcome == ContractRunPresentation.Outcome.NotRun && r.Why == "Test Data: Select a dataset." && r.Href == null);
    }

    [Fact]
    public void Sign_in_per_API_area_says_what_is_missing_and_a_big_run_asks_first()
    {
        var tests = new[]
        {
            View("GET /a", null, new ContractReadinessItem("API area", ReadinessItemState.Ok, "Barn (barn): signed-in user."), new ContractReadinessItem("Authentication", ReadinessItemState.Ok, "Attended session.")),
            View("GET /m", null, new ContractReadinessItem("API area", ReadinessItemState.Missing, "Maskin (machine): needs client credentials.")),
        };
        var signIns = ContractRunPresentation.SignIns(tests);
        signIns.Should().HaveCount(2);
        signIns.Single(g => g.Area == "Barn (barn)").Should().Match<ContractRunPresentation.SignInGroup>(g => g.Ok && g.SignIn == "Attended session.");
        signIns.Single(g => g.Area == "Maskin (machine)").Should().Match<ContractRunPresentation.SignInGroup>(g => !g.Ok && g.SignIn.Contains("client credentials"));

        ContractRunPresentation.NeedsConfirmation(ContractRunPresentation.ConfirmAbove).Should().BeFalse();
        ContractRunPresentation.NeedsConfirmation(ContractRunPresentation.ConfirmAbove + 1).Should().BeTrue();
        ContractRunPresentation.ConfirmMessage(12, "QA", 2).Should().Be("This sends 12 requests to QA, in 2 API areas. What was sent and received is saved in Execution Results.");
        ContractRunPresentation.RunDisabledReason(false, false, 3).Should().Contain("Target Environment");
        ContractRunPresentation.RunDisabledReason(false, true, 0).Should().Contain("Select at least one");
        ContractRunPresentation.RunDisabledReason(true, true, 3).Should().Contain("in progress");
        ContractRunPresentation.RunDisabledReason(false, true, 3).Should().BeNull();
    }
}
