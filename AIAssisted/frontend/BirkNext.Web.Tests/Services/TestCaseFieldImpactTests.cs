using System.Text.Json;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-08 (user: «create a test to discover all the impacts of field changes in the testcase form»): every field of a test case is in ONE
/// list (<see cref="TestCaseFields"/>), and every consumer in the browser is checked against it — the form round-trip and «Lagre» dirty check,
/// IsEmpty, the move to the twin plan and the change history. A field that is added, removed or retired fails here until each consumer handles it.
/// The server's consumers (clean-up on save, «Dupliser», the protected/shared plan file) are checked by the backend TestCaseFieldImpactTests.
/// </summary>
public sealed class TestCaseFieldImpactTests
{
    private static readonly string[] Properties = [.. typeof(TestCaseEdits).GetProperties()
        .Where(p => p.CanWrite && p.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false)
            .Cast<System.Text.Json.Serialization.JsonIgnoreAttribute>().All(a => a.Condition != System.Text.Json.Serialization.JsonIgnoreCondition.Always))
        .Select(p => p.Name)];

    /// <summary>A value a tester could have written, different from every default, per field.</summary>
    private static object Sample(string property) => property switch
    {
        nameof(TestCaseEdits.Title) => "Egen tittel",
        nameof(TestCaseEdits.Steps) => new List<string> { "Åpne rapportlisten", "Send inn rapporten" },
        nameof(TestCaseEdits.StepExpected) => new List<string?> { "Listen vises", "Rapporten har status Mottatt" },
        nameof(TestCaseEdits.TestDataNeed) => TestDataNeed.Required,
        nameof(TestCaseEdits.TestKind) => ScenarioTestKind.Technical,
        nameof(TestCaseEdits.TestType) => TestCaseType.Security,
        nameof(TestCaseEdits.ExecutionMethod) => TestExecutionMethod.ToolAssisted,
        nameof(TestCaseEdits.TestLevel) => ScenarioTestLevel.Integration,
        nameof(TestCaseEdits.ScenarioType) => ScenarioRequirementType.Mixed,
        nameof(TestCaseEdits.Priority) => "P2",
        nameof(TestCaseEdits.EstimateMinutes) => 15,
        nameof(TestCaseEdits.Performance) => new PerformanceCaseDetails { Workload = "50 brukere i 10 minutter" },
        nameof(TestCaseEdits.TemplateValues) => new Dictionary<string, string> { [TechnicalCaseTemplates.Prefix + "verktoy"] = "k6", [TestCaseFields.EvidenceKey] = "Skjermbilde av kvitteringen" },
        _ => $"Verdi for {property}",
    };

    private static TestCaseEdits With(TestCaseEdits e, string property, object? value)
    {
        var copy = e with { };
        typeof(TestCaseEdits).GetProperty(property)!.SetValue(copy, value);
        return copy;
    }

    private static string Json(object? v) => JsonSerializer.Serialize(v);
    private static object? Get(TestCaseEdits e, string property) => typeof(TestCaseEdits).GetProperty(property)!.GetValue(e);

    /// <summary>Every form field filled in.</summary>
    private static TestCaseEdits Full() => TestCaseFields.InForm.Aggregate(new TestCaseEdits(), (e, f) => With(e, f.Property, Sample(f.Property)));

    private static TestCaseDraft Case(TestCaseEdits edits, string id = "c1") => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, ScenarioId = id },
        Generated = new TestCaseContent { Title = "Generert tittel", Steps = ["Generert steg"], StepExpected = ["Generert resultat"] },
        Edits = edits,
    };

    [Fact]
    public void Every_field_of_a_test_case_is_in_the_one_field_list()
    {
        TestCaseFields.All.Select(f => f.Property).Should().BeEquivalentTo(Properties,
            "a new field must be added to TestCaseFields (and so to every consumer), and a removed one taken out");
        TestCaseFields.All.Select(f => f.Property).Should().OnlyHaveUniqueItems();
        TestCaseFields.All.Where(f => f.Use == CaseFieldUse.Legacy).Select(f => f.Property).Should().Equal(nameof(TestCaseEdits.ObservationMethod));
    }

    [Theory]
    [MemberData(nameof(AllFields))]
    public void Any_one_field_filled_in_makes_the_edits_non_empty(string property) =>
        With(new TestCaseEdits(), property, Sample(property)).IsEmpty.Should().BeFalse($"{property} is something a person wrote");

    public static IEnumerable<object[]> AllFields() => TestCaseFields.All.Select(f => new object[] { f.Property });
    public static IEnumerable<object[]> FormFields() => TestCaseFields.InForm.Select(f => new object[] { f.Property });

    [Fact]
    public void The_form_keeps_every_form_field_on_save_and_opening_a_case_is_not_an_unsaved_change()
    {
        var c = Case(Full());
        var form = P.CaseForm.From(c);
        form.IsDirty(c).Should().BeFalse("opening a case changes nothing");
        var saved = form.ToEdits(c);
        foreach (var f in TestCaseFields.InForm)
            Json(Get(saved, f.Property)).Should().Be(Json(Get(c.Edits, f.Property)), $"«{f.Label}» ({f.Property}) must survive the form");
    }

    [Theory]
    [MemberData(nameof(FormFields))]
    public void Changing_one_form_field_is_an_unsaved_change_and_appears_in_the_change_history(string property)
    {
        var before = Case(Full());
        object changedValue = property switch
        {
            nameof(TestCaseEdits.TestDataNeed) => (object)TestDataNeed.NotRequired,
            nameof(TestCaseEdits.TestKind) => ScenarioTestKind.Manual,
            nameof(TestCaseEdits.TestType) => TestCaseType.Performance,
            nameof(TestCaseEdits.ExecutionMethod) => TestExecutionMethod.Automated,
            nameof(TestCaseEdits.TestLevel) => ScenarioTestLevel.EndToEnd,
            nameof(TestCaseEdits.ScenarioType) => ScenarioRequirementType.Functional,
            nameof(TestCaseEdits.Priority) => "P1",
            nameof(TestCaseEdits.EstimateMinutes) => 30,
            nameof(TestCaseEdits.Performance) => new PerformanceCaseDetails { Workload = "100 brukere" },
            nameof(TestCaseEdits.TemplateValues) => new Dictionary<string, string> { [TechnicalCaseTemplates.Prefix + "verktoy"] = "JMeter", [TestCaseFields.EvidenceKey] = "Skjermbilde av kvitteringen" },
            nameof(TestCaseEdits.Steps) => new List<string> { "Åpne rapportlisten", "Send inn rapporten", "Logg ut" },
            nameof(TestCaseEdits.StepExpected) => new List<string?> { "Listen vises", "Kvittering vises" },
            _ => "Endret verdi",
        };
        var after = Case(With(before.Edits, property, property == nameof(TestCaseEdits.Steps) ? changedValue : changedValue));
        if (property == nameof(TestCaseEdits.Steps)) after = Case(after.Edits with { StepExpected = ["Listen vises", "Rapporten har status Mottatt", "Innloggingssiden vises"] });

        P.CaseForm.From(before).IsDirty(after).Should().BeTrue($"a changed {property} is an unsaved change");
        var label = TestCaseFields.All.Single(f => f.Property == property).Label;
        var history = PlanRevisionDiff.Compare(new TestPlanDraft { Cases = [before] }, new TestPlanDraft { Cases = [after] });
        history.Should().Contain(h => h.Text.Contains(label), $"the change history names «{label}»");
    }

    [Fact]
    public void A_retired_field_is_never_a_change_in_the_history()
    {
        var before = Case(Full() with { ObservationMethod = "I skjermbildet" });
        var after = Case(before.Edits with { ObservationMethod = "I loggen" });
        PlanRevisionDiff.Compare(new TestPlanDraft { Cases = [before] }, new TestPlanDraft { Cases = [after] }).Should().BeEmpty();
    }

    [Fact]
    public void Moving_a_case_to_the_twin_plan_carries_every_form_field_but_its_title_and_never_a_retired_field()
    {
        var source = Case(Full() with { ObservationMethod = "I skjermbildet" });
        var target = Case(new TestCaseEdits(), "twin");
        var form = P.CaseForm.From(target);
        form.CopyContentFrom(P.CaseForm.From(source));
        var moved = form.ToEdits(target);
        foreach (var f in TestCaseFields.InForm.Where(f => f.Property != nameof(TestCaseEdits.Title)))
            Json(Get(moved, f.Property)).Should().Be(Json(Get(source.Edits, f.Property)), $"«{f.Label}» ({f.Property}) moves with the case");
        moved.ObservationMethod.Should().BeNull("a retired field is not copied");
    }

    [Fact]
    public void An_older_protected_case_keeps_its_evidence_as_Ta_vare_pa_and_saving_moves_it_out_of_the_retired_field()
    {
        var old = Case(new TestCaseEdits { ObservationMethod = "Dokumentasjon: Skjermbilde av diff for Directory.Build.props." });
        var form = P.CaseForm.From(old);
        form.Evidence.Should().Be("Skjermbilde av diff for Directory.Build.props.");
        form.IsDirty(old).Should().BeFalse();
        var saved = form.ToEdits(old);
        saved.ObservationMethod.Should().BeNull();
        TestCaseFields.Evidence(saved).Should().Be("Skjermbilde av diff for Directory.Build.props.");
    }
}
