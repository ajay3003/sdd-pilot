using BirkNext.Api.Services.CriticalE2E.Automation;
using BirkNext.CriticalE2E;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.CriticalE2E;

/// <summary>
/// UI Test Automation ↔ test plans (2026-12-04): the derived status rule (never a bare claim), what suits browser automation, the plan as
/// scenarios with their test cases (a scenario, a test case, or both are separate targets), and the link store.
/// </summary>
public sealed class UiTestAutomationTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static AutomationLink Link(string? flowId = "f1", string fingerprint = "fp", AutomationTargetKind target = AutomationTargetKind.TestCase, DateTimeOffset? confirmed = null) => new()
    {
        Id = "l1", PlanId = Guid.Parse("11111111-1111-1111-1111-111111111111"), PlanName = "Regresjon", Target = target, TargetId = "c1", Title = "Søk etter barn",
        Fingerprint = fingerprint, EnvironmentId = "env-1", FlowId = flowId, LinkedAt = At, LinkedBy = "Local session", ConfirmedAt = confirmed, ConfirmedBy = confirmed is null ? null : "Local session",
    };

    private static CriticalE2EFlowDefinition Flow(int version = 2, bool enabled = true) => new()
    {
        Id = "f1", Name = "Søk", Module = "M2LB", ProfileId = "dev", EnvironmentId = "env-1", Enabled = enabled, Version = version, Mode = CriticalE2EExecutionMode.CompanionBrowser,
        Steps = [new CriticalE2EStepDefinition { StepId = "s1", BrowserAction = CompanionActionKind.AssertVisible, Selector = new CompanionSelector { Kind = CompanionSelectorKind.TestId, Value = "ok" }, IsFinalAssertion = true }],
    };

    private static CriticalE2ERunResult Run(CriticalE2EStatus status, int version = 2, int minutes = 0) =>
        new() { RunId = Guid.NewGuid().ToString("N"), FlowId = "f1", Status = status, FlowVersion = version, StartedAt = At.AddMinutes(minutes) };

    // ── Status rule ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Chosen_without_a_flow_is_planned()
    {
        AutomationLinkRules.Evaluate(Link(flowId: null), null, [], "fp").State.Should().Be(AutomationLinkState.Planned);
    }

    [Fact]
    public void A_linked_flow_without_a_passing_run_is_in_progress()
    {
        AutomationLinkRules.Evaluate(Link(), Flow(), [], "fp").State.Should().Be(AutomationLinkState.InProgress);
        AutomationLinkRules.Evaluate(Link(), Flow(), [Run(CriticalE2EStatus.Blocked)], "fp").State.Should().Be(AutomationLinkState.InProgress, "a blocked run proves nothing either way");
    }

    [Fact]
    public void A_pass_on_the_current_flow_version_is_automated()
    {
        var (state, reason) = AutomationLinkRules.Evaluate(Link(), Flow(version: 2), [Run(CriticalE2EStatus.Passed, version: 2)], "fp");
        state.Should().Be(AutomationLinkState.Automated);
        reason.Should().Contain("version 2");
    }

    [Fact]
    public void A_pass_on_an_older_flow_version_does_not_count()
    {
        AutomationLinkRules.Evaluate(Link(), Flow(version: 3), [Run(CriticalE2EStatus.Passed, version: 2)], "fp").State.Should().Be(AutomationLinkState.InProgress);
    }

    [Fact]
    public void A_person_can_confirm_automated_only_while_a_flow_is_linked()
    {
        AutomationLinkRules.Evaluate(Link(confirmed: At), Flow(), [], "fp").State.Should().Be(AutomationLinkState.Automated);
        AutomationLinkRules.Evaluate(Link(flowId: null, confirmed: At), null, [], "fp").State.Should().Be(AutomationLinkState.Planned, "a confirmation without a flow is never shown as automated");
    }

    [Fact]
    public void A_failing_latest_run_needs_a_check_even_after_an_earlier_pass()
    {
        AutomationLinkRules.Evaluate(Link(), Flow(), [Run(CriticalE2EStatus.Passed, minutes: 0), Run(CriticalE2EStatus.Failed, minutes: 5)], "fp")
            .State.Should().Be(AutomationLinkState.NeedsCheck);
    }

    [Theory]
    [InlineData("changed", "changed in the test plan")]
    [InlineData(null, "no longer in the test plan")]
    public void A_changed_or_removed_target_needs_a_check(string? current, string reason)
    {
        var result = AutomationLinkRules.Evaluate(Link(), Flow(), [Run(CriticalE2EStatus.Passed)], current);
        result.State.Should().Be(AutomationLinkState.NeedsCheck);
        result.Reason.Should().Contain(reason);
    }

    [Fact]
    public void A_removed_or_disabled_flow_needs_a_check()
    {
        AutomationLinkRules.Evaluate(Link(), null, [], "fp").Reason.Should().Contain("removed");
        AutomationLinkRules.Evaluate(Link(), Flow(enabled: false), [Run(CriticalE2EStatus.Passed)], "fp").Reason.Should().Contain("disabled");
    }

    [Theory]
    [InlineData(TestPlanLifecycle.Deleted)]
    [InlineData(null)]
    public void A_deleted_test_plan_needs_a_check_and_says_the_flow_stays(TestPlanLifecycle? plan)
    {
        var (state, reason) = AutomationLinkRules.Evaluate(Link(), Flow(), [Run(CriticalE2EStatus.Passed)], "fp", plan);
        state.Should().Be(AutomationLinkState.NeedsCheck);
        reason.Should().Contain("deleted").And.Contain("flow stays");
    }

    [Fact]
    public void An_archived_test_plan_keeps_its_status()
    {
        AutomationLinkRules.Evaluate(Link(), Flow(), [Run(CriticalE2EStatus.Passed)], "fp", TestPlanLifecycle.Archived).State.Should().Be(AutomationLinkState.Automated);
    }

    [Fact]
    public void Manual_testing_reads_norwegian_labels()
    {
        AutomationLinkRules.NorwegianLabel(AutomationLinkState.Automated).Should().Be("Automatisert");
        AutomationLinkRules.NorwegianLabel(AutomationLinkState.NeedsCheck).Should().Be("Automatisering må sjekkes");
    }

    // ── Candidacy ────────────────────────────────────────────────────────────────────────────────────────

    private static TestCaseDraft Case(string id, string title = "Søk", string? scenarioKey = null, ScenarioSourceKind kind = ScenarioSourceKind.ProjectDiscovery,
        string? capability = null, TestExecutionMethod? method = null, TestCaseType? type = null, List<TestCaseDataLink>? data = null) => new()
        {
            Source = new ScenarioReference { Kind = kind, Owner = "p", ScenarioId = id, Fingerprint = "src-" + id },
            Generated = new TestCaseContent { Title = title, Steps = ["Åpne siden", "Søk"], ExpectedResult = "Treff vises", Capability = capability },
            Edits = new TestCaseEdits { ExecutionMethod = method, TestType = type },
            ScenarioKey = scenarioKey, TestData = data ?? [],
        };

    [Fact]
    public void Candidacy_follows_what_the_plan_recorded()
    {
        AutomationLinkRules.CaseCandidacy(Case("a", method: TestExecutionMethod.Manual)).Candidacy.Should().Be(AutomationCandidacy.ManualOnly);
        AutomationLinkRules.CaseCandidacy(Case("b", capability: "api-contract")).Candidacy.Should().Be(AutomationCandidacy.NotUi);
        AutomationLinkRules.CaseCandidacy(Case("c", type: TestCaseType.Performance)).Candidacy.Should().Be(AutomationCandidacy.NotUi);
        AutomationLinkRules.CaseCandidacy(Case("d", method: TestExecutionMethod.Automated)).Candidacy.Should().Be(AutomationCandidacy.Candidate);
        AutomationLinkRules.CaseCandidacy(Case("e", capability: "ui-source")).Candidacy.Should().Be(AutomationCandidacy.Candidate);
        AutomationLinkRules.CaseCandidacy(Case("f", type: TestCaseType.EndToEnd)).Candidacy.Should().Be(AutomationCandidacy.Candidate);
        // 2026-12-10: Ende til ende is a Testnivå now; a functional case at that level is the same candidate.
        AutomationLinkRules.CaseCandidacy(Case("f2", type: TestCaseType.Functional) is var f2 ? f2 with { Edits = f2.Edits with { TestLevel = ScenarioTestLevel.EndToEnd } } : null!).Candidacy.Should().Be(AutomationCandidacy.Candidate);
        AutomationLinkRules.CaseCandidacy(Case("g")).Candidacy.Should().Be(AutomationCandidacy.Possible);
        AutomationLinkRules.CaseCandidacy(Case("h") with { Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Technical } }).Candidacy.Should().Be(AutomationCandidacy.Candidate);
        AutomationLinkRules.CaseCandidacy(Case("i") with { Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Both } }).Reason.Should().Contain("Begge");
    }

    // ── Plan tree ────────────────────────────────────────────────────────────────────────────────────────

    private static TestPlanDraft Plan() => new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), PlanName = "Regresjon", ProjectKey = "m2lb", Revision = 4,
        PlannedScenarios = [new PlannedScenario { ScenarioId = "s-planned", Title = "Planlagt scenario", Order = 0 }],
        Cases =
        [
            Case("s-search", "Søk etter barn", capability: "ui-source"),
            Case("m-1", "Søk uten treff", scenarioKey: "s-search", kind: ScenarioSourceKind.Manual),
            Case("m-loose", "Fritt testtilfelle", kind: ScenarioSourceKind.Manual),
        ],
    };

    private static AutomationLinkStatus Status(AutomationLink l, string? fp) => new() { Link = l, State = fp is null ? AutomationLinkState.NeedsCheck : AutomationLinkState.Planned, Reason = "" };

    [Fact]
    public void The_plan_reads_as_scenarios_with_their_test_cases()
    {
        var view = AutomationPlanTree.Build(Plan(), "env-1", [], Status);
        view.Scenarios.Select(s => s.Title).Should().Equal("Planlagt scenario", "Søk etter barn", "Test cases without a scenario");
        var search = view.Scenarios.Single(s => s.ScenarioId == "s-search");
        search.Scenario!.Kind.Should().Be(AutomationTargetKind.Scenario);
        search.Cases.Select(c => c.Id).Should().Equal("s-search", "m-1");
        view.Scenarios.Last().Scenario.Should().BeNull("cases without a scenario are case-only targets");
    }

    [Fact]
    public void A_scenario_and_a_test_case_under_it_are_separate_targets()
    {
        var plan = Plan();
        var fps = AutomationPlanTree.Fingerprints(plan);
        var scenarioLink = Link(flowId: null, fingerprint: fps[(AutomationTargetKind.Scenario, "s-search")], target: AutomationTargetKind.Scenario) with { Id = "ls", TargetId = "s-search" };
        var caseLink = Link(flowId: null, fingerprint: fps[(AutomationTargetKind.TestCase, "m-1")]) with { Id = "lc", TargetId = "m-1" };
        var view = AutomationPlanTree.Build(plan, "env-1", [scenarioLink, caseLink], Status);
        var search = view.Scenarios.Single(s => s.ScenarioId == "s-search");
        search.Scenario!.Status!.Link.Id.Should().Be("ls");
        search.Cases.Single(c => c.Id == "s-search").Status.Should().BeNull("the scenario's own case is not chosen just because its scenario is");
        search.Cases.Single(c => c.Id == "m-1").Status!.Link.Id.Should().Be("lc");
        view.Orphaned.Should().BeEmpty();
    }

    [Fact]
    public void A_link_whose_target_left_the_plan_is_kept_as_orphaned()
    {
        var gone = Link(flowId: null) with { Id = "lg", TargetId = "removed-case" };
        var view = AutomationPlanTree.Build(Plan(), "env-1", [gone], Status);
        view.Orphaned.Should().ContainSingle(o => o.Link.Id == "lg" && o.State == AutomationLinkState.NeedsCheck);
    }

    [Fact]
    public void Editing_a_test_case_changes_its_fingerprint_but_not_its_scenarios()
    {
        var plan = Plan();
        var before = AutomationPlanTree.Fingerprints(plan);
        var edited = plan with { Cases = [.. plan.Cases.Select(c => c.Source.ScenarioId == "m-1" ? c with { Edits = c.Edits with { ExpectedResult = "Ingen treff vises" } } : c)] };
        var after = AutomationPlanTree.Fingerprints(edited);
        after[(AutomationTargetKind.TestCase, "m-1")].Should().NotBe(before[(AutomationTargetKind.TestCase, "m-1")]);
        after[(AutomationTargetKind.Scenario, "s-search")].Should().Be(before[(AutomationTargetKind.Scenario, "s-search")]);
    }

    [Fact]
    public void A_new_flow_carries_the_test_data_the_plan_linked()
    {
        var data = new TestCaseDataLink { AssetId = "asset-1", Alias = "barn-fnr" };
        var plan = Plan() with { Cases = [Case("s-search", data: [data, new TestCaseDataLink { AssetId = "gone", Alias = "x", Resolved = false }]), Case("m-1", scenarioKey: "s-search", kind: ScenarioSourceKind.Manual, data: [data])] };
        var scenario = Link(target: AutomationTargetKind.Scenario) with { TargetId = "s-search" };
        UiTestAutomationService.DataOf(plan, scenario).Should().ContainSingle(d => d.AssetId == "asset-1", "one per asset, unresolved links left out");
    }

    // ── Store ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_store_keeps_one_link_per_plan_target_and_environment_and_survives_a_restart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "uta-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AutomationLinkStore(dir);
            var first = store.Add(Link(flowId: null));
            store.Add(Link(flowId: null) with { Id = "other" }).Id.Should().Be(first.Id, "the same target in the same environment is linked once");
            store.Add(Link(flowId: null) with { Id = "env2", EnvironmentId = "env-2" });
            store.Update(first.Id, l => l with { FlowId = "f1" });

            var reloaded = new AutomationLinkStore(dir);
            reloaded.All().Should().HaveCount(2);
            reloaded.Get(first.Id)!.FlowId.Should().Be("f1");
            reloaded.Remove("env2").Should().BeTrue();
            reloaded.Clear();
            new AutomationLinkStore(dir).All().Should().BeEmpty();
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }
}
