using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;
using E = BirkNext.TestPlanning.DpiaEvidenceStatus;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// The DPIA risk engine (2026-12-06): a risk's measures are checked against the source of the same import — Verified (production code and tests),
/// Partial (one of them), Not found, Contradicts (deployable source does the opposite), Not checkable (organisational, [AVKLARES …], no technical
/// control named) — and the residual risk credits the documented reduction only as far as the evidence supports it. Values of keys are never kept.
/// </summary>
public sealed class DpiaRiskEngineTests
{
    private static DpiaRiskEngine.Index Source(params (string Path, string Content)[] files) => new(DpiaRiskEngine.SourceOf(files));

    private static readonly (string, string) Screening = ("SkoleService/src/Api/SkjermingFilter.cs", "public class SkjermingFilter { bool Gradert(Person p) => p.Adressebeskyttelse != null; }");
    private static readonly (string, string) ScreeningTest = ("SkoleService/tests/Api.Tests/SkjermingFilterTests.cs", "public class SkjermingFilterTests { void Gradert_barn_skjules() {} }");
    private static readonly (string, string) Deletion = ("SkoleService/src/Worker/RetentionJob.cs", "public class RetentionJob { void Purge() {} }");

    [Theory]
    [InlineData("SkoleService/src/Api/Program.cs", true, DpiaRiskEngine.FileKind.Production)]
    [InlineData("SkoleService/tests/Api.Tests/X.cs", true, DpiaRiskEngine.FileKind.Test)]
    [InlineData("SkoleService/src/Api/appsettings.Local.json", true, DpiaRiskEngine.FileKind.Local)]
    [InlineData("SkoleService/src/Api/appsettings.Development.json", true, DpiaRiskEngine.FileKind.Local)]
    [InlineData("PersonService/docker-compose.yml", true, DpiaRiskEngine.FileKind.Local)]
    [InlineData("SkoleService/src/Api/appsettings.Qa.json", true, DpiaRiskEngine.FileKind.Production)]
    [InlineData("docs/analysis/dpia-kilder/del1.json", false, DpiaRiskEngine.FileKind.Production)]
    [InlineData("specs/001/contracts/api.json", false, DpiaRiskEngine.FileKind.Production)]
    [InlineData(".claude/skills/bufdir-dpia/scripts/build_docx.py", false, DpiaRiskEngine.FileKind.Local)]
    public void Source_files_are_production_test_or_local_and_documents_are_not_source(string path, bool source, DpiaRiskEngine.FileKind kind)
    {
        DpiaRiskEngine.IsSource(path).Should().Be(source);
        if (source) DpiaRiskEngine.KindOf(path).Should().Be(kind);
    }

    [Fact]
    public void Numbered_new_measures_are_items_with_their_owner_and_existing_measures_are_sentences()
    {
        var items = DpiaRiskEngine.Measures("1. Lage og teste slettingen når lagringstidene er bestemt (T-08). Tiltakseier: M2LB-utviklingsteamet.\n2. Avklare om MU har egen DPIA.\nTiltakseier: arkitekt.");
        items.Should().Equal(("Lage og teste slettingen når lagringstidene er bestemt (T-08).", "M2LB-utviklingsteamet"), ("Avklare om MU har egen DPIA.", "arkitekt"));

        var sentences = DpiaRiskEngine.Measures("Laget: skjermingen sjekkes i oppslaget. Lagringstid etter art. 6 nr. 4 gjelder. [AVKLARES: hvem. Utgangspunkt: X.] Data slettes.");
        sentences.Select(s => s.Statement).Should().Equal("Laget: skjermingen sjekkes i oppslaget.", "Lagringstid etter art. 6 nr. 4 gjelder.", "[AVKLARES: hvem. Utgangspunkt: X.]", "Data slettes.");
    }

    [Fact]
    public void A_control_in_code_and_tests_is_verified_in_code_only_is_partial_and_absent_is_not_found()
    {
        var source = Source(Screening, ScreeningTest, Deletion);

        DpiaRiskEngine.CheckMeasure("existing", "Laget: skjermingen sjekkes i selve oppslaget.", null, source)
            .Should().Match<DpiaMeasureCheck>(m => m.Status == E.Verified && m.ClaimedBuilt && m.Controls.Single().Control == "screening");
        DpiaRiskEngine.CheckMeasure("new", "Lage og teste slettingen (T-08).", null, source).Status.Should().Be(E.Partial);
        DpiaRiskEngine.CheckMeasure("new", "Erstatte barnets nummer med et pseudonym i leveransen.", null, source).Status.Should().Be(E.NotFound);
    }

    [Theory]
    [InlineData("Avklare om Meldingsutveksleren har egen lagringstid.")]
    [InlineData("Personvernombudet vurderer unntaket.")]
    [InlineData("[AVKLARES: produkteier bestemmer lagringstiden.]")]
    [InlineData("Lage informasjon tilpasset barnets alder.")]
    public void Decisions_routines_and_open_points_are_not_checkable(string measure) =>
        DpiaRiskEngine.CheckMeasure("new", measure, null, Source(Screening, Deletion)).Status.Should().Be(E.NotCheckable);

    [Fact]
    public void A_key_in_deployable_configuration_contradicts_and_its_value_is_never_kept()
    {
        const string Key = "0f3c2a9e-6b1d-4c7a-9f2e-1a2b3c4d5e6f";
        var source = Source(
            ("PersonService/src/Api/appsettings.json", $"{{ \"Person\": {{ \"ApiKey\": \"{Key}\" }} }}"),
            ("PersonService/src/Api/appsettings.Local.json", $"{{ \"ApiKey\": \"{Key}\" }}"),
            ("PersonService/src/Api/Program.cs", "var credential = new DefaultAzureCredential();"));

        var check = DpiaRiskEngine.CheckMeasure("new", "Bytte ut nøklene som ligger i kildekoden og slå på søk etter slike hemmeligheter (T-07).", null, source);

        check.Status.Should().Be(E.Contradicts);
        var secrets = check.Controls.Single(c => c.Control == "secrets");
        secrets.AgainstFiles.Should().Be(1, "the local development file is neither for nor against a measure");
        secrets.Against.Single().Path.Should().Be("PersonService/src/Api/appsettings.json");
        secrets.Against.Single().Text.Should().Contain("(value hidden)").And.NotContain(Key);
        System.Text.Json.JsonSerializer.Serialize(check).Should().NotContain(Key);
    }

    [Fact]
    public void An_identity_number_written_to_a_log_contradicts_a_measure_that_says_none_is_logged()
    {
        var source = Source(("Receiver/src/Handler.cs", "logger.LogInformation(\"Mottatt {Fodselsnummer}\", melding.Fodselsnummer);"));
        DpiaRiskEngine.CheckMeasure("existing", "M2LB lagrer ikke selve meldingene og logger ingen fødselsnummer.", null, source).Status.Should().Be(E.Contradicts);
    }

    [Theory]
    [InlineData(E.Verified, 1)]
    [InlineData(E.Partial, 2)]
    [InlineData(E.NotFound, 3)]
    [InlineData(E.Contradicts, 3)]
    [InlineData(E.NotCheckable, 1)]
    public void The_evidence_adjusted_probability_stays_between_the_documented_after_and_before_scores(E status, int expected) =>
        DpiaRiskLevels.Adjusted(before: 3, after: 1, status).Should().Be(expected);

    [Fact]
    public void A_risk_whose_new_measures_are_not_built_keeps_its_before_probability_and_says_why()
    {
        var risk = new DpiaRisk
        {
            Id = "PV-04", S = 5, K = 3, S2 = 1, K2 = 3,
            ExistingMeasures = "Lagringstiden kan stilles inn for hver type opplysning.",
            NewMeasures = "1. [AVKLARES: produkteier bestemmer lagringstiden.] Tiltakseier: produkteier.\n2. Erstatte nummeret med et pseudonym (T-08).",
        };
        var evidence = DpiaRiskEngine.Assess(risk, Source(Screening, Deletion));

        evidence.Status.Should().Be(E.NotFound);
        (evidence.S, evidence.K).Should().Be((5, 3));
        evidence.Reason.Should().Contain("not in the source");
        evidence.Measures.Select(m => (m.Origin, m.Status)).Should().Equal(("existing", E.Partial), ("new", E.NotCheckable), ("new", E.NotFound));
    }

    [Fact]
    public void Without_source_the_documents_are_unchanged()
    {
        var doc = new DpiaDocument { Id = "a", Risks = [new DpiaRisk { Id = "PV-01", S = 3, K = 5, S2 = 1, K2 = 5 }] };
        DpiaRiskEngine.Assess([doc], []).Single().Should().BeSameAs(doc);
    }

    [M2lbArchiveFact]
    public void The_real_m2lb_risks_are_checked_against_its_source_and_the_keys_in_deployable_configuration_are_found_by_path_only()
    {
        var bytes = File.ReadAllBytes(M2lbArchive.Path()!);
        var assessment = DpiaSourceReader.FromArchive(bytes).Single(d => d.Kind == DpiaDocumentKind.Assessment);

        assessment.SourceFiles.Should().BeGreaterThan(1000);
        assessment.Risks.Should().OnlyContain(r => r.Evidence != null);
        assessment.Risks.Should().OnlyContain(r => r.Evidence!.S >= r.S2 && r.Evidence.S <= Math.Max(r.S, r.S2));
        var pv11 = assessment.Risks.Single(r => r.Id == "PV-11").Evidence!;
        pv11.Status.Should().Be(E.Contradicts, "the DPIA says no passwords are used and asks for the keys in the source to be replaced; deployable appsettings hold an ApiKey");
        var against = pv11.Measures.SelectMany(m => m.Controls).Where(c => c.Control == "secrets").SelectMany(c => c.Against).ToList();
        against.Should().NotBeEmpty().And.OnlyContain(x => !x.Path.Contains(".Local.", StringComparison.OrdinalIgnoreCase) && x.Text.Contains("(value hidden)"));
        var pv01 = assessment.Risks.Single(r => r.Id == "PV-01").Evidence!;
        pv01.Measures.Where(m => m.Origin == "existing").Should().Contain(m => m.Status == E.Verified, "screening is in SkoleService code and tests");
    }
}
