using System.IO.Compression;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-06 (DPIA explorer): the DPIA and risk documents of an import — a DPIA from its source JSON (the bufdir-dpia skill's del1/del2/vedlegg1),
/// DPIA reviews and ROS/risk analyses in Markdown — are read at import, kept per project, and linked to the testplan cases that verify the findings.
/// Only what the documents say is read; skill templates (.claude/) and unrelated files are not counted.
/// </summary>
public sealed class DpiaSourceReaderTests
{
    private const string Del1 = """
        {
          "part": "Del 1 – Innledende vurdering",
          "title": "DPIA for Skolenærvær",
          "meta": { "Behandlingsansvarlig": "Bufdir", "Versjon": "0.3" },
          "intro": ["Løsningen behandler fravær. [AVKLARES med jurist]"],
          "sections": [
            { "heading": "1. Formål", "level": 1, "blocks": [
              { "type": "p", "text": "Følge opp fravær." },
              { "type": "qa", "rows": [["Hvem?", "Skoler"], ["Hva?", "Fravær"]] },
              { "type": "table", "columns": ["Felt", "Kilde"], "rows": [["Navn", "Folkeregisteret"]] }
            ] }
          ],
          "open_questions": ["Hvor lenge lagres data? Referanser: OQ-01, DEC-02", "Hvem har tilgang?"]
        }
        """;

    private const string Vedlegg1 = """
        {
          "part": "Vedlegg 1 – Risikoanalyse",
          "risks": [
            { "id": "PV-01", "scenario": "Uautorisert tilgang", "omrade": "Konfidensialitet", "s": 4, "k": 4, "s2": 2, "k2": 4, "nye_tiltak": "Tilgangsstyring" },
            { "id": "PV-02", "scenario": "Feil data", "omrade": "Integritet", "s": 2, "k": 3, "s2": 1, "k2": 3 },
            { "id": "PV-03", "scenario": "For lang lagring", "omrade": "Lagringsbegrensning", "s": 3, "k": 2, "s2": 1, "k2": 2 }
          ],
          "restrisiko": "Akseptabel etter tiltak."
        }
        """;

    private const string Review = """
        # DPIA-gjennomgang Skolenærvær

        **Dato**: 2026-11-30

        ## Overview

        | ID | Finding | Severity | Status | Action |
        |----|---------|----------|--------|--------|
        | DP-01 | Lagringstid | High | Reported | Fastsett lagringstid |
        | DP-02 | Logging | Low | Verified | Ingen |

        ## DP-01: Lagringstid er ikke fastsatt
        **In short**: Data lagres uten sletteregel (PV-03).

        Mer tekst.

        ## DP-02: Logging av oppslag
        Oppslag logges.
        """;

    private const string Ros = """
        # ROS-analyse

        | ID | Risiko | Område | S | K | S2 | K2 |
        |----|--------|--------|---|---|----|----|
        | R-01 | Nedetid | Tilgjengelighet | 3 | 4 | 2 | 3 |
        | R-02 | Datatap | Integritet | 2 | 5 | 1 | 5 |
        """;

    private static List<DpiaDocument> ReadSynthetic() => DpiaSourceReader.Read([
        ("docs/analysis/dpia-kilder/del1.json", Del1),
        ("docs/analysis/dpia-kilder/vedlegg1.json", Vedlegg1),
        ("docs/analysis/skolenaervaer-code-review-dpia.md", Review),
        ("docs/ros-analyse.md", Ros),
        (".claude/skills/bufdir-dpia/references/vedlegg1-risikoanalyse.md", Ros),
        ("specs/001/contracts/cross-module-pairs.md", Ros),
        ("docs/analysis/settings.json", Vedlegg1),
    ]);

    [Fact]
    public void Dpia_source_json_in_a_dpia_folder_is_one_assessment_with_sections_questions_and_risks()
    {
        var doc = ReadSynthetic().Single(d => d.Kind == DpiaDocumentKind.Assessment);

        doc.Title.Should().Be("DPIA for Skolenærvær");
        doc.Paths.Should().BeEquivalentTo("docs/analysis/dpia-kilder/del1.json", "docs/analysis/dpia-kilder/vedlegg1.json");
        doc.Meta.Should().Contain(new KeyValuePair<string, string>("Behandlingsansvarlig", "Bufdir"));
        doc.Sections.Should().ContainSingle().Which.Blocks.Select(b => b.Type).Should().Equal("p", "qa", "table");
        doc.OpenQuestions.Should().HaveCount(2).And.OnlyContain(q => q.Part == "Del 1 – Innledende vurdering");
        doc.Risks.Select(r => r.Id).Should().Equal("PV-01", "PV-02", "PV-03");
        doc.Risks[0].Should().Match<DpiaRisk>(r => r.S == 4 && r.K == 4 && r.S2 == 2 && r.K2 == 4 && r.Area == "Konfidensialitet" && r.NewMeasures == "Tilgangsstyring");
        doc.ResidualRisk.Should().Be("Akseptabel etter tiltak.");
        doc.Clarifications.Should().Be(1);
    }

    [Fact]
    public void A_review_reads_findings_with_the_overview_tables_severity_status_and_action()
    {
        var doc = ReadSynthetic().Single(d => d.Kind == DpiaDocumentKind.Review);

        doc.Findings.Select(f => f.Id).Should().Equal("DP-01", "DP-02");
        var first = doc.Findings[0];
        first.Title.Should().Be("Lagringstid er ikke fastsatt");
        first.Severity.Should().Be("High");
        first.Status.Should().Be("Reported");
        first.Action.Should().Be("Fastsett lagringstid");
        first.Summary.Should().Be("Data lagres uten sletteregel (PV-03).");
        first.Risks.Should().Equal("PV-03");
        doc.Meta.Should().Contain(new KeyValuePair<string, string>("Dato", "2026-11-30"));
    }

    [Fact]
    public void A_ros_analysis_reads_risks_from_a_table_with_probability_and_consequence()
    {
        var doc = ReadSynthetic().Single(d => d.Kind == DpiaDocumentKind.RiskAnalysis);

        doc.Paths.Should().Equal("docs/ros-analyse.md");
        doc.Risks.Select(r => (r.Id, r.Area, r.S, r.K, r.S2, r.K2)).Should().Equal(("R-01", "Tilgjengelighet", 3, 4, 2, 3), ("R-02", "Integritet", 2, 5, 1, 5));
    }

    [Theory]
    [InlineData(".claude/skills/bufdir-dpia/references/vedlegg1-risikoanalyse.md", false)]
    [InlineData("specs/001/contracts/cross-module-pairs.md", false)]
    [InlineData("docs/risks.md", true)]
    [InlineData("docs/skolenaervaer-dpia.md", true)]
    [InlineData("docs/PVK_vurdering.md", true)]
    [InlineData("docs/prosess.md", false)]
    public void Risk_markdown_is_recognised_by_a_word_in_its_file_name(string path, bool expected) =>
        DpiaSourceReader.IsRiskMarkdown(path).Should().Be(expected);

    [Theory]
    [InlineData("docs/analysis/dpia-kilder/del1.json", true)]
    [InlineData("docs/analysis/settings.json", false)]
    [InlineData(".claude/skills/bufdir-dpia/dpia/x.json", false)]
    [InlineData("src/node_modules/dpia/package.json", false)]
    public void Dpia_json_must_sit_in_a_dpia_folder_outside_tooling_folders(string path, bool expected) =>
        DpiaSourceReader.IsDpiaJson(path).Should().Be(expected);

    [Fact]
    public void Exactly_the_three_documents_are_read_and_their_ids_are_stable()
    {
        var docs = ReadSynthetic();
        docs.Should().HaveCount(3);
        docs.Select(d => d.Id).Should().OnlyHaveUniqueItems();
        ReadSynthetic().Select(d => d.Id).Should().Equal(docs.Select(d => d.Id));
    }

    [Fact]
    public void Findings_are_linked_to_the_testplan_cases_whose_section_source_is_in_the_same_document()
    {
        var review = DpiaSourceReader.Read([("docs/analysis/skolenaervaer-code-review-dpia.md", "# R\n\n## DP-19: Tilgang på felt- og radnivå\nTekst.\n\n## DP-99: Ukjent\nTekst.\n")]).Single();
        var other = review with { Paths = ["docs/other-dpia.md"] };

        var links = DpiaSourceReader.CasesFor(review, PermanentTestPlans.All);
        links.Should().Contain(l => l.FindingId == "DP-19" && l.CaseId == "SI-16" && l.PlanKey == "m2lb-sikkerhetstest");
        links.Should().NotContain(l => l.FindingId == "DP-99");
        DpiaSourceReader.CasesFor(other, PermanentTestPlans.All).Should().BeEmpty("a finding id alone is not evidence: the case's source must be this document");
    }

    [Fact]
    public void An_archive_is_read_and_a_broken_archive_gives_none()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, content) in new[] { ("repo/docs/analysis/dpia-kilder/vedlegg1.json", Vedlegg1), ("repo/docs/ros.md", Ros) })
            {
                using var w = new StreamWriter(zip.CreateEntry(path).Open());
                w.Write(content);
            }
        DpiaSourceReader.FromArchive(buffer.ToArray()).Select(d => d.Kind).Should().BeEquivalentTo([DpiaDocumentKind.Assessment, DpiaDocumentKind.RiskAnalysis]);
        DpiaSourceReader.FromArchive([1, 2, 3]).Should().BeEmpty();
    }

    [Fact]
    public void The_store_keeps_one_file_per_project()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dpia-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new DpiaSourceStore(dir);
            store.Read("m2lb").Should().BeNull();
            store.Save(new DpiaProjectSources("m2lb", DateTimeOffset.UtcNow, ReadSynthetic()));
            store.Read("m2lb")!.Documents.Should().HaveCount(3);
            store.Read("other").Should().BeNull();
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [M2lbArchiveFact]
    public void The_real_m2lb_archive_has_one_assessment_and_one_review_and_skill_templates_are_not_counted()
    {
        var docs = DpiaSourceReader.FromArchive(File.ReadAllBytes(M2lbArchive.Path()!));

        docs.Should().HaveCount(2);
        var assessment = docs.Single(d => d.Kind == DpiaDocumentKind.Assessment);
        assessment.Risks.Should().HaveCount(15);
        assessment.Risks.Should().OnlyContain(r => r.S > 0 && r.K > 0 && r.S2 > 0 && r.K2 > 0);
        assessment.OpenQuestions.Should().NotBeEmpty();
        var review = docs.Single(d => d.Kind == DpiaDocumentKind.Review);
        review.Findings.Should().HaveCount(27);
        review.Findings.Where(f => f.Severity is not null).Should().NotBeEmpty();
        DpiaSourceReader.CasesFor(review, PermanentTestPlans.All).Should().Contain(l => l.FindingId == "DP-19" && l.CaseId == "SI-16");
        docs.SelectMany(d => d.Paths).Should().NotContain(p => p.Contains(".claude/"));
    }
}
