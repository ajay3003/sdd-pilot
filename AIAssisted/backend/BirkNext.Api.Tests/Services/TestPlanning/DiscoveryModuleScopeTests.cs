using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-06 (user: «Finn og forstå» with AutorisasjonService listed other services' operations, «1156 av 2000»): a module's discovery keeps only
/// that module's scenarios, by Testoversikt's module rule over the roots the discovery evidences — the rule the Technical Testing board uses.
/// </summary>
public sealed class DiscoveryModuleScopeTests
{
    private static DiscoveredScenario Op(string id, params string[] files) => new()
    {
        CandidateId = id, CapabilityId = "api-contract", Evidence = [.. files.Select(f => new CandidateEvidenceRef("contract", f + "#/paths/x"))],
    };

    private static DiscoveredScenario Spec(string id, string path) => new()
    {
        CandidateId = id, CapabilityId = "specification", Evidence = [new CandidateEvidenceRef("specification", path + "#US1")],
        Story = new CoverageUserStory { StoryId = "US1", Title = "t", SpecificationPath = path },
    };

    private static readonly List<DiscoveredScenario> All =
    [
        Spec("s-auth", "AutorisasjonService/specs/001-login/spec.md"),
        Spec("s-skole", "SkoleService/specs/001-rapport/spec.md"),
        Op("op-auth", "AutorisasjonService/src/Api/openapi.yaml"),
        Op("op-skole", "SkoleService/src/Api/openapi.yaml"),
        Op("op-nested", "platform/HendelseService/src/openapi.yaml"),
        Op("flow", "AutorisasjonService/src/A.cs", "SkoleService/src/B.cs"),
        Op("root-only", "specs/002-felles/contracts/openapi.yaml"),
        Op("no-file"),
    ];

    private static IEnumerable<string> Ids(string? module) => DiscoveryModuleScope.Keep(All, module).Select(c => c.CandidateId);

    [Fact]
    public void A_module_keeps_its_own_operations_and_not_other_modules_or_flows_that_cross_modules()
    {
        Ids("AutorisasjonService").Should().BeEquivalentTo(["s-auth", "s-skole", "op-auth"],
            "specification scenarios were read for the module only (kept as read); operations by their files; a cross-module flow has its own choice");
        Ids("SkoleService").Should().Contain("op-skole").And.NotContain(["flow", "op-auth", "op-nested", "root-only", "no-file"]);
    }

    [Fact]
    public void Paa_tvers_av_moduler_keeps_only_what_crosses_modules()
    {
        Ids(DiscoveryModuleScope.CrossModule).Should().BeEquivalentTo(["flow"], "files in two modules; specification scenarios belong to their module");
    }

    [Fact]
    public void All_modules_keeps_everything_and_project_level_keeps_the_projects_own_files()
    {
        Ids(null).Should().HaveCount(All.Count);
        Ids(DiscoveryModuleScope.ProjectLevelLabel).Should().Contain("root-only").And.NotContain(["op-auth", "op-skole", "no-file"]);
    }

    [Fact]
    public void A_nested_module_folder_is_found_when_the_module_is_chosen_even_without_its_own_specification()
    {
        Ids("platform/HendelseService").Should().Contain("op-nested").And.NotContain(["op-auth", "op-skole"]);
    }

    [Fact]
    public void The_selection_names_the_module_and_a_module_result_from_before_the_rule_is_not_reused()
    {
        DiscoveryModuleScope.ModuleOf(new CoverageWorkspaceEvidence { ArtifactScope = "Module SkoleService" }).Should().Be("SkoleService");
        DiscoveryModuleScope.ModuleOf(new CoverageWorkspaceEvidence { ArtifactScope = "Module " + DiscoveryModuleScope.CrossModule }).Should().Be(DiscoveryModuleScope.CrossModule);
        DiscoveryModuleScope.ModuleOf(new CoverageWorkspaceEvidence()).Should().BeNull();
        DiscoveryModuleScope.ModuleOf(null).Should().BeNull();

        DiscoveryModuleScope.Usable(new ScenarioDiscoveryResult { SelectionScope = "module skoleservice|*" }).Should().BeFalse("computed before the module rule");
        DiscoveryModuleScope.Usable(new ScenarioDiscoveryResult { SelectionScope = "module skoleservice|*", ModuleScopeRule = DiscoveryModuleScope.Rule }).Should().BeTrue();
        DiscoveryModuleScope.Usable(new ScenarioDiscoveryResult { SelectionScope = "|*" }).Should().BeTrue("«Alle moduler» never changed");
        DiscoveryModuleScope.Usable(new ScenarioDiscoveryResult()).Should().BeTrue();
    }
}
