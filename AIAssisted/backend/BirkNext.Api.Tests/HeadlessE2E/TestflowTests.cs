using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Testflyt (D1/D2): steps that refer to Technical Testing cases. The testplans come from a fake case source (no database, nothing
/// sent anywhere); Test Data is the real «qa-testbarn» seed of the fixture. Covers: «Ny testflyt › Fra testplan» with a proposed variable,
/// «Klar for generering» and «Brukt i testflyt», «Utdatert» when a case changes, moves, is removed or deleted, «Oppdater fra testtilfellet»
/// (diff first, Utkast after, never approved silently), never «Godkjent» when the cases cannot be read, protected flows (read-only, «Lag kopi»),
/// «Tilbakestill til BirkNext-versjonen», the lock's case references, and results back to the cases «fra testflyt».
/// </summary>
public sealed class TestflowTests : IDisposable
{
    private static readonly Guid PlanId = Guid.Parse("5b1c1f53-0e1b-4a39-9a4f-7d7f1b0a5191");
    private static readonly Guid OtherPlanId = Guid.Parse("c7a3b0f2-6b8f-4a43-9d0e-1f7a3e2b9c11");
    private readonly HeadlessE2eFixture _f = new();
    private readonly FakeCases _source = new();

    public void Dispose() => _f.Dispose();

    private static TestflowCaseInput Case(string id, string title, Dictionary<string, string> technical, ScenarioTestKind kind = ScenarioTestKind.Technical) =>
        new(id, id, title, kind, TestExecutionMethod.Automated, technical);

    /// <summary>Step 1 finds the child (reads birkId from Test Data and answers barnRegistreringId); step 2 is like US51990-01 and reads barnRegistreringId.</summary>
    private static TestflowCaseInput FindBarn() => Case("TF-01", "Barnet finnes", new()
    {
        ["operation"] = "POST /api/person/graphql getBarnByBirkId",
        ["graphql-query"] = "query GetBarn($birkId: String!) {\n  barn: getBarnByBirkId(birkId: $birkId) {\n    barnRegistreringId\n    birkId\n  }\n}",
        ["api-changes"] = "birkId = {testdata:qa-testbarn/anand-ordinaert/birkId}",
        ["api-expect"] = "ingen feil; data.barn.birkId = {testdata:qa-testbarn/anand-ordinaert/birkId}",
    });

    private static TestflowCaseInput ReportMonth(string expect = "ingen feil; data.reportMonth.readable = true; data.reportMonth.periodState = \"LOCKED\"; tid < 5000 ms") =>
        Case("US51990-01", "Utdanningsforholdet er mottatt", new()
        {
            ["operation"] = "POST /api/skole/graphql reportMonth",
            ["graphql-query"] = "query GetReportMonth($barnRegistreringId: UUID!, $period: String!) {\n  reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) {\n    readable\n    periodState\n  }\n}",
            ["api-changes"] = "barnRegistreringId = {testdata:qa-testbarn/anand-ordinaert/barnRegistreringId}; period = 2026-11",
            ["api-expect"] = expect,
        });

    private static TestflowCaseInput Denied() => Case("SN-API-11", "Kodelistene nektes uten app-rolle", new()
    {
        ["operation"] = "GET /api/skole/v1/utdanning/code-lists",
        ["api-expect"] = "status = 403 (forventet nektet)",
    });

    private static TestflowCaseInput NoExpect() => Case("SN-API-12", "Uten forventning", new() { ["operation"] = "GET /api/skole/v1/utdanning/code-lists" });

    private void Plans(params TestflowPlanCases[] plans)
    {
        _source.Plans = [.. plans];
        _f.Service.UseCases(new TestflowCaseContext("m2lb", _source.Plans, _source));
    }

    private static TestflowPlanCases Plan(params TestflowCaseInput[] cases) => new(PlanId, "US 51990 – Skoletjeneste", [.. cases.Select(c => new TestflowCaseEntry(c, false))]);

    private HeadlessE2eFlowView Made()
    {
        Plans(Plan(FindBarn(), ReportMonth(), Denied(), NoExpect()));
        var result = _f.Service.ProposeFromCases(new("Skoletjeneste fra testplan", PlanId, ["US51990-01", "TF-01", "SN-API-11"]));
        result.Created.Should().BeTrue(result.Message);
        var flow = result.Flow!;
        _f.Service.Edit(flow.FlowId, new(flow.Name, flow.Description, "Saksbehandler med SkoleService:ViewReport",
            [.. flow.Steps.Select(s => new HeadlessE2eStepEdit(s.Key, s.Name, [.. s.CheckItems.Select(c => c.Enabled)]))], [])).Ok.Should().BeTrue();
        return _f.Service.FlowView(flow.FlowId)!;
    }

    [Fact]
    public void A_testflyt_from_testplan_cases_keeps_the_plan_order_refers_to_the_cases_and_proposes_a_variable()
    {
        var flow = Made();

        flow.Source.Should().Be("TestplanCases");
        flow.Steps.Select(s => s.Case!.Display).Should().Equal(["TF-01", "US51990-01", "SN-API-11"], "the steps keep the testplan's order, not the click order");
        flow.Covers.Select(c => (c.Step, c.Display, c.PlanName)).Should().Equal((1, "TF-01", "US 51990 – Skoletjeneste"), (2, "US51990-01", "US 51990 – Skoletjeneste"), (3, "SN-API-11", "US 51990 – Skoletjeneste"));
        flow.Steps[0].Captures.Should().Equal("barnRegistreringId fra data.barn.barnRegistreringId");
        flow.Steps[1].Variables.Should().Contain("{var:barnRegistreringId}").And.NotContain("{input:");
        flow.Steps[1].Bindings.Should().Equal("qa-testbarn.anand-ordinaert.barnRegistreringId ← {var:barnRegistreringId}");
        flow.Steps[1].Checks.Should().Contain("data.reportMonth.periodState = \"LOCKED\"");
        flow.Steps[2].Expect.Should().Contain("403");
        flow.Notes.Should().Contain(n => n.Contains("Steg 2 bruker «barnRegistreringId» fra svaret i steg 1"))
            .And.Contain(n => n.StartsWith("US51990-01: Tas ikke med i testflyten:") && n.Contains("tid"), "a check a step cannot hold is said, never hidden");
        flow.Problems.Should().BeEmpty();
        flow.State.Should().Be(HeadlessE2eFlowState.Utkast);
        _f.Service.Approve(flow.FlowId, new("Ajay")).Flow!.State.Should().Be(HeadlessE2eFlowState.Godkjent);
    }

    [Fact]
    public void A_case_that_is_not_ready_is_refused_with_the_reason_and_the_picker_shows_readiness_and_use()
    {
        Plans(Plan(FindBarn(), ReportMonth(), Denied(), NoExpect(), Case("MT-01", "Manuell sjekk", new(), ScenarioTestKind.Manual)));
        var refused = _f.Service.ProposeFromCases(new("Bare ikke-klare", PlanId, ["SN-API-12", "MT-01"]));
        refused.Created.Should().BeFalse();
        refused.Refused.Select(r => r.Reason).Should().Contain(r => r.Contains("mangler api-expect")).And.Contain(r => r.Contains("manuelt testtilfelle"));

        var flow = Made();
        var cases = _f.Service.CaseOverview().Plans.Single().Cases;
        cases.Single(c => c.CaseId == "US51990-01").Should().BeEquivalentTo(new { State = TestflowReadinessState.ReadyWithLimits, ReadinessText = "Klar med begrensninger" });
        cases.Single(c => c.CaseId == "SN-API-11").Should().BeEquivalentTo(new { State = TestflowReadinessState.Ready, ReadinessText = "Klar for generering" });
        cases.Single(c => c.CaseId == "SN-API-12").Missing.Should().Equal("mangler api-expect");
        cases.Single(c => c.CaseId == "US51990-01").UsedIn.Should().Equal(new TestflowCaseUse(flow.FlowId, flow.Name, 2));
    }

    [Theory]
    [InlineData("changed", "er endret i testplanen «US 51990 – Skoletjeneste»")]
    [InlineData("moved", "er flyttet til testplanen «Skolenærvær»")]
    [InlineData("removed", "er fjernet fra testplanen")]
    [InlineData("deleted", "er slettet")]
    [InlineData("manual", "er flyttet til Manuell testing")]
    public void A_flow_whose_case_changed_moved_or_disappeared_is_Utdatert_with_the_reason_and_cannot_be_approved(string change, string reason)
    {
        var flow = Made();
        _f.Service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();
        var report = ReportMonth();
        var others = new[] { FindBarn(), Denied() }.Select(c => new TestflowCaseEntry(c, false)).ToList();
        var plans = change switch
        {
            "changed" => [new(PlanId, "US 51990 – Skoletjeneste", [.. others, new(ReportMonth("ingen feil; data.reportMonth.readable = true"), false)])],
            "moved" => [new(PlanId, "US 51990 – Skoletjeneste", others), new TestflowPlanCases(OtherPlanId, "Skolenærvær", [new(report, false)])],
            "removed" => [new(PlanId, "US 51990 – Skoletjeneste", [.. others, new(report, true)])],
            "manual" => [new(PlanId, "US 51990 – Skoletjeneste", [.. others, new(report with { Kind = ScenarioTestKind.Manual }, false)])],
            _ => new List<TestflowPlanCases> { new(PlanId, "US 51990 – Skoletjeneste", others) },
        };
        Plans([.. plans]);

        var view = _f.Service.FlowView(flow.FlowId)!;
        view.State.Should().Be(HeadlessE2eFlowState.Utdatert);
        view.OutdatedByCase.Should().BeTrue();
        view.StateReason.Should().Contain($"Steg 2: testtilfellet US51990-01 {reason}");
        var approve = _f.Service.Approve(flow.FlowId, new("Ajay"));
        approve.Ok.Should().BeFalse();
        approve.Problems.Should().Contain(p => p.Contains("Oppdater fra testtilfellet"));
        _f.Service.NotGenerated().Should().Contain(n => n.StartsWith("Skoletjeneste fra testplan: Utdatert"));
    }

    [Fact]
    public void Oppdater_fra_testtilfellet_shows_the_difference_first_keeps_the_testers_additions_and_leaves_an_Utkast()
    {
        var flow = Made();
        _f.Service.Edit(flow.FlowId, new(flow.Name, flow.Description, flow.RequiredRole,
            [.. flow.Steps.Select(s => new HeadlessE2eStepEdit(s.Key, s.Name, [.. s.CheckItems.Select(c => c.Enabled)],
                AddChecks: s.Number == 2 ? [new("Absent", "data.reportMonth.personnummer", null, null)] : null))], [])).Ok.Should().BeTrue();
        _f.Service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();
        _f.Service.CaseRefreshPreview(flow.FlowId).CanRefresh.Should().BeFalse("nothing changed in the testplan");

        Plans(Plan(FindBarn(), ReportMonth("ingen feil; data.reportMonth.readable = true; felt fraværende: data.reportMonth.fodselsnummer"), Denied()));
        var preview = _f.Service.CaseRefreshPreview(flow.FlowId);
        preview.CanRefresh.Should().BeTrue(preview.Message);
        var diff = preview.Steps.Single(s => s.Changed);
        diff.OldText.Should().Contain("periodState");
        diff.NewText.Should().Contain("data.reportMonth.fodselsnummer er fraværende").And.Contain("data.reportMonth.personnummer er fraværende", "the tester's own check is kept");
        _f.Service.FlowView(flow.FlowId)!.State.Should().Be(HeadlessE2eFlowState.Utdatert, "a preview changes nothing");

        var done = _f.Service.CaseRefresh(flow.FlowId);
        done.Ok.Should().BeTrue(done.Message);
        done.Flow!.State.Should().Be(HeadlessE2eFlowState.Utkast, "never approved silently");
        done.Flow.Steps[1].Variables.Should().Contain("{var:barnRegistreringId}", "the variable binding is kept");
        done.Flow.Steps[0].Captures.Should().NotBeEmpty();
        _f.Service.Approve(flow.FlowId, new("Ajay")).Flow!.State.Should().Be(HeadlessE2eFlowState.Godkjent);
    }

    [Fact]
    public void A_case_referenced_flow_is_never_Godkjent_when_the_cases_could_not_be_read()
    {
        var flow = Made();
        _f.Service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();
        _f.Service.UseCases(null);
        var view = _f.Service.FlowView(flow.FlowId)!;
        view.State.Should().Be(HeadlessE2eFlowState.Utdatert);
        view.StateReason.Should().Contain(HeadlessE2eService.CasesNotRead);
        _f.Service.CaseOverview().Problem.Should().Be(HeadlessE2eService.CasesNotRead);
        _f.Service.FlowView(HeadlessE2eSeedFlows.BarneprofilId)!.State.Should().Be(HeadlessE2eFlowState.Godkjent, "flows without case references are not affected");
    }

    [Fact]
    public void A_protected_flow_is_read_only_and_Lag_kopi_gives_an_editable_draft_with_the_same_case_references()
    {
        var flow = Made();
        _f.Store.Update(s => s with { Flows = [.. s.Flows.Select(r => r.Draft.FlowId == flow.FlowId ? r with { Protected = true } : r)] });
        var view = _f.Service.FlowView(flow.FlowId)!;
        view.Protected.Should().BeTrue();
        _f.Service.Edit(flow.FlowId, new("Nytt navn", "", "x", [], [])).Problems.Should().ContainSingle().Which.Should().Contain("Lag kopi");
        _f.Service.Delete(flow.FlowId).Should().BeFalse();

        var copy = _f.Service.Copy(flow.FlowId);
        copy.Ok.Should().BeTrue(copy.Message);
        copy.Flow!.Should().BeEquivalentTo(new { Name = "Skoletjeneste fra testplan (kopi)", Protected = false, State = HeadlessE2eFlowState.Utkast });
        copy.Flow.Covers.Select(c => c.Display).Should().Equal("TF-01", "US51990-01", "SN-API-11");
    }

    [Fact]
    public void Tilbakestill_til_BirkNext_versjonen_puts_one_shipped_flow_back_and_leaves_the_others()
    {
        // 2026-12-14 (missing things 3.1): Barneprofil is protected (read-only), so the editable shipped flow «Skolenærvær lesing» is reset here.
        var read = _f.Service.FlowView(HeadlessE2eSeedFlows.SkolenaervaerReadId)!;
        _f.Service.Edit(read.FlowId, new("Skolenærvær lesing endret", read.Description, read.RequiredRole,
            [.. read.Steps.Select(s => new HeadlessE2eStepEdit(s.Key, s.Name, [.. s.CheckItems.Select(c => c.Enabled)]))], [])).Ok.Should().BeTrue();
        var made = Made();
        _f.Service.FlowView(read.FlowId)!.CanReset.Should().BeTrue();

        var reset = _f.Service.ResetToShipped(read.FlowId);
        reset.Ok.Should().BeTrue(reset.Message);
        reset.Flow!.Should().BeEquivalentTo(new { Name = "Skolenærvær lesing", State = HeadlessE2eFlowState.Utkast, CanReset = false });
        _f.Service.FlowView(made.FlowId).Should().NotBeNull();
        _f.Service.ResetToShipped(made.FlowId).Ok.Should().BeFalse("only flows from BirkNext can be reset");
    }

    [Fact]
    public async Task Results_go_back_to_the_cases_from_testflyt_once_per_run_and_never_greener_than_the_run()
    {
        var flow = Made();
        var run = new HeadlessE2eRunView
        {
            Id = "run-1", FileName = "headless-e2e.trx", ImportedAt = new DateTimeOffset(2026, 12, 15, 3, 0, 0, TimeSpan.Zero),
            Flows = [new HeadlessE2eFlowResultView(flow.FlowId, flow.Name, HeadlessE2eStatus.Blokkert, "Rolle", "Steg 3 ble nektet",
                [new(1, "TF-01", HeadlessE2eStatus.Bestatt, "200 OK"), new(2, "US51990-01", HeadlessE2eStatus.Feilet, "periodState var OPEN"), new(3, "SN-API-11", HeadlessE2eStatus.Blokkert, "401")])],
        };

        (await _f.Service.RecordCaseResultsAsync(run, default)).Should().Be(3);
        _source.Recorded.Select(r => (r.CaseId, r.Status)).Should().Equal(("TF-01", ScenarioExecutionStatus.Passed), ("US51990-01", ScenarioExecutionStatus.Failed), ("SN-API-11", ScenarioExecutionStatus.Blocked));
        _source.Recorded.Should().OnlyContain(r => r.PlanId == PlanId && r.Marker == "testflyt-run:run-1");
        _source.Recorded[1].Basis.Should().StartWith("Fra testflyt «Skoletjeneste fra testplan», steg 2, kjøring headless-e2e.trx").And.Contain("periodState var OPEN");
        _source.Recorded[2].Basis.Should().Contain("blokkert (Rolle)");
        (await _f.Service.RecordCaseResultsAsync(run, default)).Should().Be(0, "the same run is recorded once per case");

        var noSteps = run with { Id = "run-2", Flows = [run.Flows[0] with { Status = HeadlessE2eStatus.Feilet, Steps = [] }] };
        _f.Service.CaseResults(noSteps).Should().BeEmpty("a failed flow without step results cannot say which case failed");
        var passed = run with { Id = "run-3", Flows = [run.Flows[0] with { Status = HeadlessE2eStatus.Bestatt, Steps = [] }] };
        _f.Service.CaseResults(passed).Select(r => r.Status).Should().OnlyContain(s => s == ScenarioExecutionStatus.Passed).And.HaveCount(3);
    }

    [Fact]
    public async Task The_generated_lock_records_the_referenced_cases_and_their_content_hashes()
    {
        var flow = Made();
        _f.Service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();
        var prepared = await _f.Service.PrepareAsync(default);
        prepared.State.Should().Be(HeadlessE2ePrepareState.Ready, prepared.Message + string.Join("; ", prepared.Refusals));
        var lockFile = prepared.Files.Single(f => f.Path == HeadlessE2eLock.FileName);
        lockFile.Diff.Should().Contain("\"caseId\": \"US51990-01\"").And.Contain(TestflowCases.ContentHash(ReportMonth()));
        prepared.Files.Single(f => f.Path == "tests/Flows/SkoletjenesteFraTestplanTests.cs").Diff.Should().Contain("// Steg 2 = testtilfelle US51990-01");
        prepared.Flows.Should().Contain(c => c.FlowId == flow.FlowId && c.Change == "lagt til");
    }

    private sealed class FakeCases : ITestflowCaseSource
    {
        public List<TestflowPlanCases> Plans { get; set; } = [];
        public List<(Guid PlanId, string CaseId, ScenarioExecutionStatus Status, string Basis, string Marker)> Recorded { get; } = [];

        public Task<IReadOnlyList<TestflowPlanCases>> PlansAsync(string projectKey, CancellationToken ct) => Task.FromResult<IReadOnlyList<TestflowPlanCases>>(Plans);

        public Task<bool> RecordAsync(Guid planId, string caseId, ScenarioExecutionStatus status, string basis, string runMarker, CancellationToken ct)
        {
            if (Recorded.Any(r => r.PlanId == planId && r.CaseId == caseId && r.Marker == runMarker)) return Task.FromResult(false);
            Recorded.Add((planId, caseId, status, basis, runMarker));
            return Task.FromResult(true);
        }
    }
}
