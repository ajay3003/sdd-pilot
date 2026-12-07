using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-07 (user: «treat component also like module»): a project's component (another import, another source line) is a module named after the
/// component, with its own module folders as modules under it. Its root specs/ is no longer mixed into the main project's «Prosjektnivå», a folder
/// with the same name never merges with the main project's module, and a component's scenario never shares a path or identity with the main one's.
/// </summary>
public sealed class ComponentModuleTests
{
    private static readonly string[] Main = ["SkoleService/specs/001-skoleservice/spec.md", "specs/001-platform-contract-rename/spec.md"];

    [Fact]
    public void A_components_paths_are_its_module_and_its_own_module_folders_are_modules_under_it()
    {
        var rootSpec = ModuleStructure.WithComponent("Tiltak 2", "specs/001-x/spec.md");
        var moduleSpec = ModuleStructure.WithComponent("Tiltak 2", "SkoleService/specs/002-y/spec.md");
        var source = ModuleStructure.WithComponent("Tiltak 2", "src/Tiltak.Api/Program.cs");
        rootSpec.Should().Be("[Tiltak 2]/specs/001-x/spec.md");
        ModuleStructure.WithComponent("Tiltak 2", rootSpec).Should().Be(rootSpec, "a path already in a component is not placed twice");
        ModuleStructure.WithComponent(null, Main[0]).Should().Be(Main[0], "the main import's paths are never changed");

        var roots = new HashSet<string>(ModuleStructure.RootsOf([.. Main, rootSpec, moduleSpec, source]), StringComparer.Ordinal);
        ModuleStructure.OverviewModule(rootSpec, roots).Should().Be("[Tiltak 2]", "a component's root specs/ is the component, not «Prosjektnivå»");
        ModuleStructure.OverviewModule(moduleSpec, roots).Should().Be("[Tiltak 2]/SkoleService", "never merged with the main project's SkoleService");
        ModuleStructure.OverviewModule(Main[0], roots).Should().Be("SkoleService");
        ModuleStructure.OverviewModule(Main[1], roots).Should().Be(ModuleStructure.ProjectWide);
        ModuleStructure.OverviewModule(source, roots).Should().Be("[Tiltak 2]", "a component's source without specifications is still the component");
        ModuleStructure.ModuleOf(source, new HashSet<string>()).Should().Be("[Tiltak 2]", "known without its roots too");
        ScenarioClassification.ModuleOfPath(rootSpec).Should().Be("[Tiltak 2]");
        ScenarioClassification.ModuleOfPath("[Terraform-iac]/terraform/layers/04-apps/main.tf").Should().Be("[Terraform-iac]");

        ModuleStructure.DisplayName("[Tiltak 2]/SkoleService").Should().Be("Tiltak 2 / SkoleService");
        ModuleStructure.DisplayName("[Tiltak 2]").Should().Be("Tiltak 2");
        ModuleStructure.DisplayName("SkoleService").Should().Be("SkoleService");
        ModuleStructure.WhyOverviewModule(rootSpec, roots).Should().Contain("komponenten Tiltak 2");
    }

    [Fact]
    public void A_components_specification_never_shares_a_path_or_identity_with_the_main_applications()
    {
        const string text = "# Feature\n\n## User Scenarios\n\n### User Story 1 - Report (Priority: P1)\n\nA caseworker sees the report.\n\n**Acceptance Scenarios**:\n\n1. **Given** a case, **When** the caseworker opens it, **Then** the report is shown.\n\n## Requirements\n\n- **FR-001**: The system MUST show the report.\n";
        var main = new StoredSpecificationEvidence("specs/001-x/spec.md", "sha", SpecificationEvidenceBuilder.Build("specs/001-x/spec.md", text));
        var component = SpecificationEvidenceBuilder.UnderComponent(main, "Tiltak 2");
        SpecificationEvidenceBuilder.UnderComponent(main, null).Should().BeSameAs(main);
        component.Path.Should().Be("[Tiltak 2]/specs/001-x/spec.md");
        component.Evidence.SpecificationArtifacts.Should().OnlyContain(a => a.Path == "[Tiltak 2]/specs/001-x/spec.md");
        component.Evidence.Stories.Should().OnlyContain(s => s.SpecificationPath == "[Tiltak 2]/specs/001-x/spec.md" && s.Key.StartsWith("[Tiltak 2]/specs/001-x/spec.md#"));
        component.Evidence.AcceptanceScenarios.Should().OnlyContain(s => s.StoryKey == null || s.StoryKey.StartsWith("[Tiltak 2]/"));

        var mainScenarios = TestScenarioDiscoveryEngine.FromSpecification("p", main.Evidence with { ArtifactScope = main.Path }).Candidates;
        var componentScenarios = TestScenarioDiscoveryEngine.FromSpecification("p", component.Evidence with { ArtifactScope = component.Path }).Candidates;
        componentScenarios.Should().NotBeEmpty();
        componentScenarios.Select(c => c.SourceIdentity).Should().NotIntersectWith(mainScenarios.Select(c => c.SourceIdentity), "the same file in two imports is two scenarios");
        componentScenarios.Where(c => c.Story is not null).Should().OnlyContain(c => c.Story!.SpecificationPath == "[Tiltak 2]/specs/001-x/spec.md");
        componentScenarios.Should().OnlyContain(c => DiscoveryModuleScope.PathsOf(c).All(p => p.StartsWith("[Tiltak 2]/")));
    }

    [Fact]
    public void A_source_scenario_of_a_component_is_placed_in_the_component_by_its_component_field()
    {
        var api = new DiscoveredScenario
        {
            CandidateId = "a", CapabilityId = ScenarioOwnership.ApiContract, SourceIdentity = "tss-a", Component = "Tiltak 2",
            Evidence = [new("contract-operation", "src/Api/openapi.yaml#GET /items")],
        };
        DiscoveryModuleScope.PathsOf(api).Should().Equal("[Tiltak 2]/src/Api/openapi.yaml");
        ScenarioClassification.SourcePathOf(api).Should().Be("[Tiltak 2]/src/Api/openapi.yaml");
        ScenarioClassification.ModuleOf(api).Should().Be("[Tiltak 2]");
    }

    [Fact]
    public void A_module_with_files_but_no_scenarios_is_not_reported_as_gone()
    {
        // 2026-12-07: Testoversikt warned «Modul finnes ikke lenger» for modules listed in its own module table.
        var present = TestPlanSuggestionService.PresentModules(["PersonService/specs/001-person/spec.md", "AutorisasjonService/src/Api/Program.cs",
            "specs/001-platform/spec.md", "[Tiltak 2]/specs/001-x/spec.md#us-1"]);
        present.Should().Contain(["PersonService", "AutorisasjonService", ModuleStructure.ProjectWide, "[Tiltak 2]"]);
        present.Should().NotContain("CdcReplay", "a module with no file left is gone");
    }

    [Fact]
    public void The_basis_names_every_source_other_than_the_main_application_as_a_component()
    {
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        var basis = new DiscoverySourceBasis
        {
            ApplicationKey = "m2lb",
            Members =
            [
                new() { RepositoryKey = "m2lb", DisplayName = "M2LB", SnapshotId = a },
                new() { RepositoryKey = "tiltak2", DisplayName = "Tiltak 2", SnapshotId = b },
                new() { RepositoryKey = "terraform", DisplayName = "", SnapshotId = c },
            ],
        };
        var components = ScenarioSourceBasisResolver.Components(basis);
        components[a].Should().BeNull("the main application keeps its paths");
        components[b].Should().Be("Tiltak 2");
        components[c].Should().Be("terraform", "without a display name the source line key names it");
        ScenarioSourceBasisResolver.Components(null).Should().BeEmpty();
    }
}
