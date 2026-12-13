using BirkNext.ContractTesting;
using BirkNext.CriticalE2E;
using BirkNext.ExecutionEvidence;
using BirkNext.GeneratedDocumentation;
using BirkNext.Integrations;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;
using BirkNext.Ui;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using BirkNext.Web.Tests.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.StatusHonesty;

/// <summary>
/// 2026-12-13 status-honesty audit (Skolenærvær pack, Contract Testing, Real Calls, Call Inspector, API credentials, Test Data, Generated
/// Documentation, UI Test Automation): each test builds the limited state and asserts the summary is not green or «Ready».
/// </summary>
public sealed class CallsAndPacksStatusHonestyTests : BunitContext
{
    // ── F8 Skolenærvær TT02 readiness ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Contract_light_row_is_not_ready_while_an_optional_contract_input_is_open()
    {
        var rows = SkoleNaervaerReadinessPresentationTests.Rows("public-metadata");

        var contract = SkoleNaervaerReadinessPresentation.LightRows(rows, "dev").Single(r => r.Key == "contract");

        contract.State.Should().NotBe("Ready", "the App-kontrakt details list public metadata as not ready");
        contract.Tone.Should().NotBe("ok");
        contract.OwnerHref.Should().NotBeNull("the row names the owner that fixes it");
    }

    [Fact]
    public void A_light_row_whose_input_was_not_returned_is_not_assessed_not_ready()
    {
        var rows = SkoleNaervaerReadinessPresentationTests.Rows().Where(r => r.Key != "contract-impact").ToList();

        var contract = SkoleNaervaerReadinessPresentation.LightRows(rows, "dev").Single(r => r.Key == "contract");

        contract.State.Should().Be("Not assessed");
        contract.Tone.Should().NotBe("ok");
    }

    [Fact]
    public void TT02_decision_says_ready_with_limits_while_a_contract_input_is_open()
    {
        var decision = SkoleNaervaerReadinessPresentation.HeaderDecision(SkoleNaervaerReadinessPresentationTests.Rows("public-metadata"));

        decision.Code.Should().Be("A", "nothing mandatory blocks a supervised first submission");
        decision.Label.Should().StartWith("Ready with limits");
        decision.Limits.Should().ContainSingle().Which.Should().Contain("Public TT02 process metadata");
        SkoleNaervaerReadinessPresentation.HeaderDecision(SkoleNaervaerReadinessPresentationTests.Rows()).Label.Should().Be("Ready for first supervised TT02 submission");
    }

    [Fact]
    public void Execution_step_is_not_done_while_some_journeys_cannot_run()
    {
        IntegrationJourneyView View(string name, bool canRun) => new() { Journey = new() { JourneyId = name, DisplayName = name }, CanRun = canRun };
        var steps = SkoleNaervaerWorkflow.Derive("dev", [], "Not assessed", null, [View("Rapportmottak", true), View("Utdanningsdata", false)], "Configured", tab => tab, "dev");

        var execution = steps.Single(s => s.Id == "execution");
        execution.State.Should().NotBe(GuidedStepState.Done, "one executable journey of two is not «Done»");
        execution.StatusLabel.Should().Contain("1 of 2 journeys executable");
        execution.Explanation.Should().Contain("Utdanningsdata");
    }

    // ── F9 Skolenærvær history ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_completed_journey_run_with_limitations_is_not_a_plain_green_Fullfort()
    {
        var run = new IntegrationJourneyRunSummary(Guid.NewGuid(), "skolenaervaer", "rapportmottak", "valid-report", "dev", JourneyRunState.Completed,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, VerifiedSteps: 3, TotalSteps: 5, LimitationCount: 2);

        var row = SkoleNaervaerHistory.Build([], [], [run], []).Single();

        row.Tone.Should().Be(UiColor.Warning);
        row.Result.Should().Be("Fullført · med begrensninger");
        SkoleNaervaerHistory.Build([], [], [run with { VerifiedSteps = 5, LimitationCount = 0 }], []).Single().Tone.Should().Be(UiColor.Success);
    }

    [Fact]
    public void A_dry_run_without_scenarios_is_not_Alle_klare()
    {
        var row = SkoleNaervaerHistory.Build([new SkoleNaervaerDryRun(Guid.NewGuid(), "dev", DateTimeOffset.UnixEpoch, [])], [], [], []).Single();

        row.Result.Should().Be("Ingen scenarioer");
        row.Tone.Should().Be(UiColor.Neutral);
    }

    // ── F10 Contract Testing results ───────────────────────────────────────────────────────────────────────────────

    private static ContractTestView ContractTest(string op, ExecutionState state) =>
        new(new ContractTestDefinition { Id = Guid.NewGuid(), ContractKey = "c", Operation = op, Name = op, Template = new() { Method = "GET", Path = "/" } },
            new(ContractTestReadinessState.Ready, [new ContractReadinessItem("API area", ReadinessItemState.Ok, "Barn (barn): signed-in user.")], []), null,
            new(Guid.NewGuid(), Guid.NewGuid(), state, null, DateTimeOffset.UtcNow, null, null, []));

    [Fact]
    public void Blocked_and_not_assessed_contract_tests_are_not_counted_or_coloured_as_failed()
    {
        var group = ContractRunPresentation.Results([ContractTest("GET /a", ExecutionState.Blocked), ContractTest("GET /b", ExecutionState.NotAssessed), ContractTest("GET /c", ExecutionState.Cancelled)]).Single();

        group.Failed.Should().Be(0, "nothing failed");
        group.Blocked.Should().Be(1);
        group.NotJudged.Should().Be(2);
        group.Rows.Should().OnlyContain(r => ContractRunPresentation.OutcomeColor(r.Outcome) != UiColor.Danger);
        group.Summary.Should().Contain("0 failed").And.Contain("1 blocked").And.Contain("2 not judged");
        ContractRunPresentation.OutcomeOf(ExecutionState.Failed).Should().Be(ContractRunPresentation.Outcome.Failed);
    }

    // ── F11 Real Calls comparison ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Answers_without_comparable_bodies_are_not_the_same_answer()
    {
        var call = new ObservedCall { Id = "a", Method = "GET", Host = "h", Path = "/x", Url = "https://h/x", StatusCode = 200, ObservedAt = DateTimeOffset.UtcNow };
        var cmp = CallInspection.Compare(call, call with { Id = "b" });

        CallInspection.Verdict(cmp, cmp.Facts.Count).Should().Be(CallInspection.CompareVerdict.SameNotCompared);
        var json = new ObservedBody { Kind = ObservedBodyKind.Json, Text = "{\"a\":1}", ValuesShown = true };
        var compared = CallInspection.Compare(call with { ResponseBody = json }, call with { Id = "b", ResponseBody = json });
        CallInspection.Verdict(compared, compared.Facts.Count).Should().Be(CallInspection.CompareVerdict.Same);
    }

    // ── F12 Call Inspector ─────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_200_GraphQL_answer_with_errors_or_without_data_is_not_green()
    {
        var call = new ObservedCall { Id = "a", StatusCode = 200, GraphQl = new ObservedGraphQlResult(true, 2, [], []) };

        CallInspection.ResponseTone(call).Should().Be(CallInspection.Tone.Warn);
        CallInspection.ResponseTone(call with { GraphQl = new ObservedGraphQlResult(false, 0, [], []) }).Should().Be(CallInspection.Tone.Neutral);
        CallInspection.GraphQlTag(new ObservedGraphQlResult(false, 0, [], [])).Color.Should().NotBe(UiColor.Success, "«No errors» next to «No data returned» is not green");
        CallInspection.ResponseTone(call with { GraphQl = new ObservedGraphQlResult(true, 0, [], []) }).Should().Be(CallInspection.Tone.Good);
    }

    // ── F14 Test Data catalog row ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void An_approved_item_with_an_invalid_fixture_or_changed_mapping_is_not_a_green_Approved()
    {
        var invalid = new TestDataAssetSummary { Id = "x", Alias = "x", Approval = TestDataApproval.Approved, Validation = TestDataValidation.Invalid };

        var status = TestDataPresentation.RowStatus(TestDataAssetStatus.Approved, invalid, mappedChanged: false);
        status.Tone.Should().Be("attention");
        status.Text.Should().Be("Approved · needs a look");
        status.Tooltip.Should().Contain("Invalid");

        var valid = invalid with { Validation = TestDataValidation.Validated };
        TestDataPresentation.RowStatus(TestDataAssetStatus.Approved, valid, mappedChanged: true).Tone.Should().Be("attention");
        TestDataPresentation.RowStatus(TestDataAssetStatus.Approved, valid, mappedChanged: false).Should().Be(("Approved", "ready", (string?)null));
    }

    // ── F15 Generated Documentation ───────────────────────────────────────────────────────────────────────────────

    private static AutodocModuleInventory Module(string name, GeneratedDocumentationHealthStatus health, int candidates = 0) => new()
    {
        Name = name, Usage = AutodocUsage.Configured, Health = health, DiscrepancyCandidates = candidates,
    };

    [Fact]
    public void Overall_health_is_not_available_while_a_module_is_partial_or_has_candidates()
    {
        AutodocPresentation.OverallHealth(new AutodocDiagnostics { ModulesUsingAutodoc = 1, Modules = [Module("a", GeneratedDocumentationHealthStatus.Partial)] })
            .Should().Be("Partial");
        var candidates = new AutodocDiagnostics { ModulesUsingAutodoc = 1, Modules = [Module("a", GeneratedDocumentationHealthStatus.Pass, candidates: 2)] };
        AutodocPresentation.OverallHealth(candidates).Should().Be("Review suggested");
        AutodocPresentation.ReviewItems(candidates).Should().ContainSingle("a module whose reasons list candidates is a review item");
        AutodocPresentation.OverallHealth(new AutodocDiagnostics { ModulesUsingAutodoc = 1, Modules = [Module("a", GeneratedDocumentationHealthStatus.Pass)] })
            .Should().Be("Available");
    }

    // ── F16 UI Test Automation ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_confirmation_without_a_passing_run_is_not_green_and_never_outranks_a_flow_that_cannot_run()
    {
        var link = new AutomationLink { Id = "l", Target = AutomationTargetKind.TestCase, TargetId = "c", Fingerprint = "fp", FlowId = "f1", ConfirmedAt = DateTimeOffset.UnixEpoch, ConfirmedBy = "anna" };
        var broken = new CriticalE2EFlowDefinition { Id = "f1", Name = "Søk", Module = "M2LB", Enabled = true, Version = 1 };

        AutomationLinkRules.Evaluate(link, broken, [], "fp").State.Should().Be(AutomationLinkState.NeedsCheck, "the flow has no steps, so it cannot run");
        AutomationLinkRules.Tone(new AutomationLinkStatus { Link = link, State = AutomationLinkState.Automated, LastRunStatus = null }).Should().Be("info");
        AutomationLinkRules.Tone(new AutomationLinkStatus { Link = link, State = AutomationLinkState.Automated, LastRunStatus = CriticalE2EStatus.Passed }).Should().Be("ok");
    }

    // ── Test Data readiness: a catalog that could not be read ──────────────────────────────────────────────────────

    [Fact]
    public void Test_Data_readiness_says_could_not_be_read_instead_of_every_role_missing()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var api = new Mock<ITestDataApiService>();
        api.Setup(a => a.CatalogAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((TestDataCatalogView?)null, (string?)"HTTP 503"));
        Services.AddSingleton(api.Object);
        var journeys = new Mock<IIntegrationJourneysApiService>();
        journeys.Setup(j => j.IntegrationTemplatesAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ActiveEventApiResult<IReadOnlyList<IntegrationTemplateView>>([
                new("skolenaervaer-report-intake", "Skolenærvær – Altinn report intake", "", IntegrationKind.HttpApi, "skolenaervaer", "Skolenærvær Testing")
                {
                    SchemaName = "contract",
                    FixtureBindings = [new("Child", "child", "Klient.Identifikator.Fodselsnummer", "The child."), new("Reporter", "reporter", null, "Altinn actor.")],
                }], null));
        Services.AddSingleton(journeys.Object);

        var cut = Render<TestDataTesterReadiness>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=tdr-unavailable]").TextContent.Should().Contain("could not be read").And.Contain("HTTP 503"));
        cut.FindAll("[data-testid=tdr-role]").Should().BeEmpty("an unread catalog is unknown, not «Missing» for every role");
    }
}
