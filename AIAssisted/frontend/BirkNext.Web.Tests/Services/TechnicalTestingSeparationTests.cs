using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using D = BirkNext.Web.Services.TechnicalTestingDashboard;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;
using T = BirkNext.Web.Services.TechnicalTestingPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Technical Testing V1/V2 (2026-11-28): one inventory and one plan store, three independent assessments (what / how / how certain), the person's
/// method choice, the shared scope contract, separate manual and technical populations, technical case details and per-case results. Every figure is
/// compared by exact identities against the fixture below (the oracle), never by count alone. T-numbers refer to the V2 test matrix.
/// </summary>
public sealed class TechnicalTestingSeparationTests : BunitContext
{
    // ── Fixture (oracle): two modules (Skole, Hendelse), each with its own specification, contracts and test document ───────────────────────────

    private static DiscoveredScenario C(string id, string capability, ScenarioCandidateType type, string? contractType = null, string? canonical = null,
        bool automated = false, string? path = null, bool complete = true, params string[] morePaths) => new()
    {
        CandidateId = id, ProjectKey = "m2lb", CapabilityId = capability, Type = type, Title = $"Title {id}", SourceIdentity = "tss-" + id,
        CanonicalKey = canonical ?? $"{capability}:{id}",
        Steps = complete ? [new DiscoveredStep($"Trigger {id}", null)] : [],
        ExpectedBehaviour = complete ? $"Outcome {id}" : null,
        Evidence = [.. (contractType is null ? [] : new[] { new CandidateEvidenceRef("contract-operation", $"{path ?? "Skole/contracts/api.yaml"}:12#{id}", $"{contractType} Api 1.0") }),
            .. (contractType is null && path is not null ? new[] { new CandidateEvidenceRef("source", $"{path}#{id}") } : []),
            .. morePaths.Select(p => new CandidateEvidenceRef("source", $"{p}#{id}"))],
        ExistingTests = automated ? [new CandidateTestAssociation("T" + id, "T" + id, null, "names the scenario") { Origin = TestScenarioLinkOrigin.Scenario }]
            : [new CandidateTestAssociation("R" + id, "R" + id, null, "shares a requirement")],
    };

    private const string SkoleSpec = "Skole/specs/001-rapport/spec.md";
    /// <summary>The project's stored specifications (what Testoversikt returns): module evidence for the canonical module rule.</summary>
    private static readonly string[] Known = [SkoleSpec, "Hendelse/specs/001-inngrep/spec.md"];

    private static readonly DiscoveredScenario Acceptance = C("ac", ScenarioOwnership.Specification, ScenarioCandidateType.BusinessFunctional, canonical: "scenario:spec.md#1", path: SkoleSpec);
    private static readonly DiscoveredScenario Rest = C("rest", ScenarioOwnership.ApiContract, ScenarioCandidateType.ApiContract, "OpenApi", path: "Skole/contracts/rapport.openapi.yaml");
    private static readonly DiscoveredScenario GraphQl = C("gql", ScenarioOwnership.ApiContract, ScenarioCandidateType.ApiContract, "GraphQlSchema", automated: true, path: "Hendelse/autodoc/schema.graphql");
    private static readonly DiscoveredScenario Journey = C("jr", ScenarioOwnership.IntegrationJourneys, ScenarioCandidateType.Integration, path: "Skole/journeys/rapport.json", morePaths: ["Hendelse/journeys/rapport.json"]);
    private static readonly DiscoveredScenario GuideE2E = C("guide", ScenarioOwnership.SystemGuide, ScenarioCandidateType.BusinessE2E, path: SkoleSpec);
    private static readonly DiscoveredScenario TestE = C("teste", E2ERules.TestSpecification, ScenarioCandidateType.BusinessE2E, canonical: "testspec:Hendelse/docs/Testspesifikasjon.md#TEST-E-01", path: "Hendelse/docs/Testspesifikasjon.md");
    private static readonly DiscoveredScenario TestI = C("testi", E2ERules.TestSpecification, ScenarioCandidateType.Integration, canonical: "testspec:Hendelse/docs/Testspesifikasjon.md#TEST-I-01", path: "Hendelse/docs/Testspesifikasjon.md");
    private static readonly DiscoveredScenario DevMessaging = C("dev", ScenarioOwnership.DeveloperTests, ScenarioCandidateType.Integration, path: "Hendelse/tests/Messaging.cs");
    private static readonly DiscoveredScenario Unknown = C("unknown", "some-new-producer", ScenarioCandidateType.BusinessFunctional, path: SkoleSpec);
    private static readonly DiscoveredScenario IncompleteJourney = C("jr-x", ScenarioOwnership.IntegrationJourneys, ScenarioCandidateType.Integration, path: "Skole/journeys/x.json", complete: false);

    private static readonly IReadOnlyList<DiscoveredScenario> Inventory =
        [Acceptance, Rest, Rest with { CandidateId = "rest-copy" }, GraphQl, Journey, GuideE2E, TestE, TestI, DevMessaging, Unknown, IncompleteJourney];

    private static IReadOnlyList<string> Ids(D.Figure f) => [.. f.Candidates.Select(w => w.Candidate.CandidateId).Order(StringComparer.Ordinal)];

    // ── T01–T13, T32–T34: what / how / how certain ────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void T01_an_acceptance_scenario_is_manual_business_work_and_never_end_to_end_by_itself()
    {
        var c = TestWorkClassifier.Classify(Acceptance);
        (c.Category, c.Subject, c.E2E.Status, c.ManualDefault, c.TechnicalDefault).Should().Be((TestWorkCategory.ManualBusiness, TestSubject.Business, E2EStatus.NotE2E, true, false));
    }

    [Fact]
    public void T02_T05_T06_T33_contract_operations_are_REST_or_GraphQL_by_recorded_contract_type_technical_only_and_never_E2E()
    {
        TestWorkClassifier.Classify(Rest).Category.Should().Be(TestWorkCategory.TechnicalApi);
        TestWorkClassifier.Classify(GraphQl).Category.Should().Be(TestWorkCategory.TechnicalGraphQl);
        TestWorkClassifier.Classify(GraphQl).Subject.Should().Be(TestSubject.GraphQl);
        TestWorkClassifier.Classify(GraphQl).E2E.Status.Should().Be(E2EStatus.NotE2E, "a GraphQL operation alone is not proof of E2E");
        TestWorkClassifier.Classify(Rest).E2E.Reasons.Should().Contain(r => r.Contains("kontrakttest"));
        TestWorkClassifier.Classify(Rest).ManualDefault.Should().BeFalse();
        TestWorkClassifier.Classify(Rest with { Title = "GraphQL query getBarn" }).Category.Should().Be(TestWorkCategory.TechnicalApi, "the title never decides");
    }

    [Fact]
    public void T07_T08_T09_a_proven_chain_is_confirmed_a_business_flow_is_hybrid_and_a_technical_chain_technical()
    {
        foreach (var flow in new[] { Journey, GuideE2E })
        {
            var c = TestWorkClassifier.Classify(flow);
            c.E2E.Status.Should().Be(E2EStatus.Confirmed, flow.CapabilityId);
            c.E2E.Evidence!.Missing().Should().BeEmpty();
        }
        TestWorkClassifier.Classify(GuideE2E).Category.Should().Be(TestWorkCategory.Hybrid);
        (TestWorkClassifier.Classify(GuideE2E).ManualDefault, TestWorkClassifier.Classify(GuideE2E).TechnicalDefault).Should().Be((true, true), "a business flow stays accessible in both workspaces");
        // e2e-rules/4 (2026-12-02, fidelity audit on M2LB): a test-pack journey is a technical chain, proposed Teknisk — not manual work by default.
        TestWorkClassifier.Classify(Journey).Category.Should().Be(TestWorkCategory.TechnicalE2E);
        (TestWorkClassifier.Classify(Journey).ManualDefault, TestWorkClassifier.Classify(Journey).TechnicalDefault).Should().Be((false, true));
        TestWorkClassifier.Classify(Journey).E2E.Proposed.Should().Be(TestExecutionStyle.Technical);
        foreach (var chain in new[] { TestE, DevMessaging, IncompleteJourney })
            TestWorkClassifier.Classify(chain).E2E.Proposed.Should().Be(TestExecutionStyle.Technical, $"{chain.CapabilityId}: an end-to-end technical chain");
        TestWorkClassifier.Classify(Journey).Subject.Should().Be(TestSubject.TechnicalE2E);
        TestWorkClassifier.Classify(GuideE2E).Subject.Should().Be(TestSubject.BusinessE2E);
        TestWorkClassifier.Classify(GuideE2E, ScenarioTestKind.Manual).Category.Should().Be(TestWorkCategory.ManualE2E, "T08 a confirmed flow chosen «Manuell»");
    }

    [Fact]
    public void A_proven_chain_without_trigger_or_outcome_is_only_a_candidate_with_the_missing_evidence_named()
    {
        var c = TestWorkClassifier.Classify(IncompleteJourney);
        c.E2E.Status.Should().Be(E2EStatus.Candidate);
        c.E2E.Evidence!.Missing().Should().Contain(m => m.Contains("startpunkt")).And.Contain(m => m.Contains("sluttresultat"));
    }

    [Fact]
    public void T34_declared_or_suggested_E2E_is_a_candidate_and_a_documented_integration_test_is_technical_integration()
    {
        TestWorkClassifier.Classify(TestE).E2E.Status.Should().Be(E2EStatus.Candidate, "TEST-E declares the level; it is not verified");
        TestWorkClassifier.Classify(DevMessaging).E2E.Status.Should().Be(E2EStatus.Candidate);
        TestWorkClassifier.Classify(DevMessaging).Surface.Should().Be(TechnicalSurface.Messaging);
        var testI = TestWorkClassifier.Classify(TestI);
        (testI.E2E.Status, testI.Category, testI.ManualDefault).Should().Be((E2EStatus.NotE2E, TestWorkCategory.TechnicalIntegration, false));
    }

    [Fact]
    public void T04_unknown_producer_needs_classification_and_stays_visible_in_technical_testing()
    {
        var c = TestWorkClassifier.Classify(Unknown);
        (c.Category, c.E2E.Status, c.TechnicalDefault).Should().Be((TestWorkCategory.NeedsClassification, E2EStatus.NeedsClarification, true));
    }

    [Fact]
    public void T03_T13_the_persons_choice_decides_the_method_is_shown_as_a_deviation_and_never_promotes_certainty()
    {
        var manualApi = TestWorkClassifier.Classify(Rest, ScenarioTestKind.Manual);
        manualApi.Category.Should().Be(TestWorkCategory.ManualBusiness);
        manualApi.E2E.Deviates.Should().BeTrue();
        manualApi.E2E.Proposed.Should().Be(TestExecutionStyle.Technical);
        manualApi.E2E.Reasons.Should().Contain(r => r.Contains("valget gjelder"));
        TestWorkClassifier.Classify(Acceptance, ScenarioTestKind.Both).Category.Should().Be(TestWorkCategory.Hybrid, "«Begge» shows it in both");
        TestWorkClassifier.Classify(Acceptance, ScenarioTestKind.Both).E2E.Status.Should().Be(E2EStatus.NotE2E, "a method choice never makes a flow E2E");
        TestWorkClassifier.Classify(TestE, ScenarioTestKind.Technical).E2E.Status.Should().Be(E2EStatus.Candidate, "never promoted to Confirmed");
        TestWorkClassifier.Classify(Journey, ScenarioTestKind.Technical).Category.Should().Be(TestWorkCategory.TechnicalE2E);
        TestWorkClassifier.Classify(Journey, ScenarioTestKind.Technical).E2E.Deviates.Should().BeFalse("same as the proposal (e2e-rules/4: a technical chain is Teknisk)");
        TestWorkClassifier.Classify(Journey, ScenarioTestKind.Both).E2E.Deviates.Should().BeTrue("«Begge» is now a person's choice for a journey");
        TestWorkClassifier.Classify(Journey, ScenarioTestKind.Both).Category.Should().Be(TestWorkCategory.Hybrid, "the choice decides");
        TestWorkClassifier.Classify(GuideE2E, ScenarioTestKind.Both).E2E.Deviates.Should().BeFalse("a business flow is still proposed «Begge»");
        TestWorkClassifier.RuleVersion.Should().Be("test-work/3", "PD-3 (2026-11-30): modules without UI pages are proposed Teknisk");
        E2ERules.RuleVersion.Should().Be("e2e-rules/4");
    }

    [Fact]
    public void T11_T12_one_identity_is_one_piece_of_work_and_the_same_title_in_two_documents_is_two()
    {
        var sameTitle = Acceptance with { CandidateId = "ac2", SourceIdentity = "tss-ac2" };
        var work = D.Classify([Acceptance, sameTitle, Rest, Rest with { CandidateId = "rest-copy" }]);
        work.Select(w => w.Candidate.CandidateId).Should().BeEquivalentTo(["ac", "ac2", "rest"], "identity decides, never the title");
    }

    // ── Scope (T24–T28, T30) and cross-module flows (T10) ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void T10_T24_T25_a_cross_module_flow_is_under_paa_tvers_av_moduler_and_a_modules_own_flows_stay_in_it()
    {
        var all = D.Classify(Inventory, null, Known);
        var journey = all.Single(w => w.Candidate.CandidateId == "jr");
        journey.CrossModule.Should().BeTrue();
        journey.Modules.Should().BeEquivalentTo(["Skole", "Hendelse"]);
        IReadOnlyList<string> In(O.Scope s) => [.. all.Where(w => D.InScope(w, s)).Select(w => w.Candidate.CandidateId).Order(StringComparer.Ordinal)];
        In(O.Scope.Project).Should().HaveCount(all.Count, "T24 project = everything");
        // 2026-12-06 (user: «cross module in module list»): a flow in two modules is listed once, under «På tvers av moduler»; flows in one module stay there.
        In(new O.Scope(O.Level.Module, "Skole", null)).Should().Equal(["ac", "guide", "jr-x", "rest", "unknown"]);
        In(new O.Scope(O.Level.Module, "Hendelse", null)).Should().Equal(["dev", "gql", "teste", "testi"]);
        In(new O.Scope(O.Level.Module, BirkNext.TestPlanning.DiscoveryModuleScope.CrossModule, null)).Should().Equal(["jr"]);
    }

    [Fact]
    public void T26_T27_T30_specification_and_document_scope_count_only_their_files_and_an_unknown_choice_is_empty_not_broader()
    {
        var all = D.Classify(Inventory, null, Known);
        IReadOnlyList<string> In(O.Scope s) => [.. all.Where(w => D.InScope(w, s)).Select(w => w.Candidate.CandidateId).Order(StringComparer.Ordinal)];
        In(new O.Scope(O.Level.Specification, "Skole", null, "001-rapport")).Should().Equal(["ac", "guide", "unknown"], "T26 the pack's files only");
        In(new O.Scope(O.Level.Specification, "Skole", SkoleSpec)).Should().Equal(["ac", "guide", "unknown"], "T27 the document exactly");
        In(new O.Scope(O.Level.Specification, "Hendelse", SkoleSpec)).Should().BeEmpty("a document outside the chosen module is never matched");
        In(new O.Scope(O.Level.Specification, "Skole", "Skole/specs/999-gone/spec.md")).Should().BeEmpty("T30 a stale choice is empty, never broadened");
        // V4 round 4 (TECH-B26): a document that does not belong to the chosen specification — never the pack, the module or the project instead.
        In(new O.Scope(O.Level.Specification, "Skole", "Skole/specs/002-other/spec.md", "001-rapport")).Should().BeEmpty("an invalid document/specification combination is empty, never broadened");
        In(new O.Scope(O.Level.Specification, null, null)).Should().BeEmpty();
    }

    /// <summary>2026-12-12 (final hardening, A-1): real M2LB with SkoleService and its specification chosen showed «Ingenting funnet i kilden» for
    /// API/Integrasjon: contract operations cite contract files, never the specification. A VALID choice keeps the module's technical work (as the
    /// scenario list does) and narrows only specification scenarios; an invalid or stale choice still never widens.</summary>
    [Fact]
    public void A1_a_valid_specification_choice_keeps_the_modules_technical_work_and_narrows_only_specification_scenarios()
    {
        var document = new O.Scope(O.Level.Specification, "Skole", SkoleSpec);
        var pack = new O.Scope(O.Level.Specification, "Skole", null, "001-rapport");
        D.TechnicalWorkFollowsModule(document, Known).Should().BeTrue();
        D.TechnicalWorkFollowsModule(pack, Known).Should().BeTrue();
        D.TechnicalWorkFollowsModule(new O.Scope(O.Level.Specification, "Skole", "Skole/specs/999-gone/spec.md"), Known).Should().BeFalse("T30 a stale choice never widens");
        D.TechnicalWorkFollowsModule(new O.Scope(O.Level.Specification, "Hendelse", SkoleSpec), Known).Should().BeFalse("a document outside the module");
        D.TechnicalWorkFollowsModule(new O.Scope(O.Level.Specification, "Skole", "Skole/specs/002-other/spec.md", "001-rapport"), Known).Should().BeFalse("TECH-B26");
        D.TechnicalWorkFollowsModule(document, null).Should().BeFalse("without the project's specifications nothing is widened");

        var all = D.Classify(Inventory, null, Known);
        IReadOnlyList<string> In(O.Scope s) => [.. all.Where(w => D.InScope(w, s, technicalFollowsModule: true)).Select(w => w.Candidate.CandidateId).Order(StringComparer.Ordinal)];
        In(document).Should().Equal(["ac", "guide", "jr-x", "rest", "unknown"], "the module's technical work stays; the specification scenario is the document's");
        In(document).Should().NotContain(["gql", "dev", "teste", "testi"], "another module's work never appears");
        // A specification scenario from another document of the same module stays out.
        var otherDoc = C("ac-other", ScenarioOwnership.Specification, ScenarioCandidateType.BusinessFunctional, canonical: "scenario:other#1", path: "Skole/specs/002-other/spec.md");
        D.Classify([.. Inventory, otherDoc], null, [.. Known, "Skole/specs/002-other/spec.md"])
            .Where(w => D.InScope(w, document, technicalFollowsModule: true)).Select(w => w.Candidate.CandidateId).Should().NotContain("ac-other");

        // Build uses it: the REST figure is the module's at a valid specification choice, and empty at a stale one.
        D.Build(Inventory, [], null, document, Known).Discovered.SelectMany(f => f.Candidates).Select(w => w.Candidate.CandidateId).Should().Contain("rest");
        D.Build(Inventory, [], null, new O.Scope(O.Level.Specification, "Skole", "Skole/specs/999-gone/spec.md"), Known).Discovered
            .Sum(f => f.Value).Should().Be(0, "a stale choice shows nothing rather than a broader population");
    }

    [Fact]
    public void T28_clearing_a_selector_widens_exactly_one_level()
    {
        var all = D.Classify(Inventory, null, Known);
        int Count(O.Scope s) => all.Count(w => D.InScope(w, s));
        var document = Count(new O.Scope(O.Level.Specification, "Skole", SkoleSpec));
        var module = Count(new O.Scope(O.Level.Module, "Skole", null));
        var project = Count(O.Scope.Project);
        (document < module && module < project).Should().BeTrue("document ⊂ module ⊂ project");
    }

    // ── Populations (T21, T22) and exact figures (T23, T32) ─────────────────────────────────────────────────────────────────────────────────

    private static readonly Guid Plan = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private static OverviewCase Case(string id, string? identity, ScenarioTestKind? kind, TestCaseReviewState review = TestCaseReviewState.Generated, CaseSourceState? source = null,
        ScenarioExecutionStatus? run = null, bool ready = false, string? spec = null) =>
        new() { PlanId = Plan, CaseId = id, Title = id, ScenarioIdentity = identity, TestKind = kind, Review = review, SourceState = source, Execution = run, Ready = ready,
            SpecificationPath = spec, Module = spec is null ? "Uten modultilknytning" : spec.Split('/')[0] };

    private static readonly IReadOnlyList<OverviewCase> Cases =
    [
        Case("c-rest", "tss-rest", null, TestCaseReviewState.Accepted, run: ScenarioExecutionStatus.Passed, ready: true),
        Case("c-ac", "tss-ac", null, spec: SkoleSpec),
        Case("c-ac-tech", "tss-ac", ScenarioTestKind.Technical, source: CaseSourceState.Changed, run: ScenarioExecutionStatus.Failed, spec: SkoleSpec),
        Case("c-jr-manual", "tss-jr", ScenarioTestKind.Manual, ready: true),
        Case("c-jr", "tss-jr", null, source: CaseSourceState.NotCompared),
        Case("c-legacy", null, null),
    ];

    [Fact]
    public void T22_T23_T32_technical_figures_count_exactly_their_records_once_and_code_evidence_is_never_a_run()
    {
        var d = D.Build(Inventory, Cases);
        Ids(d.Find(D.E2EConfirmed)!).Should().Equal(["guide", "jr"]);
        Ids(d.Find(D.E2ECandidate)!).Should().Equal(["dev", "jr-x", "teste"]);
        Ids(d.Find(D.Api)!).Should().Equal(["rest"]);
        Ids(d.Find(D.GraphQl)!).Should().Equal(["gql"]);
        Ids(d.Find(D.Integration)!).Should().Equal(["testi"]);
        Ids(d.Find(D.Automated)!).Should().Equal(["gql"], "a test that names the scenario; a shared requirement is not a link");
        Ids(d.Find(D.Clarify)!).Should().Equal(["unknown"]);
        d.Discovered.Concat(d.Prepared).Concat(d.Execution).Where(f => f.Key != D.E2EFlowsKey).Should().OnlyContain(f => f.Value == f.Candidates.Count + f.Cases.Count);
        // V4: the logical-flow figure counts distinct flows (E2EFlows) and opens every scenario of them.
        var flows = d.Find(D.E2EFlowsKey)!;
        flows.Value.Should().Be(flows.Candidates.Select(w => E2EFlows.KeyOf(w.Candidate)).Distinct().Count());
        Ids(flows).Should().BeEquivalentTo([.. Ids(d.Find(D.E2EConfirmed)!), .. Ids(d.Find(D.E2ECandidate)!)], "the flows' scenarios are exactly the E2E scenarios");

        IReadOnlyList<string> Cs(string key) => [.. d.Find(key)!.Cases.Select(c => c.CaseId).Order(StringComparer.Ordinal)];
        Cs(D.Prepared).Should().Equal(["c-ac-tech", "c-jr", "c-rest"], "«Manuell» and unclassified manual work are never technical");
        Cs(D.Ready).Should().Equal(["c-rest"]);
        Cs(D.SourceAffected).Should().Equal(["c-ac-tech", "c-jr"]);
        Cs(D.Executed).Should().Equal(["c-ac-tech", "c-rest"]);
        Cs(D.Passed).Should().Equal(["c-rest"]);
        Cs(D.Failed).Should().Equal(["c-ac-tech"]);
        d.Find(D.Executed)!.Cases.Should().NotContain(c => c.CaseId == "c-jr", "never inferred from automated evidence");
    }

    [Fact]
    public void T13_the_persons_choice_moves_a_scenario_between_populations_without_duplicating_it()
    {
        var decided = D.Decisions([new OverviewMethodDecision(SkoleSpec, "ac", "tss-ac", ScenarioTestKind.Technical, "lead", DateTimeOffset.UtcNow)]);
        var d = D.Build(Inventory, Cases, decided);
        d.Find(D.Prepared)!.Cases.Select(c => c.CaseId).Should().Contain("c-ac", "its scenario was decided «Teknisk»");
        d.Find(D.Deviation)!.Candidates.Select(w => w.Candidate.CandidateId).Should().Equal("ac");
        d.All.Count(w => w.Candidate.SourceIdentity == "tss-ac").Should().Be(1, "one logical scenario");
        D.Decisions([new OverviewMethodDecision(SkoleSpec, "old", null, ScenarioTestKind.Technical, "lead", DateTimeOffset.UtcNow)]).Should().BeEmpty("a legacy choice is never guessed onto a scenario");
    }

    [Fact]
    public void T21_the_manual_population_leaves_out_technical_only_work_and_keeps_hybrid_and_legacy()
    {
        var o = new ManualTestingOverview
        {
            ProjectKey = "m2lb", ScenariosAvailable = true,
            Specifications =
            [
                new(SkoleSpec, "Skole", "001-rapport", [new("tss-ac", "k", "US1", "S", 1, "P1", "AC"), new("tss-ac9", "k", "US1", "S", 2, "P1", "AC9")]),
                new("Hendelse/docs/Testspesifikasjon.md", "Hendelse", "Test", [
                    new("tss-teste", null, null, null, null, null, "TEST-E-01") { Level = ScenarioTestLevel.EndToEnd, LevelDeclared = true, Standalone = true },
                    new("tss-testi", null, null, null, null, null, "TEST-I-01") { Level = ScenarioTestLevel.Integration, Standalone = true }]),
            ],
            Cases = [.. Cases, Case("c-ac9", "tss-ac9", null, spec: SkoleSpec)],
            MethodDecisions = [new(SkoleSpec, "ac9", "tss-ac9", ScenarioTestKind.Technical, "lead", DateTimeOffset.UtcNow)],
        };
        var manual = O.ForManual(o);
        manual.Specifications.SelectMany(s => s.Scenarios).Select(s => s.Identity).Should().BeEquivalentTo(["tss-ac", "tss-teste"],
            "a scenario decided «Teknisk» and a documented non-E2E module test are technical-only; a declared TEST-E is hybrid");
        manual.Cases.Select(c => c.CaseId).Should().BeEquivalentTo(["c-rest", "c-ac", "c-jr-manual", "c-jr", "c-legacy"],
            "a case typed «Teknisk» and a case of a technical-only scenario leave; untyped and legacy cases stay (never gone from both)");
        o.Cases.Should().HaveCount(7, "nothing is removed from the data");
    }

    /// <summary>2026-12-06 (bug: «Testoversikt in Manual Testing shows Technical testplans as well»): Manual Testing's Testoversikt keeps only the
    /// plans Manual Testing → Testplaner lists (Manuell or untagged) — cards, recent changes and the plans' cases; Teknisk and Manuell og teknisk
    /// plans are Technical Testing's.</summary>
    [Fact]
    public void Manual_Testoversikt_leaves_out_plans_tagged_Teknisk_or_Manuell_og_teknisk_and_their_cases()
    {
        OverviewPlan P(string name, ScenarioTestKind? kind) => new(Guid.NewGuid(), name, 1, 0, 1, 0, ["Skole"], DateTimeOffset.UtcNow) { Kind = kind };
        var manual = P("Manuell", ScenarioTestKind.Manual);
        var untagged = P("Uten merke", null);
        var technical = P("Teknisk", ScenarioTestKind.Technical);
        var both = P("Begge", ScenarioTestKind.Both);
        OverviewCase C(OverviewPlan p) => new() { PlanId = p.Id, PlanName = p.Name, CaseId = "c-" + p.Name, Title = p.Name, Module = "Skole", TestKind = ScenarioTestKind.Manual };
        var o = new ManualTestingOverview
        {
            ProjectKey = "m2lb",
            Plans = [manual, untagged, technical, both],
            Cases = [C(manual), C(untagged), C(technical), C(both)],
            RecentRevisions = [.. new[] { manual, technical, both }.Select(p => new OverviewRevision(p.Id, p.Name, 2, "Lagret", "anna", DateTimeOffset.UtcNow))],
        };
        var shown = O.ForManual(o);
        shown.Plans.Select(p => p.Name).Should().Equal("Manuell", "Uten merke");
        shown.Cases.Select(c => c.PlanName).Should().Equal("Manuell", "Uten merke");
        shown.RecentRevisions.Select(r => r.PlanName).Should().Equal("Manuell");
        O.Compute(O.Of(shown, O.Scope.Project), shown.Plans).Should().NotBeNull();
        o.Plans.Should().HaveCount(4, "nothing is removed from the data");
    }

    [Fact]
    public void Manual_E2E_figures_count_only_manual_or_both_flows_and_their_manual_cases()
    {
        var manualCases = O.ForManual(new ManualTestingOverview { Cases = [.. Cases] }).Cases;
        // e2e-rules/4: without a person's choice only the business flow (the guide's) is manual E2E work; the technical chains are Teknisk.
        Ids(D.ManualE2E(Inventory, manualCases).Single(x => x.Key == D.ManualE2EConfirmed)).Should().Equal(["guide"]);
        Ids(D.ManualE2E(Inventory, manualCases).Single(x => x.Key == D.ManualE2ECandidate)).Should().BeEmpty();
        // A person who chooses «Begge» (or «Manuell») for a technical chain makes it manual work: the figures then count it, with its manual cases.
        var chosen = new Dictionary<string, ScenarioTestKind> { ["tss-jr"] = ScenarioTestKind.Both, ["tss-jr-x"] = ScenarioTestKind.Manual, ["tss-dev"] = ScenarioTestKind.Both, ["tss-teste"] = ScenarioTestKind.Both };
        var f = D.ManualE2E(Inventory, manualCases, chosen).ToDictionary(x => x.Key);
        Ids(f[D.ManualE2EConfirmed]).Should().Equal(["guide", "jr"], "confirmed never includes unreviewed candidates");
        Ids(f[D.ManualE2ECandidate]).Should().Equal(["dev", "jr-x", "teste"]);
        f[D.ManualE2ECases].Cases.Select(c => c.CaseId).Should().BeEquivalentTo(["c-jr-manual", "c-jr"]);
        f[D.ManualE2EReady].Cases.Select(c => c.CaseId).Should().Equal("c-jr-manual");
        Ids(f[D.ManualE2EMissing]).Should().Equal(["dev", "guide", "jr-x", "teste"], "flows without a case");
    }

    // ── Technical case model (T17) and secrets ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void T17_technical_details_round_trip_through_the_case_form_without_touching_other_template_values()
    {
        var saved = new TestCaseDraft
        {
            Source = new ScenarioReference { ScenarioId = "c1" }, Generated = new TestCaseContent { Title = "T" },
            Edits = new TestCaseEdits { TestKind = ScenarioTestKind.Technical, TemplateValues = new() { ["operation"] = "candidate field", ["tech.objective"] = "Old" } },
        };
        var form = PlanPreparePresentation.CaseForm.From(saved);
        form.Technical.Should().Equal(new Dictionary<string, string> { ["objective"] = "Old" });
        form.IsDirty(saved).Should().BeFalse();
        form.Technical["objective"] = "Rapporten lagres";
        form.Technical["operation"] = "POST /api/reports";
        form.IsDirty(saved).Should().BeTrue();
        var edits = form.ToEdits(saved);
        edits.TemplateValues.Should().Equal(new Dictionary<string, string> { ["operation"] = "candidate field", ["tech.objective"] = "Rapporten lagres", ["tech.operation"] = "POST /api/reports" });
        TechnicalCaseTemplates.Described(edits).Should().BeFalse("no expected response or state yet");
        TechnicalCaseTemplates.For(TestWorkCategory.TechnicalGraphQl).Select(f => f.Key).Should().Contain("operation").And.NotContain("events");
    }

    /// <summary>2026-12-06: «Verktøy» belongs to every template (once, last when the template does not name it); the API case fields only to API/GraphQL.</summary>
    [Fact]
    public void Every_template_ends_with_tools_and_only_API_templates_show_the_API_case_fields()
    {
        TechnicalCaseTemplates.Fields.Select(f => f.Key).Should().Contain(["tools", "api-changes", "api-expect"]).And.OnlyHaveUniqueItems();
        foreach (var type in Enum.GetValues<TestWorkCategory>())
        {
            var keys = TechnicalCaseTemplates.For(type).Select(f => f.Key).ToList();
            keys.Should().ContainSingle(k => k == "tools", $"{type} shows «Verktøy» once");
            keys[^1].Should().Be("tools");
            var api = type is TestWorkCategory.TechnicalApi or TestWorkCategory.TechnicalGraphQl;
            keys.Contains("api-changes").Should().Be(api, $"{type}");
            keys.Contains("api-expect").Should().Be(api, $"{type}");
        }
    }

    [Theory]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz", true)]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", true)]
    [InlineData("client_secret=Abc123xyz789", true)]
    [InlineData("password: hemmelig1", true)]
    [InlineData("Rolle: rapportinnsender (Entra-app), token hentes av testverktøyet", false)]
    [InlineData("POST /api/skole/v1/skolenaervaer/reports", false)]
    [InlineData("correlation-id 9f1c2a", false)]
    public void Secrets_are_recognised_and_ordinary_technical_descriptions_are_not(string value, bool secret) =>
        TechnicalCaseTemplates.LooksLikeSecret(value).Should().Be(secret);

    // ── Rendering and drilldowns ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private void Api(int? notKept = null, TechnicalPopulationFilter? population = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var api = new Mock<ITestPlanSuggestionsApiService>();
        var result = new ScenarioDiscoveryResult { DiscoveryId = "d", ProjectKey = "m2lb", DiscoveredAt = DateTimeOffset.UtcNow, Candidates = [.. Inventory], NotKept = notKept, Population = population };
        api.Setup(a => a.LastDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((result, (string?)null));
        // DEF-V3-01: the technical pages read the complete technical population only (the specification-first window is never asked for).
        api.Setup(a => a.TechnicalDiscoveryAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((result, (string?)null));
        api.Setup(a => a.OverviewAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            // 2026-12-06: Teknisk testoversikt counts only the cases of the testplans Technical Testing lists — the fixture's plan is tagged Teknisk.
            .ReturnsAsync((new ManualTestingOverview { ProjectKey = "m2lb", Cases = [.. Cases],
                Plans = [new OverviewPlan(Plan, "Teknisk testplan", Cases.Count, 0, 0, 0, ["Skole"], DateTimeOffset.UtcNow) { Kind = ScenarioTestKind.Technical }] }, (string?)null));
        Services.AddSingleton(api.Object);
    }

    [Fact]
    public void T22_T23_Teknisk_testoversikt_has_three_groups_candidate_figures_link_to_Finn_og_analyser_and_case_figures_open_exactly_their_cases()
    {
        Api();
        var cut = Render<TechnicalDashboard>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=ttd-kpi]").Should().HaveCount(20)); // V4: + logical E2E flows; 2026-12-01: + Sidesjekker, Tilgangskontroller; 2026-12-06: + Uten kjent test
        cut.FindAll("[data-testid=ttd-group]").Select(g => g.GetAttribute("data-group")).Should().Equal("found", "prepared", "execution");
        var kpis = cut.FindAll("[data-testid=ttd-kpi]").ToDictionary(k => k.GetAttribute("data-key")!, k => k);
        kpis[D.E2EConfirmed].GetAttribute("data-value").Should().Be("2");
        kpis[D.Api].QuerySelector("[data-testid=ttd-open]")!.GetAttribute("href").Should().Be("technical-testing/discover?work=api");
        kpis[D.Blocked].QuerySelector("[data-testid=ttd-open]").Should().BeNull("an empty figure opens nothing");
        cut.Markup.Should().NotContain("Title rest", "no inline candidate list on the overview");

        kpis[D.Failed].QuerySelector("[data-testid=ttd-open]")!.Click();
        var written = JSInterop.Invocations.Last(i => i.Identifier == "sessionStorage.setItem" && (string)i.Arguments[0]! == TabDraftStore.PlanCaseSelectionKey("m2lb"));
        var selection = System.Text.Json.JsonSerializer.Deserialize<PlanPreparePresentation.CaseSelection>((string)written.Arguments[1]!)!;
        selection.Cases.Select(c => c.CaseId).Should().Equal("c-ac-tech");
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.Should().Contain($"manual-testing/plan?draft={Plan}");
    }

    [Fact]
    public void DEF_V3_01_a_cut_result_is_always_partial_whatever_source_was_cut()
    {
        // Specification candidates count too: a specification scenario can be technical (a Teknisk/Begge choice, one that needs classification).
        D.TechnicalNotSent(new ScenarioDiscoveryResult { NotKept = 900, NotKeptByCapability = new() { ["specification"] = 900 } }).Should().Be(900);
        D.TechnicalNotSent(new ScenarioDiscoveryResult()).Should().Be(0, "an uncut result");
        D.TechnicalNotSent(new ScenarioDiscoveryResult { Population = new("technical-population-v1", 3000, 600, 2400, 0) }).Should().Be(0, "the complete population");
        Api(notKept: 261);
        var cut = Render<TechnicalDashboard>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=ttd-partial]").GetAttribute("data-missing").Should().Be("261"));
    }

    [Fact]
    public void DEF_V3_01_complete_technical_figures_show_no_partial_notice_and_say_what_they_are_built_from()
    {
        Api(population: new("technical-population-v1", 2261, 569, 1692, 0));
        var cut = Render<TechnicalDashboard>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=ttd-kpi]").Should().HaveCount(20)); // V4: + logical E2E flows; 2026-12-01: + Sidesjekker, Tilgangskontroller; 2026-12-06: + Uten kjent test
        cut.FindAll("[data-testid=ttd-partial]").Should().BeEmpty();
        var pop = cut.Find("[data-testid=ttd-population]");
        (pop.GetAttribute("data-stored"), pop.GetAttribute("data-included"), pop.GetAttribute("data-excluded")).Should().Be(("2261", "569", "1692"));
    }

    [Fact]
    public void Finn_og_analyser_lists_exactly_the_candidates_of_the_opened_figure_with_why_and_missing_evidence()
    {
        Api();
        var cut = Render<TechnicalWorkList>(p => p.Add(x => x.ProjectKey, "m2lb").Add(x => x.Work, D.E2ECandidate));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=twl-item]").Should().HaveCount(3));
        cut.FindAll("[data-testid=twl-item]").Select(i => i.GetAttribute("data-candidate")).Should().BeEquivalentTo(["dev", "jr-x", "teste"]);
        cut.Markup.Should().Contain("Mangler bevis for");
        cut.FindAll("[data-testid=twl-cross-module]").Should().BeEmpty("none of these three spans modules");
    }

    [Fact]
    public void An_unknown_or_case_figure_key_is_never_widened_to_a_list()
    {
        Api();
        var cut = Render<TechnicalWorkList>(p => p.Add(x => x.ProjectKey, "m2lb").Add(x => x.Work, D.Prepared));
        cut.WaitForAssertion(() => cut.Find("[data-testid=twl-unknown]"));
        cut.FindAll("[data-testid=twl-item]").Should().BeEmpty();
    }

    [Fact]
    public void Technical_details_open_and_close_only_on_the_summary_click_never_on_the_browsers_toggle_event()
    {
        // 2026-12-07 (user: «Its Forslag fra testtilfellets tekst that flickers»): an @ontoggle handler that flipped the state looped with the
        // «open» attribute it set. Blazor owns «open»; the summary click flips it and the browser's own toggle is prevented.
        var form = new PlanPreparePresentation.CaseForm { CaseId = "c1", TestKind = ScenarioTestKind.Technical };
        form.Technical["objective"] = "Barnet hentes";
        var cut = Render<TechnicalCaseDetails>(p => p.Add(x => x.Form, form).Add(x => x.Suggested, TestWorkCategory.TechnicalGraphQl));
        var details = cut.Find("[data-testid=tcd]");
        details.HasAttribute("open").Should().BeTrue("a section with something filled in opens");
        details.HasAttribute("blazor:ontoggle").Should().BeFalse("no toggle handler: it fed back into «open»");
        cut.Find("[data-testid=tcd-summary]").Click();
        cut.Find("[data-testid=tcd]").HasAttribute("open").Should().BeFalse();
        cut.Find("[data-testid=tcd-summary]").Click();
        cut.Find("[data-testid=tcd]").HasAttribute("open").Should().BeTrue();
        File.ReadAllText(Path.Combine(Root(), "frontend", "BirkNext.Web", "Components", "TechnicalCaseDetails.razor")).Should().NotContain("@ontoggle");
    }

    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "frontend", "BirkNext.Web"))) return dir.FullName;
        throw new DirectoryNotFoundException();
    }

    [Fact]
    public void Technical_details_are_shown_only_for_a_technical_case_with_a_type_template_and_advanced_details()
    {
        var form = new PlanPreparePresentation.CaseForm { CaseId = "c1", TestKind = ScenarioTestKind.Technical };
        var cut = Render<TechnicalCaseDetails>(p => p.Add(x => x.Form, form).Add(x => x.Suggested, TestWorkCategory.TechnicalGraphQl));
        // 2026-12-06: the GraphQL template also shows the API case fields and «Verktøy»; 2026-12-10 (0760f21f): and the case's own query and variables,
        // so API Quality Review can send it without a captured call (13 fields). Every other field stays under advanced details.
        var shown = TechnicalCaseTemplates.For(TestWorkCategory.TechnicalGraphQl).Select(f => f.Key).ToList();
        shown.Should().Equal("objective", "system", "operation", "graphql-query", "graphql-variables", "auth", "environment", "input", "response", "failure", "api-changes", "api-expect", "api-sign-in", "run-as", "api-review-checks", "tools");
        cut.FindAll("[data-testid=tcd-field]").Take(shown.Count).Select(f => f.GetAttribute("data-key")).Should().Equal(shown);
        cut.Find("[data-testid=tcd-advanced]").QuerySelectorAll("[data-testid=tcd-field]").Should().HaveCount(TechnicalCaseTemplates.Fields.Count - shown.Count);
        cut.Find("textarea[data-key=objective]").Input("Barnet hentes");
        form.Technical["objective"].Should().Be("Barnet hentes");
        cut.Find("textarea[data-key=auth]").Input("token=abcdefghijklmnop");
        cut.Find("[data-testid=tcd-secret]");
    }

    // ── Navigation ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_Technical_Testing_view_has_the_same_shape_as_Manual_Testing_and_no_duplicate_destination()
    {
        var group = WorkspaceViews.Of(WorkspaceView.TechnicalTester).Groups!.Single(g => g.Id == "tt-workspace");
        // 2026-12-06: the same three stages as Manual Testing (Finn og forstå, Planlegg og klargjør, Testplaner); Integrasjonstesting was retired.
        group.Links!.Select(l => l.Label).Should().Equal("Teknisk testoversikt", "Finn og forstå", "Planlegg og klargjør", "Testplaner"); // 2026-12-04: Testplaner is back, for the plans tagged Teknisk. // 2026-12-01: the shared plans live in Manual Testing → Testplaner
        group.Links!.Select(l => l.Route).Should().OnlyHaveUniqueItems();
        group.Routes.Should().Contain(TechnicalTestingPresentation.PlansRoute, "the tools' results are shown in Testplaner");
        var manual = WorkspaceViews.Of(WorkspaceView.ManualTesting).Groups!.Single(g => g.Id == "manual-workspace");
        manual.Links!.Select(l => l.Label).Should().Equal("Testoversikt", "Finn og forstå", "Planlegg og klargjør", "Testplaner");
    }

    // ── 2026-12-06 workflow correction: separate populations, coverage per area ─────────────────────────────────────────────────────────────

    [Fact]
    public void WC_no_known_test_is_work_with_neither_a_test_in_the_source_nor_a_technical_case_and_coverage_is_per_area()
    {
        var board = D.Build(Inventory, Cases, null, null, Known);
        var noKnown = board.Find(D.NoKnownTest)!;
        noKnown.Candidates.Should().NotContain(w => D.HasAutomatedTest(w), "a test in the source that names the work is known (not verified)");
        var covered = D.CaseIdentities(board.TechnicalCases);
        noKnown.Candidates.Should().NotContain(w => covered.Contains(w.Candidate.SourceIdentity), "a technical case covers it");

        var cov = T.CoverageByArea(board);
        cov[TechnicalArea.Api].Found.Should().Be(2, "the REST operation (two contract copies, one identity) and the GraphQL operation");
        cov[TechnicalArea.Api].Automated.Should().Be(1, "the GraphQL operation is named by a test in the source");
        foreach (var c in cov.Values)
        {
            (c.Automated + c.NoKnownTest).Should().BeLessThanOrEqualTo(c.Found);
            (c.Passed + c.Failed + c.Blocked).Should().Be(c.Executed);
        }
        cov[TechnicalArea.Performance].Found.Should().Be(0, "performance has no discovered work");
    }

    [Fact]
    public void WC_the_overview_shows_five_separate_populations_and_says_CI_results_are_not_imported()
    {
        Api(population: new("technical-population-v1", 2261, 569, 1692, 0));
        var cut = Render<TechnicalDashboard>(p => p.Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=ttd-primary]").Should().HaveCount(5));
        cut.FindAll("[data-testid=ttd-primary]").Select(k => k.GetAttribute("data-group")).Should().Equal("inventory", "automation", "planned", "recorded", "unverified");
        cut.Find("[data-testid=ttd-inventory-detail]").TextContent.Should().Contain("ikke tester som må lages");
        var kpis = cut.FindAll("[data-testid=ttd-kpi]").ToDictionary(k => k.GetAttribute("data-key")!, k => k.GetAttribute("data-value"));
        cut.Find("[data-testid=ttd-primary][data-key=no-known-test]").GetAttribute("data-value").Should().Be(kpis[D.NoKnownTest], "the same figure as under the details");
        cut.Find("[data-testid=ttd-primary][data-key=automated]").GetAttribute("data-value").Should().Be(kpis[D.Automated]);
        cut.Find("[data-testid=ttd-next]").GetAttribute("data-next").Should().NotBe("coverage");
        cut.Find("[data-testid=ttd-next-why]").TextContent.Should().NotContain("tekniske scenarioforslag, ingen forberedt", "never «analyse every suggestion»");
    }
}
