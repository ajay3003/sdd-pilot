using System.Security;
using System.Text;
using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E «Resultater» and «Oversikt»: a TRX file from M2lbE2eTests' pipeline (read by the existing TRX import) mapped to
/// flows and steps. Blokkert is a skipped test with «BLOKKERT[cause]» — never Feilet, never hidden; 403 is Blokkert (rolle). A skipped test
/// without the marker is «Ikke kjørt». Prerequisites are never greener than what a push or a run has shown.
/// </summary>
public sealed class HeadlessE2eResultsTests : IDisposable
{
    private const string Fqn = "M2lbE2eTests.Flows.BarneprofilTests";
    private readonly HeadlessE2eFixture _f = new();
    private readonly TestExecutionImportService _import = new([new TrxTestExecutionEvidenceProvider(TestEvidenceOptions.Default)], null!);

    public void Dispose() => _f.Dispose();

    private static string Step(int n, E2eOutcome outcome, string detail) => E2eMarkers.StepLine(HeadlessE2eSeedFlows.BarneprofilId, new E2eStepResult(n, $"Steg {n}", outcome, detail));

    private static string Trx(string outcome, string? message, params string[] stdout)
    {
        var output = message is null && stdout.Length == 0 ? "" :
            $"<Output>{(stdout.Length == 0 ? "" : $"<StdOut>{SecurityElement.Escape(string.Join("\n", stdout))}</StdOut>")}{(message is null ? "" : $"<ErrorInfo><Message>{SecurityElement.Escape(message)}</Message></ErrorInfo>")}</Output>";
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="8a9274ba-98ae-417a-bfcc-b23e4992b813" name="agent 2026-12-15" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Times creation="2026-12-15T03:00:00.0000000Z" start="2026-12-15T03:00:00.0000000Z" finish="2026-12-15T03:00:09.0000000Z" />
              <Results>
                <UnitTestResult executionId="e1" testId="t1" testName="{Fqn}.Barneprofil" duration="00:00:05.0000000" startTime="2026-12-15T03:00:01.0000000Z" endTime="2026-12-15T03:00:06.0000000Z" outcome="{outcome}">{output}</UnitTestResult>
                <UnitTestResult executionId="e2" testId="t2" testName="Other.Tests.Something.Works" outcome="Passed" />
              </Results>
              <TestDefinitions>
                <UnitTest name="{Fqn}.Barneprofil" storage="m2lbe2etests.dll" id="t1"><Execution id="e1" /><TestMethod codeBase="M2lbE2eTests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="{Fqn}" name="Barneprofil" /></UnitTest>
                <UnitTest name="Other.Tests.Something.Works" storage="other.dll" id="t2"><Execution id="e2" /><TestMethod codeBase="Other.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="Other.Tests.Something" name="Works" /></UnitTest>
              </TestDefinitions>
              <ResultSummary outcome="Completed" />
            </TestRun>
            """;
    }

    private async Task<HeadlessE2eImportResult> Import(string trx, string name = "headless-e2e.trx") =>
        await _f.Service.ImportAsync(new HeadlessE2eImportRequest(name, Convert.ToBase64String(Encoding.UTF8.GetBytes(trx))), _import, default);

    [Fact]
    public async Task A_passed_run_maps_every_step_and_shows_the_uncovered_business_step_as_not_covered()
    {
        var result = await Import(Trx("Passed", null, Step(1, E2eOutcome.Passed, "200 OK"), Step(2, E2eOutcome.Passed, "200 OK"), Step(3, E2eOutcome.Passed, "200 OK"), Step(4, E2eOutcome.Passed, "200 OK")));

        result.Imported.Should().BeTrue(result.Message);
        var flow = result.Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.Bestatt);
        flow.Steps.Where(s => s.Number <= 4).Should().OnlyContain(s => s.Status == HeadlessE2eStatus.Bestatt);
        flow.Steps.Single(s => s.Number == 5).Status.Should().Be(HeadlessE2eStatus.IkkeDekket);
        result.Run.OtherResults.Should().Be(1);
        result.Run.RunStartedAt.Should().NotBeNull();
        _f.Service.Runs().Should().ContainSingle();
    }

    /// <summary>
    /// A TRX written by the real xunit.v3 4.0.4 runner (its own TRX writer, <c>dotnet M2lbE2eTests.dll -result-trx</c>) for the golden Barneprofil
    /// test with no E2E_TEST_PASSWORD: no network call was made. Machine name, user and paths are replaced; the rest is as the runner wrote it.
    /// The skip reason is in StdOut and the step lines are in TextMessages.
    /// </summary>
    [Fact]
    public async Task A_TRX_from_the_xunit_v3_4_runner_maps_the_blocked_flow_and_reads_the_step_lines_from_TextMessages()
    {
        var trx = File.ReadAllText(Path.Combine(Folder(), "Trx", "xunit-v3-4.0.4-blocked-sign-in.trx"));
        trx.Should().Contain("executor://").And.Contain("/xunit.v3/4.0.4\"", "the file was written by xunit.v3 4.0.4");

        var result = await Import(trx);

        result.Imported.Should().BeTrue(result.Message);
        result.Run!.OtherResults.Should().Be(0);
        var flow = result.Run.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.Blokkert, "a skipped test with BLOKKERT[sign-in] is Blokkert, never Feilet");
        flow.Cause.Should().Be("Innlogging");
        flow.Message.Should().Contain("E2E_TEST_PASSWORD er ikke satt");
        flow.Steps.Where(s => s.Number <= 4).Should().OnlyContain(s => s.Status == HeadlessE2eStatus.IkkeKjort && s.Detail == "Ikke kjørt: flyten ble blokkert før første steg.",
            "the step lines come from TextMessages, not «Ingen steglinje i filen»");
        flow.Steps.Single(s => s.Number == 5).Status.Should().Be(HeadlessE2eStatus.IkkeDekket);
    }

    private static string Folder([System.Runtime.CompilerServices.CallerFilePath] string here = "") => Path.GetDirectoryName(here)!;

    [Fact]
    public async Task A_failed_check_is_Feilet_on_its_step_and_later_steps_are_not_run()
    {
        var message = "Steg 2 «Hent barnet»: Sjekken «birkId er B022-0059» feilet: fant B022-0098.";
        var result = await Import(Trx("Failed", message, Step(1, E2eOutcome.Passed, "200 OK"), Step(2, E2eOutcome.Failed, "fant B022-0098"), Step(3, E2eOutcome.NotRun, "ikke kjørt"), Step(4, E2eOutcome.NotRun, "ikke kjørt")));

        var flow = result.Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.Feilet);
        flow.Message.Should().Be(message);
        flow.Steps.Select(s => s.Status).Should().Equal(HeadlessE2eStatus.Bestatt, HeadlessE2eStatus.Feilet, HeadlessE2eStatus.IkkeKjort, HeadlessE2eStatus.IkkeKjort, HeadlessE2eStatus.IkkeDekket);
    }

    [Fact]
    public async Task A_403_is_Blokkert_with_the_role_cause_never_Feilet_and_turns_the_role_prerequisite_red()
    {
        var reason = E2eMarkers.SkipReason(E2eBlockCause.Role, "Steg 1: QA svarte 403. testbruker01 mangler rollen Hovedsaksbehandler.");
        var result = await Import(Trx("NotExecuted", reason, Step(1, E2eOutcome.Blocked, "403"), Step(2, E2eOutcome.NotRun, "ikke kjørt")));

        var flow = result.Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.Blokkert);
        flow.Cause.Should().Be("Rolle");
        flow.Message.Should().Contain("403");
        flow.Steps[0].Status.Should().Be(HeadlessE2eStatus.Blokkert);
        flow.Steps[1].Status.Should().Be(HeadlessE2eStatus.IkkeKjort);

        var role = _f.Service.Overview().Prerequisites.Single(p => p.Key == "role");
        role.State.Should().Be(HeadlessE2ePrerequisiteState.Missing);
        role.StateText.Should().Contain("Blokkert: rolle");
    }

    [Theory]
    [InlineData(E2eBlockCause.SignIn, "Innlogging")]
    [InlineData(E2eBlockCause.QaUnreachable, "QA ikke tilgjengelig")]
    [InlineData(E2eBlockCause.Environment, "Miljø")]
    public async Task Every_blocked_cause_keeps_its_name(E2eBlockCause cause, string text)
    {
        var result = await Import(Trx("NotExecuted", E2eMarkers.SkipReason(cause, "Årsaken med ord.")));
        result.Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).Should().Match<HeadlessE2eFlowResultView>(f => f.Status == HeadlessE2eStatus.Blokkert && f.Cause == text && f.Message == "Årsaken med ord.");
    }

    [Fact]
    public async Task A_skipped_test_without_the_marker_is_not_run_not_blocked()
    {
        var flow = (await Import(Trx("NotExecuted", "Skipped by filter"))).Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.IkkeKjort);
        flow.Cause.Should().BeNull();
    }

    [Theory]
    [InlineData("Timeout")]
    [InlineData("Error")]
    [InlineData("Aborted")]
    public async Task A_run_that_did_not_finish_is_Feilet_never_greener(string outcome)
    {
        var flow = (await Import(Trx(outcome, null, Step(1, E2eOutcome.Passed, "200 OK")))).Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.Feilet);
        flow.Steps.Skip(1).Where(s => s.Status != HeadlessE2eStatus.IkkeDekket).Should().OnlyContain(s => s.Status == HeadlessE2eStatus.IkkeKjort);
    }

    [Fact]
    public async Task A_flow_missing_from_the_file_is_not_run_and_only_trx_files_are_accepted()
    {
        var other = Trx("Passed", null).Replace(Fqn, "Somebody.Else");
        var flow = (await Import(other)).Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.IkkeKjort);
        flow.Message.Should().Be("Flyten er ikke med i filen.");

        (await Import(Trx("Passed", null), "results.xml")).Imported.Should().BeFalse();
        (await _f.Service.ImportAsync(new("x.trx", "not base64!"), _import, default)).Imported.Should().BeFalse();
        (await Import("<not-trx/>")).Imported.Should().BeFalse();
    }

    [Fact]
    public void Before_anything_ran_the_prerequisites_say_what_is_not_confirmed_and_the_role_is_the_users_word_only()
    {
        var list = _f.Service.Overview().Prerequisites;

        list.Single(p => p.Key == "repository").StateText.Should().Be("Opprettet – tilgang ikke bekreftet");
        list.Single(p => p.Key == "role").Should().Match<HeadlessE2ePrerequisite>(p => p.State == HeadlessE2ePrerequisiteState.UserConfirmed && p.StateText == "Bekreftet av bruker (manuelt)");
        var secret = list.Single(p => p.Key == "secret");
        // 2026-12-15 («too much text»): a short title; the group and the variable are copyable codes, the explanation is the detail.
        secret.Title.Should().Be("Variabelgruppe med passord");
        secret.Codes.Should().Equal("M2lbE2eTests", "E2E_TEST_PASSWORD");
        secret.Detail.Should().Contain("Pipelines › Library").And.Contain("tilgang til gruppen");
        list.Should().OnlyContain(p => p.Title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 6, "prerequisite titles are short");
        secret.StateText.Should().Be("Ikke bekreftet");
        list.Single(p => p.Key == "sign-in").State.Should().Be(HeadlessE2ePrerequisiteState.NotConfirmed);
        list.Single(p => p.Key == "pipeline").State.Should().Be(HeadlessE2ePrerequisiteState.NotConfirmed);
        list.Should().NotContain(p => p.Title.Contains("feed", StringComparison.OrdinalIgnoreCase) || p.Title.Contains("PAT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_run_where_sign_in_ran_confirms_the_secret_and_a_green_run_confirms_the_role()
    {
        await Import(Trx("Failed", "Steg 2 feilet.", Step(1, E2eOutcome.Passed, "200 OK"), Step(2, E2eOutcome.Failed, "x")));
        var afterFailed = _f.Service.Overview().Prerequisites;
        afterFailed.Single(p => p.Key == "secret").State.Should().Be(HeadlessE2ePrerequisiteState.Verified);
        afterFailed.Single(p => p.Key == "role").State.Should().Be(HeadlessE2ePrerequisiteState.UserConfirmed, "a failed run does not prove the role");

        await Import(Trx("Passed", null, Step(1, E2eOutcome.Passed, "200 OK")));
        _f.Service.Overview().Prerequisites.Single(p => p.Key == "role").State.Should().Be(HeadlessE2ePrerequisiteState.Verified);
    }

    [Fact]
    public async Task A_missing_password_in_the_pipeline_turns_the_secret_prerequisite_red()
    {
        await Import(Trx("NotExecuted", E2eMarkers.SkipReason(E2eBlockCause.SignIn, "E2E_TEST_PASSWORD mangler i pipelinen (variabelgruppen M2lbE2eTests).")));
        var secret = _f.Service.Overview().Prerequisites.Single(p => p.Key == "secret");
        secret.State.Should().Be(HeadlessE2ePrerequisiteState.Missing);
        _f.Service.Overview().Prerequisites.Single(p => p.Key == "sign-in").State.Should().Be(HeadlessE2ePrerequisiteState.NotConfirmed);
    }

    [Fact]
    public void The_test_name_is_the_generated_class_and_method()
    {
        HeadlessE2eResultMapper.TestName("M2lbE2eTests", HeadlessE2eSeedFlows.Barneprofil()).Should().Be("M2lbE2eTests.Flows.BarneprofilTests.Barneprofil");
        HeadlessE2eGenerator.ClassName("Barneprofil").Should().Be("Barneprofil");
    }
}
