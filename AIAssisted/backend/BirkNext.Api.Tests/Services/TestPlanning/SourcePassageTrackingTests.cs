using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-06: «Kildegrunnlag» beyond acceptance scenarios — success criteria (where the performance, security, privacy and accessibility targets
/// are) and document sections (DPIA findings) are read at import and compared with the version a case was written against; the update flow
/// (Detect → Propose → Decide → new baseline) proposes the case's changed numbers or a newer plan definition, and applies nothing by itself.
/// </summary>
public sealed class SourcePassageTrackingTests
{
    private const string Spec = "SkoleService/specs/001-skoleservice/spec.md";
    private const string Dpia = "docs/analysis/skolenaervaer-code-review-dpia.md";

    private const string SpecText = """
        # Feature

        ## Success Criteria

        - **SC-001**: Alle rapporter får et utfall.
        - **SC-010**: 95 % av rapportene besvares innen 5 sekunder
          ved 10 000 rapporter per periode.
        ~~- **SC-011**: Fjernet kriterium.~~
        - **SC-012**: Ingen tapte meldinger.

        ```
        - **SC-099**: i en kodeblokk
        ```
        """;

    private const string DpiaText = """
        # DPIA-gjennomgang

        ## DP-19: Tilgang på felt- og radnivå
        Graderte felter skal skjules.

        ### Detaljer
        Mer tekst.

        ## DP-22: Kryptering
        Holdte identifikatorer krypteres.
        """;

    [Fact]
    public void Success_criteria_are_read_with_their_continuation_lines_and_struck_or_fenced_ones_are_skipped()
    {
        var criteria = SourcePassageReader.Criteria(SpecText);
        criteria.Select(c => c.Id).Should().Equal("SC-001", "SC-010", "SC-012");
        criteria.Single(c => c.Id == "SC-010").Text.Should().Be("95 % av rapportene besvares innen 5 sekunder ved 10 000 rapporter per periode.");
    }

    [Fact]
    public void Sections_are_identified_by_the_id_their_heading_starts_with_and_run_to_the_next_heading_of_the_same_level()
    {
        var sections = SourcePassageReader.Sections(DpiaText);
        sections.Select(s => s.Id).Should().Contain(["DP-19", "Detaljer", "DP-22"]);
        sections.Single(s => s.Id == "DP-19").Text.Should().Contain("Graderte felter").And.Contain("Mer tekst", "a sub-heading belongs to its section");
        sections.Single(s => s.Id == "DP-19").Text.Should().NotContain("Kryptering");
    }

    [Fact]
    public void Capture_keeps_criteria_of_every_spec_and_sections_only_of_tracked_documents_matched_at_the_end_of_the_path()
    {
        var tracked = new HashSet<string> { SourcePassageReader.NormalPath(Dpia) };
        var docs = SourcePassageReader.Capture(
        [
            ("M2LB-main/" + Spec, SpecText),
            ("M2LB-main/" + Dpia, DpiaText),
            ("M2LB-main/docs/other.md", DpiaText),
        ], tracked);
        docs.Should().HaveCount(2, "an untracked document without criteria is not kept");
        docs.Single(d => d.Path.EndsWith("spec.md")).Criteria.Should().HaveCount(3);
        docs.Single(d => d.Path.EndsWith("dpia.md")).Sections.Should().Contain(s => s.Id == "DP-22");
        docs.SelectMany(d => d.Criteria.Concat(d.Sections)).Should().OnlyContain(p => p.Fingerprint != null);
    }

    private static DocumentCheckContext Context(string specText, string dpiaText) =>
        new(null, new ProjectPassages("import:x", DateTimeOffset.UtcNow, SourcePassageReader.Capture([(Spec, specText), (Dpia, dpiaText)],
            new HashSet<string> { SourcePassageReader.NormalPath(Dpia) })), new HashSet<string> { SourcePassageReader.NormalPath(Dpia) });

    private static TestCaseDraft PerformanceCase(string acceptance = "95 % besvart innen 5 sekunder") => new()
    {
        Source = new ScenarioReference { ScenarioId = "manual:yt-01", Kind = ScenarioSourceKind.Manual },
        Generated = new TestCaseContent { Title = "YT-01 Rapportinntak under last", Purpose = "Verifisere 5 sekunder for 95 %.", Steps = ["Kjør lasttesten."] },
        Edits = new TestCaseEdits
        {
            Steps = ["Kjør lasttesten med 10 000 rapporter.", "Mål svartiden."], StepExpected = ["Testen kjører.", "95 % er besvart innen 5 sekunder."],
            Performance = new PerformanceCaseDetails { Subtype = PerformanceTestSubtype.Load, AcceptanceCriteria = acceptance, Workload = "10 000 rapporter", ThresholdSource = "SC-010 i " + Spec },
        },
        // A definition criterion in the case's specification (where its threshold id SC-010 is read) and a DPIA finding.
        DocumentLinks =
        [
            new CaseDocumentLink { Ref = CaseDocumentLink.RefOf(CaseDocumentLinkKind.Section, Dpia, "DP-19"), Kind = CaseDocumentLinkKind.Section, Path = Dpia, Id = "DP-19", Origin = "definition" },
            new CaseDocumentLink { Ref = CaseDocumentLink.RefOf(CaseDocumentLinkKind.Criterion, Spec, "SC-001"), Kind = CaseDocumentLinkKind.Criterion, Path = Spec, Id = "SC-001", Origin = "definition" },
        ],
    };

    private static TestPlanDraft Plan(TestCaseDraft c) => new() { ProjectKey = "import:x", Cases = [c] };

    [Fact]
    public void A_performance_case_follows_the_criterion_its_thresholds_name_and_a_changed_number_is_detected_after_the_baseline()
    {
        var c = PerformanceCase();
        var stamped = TestPlanSuggestionService.StampBaselines(Plan(c), Context(SpecText, DpiaText)).Cases[0];
        stamped.DocumentLinks!.Select(l => l.Id).Should().Contain(["DP-19", "SC-001", "SC-010"]);
        stamped.DocumentLinks!.Should().OnlyContain(l => l.BaselineFingerprint != null, "every passage found gets its baseline on write");

        var unchanged = TestPlanSuggestionService.CheckDocuments(stamped, Context(SpecText, DpiaText))!;
        unchanged.Should().OnlyContain(l => l.Compared && l.Found && !l.NeedsReview);

        var changedSpec = SpecText.Replace("innen 5 sekunder", "innen 3 sekunder");
        var after = TestPlanSuggestionService.CheckDocuments(stamped, Context(changedSpec, DpiaText))!;
        after.Single(l => l.Id == "SC-010").Changed.Should().BeTrue();
        after.Single(l => l.Id == "SC-001").NeedsReview.Should().BeFalse();
        after.Single(l => l.Id == "DP-19").NeedsReview.Should().BeFalse();
    }

    [Fact]
    public void A_passage_the_source_no_longer_has_is_gone_and_an_import_without_passages_is_not_compared_never_changed()
    {
        var c = PerformanceCase();
        var stamped = TestPlanSuggestionService.StampBaselines(Plan(c), Context(SpecText, DpiaText)).Cases[0];
        var gone = TestPlanSuggestionService.CheckDocuments(stamped, Context(SpecText, DpiaText.Replace("## DP-19: Tilgang på felt- og radnivå", "## Annet")))!;
        gone.Single(l => l.Id == "DP-19").Gone.Should().BeTrue();
        gone.Single(l => l.Id == "DP-19").NeedsReview.Should().BeTrue();

        var none = TestPlanSuggestionService.CheckDocuments(stamped, DocumentCheckContext.None)!;
        none.Should().OnlyContain(l => !l.Compared && !l.NeedsReview);
    }

    [Fact]
    public void The_proposal_replaces_only_the_numbers_the_source_changed_and_applying_it_changes_text_fields_only()
    {
        var c = PerformanceCase();
        var stamped = TestPlanSuggestionService.StampBaselines(Plan(c), Context(SpecText, DpiaText)).Cases[0];
        var read = stamped with { DocumentLinks = TestPlanSuggestionService.CheckDocuments(stamped, Context(SpecText.Replace("innen 5 sekunder", "innen 3 sekunder"), DpiaText)) };

        var review = SourceChangeProposals.Review(read);
        review.Pending.Should().BeTrue();
        review.Numbers.Should().Equal(new SourceChangeNumber("5", "3"));
        review.Proposals.Select(p => p.Field).Should().Contain(["purpose", "expected:1", "perf:acceptance"]);
        review.Proposals.Should().NotContain(p => p.Field == "perf:workload", "10 000 did not change");

        var edits = SourceChangeProposals.Apply(read, review);
        edits.Performance!.AcceptanceCriteria.Should().Be("95 % besvart innen 3 sekunder");
        edits.Performance.Workload.Should().Be("10 000 rapporter");
        edits.StepExpected![1].Should().Be("95 % er besvart innen 3 sekunder.");
        edits.Purpose.Should().Be("Verifisere 3 sekunder for 95 %.");
        edits.Title.Should().BeNull("the title had no changed number");
        edits.Performance.ThresholdSource.Should().Be(c.Edits.Performance!.ThresholdSource, "an id such as SC-010 is never a number to replace");
    }

    [Fact]
    public void Numbers_are_paired_only_when_a_passage_keeps_its_count_of_numbers()
    {
        SourceChangeProposals.NumberChanges("innen 5 sekunder ved 10 000", "innen 3 sekunder ved 20 000").Should()
            .Equal(new SourceChangeNumber("5", "3"), new SourceChangeNumber("10 000", "20 000"));
        SourceChangeProposals.NumberChanges("innen 5 sekunder", "innen 5 sekunder for 99 %").Should().BeNull();
        SourceChangeProposals.NumberChanges("SC-010 p95 2,5", "SC-011 p99 2,5").Should().BeEmpty("ids and labels are not numbers");
    }

    [Fact]
    public void Nothing_is_pending_without_a_change_so_the_flow_is_not_shown()
    {
        var c = PerformanceCase();
        var stamped = TestPlanSuggestionService.StampBaselines(Plan(c), Context(SpecText, DpiaText)).Cases[0];
        var read = stamped with { DocumentLinks = TestPlanSuggestionService.CheckDocuments(stamped, Context(SpecText, DpiaText)) };
        SourceChangeProposals.Review(read).Pending.Should().BeFalse();
    }

    [Fact]
    public void A_definition_case_is_aligned_silently_the_first_time_and_a_newer_definition_becomes_a_proposal()
    {
        var def = PermanentTestPlans.All.Single(d => d.Key == "m2lb-ytelsestest").Cases.Single(c => c.Id == "YT-01");
        var c = new TestCaseDraft { Source = new ScenarioReference { ScenarioId = "manual:1", Kind = ScenarioSourceKind.Manual }, Edits = def.Edits(null) };

        var aligned = TestPlanSuggestionService.WithDefinitionCheck(c, def, DateTimeOffset.UtcNow);
        aligned.DefinitionFingerprint.Should().NotBeNull();
        aligned.DefinitionUpdate.Should().BeNull("an older plan is aligned without a false alarm");
        TestPlanSuggestionService.WithDefinitionCheck(aligned, def, DateTimeOffset.UtcNow).Should().BeSameAs(aligned);

        var newer = def with { Purpose = def.Purpose + " Oppdatert." };
        var proposed = TestPlanSuggestionService.WithDefinitionCheck(aligned, newer, DateTimeOffset.UtcNow);
        proposed.DefinitionUpdate!.Purpose.Should().EndWith("Oppdatert.");
        proposed.Edits.Purpose.Should().Be(def.Purpose, "nothing is applied automatically");
        var review = SourceChangeProposals.Review(proposed);
        review.Pending.Should().BeTrue();
        review.Proposals.Should().ContainSingle(p => p.Field == "purpose");
        SourceChangeProposals.Apply(proposed, review).Purpose.Should().EndWith("Oppdatert.");
    }

    [Fact]
    public void A_definition_source_names_exactly_one_kind()
    {
        var def = PermanentTestPlans.All.Single(d => d.Key == "m2lb-sikkerhetstest");
        var broken = def with { Cases = [def.Cases[0] with { Sources = [new PermanentSourceRef { Specification = Spec, Criterion = "SC-001", Requirement = "FR-001" }] }, .. def.Cases.Skip(1)] };
        var act = () => PermanentTestPlans.Validate(broken, "test");
        act.Should().Throw<InvalidDataException>().WithMessage("*exactly one of story+ac, requirement, criterion or section*");
    }

    [Fact]
    public void The_four_M2LB_quality_plans_load_protected_with_their_tags_types_and_sources()
    {
        var plans = PermanentTestPlans.All.Where(d => d.Key is "m2lb-ytelsestest" or "m2lb-sikkerhetstest" or "m2lb-personverntest" or "m2lb-universell-utforming")
            .ToDictionary(d => d.Key);
        plans.Should().HaveCount(4);
        plans.Values.Should().OnlyContain(d => d.Protected && d.ApplicationKey == "m2lb" && d.Cases.All(c => c.Sources.Count > 0));
        (plans["m2lb-ytelsestest"].Kind, plans["m2lb-sikkerhetstest"].Kind, plans["m2lb-personverntest"].Kind, plans["m2lb-universell-utforming"].Kind)
            .Should().Be((ScenarioTestKind.Technical, ScenarioTestKind.Technical, ScenarioTestKind.Technical, ScenarioTestKind.Both));
        plans["m2lb-ytelsestest"].Cases.Where(c => c.ExecutionMethod == TestExecutionMethod.Automated).Select(c => c.Id).Should()
            .Equal(["YT-13", "YT-14", "YT-15", "YT-16"], "2026-12-11: only the read cases get an automated light-load twin; the full load stays manual");
        plans["m2lb-ytelsestest"].Cases.Should().HaveCount(16).And.OnlyContain(c => c.TestType == TestCaseType.Performance
            && c.Performance != null && !string.IsNullOrWhiteSpace(c.Performance.AcceptanceCriteria) && !string.IsNullOrWhiteSpace(c.Performance.ThresholdSource));
        plans["m2lb-sikkerhetstest"].Cases.Should().OnlyContain(c => c.TestType == TestCaseType.Security);
        // The DPIA: security findings in Sikkerhet, privacy findings in Personvern.
        string[] Sections(string key) => [.. plans[key].Cases.SelectMany(c => c.Sources).Where(s => s.Section != null).Select(s => s.Section!)];
        Sections("m2lb-sikkerhetstest").Should().Contain(["DP-19", "DP-06", "DP-07", "DP-22"]);
        Sections("m2lb-personverntest").Should().Contain(["DP-05", "DP-09", "DP-12", "DP-16", "DP-18", "DP-20", "DP-21", "DP-23", "DP-24", "DP-26"]);
        Sections("m2lb-sikkerhetstest").Intersect(Sections("m2lb-personverntest").Where(s => s.StartsWith("DP-"))).Should().BeEmpty();
        plans["m2lb-universell-utforming"].Cases.Should().Contain(c => c.TestKind == ScenarioTestKind.Manual).And.Contain(c => c.TestKind == ScenarioTestKind.Technical);
        SourcePassageReader.TrackedDocuments(PermanentTestPlans.All).Should().Contain(Dpia);
    }
}
