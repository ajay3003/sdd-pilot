using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-08 (user: «Connect testplan cases to modules … go ahead with your audit + risk prevention implementation»): a test case has ONE module —
/// its specification's, else its «System eller komponent» field when that names a real module. Each test guards one risk from the audit.
/// </summary>
public sealed class CaseModuleTests : BunitContext
{
    private static readonly string[] Known = ["SkoleService", "SkoleAdapter", ModuleStructure.ProjectWide, ModuleStructure.Unassigned];

    [Fact]
    public void The_specification_wins_over_the_case_field_so_a_case_never_moves_away_from_its_scenario()
    {
        ModuleStructure.OfCase("SkoleService", "SkoleAdapter", Known).Should().Be(("SkoleService", CaseModuleSource.Specification));
        ModuleStructure.OfCase(ModuleStructure.ProjectWide, "SkoleAdapter", Known).Should().Be((ModuleStructure.ProjectWide, CaseModuleSource.Specification));
    }

    [Fact]
    public void Without_a_specification_the_field_gives_the_module_in_the_projects_spelling()
    {
        ModuleStructure.OfCase(null, "  skoleadapter ", Known).Should().Be(("SkoleAdapter", CaseModuleSource.CaseField), "case and spacing ignored (name-mismatch risk)");
        ModuleStructure.OfCase(ModuleStructure.Unassigned, "SkoleService", Known).Should().Be(("SkoleService", CaseModuleSource.CaseField));
    }

    [Fact]
    public void Free_text_a_renamed_module_or_the_project_level_labels_never_become_a_module()
    {
        ModuleStructure.OfCase(null, "Altinn", Known).Should().Be((ModuleStructure.Unassigned, CaseModuleSource.None), "typing must not create module rows");
        ModuleStructure.OfCase(null, "SkoleServiceOld", Known).Module.Should().Be(ModuleStructure.Unassigned);
        ModuleStructure.OfCase(null, ModuleStructure.ProjectWide, Known).Module.Should().Be(ModuleStructure.Unassigned);
        ModuleStructure.OfCase(null, null, Known).Should().Be((ModuleStructure.Unassigned, CaseModuleSource.None));
    }

    [Fact]
    public void A_modules_rows_add_up_to_its_case_count_when_cases_come_from_the_field()
    {
        const string spec = "SkoleService/specs/001-x/spec.md";
        var overview = new ManualTestingOverview
        {
            ProjectKey = "p", ScenariosAvailable = true,
            Specifications = [new OverviewSpecification(spec, "SkoleService", "001-x", [])],
            Cases =
            [
                new OverviewCase { PlanId = Guid.NewGuid(), CaseId = "a", Title = "A", SpecificationPath = spec, Module = "SkoleService", ModuleSource = CaseModuleSource.Specification },
                new OverviewCase { PlanId = Guid.NewGuid(), CaseId = "b", Title = "B", Module = "SkoleService", ModuleSource = CaseModuleSource.CaseField, Review = TestCaseReviewState.Accepted },
            ],
        };
        var project = O.Rows(O.Of(overview, O.Scope.Project), O.Level.Project).Single(r => r.Key == "SkoleService");
        var module = O.Rows(O.Of(overview, new O.Scope(O.Level.Module, "SkoleService", null)), O.Level.Module);
        module.Sum(r => r.Cases).Should().Be(project.Cases).And.Be(2);
        var own = module.Single(r => r.Key == O.CaseFieldRowKey);
        own.Cases.Should().Be(1);
        own.Approved.Should().Be(1);
        own.Scenarios.Should().BeNull("the row has no scenarios of its own, so no coverage is claimed");
    }

    [Fact]
    public void The_editor_says_what_Testoversikt_does_with_the_field()
    {
        string? Note(string? scenarioModule, string value)
        {
            var form = new PlanPreparePresentation.CaseForm { CaseId = "c1", TestKind = ScenarioTestKind.Technical };
            form.Technical["system"] = value;
            var cut = Render<TechnicalCaseDetails>(p => p.Add(x => x.Form, form).Add(x => x.Suggested, TestWorkCategory.TechnicalApi)
                .Add(x => x.Modules, ["SkoleService", "SkoleAdapter"]).Add(x => x.ScenarioModule, scenarioModule));
            return cut.FindAll("[data-testid=tcd-module-note]").SingleOrDefault()?.TextContent;
        }
        Note(null, "SkoleAdapter").Should().Be("Testoversikt viser testtilfellet under «SkoleAdapter».");
        Note(null, "Altinn").Should().Contain("Ikke en modul i prosjektet").And.Contain("«Uten modultilknytning»");
        Note("SkoleService", "SkoleAdapter").Should().Be("Scenarioet hører til «SkoleService». Testoversikt viser testtilfellet der.");
        Note("SkoleService", "SkoleService").Should().BeNull("nothing to explain");
        Note(null, "").Should().BeNull();
    }
}
