using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Classification rules and Testoversikt's figures (2026-12-04, M2LB: «853 krav uten scenario» although 517 of the archive's 925 requirements are in
/// specifications the rules make technical). A specification a rule makes technical leaves Testoversikt's manual figures with all it holds:
/// its acceptance scenarios AND its requirements without a scenario.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    [Fact]
    public async Task A_technical_rule_removes_the_specifications_scenarios_and_requirements_from_the_manual_figures()
    {
        const string manualPath = "SkoleService/specs/001-skole/spec.md", technicalPath = "HendelseAdapter/specs/001-adapter/spec.md";
        var snapshot = await ImportWithProvenanceAsync("imp-cls-figures", "repo:cls-figures", 'c', DateTimeOffset.UtcNow, (manualPath, Spec(A)), (technicalPath, Spec(B)));
        var project = SpecificationCatalogService.ProjectKeyOf("imp-cls-figures");
        var store = new ScenarioClassificationStore(Path.Combine(_dir, "classification"));
        store.Save(TestScenarioDiscoveryService.Key(project), new ScenarioClassificationSettings
        {
            Enabled = true,
            Rules = [new ScenarioClassificationRule { Id = "adapters", Pattern = "*Adapter/specs/*", Kind = ScenarioTestKind.Technical }],
        }, false, null, "test", DateTimeOffset.UtcNow);
        await using var db = Context();
        var x = Services(db, classification: store);
        await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = project, SnapshotId = snapshot, MemberSnapshotIds = [snapshot] }, default);

        var overview = await x.Plans.OverviewAsync(project, default);
        var technical = overview.Specifications.Single(s => s.Path.EndsWith(technicalPath, StringComparison.OrdinalIgnoreCase));
        technical.Scenarios.Should().Contain(s => s.RequirementOnly, "the premise: the adapter specification has requirements without a scenario");
        technical.Scenarios.Should().Contain(s => !s.RequirementOnly, "and an acceptance scenario");

        // Testoversikt's manual view (ManualTestingOverviewPresentation.ForManual) leaves out a row whose (document, identity) has a «Teknisk» decision.
        static string Key(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";
        var technicalKeys = overview.MethodDecisions.Where(d => d.Kind == ScenarioTestKind.Technical && d.SourceIdentity is not null)
            .Select(d => Key(d.SpecificationPath, d.SourceIdentity!)).ToHashSet(StringComparer.Ordinal);
        IEnumerable<OverviewScenario> Manual(OverviewSpecification spec) => spec.Scenarios.Where(sc => !technicalKeys.Contains(Key(spec.Path, sc.Identity)));
        var decisions = string.Join("; ", overview.MethodDecisions.Select(d => $"{d.SpecificationPath}|{d.SourceIdentity}|{d.Kind}"));
        var rows = string.Join("; ", technical.Scenarios.Select(s => $"{technical.Path}|{s.Identity}|{(s.RequirementOnly ? "krav" : "scenario")}"));
        Manual(technical).Should().BeEmpty($"a technical rule takes the whole specification out of manual testing. Decisions: {decisions}. Rows: {rows}");
        Manual(overview.Specifications.Single(s => s.Path.EndsWith(manualPath, StringComparison.OrdinalIgnoreCase)))
            .Should().Contain(s => s.RequirementOnly).And.Contain(s => !s.RequirementOnly, "the manual specification keeps everything");
    }

    /// <summary>The rules apply to Testoversikt's own rows, whatever the project's discovery covered (in M2LB a partial discovery left 234 rule
    /// decisions where the complete one gives 1011): with no discovery at all the technical document still leaves the manual figures; a person's
    /// «Manuell» choice still wins over the rule.</summary>
    [Fact]
    public async Task Testoversikt_applies_the_rules_to_its_own_rows_without_a_complete_discovery()
    {
        const string manualPath = "SkoleService/specs/001-skole/spec.md", technicalPath = "HendelseAdapter/specs/001-adapter/spec.md";
        await ImportWithProvenanceAsync("imp-cls-rows", "repo:cls-rows", 'r', DateTimeOffset.UtcNow, (manualPath, Spec(A)), (technicalPath, Spec(B)));
        var project = SpecificationCatalogService.ProjectKeyOf("imp-cls-rows");
        var store = new ScenarioClassificationStore(Path.Combine(_dir, "classification-rows"));
        var settings = new ScenarioClassificationSettings
        {
            Enabled = true,
            Rules = [new ScenarioClassificationRule { Id = "adapters", Pattern = "*Adapter/specs/*", Kind = ScenarioTestKind.Technical }],
        };
        store.Save(TestScenarioDiscoveryService.Key(project), settings, false, null, "test", DateTimeOffset.UtcNow);
        await using var db = Context();
        var x = Services(db, classification: store);

        var overview = await x.Plans.OverviewAsync(project, default);
        var technical = overview.Specifications.Single(s => s.Path.EndsWith(technicalPath, StringComparison.OrdinalIgnoreCase));
        technical.Scenarios.Should().NotBeEmpty("the premise: Testoversikt lists the adapter document's rows without a discovery");
        overview.MethodDecisions.Where(d => d.By == ScenarioClassification.RuleActor && d.Kind == ScenarioTestKind.Technical)
            .Select(d => d.SourceIdentity).Should().BeEquivalentTo(technical.Scenarios.Select(s => s.Identity), "every row of the technical document gets the rule's decision");
        overview.MethodDecisions.Should().NotContain(d => d.SpecificationPath.EndsWith(manualPath, StringComparison.OrdinalIgnoreCase), "no rule covers the manual document");

        var person = new OverviewMethodDecision(technical.Path, technical.Scenarios[0].Identity, technical.Scenarios[0].Identity, ScenarioTestKind.Manual, "Kari", DateTimeOffset.UtcNow);
        TestPlanSuggestionService.RowRuleDecisions(overview.Specifications, [person], settings)
            .Should().NotContain(d => d.SourceIdentity == person.SourceIdentity, "a person's choice wins over the rule");
    }
}
