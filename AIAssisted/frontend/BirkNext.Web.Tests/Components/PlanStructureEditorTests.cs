using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// «Rediger struktur» on Testplaner (2026-12-01): the one place a plan's structure is edited. Every change is one saved revision of the plan;
/// a scenario moves with all its test cases; removing a group never deletes a case; a plan changed by someone else is never overwritten.
/// </summary>
public sealed class PlanStructureEditorTests : BunitContext
{
    private static readonly Guid Id = Guid.Parse("7a9c3a1e-0000-0000-0000-000000000001");
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private readonly List<SaveTestPlanDraftRequest> _saved = [];
    private TestPlanDraft _plan = Plan();

    private static TestCaseDraft Case(string id, string suite, string title) => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.ProjectDiscovery, Owner = "library", ScenarioId = id },
        SuiteId = suite, ScenarioKey = id,
        Generated = new TestCaseContent { Title = title, Steps = ["Do it"], ExpectedResult = "Done" },
    };

    private static TestPlanDraft Plan() => new()
    {
        Id = Id, ProjectKey = "library", PlanName = "Regresjon", Revision = 4,
        Suites = [new("a", "Rapportmottak", "reviewer", null) { Order = 0 }, new("b", "Periodeavslutning", "reviewer", null) { Order = 1 }],
        Cases = [Case("c1", "a", "Valid report"), Case("c2", "b", "Close valid period")],
    };

    private IRenderedComponent<PlanStructureEditor> Render(Action<TestPlanDraft>? changed = null)
    {
        _api.Setup(a => a.DraftAsync(Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => (_plan, (string?)null));
        _api.Setup(a => a.SaveAsync(Id, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, SaveTestPlanDraftRequest, CancellationToken>((_, r, _) => _saved.Add(r))
            .ReturnsAsync((Guid _, SaveTestPlanDraftRequest r, CancellationToken _) =>
            {
                _plan = _plan with { Revision = _plan.Revision + 1, Suites = r.Suites, Cases = [.. _plan.Cases.Select(c => c with { SuiteId = r.Cases.FirstOrDefault(x => x.ScenarioId == c.Source.ScenarioId)?.SuiteId ?? c.SuiteId })] };
                return (_plan, (string?)null);
            });
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<PlanStructureEditor>(p => p.Add(x => x.Api, _api.Object).Add(x => x.PlanId, Id)
            .Add(x => x.Changed, Microsoft.AspNetCore.Components.EventCallback.Factory.Create<TestPlanDraft>(this, d => changed?.Invoke(d))));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=pse-group]").Should().HaveCount(2));
        return cut;
    }

    private static List<string?> Groups(IRenderedComponent<PlanStructureEditor> cut) => [.. cut.FindAll("[data-testid=pse-group]").Select(g => g.GetAttribute("data-suite"))];

    [Fact]
    public void A_group_is_renamed_in_place_and_saved_as_one_revision()
    {
        TestPlanDraft? changed = null;
        var cut = Render(d => changed = d);
        cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-rename]").Click();
        cut.Find("[data-testid=pse-rename-input]").Input("Innsending");
        cut.Find("[data-testid=pse-rename-save]").Click();

        cut.WaitForAssertion(() => _saved.Should().ContainSingle().Which.Suites.Single(s => s.Id == "a").Name.Should().Be("Innsending"));
        _saved[0].BaseRevision.Should().Be(4, "the change is saved against the revision shown");
        cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-rename]").TextContent.Should().Be("Innsending");
        changed!.Revision.Should().Be(5, "the owner is told the plan changed");
    }

    [Fact]
    public void A_new_group_and_a_subgroup_are_added()
    {
        var cut = Render();
        cut.Find("[data-testid=pse-new-name]").Input("Feilhåndtering");
        cut.Find("[data-testid=pse-new-add]").Click();
        cut.WaitForAssertion(() => Groups(cut).Should().HaveCount(3));

        cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-add-child]").Click();
        cut.Find("[data-testid=pse-new-child-name]").Input("Korrigering");
        cut.Find("[data-testid=pse-new-child-add]").Click();
        cut.WaitForAssertion(() => _plan.Suites.Should().ContainSingle(s => s.Name == "Korrigering").Which.ParentId.Should().Be("a", "a subgroup of «Rapportmottak»"));
        cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-group]").GetAttribute("data-depth").Should().Be("1");
    }

    [Fact]
    public void Up_and_down_reorder_the_groups_of_a_level()
    {
        var cut = Render();
        Groups(cut).Should().Equal("a", "b");
        cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-up]").HasAttribute("disabled").Should().BeTrue("the first cannot move up");
        cut.Find("[data-testid=pse-group][data-suite=b] [data-testid=pse-up]").Click();
        cut.WaitForAssertion(() => Groups(cut).Should().Equal("b", "a"));
        _plan.Suites.Select(s => (s.Id, s.Order)).Should().BeEquivalentTo(new[] { ("b", 0), ("a", 1) });
    }

    [Fact]
    public void A_group_moved_under_another_becomes_its_subgroup_and_never_into_itself()
    {
        PlanSuiteEditing.Place(Plan(), "a", "a", 0).Error.Should().Contain("kan ikke flyttes inn i seg selv");
        var cut = Render();
        cut.Find("[data-testid=pse-group][data-suite=b] [data-testid=pse-move-group]").Change("a");
        cut.WaitForAssertion(() => _plan.Suites.Single(s => s.Id == "b").ParentId.Should().Be("a"));
    }

    [Fact]
    public void A_scenario_moves_with_all_its_test_cases_through_the_server_operation()
    {
        _api.Setup(a => a.PlaceScenarioAsync(Id, It.IsAny<PlaceScenarioRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, PlaceScenarioRequest r, CancellationToken _) =>
                (_plan = _plan with { Revision = _plan.Revision + 1, Cases = [.. _plan.Cases.Select(c => c.Source.ScenarioId == r.ScenarioId ? c with { SuiteId = r.ToSuiteId! } : c)] }, (string?)null));
        var cut = Render();
        var scenario = cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-scenario]");
        scenario.QuerySelector("[data-testid=pse-move-scenario]")!.Change("b");

        _api.Verify(a => a.PlaceScenarioAsync(Id, It.Is<PlaceScenarioRequest>(r => r.ScenarioId == "c1" && r.ToSuiteId == "b" && r.BaseRevision == 4 && !r.Remove), It.IsAny<CancellationToken>()), Times.Once);
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=pse-group][data-suite=b] [data-testid=pse-scenario]").Should().HaveCount(2));
    }

    [Fact]
    public void Removing_a_group_needs_a_target_for_its_scenarios_and_deletes_no_case()
    {
        _api.Setup(a => a.PlaceScenarioAsync(Id, It.IsAny<PlaceScenarioRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, PlaceScenarioRequest r, CancellationToken _) =>
                (_plan = _plan with { Revision = _plan.Revision + 1, Cases = [.. _plan.Cases.Select(c => c.Source.ScenarioId == r.ScenarioId ? c with { SuiteId = r.ToSuiteId! } : c)] }, (string?)null));
        var cut = Render();
        cut.Find("[data-testid=pse-group][data-suite=a] [data-testid=pse-remove]").Click();
        cut.Find("[data-testid=pse-remove-confirm]").HasAttribute("disabled").Should().BeTrue("its scenario needs somewhere to go");
        cut.Find("[data-testid=pse-remove-target]").Change("b");
        cut.Find("[data-testid=pse-remove-confirm]").Click();

        cut.WaitForAssertion(() => _plan.Suites.Select(s => s.Id).Should().Equal("b"));
        _plan.Cases.Should().HaveCount(2, "no case is deleted").And.OnlyContain(c => c.SuiteId == "b");
    }

    [Fact]
    public void A_plan_changed_by_someone_else_is_read_again_and_never_overwritten()
    {
        var cut = Render();
        _api.Setup(a => a.SaveAsync(Id, It.IsAny<SaveTestPlanDraftRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((TestPlanDraft?)null, "The plan was changed by someone else: it is at revision 5."));
        cut.Find("[data-testid=pse-group][data-suite=b] [data-testid=pse-up]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pse-error]").TextContent.Should().Contain("endret av noen andre"));
        _api.Verify(a => a.DraftAsync(Id, It.IsAny<CancellationToken>()), Times.Exactly(2), "the plan is read again");
    }

    [Fact]
    public void Lagre_som_mal_saves_the_plan_structure_as_a_template()
    {
        _api.Setup(x => x.CreateTemplateAsync(It.IsAny<SaveTestPlanTemplateRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new TestPlanTemplate { Id = "custom:1", Name = "Regresjon" }, (string?)null));
        var cut = Render();
        cut.Find("[data-testid=mtp-save-template-button]").HasAttribute("disabled").Should().BeTrue("a name is needed");
        cut.Find("[data-testid=mtp-save-template-name]").Input("Regresjon");
        cut.Find("[data-testid=mtp-save-template-button]").Click();

        _api.Verify(x => x.CreateTemplateAsync(It.Is<SaveTestPlanTemplateRequest>(r => r.Name == "Regresjon" && r.FromPlan == Id && r.Suites == null), It.IsAny<CancellationToken>()), Times.Once);
        cut.WaitForAssertion(() => cut.Find("[data-testid=pse-notice]").TextContent.Should().Contain("Malen «Regresjon» er lagret"));
    }
}
