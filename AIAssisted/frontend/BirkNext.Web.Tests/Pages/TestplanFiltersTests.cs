using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Moq;
using F = BirkNext.Web.Services.SavedPlanFilters;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-10 (user: «Its becoming long … lets add filters»; «what about automatisert og manuell filters?»; «We need filter for seeded testplans as
/// well»): Testplaner filters in Manuell testing and Teknisk testing — Status, Kjøring, Gjennomføring (+ Verktøy), Opprinnelse, Kilde, search,
/// «Trenger handling» and sorting, from what each row already shows, remembered per workspace in this browser.
/// </summary>
public sealed class TestplanFiltersTests : BunitContext
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid Us52881 = Guid.NewGuid(), Ytelse = Guid.NewGuid(), Own = Guid.NewGuid(), Renovate = Guid.NewGuid(), Mixed = Guid.NewGuid(), Shared = Guid.NewGuid();

    private static TestPlanReadiness R(TestPlanReadinessState state, int active) => new(state, active, 0, state == TestPlanReadinessState.WaitingForAnswer ? 1 : 0, 0, 0, null);

    private static TestPlanDraftSummary Plan(Guid id, string name, int cases, TestPlanReadinessState state, int minutesAgo, string? delivery = null) =>
        new(id, "project:m2lb", name, delivery, 1, cases, 0, 0, 0, 0, 0, "anna", T0.AddMinutes(-minutesAgo)) { ProjectName = "M2LB", Readiness = R(state, cases), AutomatedCases = 0 };

    private static List<TestPlanDraftSummary> Plans() =>
    [
        Plan(Us52881, "US 52881 – kodemappinger via API Quality Review", 13, TestPlanReadinessState.InProgress, 5, "US 52881 · T093") with
            { Seeded = true, SeedKey = "m2lb-us52881-kodemappinger", Automation = new(true, ["API Quality Review"]), AutomatedCases = 13 },
        Plan(Ytelse, "M2LB – Ytelsestest", 12, TestPlanReadinessState.InProgress, 50) with { Permanent = true },
        Plan(Own, "Regresjon sprint 14", 4, TestPlanReadinessState.WaitingForAnswer, 1),
        Plan(Renovate, "M2LB – Renovate-regler for skolenærvær-modulene", 7, TestPlanReadinessState.WaitingForAnswer, 30) with
            { Seeded = true, Automation = new(true, ["Dependency Review"]) },
        Plan(Mixed, "Skolenærvær – blandet", 6, TestPlanReadinessState.ReadyToRun, 20) with { Seeded = true, AutomatedCases = 2 },
        Plan(Shared, "Delt plan fra Kari", 3, TestPlanReadinessState.Empty, 40) with { SharedBy = "kari" },
    ];

    private IRenderedComponent<SavedPlans> Render(Dictionary<Guid, PlanSourceStatus>? status = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var workspace = new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = Plans(), PlanStatus = status };
        return Render<SavedPlans>(p => p.Add(x => x.Workspace, workspace).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object));
    }

    private static List<string?> Shown(IRenderedComponent<SavedPlans> cut) => [.. cut.FindAll("[data-testid=mt-plan]").Select(r => r.GetAttribute("data-plan"))];

    private static void Choose(IRenderedComponent<SavedPlans> cut, string filter, string value) =>
        cut.Find($"[data-testid=mt-plans-filter][data-filter={filter}] [data-testid=mt-plans-filter-option][data-value='{value}']").Click();

    [Fact]
    public void Gjennomforing_splits_automated_manual_and_mixed_and_Verktoy_appears_only_for_automated_work()
    {
        var cut = Render();
        cut.FindAll("[data-testid=mt-plans-filter][data-filter=tool]").Should().BeEmpty("Verktøy comes with Automatisert or Blandet");

        Choose(cut, F.Execution, "automated");
        Shown(cut).Should().BeEquivalentTo([Us52881.ToString(), Renovate.ToString()], "a plan set to run automatically, or with only automated cases");
        cut.FindAll("[data-testid=mt-plans-filter][data-filter=tool] [data-testid=mt-plans-filter-option]").Select(o => o.GetAttribute("data-value"))
            .Should().Equal("API Quality Review", "Dependency Review");

        Choose(cut, F.Tool, "API Quality Review");
        Shown(cut).Should().Equal(Us52881.ToString());

        Choose(cut, F.Execution, "automated");   // off again: Verktøy is cleared with it
        Choose(cut, F.Execution, "mixed");
        Shown(cut).Should().Equal(Mixed.ToString());
        Choose(cut, F.Execution, "mixed");
        Choose(cut, F.Execution, "manual");
        Shown(cut).Should().BeEquivalentTo([Ytelse.ToString(), Own.ToString(), Shared.ToString()]);
    }

    [Fact]
    public void Opprinnelse_finds_seeded_protected_own_and_shared_plans()
    {
        var cut = Render();
        var origin = cut.FindAll("[data-testid=mt-plans-filter][data-filter=origin] [data-testid=mt-plans-filter-option]");
        origin.Select(o => (o.GetAttribute("data-value"), o.QuerySelector(".ui-chip-text")!.TextContent.Trim(), o.QuerySelector(".ui-chip-count")!.TextContent.Trim())).Should().Equal(
            ("own", "Egne", "1"), ("seeded", "Fra BirkNext", "3"), ("protected", "Fra BirkNext · felles", "1"), ("shared", "Delt med meg", "1"));

        Choose(cut, F.Origin, "seeded");
        Shown(cut).Should().BeEquivalentTo([Us52881.ToString(), Renovate.ToString(), Mixed.ToString()]);
        Choose(cut, F.Origin, "protected");
        Shown(cut).Should().HaveCount(4, "two options in one filter widen");
        Choose(cut, F.Execution, "automated");
        Shown(cut).Should().BeEquivalentTo([Us52881.ToString(), Renovate.ToString()], "two filters narrow each other");
    }

    [Fact]
    public void Search_needs_action_and_sorting_work_together_and_a_count_says_how_many_are_shown()
    {
        var cut = Render(new() { [Ytelse] = new() { State = "Må gjennomgås" } });

        cut.Find("[data-testid=mt-plans-filter-count]").TextContent.Should().Be("Viser 6 av 6 testplaner");
        cut.Find("[data-testid=mt-plans-search]").Input("52881");
        Shown(cut).Should().Equal(Us52881.ToString());
        cut.Find("[data-testid=mt-plans-search]").Input("T093");
        Shown(cut).Should().Equal([Us52881.ToString()], "the delivery label is searched too");
        cut.Find("[data-testid=mt-plans-filter-count]").TextContent.Should().Be("Viser 1 av 6 testplaner (filtrert)");
        cut.Find("[data-testid=mt-plans-filters-clear]").Click();

        cut.Find("[data-testid=mt-plans-needs-action]").Click();
        Shown(cut).Should().BeEquivalentTo([Own.ToString(), Renovate.ToString(), Ytelse.ToString()], "waiting for an answer, or must be reviewed against the source");
        cut.Find("[data-testid=mt-plans-needs-action]").Click();

        Shown(cut).First().Should().Be(Own.ToString(), "newest change first; protected plans are no longer pinned on top");
        cut.Find("[data-testid=mt-plans-sort]").Change(nameof(F.Sort.Name));
        Shown(cut).First().Should().Be(Shared.ToString());
    }

    [Fact]
    public void A_filter_that_hides_everything_says_so_and_offers_to_clear()
    {
        var cut = Render();
        Choose(cut, F.Origin, "shared");
        cut.FindAll("[data-testid=mt-plans-filter][data-filter=execution] [data-value=automated]").Should().BeEmpty("an option no plan has under the other filters is hidden");
        cut.Find("[data-testid=mt-plans-search]").Input("52881");
        Shown(cut).Should().BeEmpty();
        cut.Find("[data-testid=mt-plans-filtered-none]").TextContent.Should().Contain("Ingen testplaner passer filtrene");
        cut.FindAll("[data-testid=mt-plans-none]").Should().BeEmpty("the project has plans; they are only filtered away");
        cut.Find("[data-testid=mt-plans-filtered-clear]").Click();
        Shown(cut).Should().HaveCount(6);
    }

    [Fact]
    public void The_choice_is_remembered_per_workspace_and_a_broken_stored_value_is_no_filter()
    {
        var stored = F.Serialize(new F.State().Toggle(F.Origin, "seeded") with { Search = "skole", Order = F.Sort.Status });
        var back = F.Deserialize(stored);
        back.Has(F.Origin, "seeded").Should().BeTrue();
        (back.Search, back.Order).Should().Be(("skole", F.Sort.Status));
        F.Deserialize("{not json").Any.Should().BeFalse();
        F.Deserialize("""{"Chosen":{"unknown":["x"]}}""").Chosen.Should().BeEmpty("an unknown filter is dropped");
        F.StorageKey(true).Should().NotBe(F.StorageKey(false));

        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", F.StorageKey(false)).SetResult(F.Serialize(new F.State().Toggle(F.Origin, "shared")));
        var workspace = new TestPlanWorkspace { ProjectKey = "m2lb", CanWrite = true, Drafts = Plans() };
        var cut = Render<SavedPlans>(p => p.Add(x => x.Workspace, workspace).Add(x => x.Api, new Mock<ITestPlanSuggestionsApiService>().Object));
        cut.WaitForAssertion(() => Shown(cut).Should().Equal(Shared.ToString()));
    }
}
