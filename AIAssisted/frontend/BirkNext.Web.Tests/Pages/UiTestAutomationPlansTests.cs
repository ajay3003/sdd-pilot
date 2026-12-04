using BirkNext.CriticalE2E;
using BirkNext.TestPlanning;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// UI Test Automation's test plan panel (2026-12-04): a test plan is chosen, then a scenario, a test case, or a scenario and individual test cases
/// under it; each becomes its own link with a derived status. Archived and deleted plans say what happens to their links.
/// </summary>
public sealed class UiTestAutomationPlansTests : BunitContext
{
    private static readonly Guid PlanId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class FakeApi(AutomationPlanView view, List<AutomationPlanOption>? plans = null) : IUiTestAutomationApiService
    {
        public AutomationPlanView View { get; set; } = view;
        public AutomationLinkRequest? Linked { get; private set; }
        public AutomationConfirmRequest? Confirmed { get; private set; }
        public Task<List<AutomationPlanOption>> PlansAsync(string environmentId, CancellationToken ct = default) =>
            Task.FromResult(plans ?? [new AutomationPlanOption(PlanId, "Regresjon", "m2lb", "M2LB", 1, 2, 0, DateTimeOffset.UnixEpoch, View.Lifecycle)]);
        public Task<AutomationPlanView?> PlanAsync(Guid planId, string environmentId, CancellationToken ct = default) => Task.FromResult<AutomationPlanView?>(View);
        public Task<List<PlanAutomationStatus>> PlanStatusAsync(Guid planId, CancellationToken ct = default) => Task.FromResult(new List<PlanAutomationStatus>());
        public Task<AutomationPlanView> LinkAsync(AutomationLinkRequest request, CancellationToken ct = default) { Linked = request; return Task.FromResult(View); }
        public Task<AutomationLinkStatus> LinkFlowAsync(AutomationFlowLinkRequest request, CancellationToken ct = default) => Task.FromResult(new AutomationLinkStatus());
        public Task<AutomationLinkStatus> CreateFlowAsync(AutomationCreateFlowRequest request, CancellationToken ct = default) => Task.FromResult(new AutomationLinkStatus());
        public Task<AutomationLinkStatus> ConfirmAsync(AutomationConfirmRequest request, CancellationToken ct = default) { Confirmed = request; return Task.FromResult(new AutomationLinkStatus()); }
        public Task UnlinkAsync(string linkId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<List<AutomationLink>> LinksOfFlowAsync(string flowId, CancellationToken ct = default) => Task.FromResult(new List<AutomationLink>());
    }

    private static AutomationPlanItem Item(AutomationTargetKind kind, string id, string title, AutomationLinkStatus? status = null,
        AutomationCandidacy candidacy = AutomationCandidacy.Candidate) =>
        new() { Kind = kind, Id = id, Title = title, Candidacy = candidacy, CandidacyReason = "test", Fingerprint = "fp-" + id, Status = status };

    private static AutomationLinkStatus Linked(string linkId, AutomationLinkState state, string? flowId = null) => new()
    {
        Link = new AutomationLink { Id = linkId, PlanId = PlanId, TargetId = "x", Title = "x", EnvironmentId = "env-1", FlowId = flowId },
        State = state, Reason = AutomationLinkRules.Label(state) + " because of the test", FlowName = flowId is null ? null : "Søk",
    };

    private static AutomationPlanView View(TestPlanLifecycle lifecycle = TestPlanLifecycle.Active, AutomationLinkStatus? caseStatus = null, List<AutomationLinkStatus>? orphaned = null) => new()
    {
        PlanId = PlanId, PlanName = "Regresjon", EnvironmentId = "env-1", Lifecycle = lifecycle,
        Scenarios =
        [
            new AutomationPlanScenario
            {
                ScenarioId = "s1", Title = "Søk etter barn", Scenario = Item(AutomationTargetKind.Scenario, "s1", "Søk etter barn"),
                Cases = [Item(AutomationTargetKind.TestCase, "s1", "Søk etter barn"), Item(AutomationTargetKind.TestCase, "m1", "Søk uten treff", caseStatus),
                    Item(AutomationTargetKind.TestCase, "m2", "Manuell kontroll", candidacy: AutomationCandidacy.ManualOnly)],
            },
        ],
        Orphaned = orphaned ?? [],
    };

    private IRenderedComponent<UiTestAutomationPlans> Render(FakeApi api)
    {
        Services.AddSingleton<IUiTestAutomationApiService>(api);
        var cut = Render<UiTestAutomationPlans>(p => p.Add(c => c.EnvironmentId, "env-1").Add(c => c.ProfileId, "dev"));
        cut.Find("[data-testid=uta-plan-select]").Change(PlanId.ToString());
        return cut;
    }

    [Fact]
    public void A_scenario_and_one_test_case_under_it_can_be_chosen_together()
    {
        var api = new FakeApi(View());
        var cut = Render(api);
        cut.Find("[data-testid=uta-check-Scenario-s1]").Change(true);
        cut.Find("[data-testid=uta-check-TestCase-m1]").Change(true);
        cut.Find("[data-testid=uta-link]").TextContent.Should().Contain("(2)");
        cut.Find("[data-testid=uta-link]").Click();
        api.Linked!.Targets.Should().BeEquivalentTo([new AutomationTargetRef(AutomationTargetKind.Scenario, "s1"), new AutomationTargetRef(AutomationTargetKind.TestCase, "m1")]);
        api.Linked.EnvironmentId.Should().Be("env-1");
    }

    [Fact]
    public void Only_a_test_case_can_be_chosen()
    {
        var api = new FakeApi(View());
        var cut = Render(api);
        cut.Find("[data-testid=uta-check-TestCase-s1]").Change(true);
        cut.Find("[data-testid=uta-link]").Click();
        api.Linked!.Targets.Should().Equal(new AutomationTargetRef(AutomationTargetKind.TestCase, "s1"));
    }

    [Fact]
    public void The_suited_filter_hides_manual_only_items()
    {
        var cut = Render(new FakeApi(View()));
        cut.FindAll("[data-testid=uta-item-TestCase-m2]").Should().HaveCount(1);
        cut.Find("[data-testid=uta-only-suited]").Change(true);
        cut.FindAll("[data-testid=uta-item-TestCase-m2]").Should().BeEmpty();
    }

    [Fact]
    public void A_planned_item_offers_create_or_link_and_no_automated_mark()
    {
        var cut = Render(new FakeApi(View(caseStatus: Linked("l1", AutomationLinkState.Planned))));
        cut.Find("[data-testid=uta-state-l1]").TextContent.Should().Be("Planned");
        cut.FindAll("[data-testid=uta-create-flow-l1]").Should().HaveCount(1);
        cut.FindAll("[data-testid=uta-confirm-l1]").Should().BeEmpty("without a linked flow nothing can be marked automated");
        cut.FindAll("[data-testid=uta-check-TestCase-m1]").Should().BeEmpty("a chosen item is not chosen twice");
    }

    [Fact]
    public void A_linked_flow_can_be_marked_automated()
    {
        var api = new FakeApi(View(caseStatus: Linked("l1", AutomationLinkState.InProgress, flowId: "f1")));
        var cut = Render(api);
        cut.Find("[data-testid=uta-confirm-l1]").Click();
        api.Confirmed.Should().Be(new AutomationConfirmRequest("l1", true));
    }

    [Fact]
    public void An_archived_plan_keeps_statuses_but_nothing_new_is_chosen()
    {
        var cut = Render(new FakeApi(View(TestPlanLifecycle.Archived)));
        cut.Find("[data-testid=uta-plan-archived]").TextContent.Should().Contain("restored");
        cut.Find("[data-testid=uta-check-Scenario-s1]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=uta-link]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void A_deleted_plan_lists_its_links_to_unlink_and_says_flows_stay()
    {
        var view = View(TestPlanLifecycle.Deleted, orphaned: [Linked("l9", AutomationLinkState.NeedsCheck, flowId: "f1")]) with { Scenarios = [] };
        var cut = Render(new FakeApi(view));
        cut.Find("[data-testid=uta-plan-deleted]").TextContent.Should().Contain("flows stay");
        cut.Find("[data-testid=uta-state-l9]").TextContent.Should().Be("Needs check");
        cut.FindAll("[data-testid=uta-unlink-l9]").Should().NotBeEmpty();
    }

    [Fact]
    public void Without_the_service_the_panel_says_so_instead_of_failing()
    {
        var cut = Render<UiTestAutomationPlans>(p => p.Add(c => c.EnvironmentId, "env-1"));
        cut.Find("[data-testid=uta-unavailable]").Should().NotBeNull();
    }
}
