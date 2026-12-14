using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using FluentAssertions;
using Xunit;

namespace BirkNext.E2E.Generator.Tests;

/// <summary>Phase 3: operations from the imported source → proposed flows «Forslag fra kode». Reads only; ids feed on as variables.</summary>
public sealed class HeadlessE2eCodeProposerTests
{
    private static readonly HeadlessE2eSourceOperation Search = new("graphql:/api/person:searchBarn", "GraphQL-skjema (person)", "/api/person", true, "POST", "/api/person/graphql",
        "query", "searchBarn", [new("birkId", "String", true)], ["barnRegistreringId", "birkId"], true, "Person/schema.graphql");
    private static readonly HeadlessE2eSourceOperation GetBarn = new("graphql:/api/person:getBarn", "GraphQL-skjema (person)", "/api/person", true, "POST", "/api/person/graphql",
        "query", "getBarn", [new("barnRegistreringId", "UUID", true)], ["barnRegistreringId", "birkId", "name"], false, "Person/schema.graphql");
    private static readonly HeadlessE2eSourceOperation Tjenester = new("openapi:/api/tjeneste:GET /api/tjeneste/barn/{barnId}", "OpenAPI (tjeneste)", "/api/tjeneste", false, "GET",
        "/api/tjeneste/barn/{barnId}", "GET", "tjenesterForBarn", [new("barnId", "uuid", true)], ["id"], true, "Tjeneste/openapi.json");
    private static readonly HeadlessE2eSourceOperation Lagre = new("graphql:/api/person:updateBarn", "GraphQL-skjema (person)", "/api/person", true, "POST", "/api/person/graphql",
        "mutation", "updateBarn", [new("input", "BarnInput", true)], ["barnRegistreringId"], false, "Person/schema.graphql");

    private static readonly IReadOnlyList<HeadlessE2eTestDataCandidate> Data =
    [
        new("{testdata:qa-testbarn/anand-ordinaert/birkId}", "qa-testbarn/anand-ordinaert", "birkId", "Testbarnets BirkId", "B022-0059", true),
        new("{testdata:qa-testbarn/anand-ordinaert/barnRegistreringId}", "qa-testbarn/anand-ordinaert", "barnRegistreringId", "Testbarnets id", "x", true),
    ];

    [Fact]
    public void A_page_becomes_a_chain_where_the_returned_id_feeds_the_next_calls_and_the_mutation_is_refused()
    {
        var page = new HeadlessE2eSourcePage("BarnProfilePage", "Pages/BarnProfilePage.razor", [Search.Id, Lagre.Id, GetBarn.Id, Tjenester.Id]);
        var proposal = HeadlessE2eCodeProposer.ProposePage("hl-e2e:barnprofilepage", page, [Search, GetBarn, Tjenester, Lagre], Data);

        proposal.Refused.Should().ContainSingle(r => r.CallId == Lagre.Id && r.Reason.Contains("mutation"));
        var flow = proposal.Flow!.ToFlow();
        flow.Steps.Select(s => s.OperationName ?? s.Path).Should().Equal("SearchBarn", "GetBarn", "/api/tjeneste/barn/{var:barnId}");
        flow.Steps[0].VariablesJson.Should().Be("""{"birkId":"{input:child.birkId}"}""", "the first argument is bound to Test Data by name");
        flow.Steps[0].Captures.Select(c => (c.Name, c.Path)).Should().Contain(("barnRegistreringId", "data.searchBarn[0].barnRegistreringId"));
        flow.Steps[1].VariablesJson.Should().Be("""{"barnRegistreringId":"{var:barnRegistreringId}"}""");
        flow.Steps[1].Checks.Should().Contain(c => c.Kind == E2eCheckKind.EqualsValue && c.Expected == "{var:barnRegistreringId}");
        flow.Inputs.Select(i => i.Key).Should().Equal("child.birkId");
        flow.Steps.Should().OnlyContain(s => s.Origin.StartsWith("Source:"));
        HeadlessE2eGenerator.ValidateFlow(flow, null).Should().BeEmpty();
        E2eReadOnlyRule.Violations(flow).Should().BeEmpty();
    }

    [Fact]
    public void A_synthesized_document_has_the_arguments_and_the_scalar_fields_of_the_result()
    {
        var step = HeadlessE2eCodeProposer.ProposeOperation("hl-e2e:getbarn", GetBarn, Data).Flow!.ToFlow().Steps.Single();
        step.Document.Should().Be("query GetBarn($barnRegistreringId: UUID!) {\n    getBarn(barnRegistreringId: $barnRegistreringId) {\n        barnRegistreringId\n        birkId\n        name\n    }\n}");
        step.Checks.Should().Contain(c => c.Kind == E2eCheckKind.EqualsValue && c.Path == "data.getBarn.barnRegistreringId" && c.Expected == "{input:child.barnRegistreringId}");
    }

    [Fact]
    public void Only_a_mutation_gives_no_flow_and_an_unbound_argument_is_named_for_the_tester()
    {
        HeadlessE2eCodeProposer.ProposeOperation("hl-e2e:lagre", Lagre, Data).Flow.Should().BeNull();
        var lonely = GetBarn with { Arguments = [new("sakId", "UUID", true)] };
        var proposal = HeadlessE2eCodeProposer.ProposeOperation("hl-e2e:sak", lonely, Data);
        proposal.Flow!.Inputs.Single().TestDataReference.Should().BeEmpty();
        proposal.Notes.Should().Contain(n => n.Contains("uten Test Data"));
        HeadlessE2eCodeProposer.Refusal(Tjenester with { Method = "DELETE" }).Should().Contain("endrer data");
    }

    [Fact]
    public void A_negative_step_uses_a_value_that_never_exists_and_expects_an_empty_answer()
    {
        var negatives = new[] { new HeadlessE2eTestDataCandidate("{testdata:negative-verdier/ukjent-barn/birkId}", "negative-verdier/ukjent-barn", "birkId", "BirkId som aldri finnes", "B000-0000", false) };
        var step = HeadlessE2eCodeProposer.NegativeStep(Search, negatives, out var input)!;
        input!.TestDataReference.Should().Be("{testdata:negative-verdier/ukjent-barn/birkId}");
        step.Step.Expect!.Kind.Should().Be(E2eExpectKind.NotFoundOrEmpty);
        step.Checks.Single().Check.Kind.Should().Be(E2eCheckKind.CountEquals);
    }

    [Fact]
    public void The_signature_changes_when_the_operation_changes()
    {
        GetBarn.Signature.Should().Be(GetBarn.Signature);
        (GetBarn with { ResultFields = ["barnRegistreringId"] }).Signature.Should().NotBe(GetBarn.Signature);
    }
}
