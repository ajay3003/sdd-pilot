using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-07 (user: «Make sure exporting and importing testplans as json format also works after this fix», «And we also have transfer to azure
/// devops»): the case's Testtype, Utførelse, performance fields, Roller and Avhengigheter survive the plan file (export → import), the loader no
/// longer copies the last step's expected result or appends the dependencies to the preconditions, and Azure DevOps still receives them.
/// </summary>
public sealed class CaseTypeExportTests
{
    private static PermanentTestCase Def => new()
    {
        Id = "YT-01", Title = "Innsending under last", Priority = "P1", Purpose = "Tåler topplast.", Preconditions = ["QA er oppe"],
        Steps = [new("Send rapportene", "Alle mottas")], TestData = "Syntetiske", Evidence = "k6-rapport", Dependencies = "Skoleregisteret", Roles = "Rapportør",
        TestKind = ScenarioTestKind.Technical, ExecutionMethod = TestExecutionMethod.ToolAssisted, TestType = TestCaseType.Performance,
        Performance = new PerformanceCaseDetails { Workload = "10 000 rapporter", AcceptanceCriteria = "95 % innen 5 sekunder" },
    };

    [Fact]
    public void The_loader_keeps_dependencies_and_the_overall_expected_result_in_their_own_fields()
    {
        var e = Def.Edits("Plan blokkert", ScenarioTestKind.Technical);
        e.Preconditions.Should().Be("• QA er oppe").And.NotContain("Avhengigheter");
        e.Dependencies.Should().Be("Skoleregisteret");
        e.ExpectedResult.Should().BeNull("the last step's expected result is not copied");
        (Def with { ExpectedResult = "Ingen rapporter tapt" }).Edits(null).ExpectedResult.Should().Be("Ingen rapporter tapt");
    }

    [Fact]
    public void The_definition_fingerprint_is_unchanged_so_seeded_cases_are_not_flagged()
    {
        // The fingerprint as it was before 2026-12-07 (dependencies after the preconditions, the last step's expected result as the overall one).
        var text = string.Join("\u001f", new[] { "YT-01 Innsending under last", "Tåler topplast.", "• QA er oppe\n\nAvhengigheter: Skoleregisteret", "Alle mottas",
            "95 % innen 5 sekunder", "10 000 rapporter", "Send rapportene", "Alle mottas" });
        var before = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16].ToLowerInvariant();
        TestPlanSuggestionService.DefinitionFingerprintOf(Def).Should().Be(before);
    }

    [Fact]
    public void A_plan_file_keeps_type_method_performance_roles_and_dependencies()
    {
        var d = new PermanentTestPlanDefinition { Key = "yt", PlanName = "Ytelse", Groups = [new("g", "Gruppe", ["YT-01"])], Cases = [Def] };
        var edits = Def.Edits(null) with { ExpectedResult = "Ingen rapporter tapt", Performance = Def.Performance! with { Concurrency = "50" } };
        var c = new TestCaseDraft
        {
            Source = new ScenarioReference { ScenarioId = "m:yt-01", Kind = ScenarioSourceKind.Manual }, SuiteId = "g",
            Generated = new TestCaseContent { Title = "x" }, Edits = edits,
        };
        var plan = new TestPlanDraft { PlanName = "Ytelse", Cases = [c], Suites = [new TestSuiteDraft("g", "Gruppe", "Manual", null)] };
        var exported = TestPlanSuggestionService.ToDefinition(plan, d).Cases.Single();
        (exported.TestKind, exported.ExecutionMethod, exported.TestType).Should().Be((ScenarioTestKind.Technical, TestExecutionMethod.ToolAssisted, TestCaseType.Performance));
        exported.Performance!.Concurrency.Should().Be("50");
        (exported.Roles, exported.Dependencies, exported.ExpectedResult).Should().Be(("Rapportør", "Skoleregisteret", "Ingen rapporter tapt"));

        var json = System.Text.Json.JsonSerializer.Serialize(exported, PermanentTestPlans.WriteJson);
        var back = System.Text.Json.JsonSerializer.Deserialize<PermanentTestCase>(json, PermanentTestPlans.Json)!.Edits(null);
        (back.TestType, back.ExecutionMethod, back.Performance!.Concurrency, back.Roles, back.Dependencies, back.ExpectedResult)
            .Should().Be((TestCaseType.Performance, TestExecutionMethod.ToolAssisted, "50", "Rapportør", "Skoleregisteret", "Ingen rapporter tapt"));
    }

    [Fact]
    public void Azure_DevOps_preconditions_carry_roles_and_dependencies()
    {
        AdoTestPlanExporter.WithRolesAndDependencies("• QA er oppe", new TestCaseEdits { Roles = "Rapportør", Dependencies = "Skoleregisteret" })
            .Should().Be("• QA er oppe\n\nRoller: Rapportør\n\nAvhengigheter: Skoleregisteret");
        AdoTestPlanExporter.WithRolesAndDependencies("• QA\n\nAvhengigheter: X", new TestCaseEdits { Dependencies = "X" }).Should().Be("• QA\n\nAvhengigheter: X", "an older case already has it");
        AdoTestPlanExporter.WithRolesAndDependencies(null, new TestCaseEdits()).Should().BeNull();
    }
}
