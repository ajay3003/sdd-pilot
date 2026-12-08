using System.Reflection;
using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-08 (user: «create a test to discover all the impacts of field changes in the testcase form»): the server's consumers of a test case's
/// fields checked against the one field list (<see cref="TestCaseFields"/>) — the clean-up on every save and the protected/shared plan file
/// (the JSON a protected plan is shared and seeded with). «Dupliser» is checked on a database in ScenarioCentricPlanningServiceTests (B29).
/// The browser's consumers are checked by the frontend TestCaseFieldImpactTests.
/// </summary>
public sealed class TestCaseFieldImpactTests
{
    /// <summary>The form fields with a home in the shared plan file, and the two that are the plan's, not the case's.</summary>
    private static readonly string[] PlanLevel = [nameof(TestCaseEdits.TestDataNeed), nameof(TestCaseEdits.BlockedBy)];

    internal static TestCaseEdits Full() => new()
    {
        Title = "ADM-01 Egen tittel", Purpose = "Formål", Preconditions = "• Innlogget som saksbehandler", Steps = ["Åpne rapportlisten", "Send inn rapporten"],
        StepExpected = ["Listen vises", "Rapporten har status Mottatt"], ExpectedResult = "Rapporten er mottatt og synlig for saksbehandleren",
        EnvironmentPrerequisites = "QA-miljøet", Roles = "Saksbehandler", Dependencies = "Personregisteret", TestDataNeed = TestDataNeed.Required,
        TestDataDescription = "Et testbarn med aktiv sak", BlockedBy = "QA er nede", TestKind = ScenarioTestKind.Technical, TestType = TestCaseType.Security,
        ExecutionMethod = TestExecutionMethod.ToolAssisted, TestLevel = ScenarioTestLevel.Integration, ScenarioType = ScenarioRequirementType.Mixed, Priority = "P2",
        EstimateMinutes = 15, Performance = new PerformanceCaseDetails { Workload = "50 brukere i 10 minutter" },
        TemplateValues = new() { [TechnicalCaseTemplates.Prefix + "verktoy"] = "k6", [TestCaseFields.EvidenceKey] = "Skjermbilde av kvitteringen" },
        Comments = "Egen merknad",
    };

    private static string Json(object? v) => JsonSerializer.Serialize(v);
    private static object? Get(TestCaseEdits e, string property) => typeof(TestCaseEdits).GetProperty(property)!.GetValue(e);

    [Fact]
    public void The_clean_up_on_save_keeps_every_form_field_and_an_old_value_of_a_retired_one()
    {
        var clean = typeof(TestPlanSuggestionService).GetMethod("Clean", BindingFlags.NonPublic | BindingFlags.Static, [typeof(TestCaseEdits)])!;
        var input = Full() with { ObservationMethod = "I skjermbildet" };
        var cleaned = (TestCaseEdits)clean.Invoke(null, [input])!;
        foreach (var f in TestCaseFields.All)
            Json(Get(cleaned, f.Property)).Should().Be(Json(Get(input, f.Property)), $"«{f.Label}» ({f.Property}) survives a save");
    }

    [Fact]
    public void The_shared_plan_file_carries_every_form_field_of_a_case_and_never_a_retired_one()
    {
        var toCase = typeof(TestPlanSuggestionService).GetMethod("ToCase", BindingFlags.NonPublic | BindingFlags.Static)!;
        var edits = Full() with { ObservationMethod = "I skjermbildet" };
        var draft = new TestCaseDraft { Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, ScenarioId = "m1" }, Edits = edits };
        var written = (PermanentTestCase)toCase.Invoke(null, [draft, "ADM-01", new PermanentTestGroup("g1", "Gruppe", ["ADM-01"]), null, null])!;
        var read = written.Edits(null);

        foreach (var f in TestCaseFields.InForm.Where(f => !PlanLevel.Contains(f.Property) && f.Property != nameof(TestCaseEdits.TemplateValues)))
            Json(Get(read, f.Property)).Should().Be(Json(Get(edits, f.Property)), $"«{f.Label}» ({f.Property}) goes through the shared file");
        read.TemplateValues.Should().Contain(TechnicalCaseTemplates.Prefix + "verktoy", "k6").And.Contain(TestCaseFields.EvidenceKey, "Skjermbilde av kvitteringen");
        written.Evidence.Should().Be("Skjermbilde av kvitteringen");
        read.ObservationMethod.Should().BeNull("«Slik ser du resultatet» is retired");
        JsonSerializer.Serialize(written).Should().NotContain("I skjermbildet", "a retired field is never written to the file");
    }

    [Fact]
    public void A_protected_plans_evidence_is_Ta_vare_pa_and_an_older_case_still_writes_it_back()
    {
        var defined = new PermanentTestCase { Id = "REN-04", Title = "Patch-PR", Purpose = "p", Priority = "P1", TestData = "t", Evidence = "Skjermbilde av diff", Preconditions = ["x"], Steps = [new("a", "b")] };
        var e = defined.Edits(null);
        e.ObservationMethod.Should().BeNull();
        TestCaseFields.Evidence(e).Should().Be("Skjermbilde av diff");
        TestCaseFields.Evidence(new TestCaseEdits { ObservationMethod = "Dokumentasjon: Skjermbilde av diff" }).Should().Be("Skjermbilde av diff", "a case saved before 2026-12-08");
    }
}
