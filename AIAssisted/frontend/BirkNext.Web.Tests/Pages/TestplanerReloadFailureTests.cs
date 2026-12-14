using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14 (status honesty, found by TesterJourneysRealM2lbTests while the PC was suspended): a reload after an action on Testplaner (copy,
/// share, archive, import) that could not read the plans replaced the list with «0 aktive · 0 arkiverte testplaner» and «Du har ikke tilgang til å
/// opprette testplaner» — neither was known. The list shown stays under a warning with «Prøv igjen»; a first load that fails never says «0» or
/// «ingen tilgang». Manual Testing and Technical Testing → Testplaner.
/// </summary>
public sealed class TestplanerReloadFailureTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private const string Unreachable = "Test Plan Suggestions is not reachable.";
    private readonly Mock<ITestPlanSuggestionsApiService> _api = new();
    private readonly Queue<bool> _answers = new();

    private static TestPlanDraftSummary Summary(Guid id, string name, ScenarioTestKind kind) =>
        new(id, "project:library", name, null, 3, 2, 1, 0, 0, 0, 0, "anna", DateTimeOffset.UtcNow) { Kind = kind };

    /// <param name="answers">Per read of the plans: true = the plans, false = not reachable (the last answer repeats).</param>
    private void Setup(ScenarioTestKind kind, params bool[] answers)
    {
        foreach (var a in answers) _answers.Enqueue(a);
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Loaded("Imported", "library", "Library")).Object);
        _api.Setup(x => x.ProjectAsync("library", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                var ok = _answers.Count > 1 ? _answers.Dequeue() : _answers.Peek();
                return ok
                    ? (new TestPlanWorkspace { ProjectKey = "library", GuideKey = "project:library", CanWrite = true, Drafts = [Summary(PlanId, "Library – aktiv plan", kind)], ArchivedDrafts = [] }, (string?)null)
                    : ((TestPlanWorkspace?)null, Unreachable);
            });
        Services.AddSingleton(_api.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<T> Open<T>(string url) where T : IComponent
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(url);
        var cut = Render<T>();
        cut.WaitForAssertion(() => cut.Find("[aria-busy=false]"));
        return cut;
    }

    /// <summary>What every action on a plan does afterwards (copy, share, archive, import): SavedPlans asks the page to read the plans again.</summary>
    private static void ReloadAfterAnAction(IRenderedComponent<SavedPlans> saved) =>
        saved.InvokeAsync(() => saved.Instance.Changed.InvokeAsync()).GetAwaiter().GetResult();

    [Fact]
    public void Manual_Testing_keeps_the_list_under_a_warning_when_the_reload_after_an_action_fails_and_never_claims_0_plans_or_no_access()
    {
        Setup(ScenarioTestKind.Manual, true, false);
        var cut = Open<ManualTesting>("manual-testing/plans");
        cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle();

        ReloadAfterAnAction(cut.FindComponent<SavedPlans>());

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-reload-error]").TextContent.Should().Contain("Kunne ikke hente testplanene på nytt").And.Contain(Unreachable));
        cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle("the list shown before stays");
        cut.Find("[data-testid=mt-plans-counts]").TextContent.Should().Be("1 aktive · 0 arkiverte testplaner");
        cut.Markup.Should().NotContain("Du har ikke tilgang til å opprette testplaner");
        cut.FindAll("[data-testid=mt-create-action] button").Should().OnlyContain(b => !b.HasAttribute("disabled"), "access was known before the failed reload");
        cut.FindAll("[data-testid=mt-error]").Should().BeEmpty("one message, above the list");
    }

    [Fact]
    public void Manual_Testing_Prov_igjen_after_a_failed_reload_reads_the_plans_again_and_the_warning_goes()
    {
        Setup(ScenarioTestKind.Manual, true, false, true);
        var cut = Open<ManualTesting>("manual-testing/plans");
        ReloadAfterAnAction(cut.FindComponent<SavedPlans>());
        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-reload-error]"));

        cut.Find("[data-testid=mt-plans-reload-retry]").Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-plans-reload-error]").Should().BeEmpty());
        cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle();
    }

    [Fact]
    public void Manual_Testing_whose_first_read_fails_says_the_number_and_the_access_are_unknown_not_0_and_no_access()
    {
        Setup(ScenarioTestKind.Manual, false);
        var cut = Open<ManualTesting>("manual-testing/plans");

        var counts = cut.Find("[data-testid=mt-plans-counts]");
        counts.GetAttribute("data-unknown").Should().Be("true");
        counts.TextContent.Should().Be("Antall testplaner er ukjent");
        cut.Markup.Should().NotContain("Du har ikke tilgang til å opprette testplaner");
        cut.Find("[data-testid=mt-new-plan-why]").GetAttribute("data-reason").Should().Be("unknown");
        cut.Find("[data-testid=mt-error]").TextContent.Should().Contain(Unreachable);
    }

    [Fact]
    public void Technical_Testing_keeps_the_list_under_a_warning_when_the_reload_after_an_action_fails()
    {
        Setup(ScenarioTestKind.Technical, true, false);
        var cut = Open<TechnicalTestingPlans>("technical-testing/plans");
        cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle();

        ReloadAfterAnAction(cut.FindComponent<SavedPlans>());

        cut.WaitForAssertion(() => cut.Find("[data-testid=mt-plans-reload-error]").TextContent.Should().Contain("Kunne ikke hente testplanene på nytt"));
        cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle("the list shown before stays");
        cut.FindAll("[data-testid=ttp-error]").Should().BeEmpty();
    }

    [Fact]
    public void Technical_Testing_whose_first_read_fails_says_so_with_Prov_igjen_never_Velg_et_prosjekt()
    {
        Setup(ScenarioTestKind.Technical, false, true);
        var cut = Open<TechnicalTestingPlans>("technical-testing/plans");

        cut.Find("[data-testid=ttp-error]").TextContent.Should().Contain(Unreachable);
        cut.FindAll("[data-testid=ttp-no-project]").Should().BeEmpty();
        cut.Find("[data-testid=ttp-retry]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=mt-plan]").Should().ContainSingle());
        cut.FindAll("[data-testid=ttp-error]").Should().BeEmpty();
    }
}
