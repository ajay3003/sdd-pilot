using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-03 (screenshot of M03 in Planlegg og klargjør): hand-written cases are listed under their test groups (not one «Uten scenario» row); a case
/// written in Norwegian is its own Norwegian text (no machine translation, no «Maskinoversatt»); comments and the test data description are saved
/// with the case.
/// </summary>
public sealed class HandWrittenNorwegianPlanTests
{
    private static TestCaseDraft Manual(string id, string suite, string title, string purpose) => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, Owner = "m2lb", ScenarioId = id }, SuiteId = suite,
        Generated = new TestCaseContent { Title = title, Purpose = purpose, Steps = ["Gjør noe"], ExpectedResult = "Noe skjer" },
    };

    private static TestPlanDraft Plan(params TestCaseDraft[] cases) => new()
    {
        Id = Guid.NewGuid(), ProjectKey = "m2lb", PlanName = "M03", Revision = 3,
        Suites = [new("g1", "1. Mottak", "reviewer", null) { Order = 0 }, new("g2", "2. Duplikater", "reviewer", null) { Order = 1 }],
        Cases = [.. cases],
    };

    private static readonly TestCaseDraft Nb1 = Manual("m1", "g1", "MT-01 Gyldig rapport gjennom hele kjeden", "Verifisere at en gyldig rapport mottas korrekt i SkoleService.");
    private static readonly TestCaseDraft Nb2 = Manual("m2", "g1", "MT-02 Mottatt rapport vises riktig", "Kontrollere at saksbehandler kan finne og åpne rapporten.");
    private static readonly TestCaseDraft Nb3 = Manual("m3", "g2", "MT-03 Duplikatrapport gir ikke dobbeltregistrering", "Verifisere korrekt håndtering av gjentatt levering.");
    private static readonly TestCaseDraft En = Manual("m4", "g2", "Report is received", "Check that the report is stored and the service responds.");

    [Fact]
    public void Hand_written_cases_are_listed_per_test_group_and_the_group_tree_is_shown()
    {
        var plan = Plan(Nb1, Nb2, Nb3);
        var (rows, _) = P.Rows(plan, showTechnical: true);
        rows.Select(r => (r.Title, Suite: r.Cases[0].SuiteId, r.Cases.Count)).Should().Equal((P.HandWrittenTitle, "g1", 2), (P.HandWrittenTitle, "g2", 1));
        PlanSuiteEditing.ShowTree(plan).Should().BeTrue("a plan of several groups with hand-written cases shows its groups");
        PlanSuiteEditing.ShowTree(plan with { Suites = [plan.Suites[0]], Cases = [Nb1 with { SuiteId = "g1" }] }).Should().BeFalse("one group: nothing to group by");
    }

    [Fact]
    public void A_case_written_in_Norwegian_needs_no_translation_and_says_so()
    {
        ScenarioPlanning.OriginalIsNorwegian(Nb1).Should().BeTrue();
        ScenarioPlanning.OriginalIsNorwegian(En).Should().BeFalse();
        P.TranslationStatus(Nb1).Should().Be(("Skrevet på norsk", "ok"));
        P.MissingTranslation(Plan(Nb1, Nb2, Nb3)).Should().BeFalse("nothing to translate: the page starts no translation");
        P.MissingTranslation(Plan(Nb1, En)).Should().BeTrue("the English case still needs a Norwegian text");
        ScenarioPlanning.Localized(Nb1, "nb").Should().Match<(string Title, string? Preconditions, List<string> Steps, List<string?> StepExpected, bool Translated, string? Note)>(
            l => l.Translated && l.Title == Nb1.EffectiveTitle && l.Note == null, "exported as Norwegian without a translation");
    }

    [Fact]
    public void Comments_and_the_test_data_description_are_saved_with_the_case()
    {
        var form = P.CaseForm.From(Nb1);
        form.Comments = "Kjent avvik: begrunnelsen lagres ikke.";
        form.TestDataDescription = "Gyldig rapport, kjent testbarn og åpen periode.";
        form.IsDirty(Nb1).Should().BeTrue();
        var edits = form.ToEdits(Nb1);
        (edits.Comments, edits.TestDataDescription).Should().Be(("Kjent avvik: begrunnelsen lagres ikke.", "Gyldig rapport, kjent testbarn og åpen periode."));
        P.CaseForm.From(Nb1 with { Edits = edits }).IsDirty(Nb1 with { Edits = edits }).Should().BeFalse();
    }

    [Fact]
    public void A_priority_is_edited_on_the_case_and_the_storys_own_priority_chosen_again_is_no_edit()
    {
        var form = P.CaseForm.From(Nb1);
        form.Priority.Should().BeEmpty("a hand-written case without a priority");
        form.Priority = "P2";
        form.IsDirty(Nb1).Should().BeTrue();
        form.ToEdits(Nb1).Priority.Should().Be("P2");

        var fromStory = Nb1 with { Generated = Nb1.Generated with { Story = new BirkNext.TestCoverage.CoverageUserStory { Key = "s1", StoryId = "US1", Title = "Historie", Priority = "P1" } } };
        var storyForm = P.CaseForm.From(fromStory);
        storyForm.Priority.Should().Be("P1", "the story's priority until the case has its own");
        storyForm.ToEdits(fromStory).Priority.Should().BeNull("choosing the story's own priority is no edit");
        storyForm.Priority = "P3";
        storyForm.ToEdits(fromStory).Priority.Should().Be("P3");
        storyForm.Priority = "";
        storyForm.ToEdits(fromStory).Priority.Should().BeNull("«Ikke angitt» clears the case's own priority");
    }
}
