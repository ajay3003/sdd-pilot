using BirkNext.Integrations;
using BirkNext.TestData;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-06: «Kjør alle Kode 6/7-tester» builds its runtime context from the seeded Test Data and the active Target Environment.</summary>
public sealed class Kode67QuickRunTests
{
    private static TestDataTypedEntry E(string name, string value) => new(name, TestDataPrimitive.String, value);

    private static TestDataResourceView Children() => new()
    {
        Alias = Kode67QuickRun.ChildrenAlias,
        Content = new TestDataResourceContent
        {
            Kind = TestDataResourceKind.Dataset,
            Rows =
            [
                new("kode6", [E("birkId", "B999-9606"), E("barnRegistreringId", "c6c6c6c6-0b67-4c06-8a06-b999c6c69606"), E("sikkerhetsnivaaKode", "3")]),
                new("kode7", [E("birkId", "B999-9607"), E("barnRegistreringId", "c7c7c7c7-0b67-4c07-8a07-b999c7c79607"), E("sikkerhetsnivaaKode", "2")]),
                new("skjult", [E("birkId", "B999-9601"), E("barnRegistreringId", "c1c1c1c1-0b67-4c01-8a01-b999c1c19601"), E("sikkerhetsnivaaKode", "1")]),
                new("ugradert", [E("birkId", "B999-9600"), E("barnRegistreringId", "c0c0c0c0-0b67-4c00-8a00-b999c0c09600"), E("sikkerhetsnivaaKode", "0")]),
            ],
        },
    };

    private static TestDataResourceView Handlers() => new()
    {
        Alias = Kode67QuickRun.CaseHandlersAlias,
        Content = new TestDataResourceContent
        {
            Kind = TestDataResourceKind.Dataset,
            Rows =
            [
                new(Kode67QuickRun.AuthorizedRow, [E("brukerId", "aaaa9600-0b67-4a0a-8a0a-5a5a5a5a960a")]),
                new(Kode67QuickRun.UnauthorizedRow, [E("brukerId", "bbbb9600-0b67-4b0b-8b0b-5b5b5b5b960b")]),
            ],
        },
    };

    private static FrontendAnalysisProfile Profile(FrontendEnvironmentType type, string? endpoint) =>
        new() { Id = "p1", Name = "M2LB lokal", EnvironmentType = type, GraphQlEndpoint = endpoint };

    [Fact]
    public void Local_M2LB_is_ready_with_one_child_per_level_and_case_handler_ids_as_development_tokens()
    {
        var plan = Kode67QuickRun.Build(Profile(FrontendEnvironmentType.Local, "http://localhost:5100/api/person/graphql/"), Children(), Handlers());

        plan.CanRun.Should().BeTrue();
        plan.LocalDevelopmentLogin.Should().BeTrue();
        plan.Context!.Environment.Should().Be("DEV");
        plan.Context.GraphQlEndpoint.Should().Be("http://localhost:5100/api/person/graphql");
        plan.Context.TestChildren.Select(c => c.Nivaa).Should().BeEquivalentTo([0, 1, 2, 3]);
        plan.Context.TestChildren.Single(c => c.Nivaa == 3).BirkId.Should().Be("B999-9606");
        plan.Context.Validate().Should().BeNull();
        plan.Context.ApprovedByTestLead.Should().BeFalse("approval is the person's click, never part of the seed");
        plan.AuthorizedToken.Should().Be("aaaa9600-0b67-4a0a-8a0a-5a5a5a5a960a");
        plan.UnauthorizedToken.Should().Be("bbbb9600-0b67-4b0b-8b0b-5b5b5b5b960b");
    }

    [Fact]
    public void A_real_QA_environment_needs_tokens_from_a_person_and_never_uses_ids_as_tokens()
    {
        var plan = Kode67QuickRun.Build(Profile(FrontendEnvironmentType.QA, "https://m2lbqa.example.test/api/person/graphql"), Children(), Handlers());

        plan.CanRun.Should().BeTrue();
        plan.LocalDevelopmentLogin.Should().BeFalse();
        plan.AuthorizedToken.Should().BeNull();
        plan.UnauthorizedToken.Should().BeNull();
        plan.Steps.Single(s => s.Key == "innlogging").State.Should().Be(Kode67QuickRun.StepState.KreverHandling);
    }

    [Fact]
    public void Production_missing_endpoint_or_deleted_seed_data_are_named_and_block_the_run()
    {
        Kode67QuickRun.Build(Profile(FrontendEnvironmentType.Production, "https://m2lb.example.test/api/person/graphql"), Children(), Handlers())
            .Steps.Single(s => s.Key == "miljo").State.Should().Be(Kode67QuickRun.StepState.Mangler);
        Kode67QuickRun.Build(Profile(FrontendEnvironmentType.QA, null), Children(), Handlers()).CanRun.Should().BeFalse();
        var noData = Kode67QuickRun.Build(Profile(FrontendEnvironmentType.QA, "https://m2lbqa.example.test/graphql"), null, null);
        noData.CanRun.Should().BeFalse();
        noData.Steps.Where(s => s.State == Kode67QuickRun.StepState.Mangler).Select(s => s.Key).Should().BeEquivalentTo(["barn", "saksbehandlere"]);
        noData.Steps.Where(s => s.State == Kode67QuickRun.StepState.Mangler).Should().OnlyContain(s => s.Detail.Contains("Test Data → «Restore built-in defaults»"),
            "the Norwegian text names the real English button");
        Kode67QuickRun.Build(null, Children(), Handlers()).CanRun.Should().BeFalse();
    }

    [Fact]
    public void The_summary_counts_live_checks_in_Norwegian()
    {
        var result = new ClassificationReviewResult
        {
            Live = new ClassificationLiveEvidence
            {
                State = IntegrationEvidenceState.Available,
                Observations = [new() { State = ClassificationState.Pass }, new() { State = ClassificationState.Pass }, new() { State = ClassificationState.Fail }],
            },
        };
        Kode67QuickRun.Summary(result).Should().Be("Ferdig med feil: 3 sjekker – 2 bestått, 1 feilet. Kjøringen er lagret i historikken.");
        Kode67QuickRun.Summary(new ClassificationReviewResult { Live = new ClassificationLiveEvidence { Reason = "Ingen token." } })
            .Should().StartWith("Kjøringen er lagret, men ingen live-sjekker ble gjort");
    }
}
