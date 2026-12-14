using System.Net;
using BirkNext.E2E.Runtime;
using FluentAssertions;
using Xunit;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>
/// The stage kinds the Terraform/source evidence of 2026-12-14 added (stand-ins only): MU seen as «buf»'s download confirmation on the Altinn
/// instance, a receiver confirmed only indirectly by a later read, SkoleService's <c>readable: false</c> as a role block, and a stage that is not
/// implemented yet («Ikke implementert»: never green, never a failure, outside the verdict).
/// </summary>
public sealed class E2eEvidenceStageTests
{
    private static List<(int Number, E2eOutcome Outcome, string Detail)> Lines(IEnumerable<string> output) =>
        [.. output.Select(E2eMarkers.ParseStepLine).OfType<(string FlowId, int Number, E2eOutcome Outcome, string Detail)>().Select(l => (l.Number, l.Outcome, l.Detail))];

    private static IReadOnlyList<E2eStage> Chain(IReadOnlyList<E2eStage> stages) =>
    [
        stages[0],
        stages[1],
        new(3, "MU har hentet rapporten", E2eStageKind.WaitUntil, "Altinn TT02 (MU)", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnDownloadConfirmed, "Bekreftet av buf",
            Wait: new E2eWaitLimit(900, false, "Fra Terraform (pollingintervall)", 30)),
        new(4, "Mottaket har levert", E2eStageKind.WaitUntil, "Mottaket", E2eIdentity.None, E2eStageObserver.NotObservable, "Levert",
            NotObservableReason: "Mottaket har ikke noe lese-API (Program.cs:99).", ConfirmedBy: 5),
        new(5, "SkoleService viser rapporten", E2eStageKind.WaitUntil, "M2LB", E2eIdentity.TestAccount, E2eStageObserver.M2lbApi, "Rapporten finnes",
            Wait: new E2eWaitLimit(120, true, "standard", 10),
            Read: new E2eStep(1, "Les månedsrapporten", "/api/skole", E2eStepKind.GraphQl, "POST", "/api/skole/graphql", "GetReportMonth",
                "query GetReportMonth($p: String!) { reportMonth(period: $p) { readable period reports { receivedAt } } }", """{"p":"{var:period}"}""", [],
                [new(E2eCheckKind.Status), new(E2eCheckKind.NoGraphQlErrors), new(E2eCheckKind.Readable, "data.reportMonth.readable", Label: "SkoleService:ViewReport for barnet"),
                 new(E2eCheckKind.EqualsValue, "data.reportMonth.period", "{var:period}"), new(E2eCheckKind.NotEmpty, "data.reportMonth.reports")], "Manual")),
        new(6, "Bufdata har fått perioden", E2eStageKind.WaitUntil, "Bufdata", E2eIdentity.None, E2eStageObserver.NotImplemented, "Levert",
            NotObservableReason: "Ikke implementert ennå (bekreftet av produkteier 2026-12-14)."),
    ];

    private static async Task<(E2eFlowResult Result, List<string> Output, StandInAltinn Altinn)> RunAsync(StandInAltinn altinn, StandInQa qa)
    {
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero));
        var target = new E2eAltinnTarget("TT02", ["buf/skolenaervaer"]);
        var inputs = new Dictionary<string, E2eInputValue>
        {
            ["integration.child"] = new("syntetisk-barn-1", "Test Data", true, E2eIdPortenTestSettings.ChildVariable),
            ["integration.reporter"] = new("innsender-a", "Test Data", true, E2eIdPortenTestSettings.ReporterVariable),
        };
        var settings = E2eIdPortenTestSettings.FromEnvironment(n => IntegrationSetup.Environment().GetValueOrDefault(n), out _)!;
        using var guarded = E2eAltinnGuardHandler.CreateClient(target, altinn);
        var output = new List<string>();
        var runner = new E2eIntegrationRunner(new E2eAltinnTt02Client(guarded), new E2eIdPortenTestSignIn(guarded, settings),
            new E2eRunner(new HttpClient(qa), new FixedTokens(), Flows.Qa, inputs, output.Add), null,
            new E2eIntegrationContext(Flows.Qa, target, inputs, StandInAltinn.Child, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14), "bn-test"),
            clock, (d, _) => { clock.Advance(d); return Task.CompletedTask; }, output.Add);
        return (await runner.RunAsync(IntegrationSetup.Flow(Chain)), output, altinn);
    }

    private static StandInQa Report(bool readable = true) => new((_, _) => StandInQa.Json(readable
        ? """{"data":{"reportMonth":{"readable":true,"period":"2026-12","reports":[{"receivedAt":"2026-12-14T03:10:00Z"}]}}}"""
        : """{"data":{"reportMonth":{"readable":false,"period":"2026-12","reports":null}}}"""));

    [Fact]
    public async Task MU_is_seen_when_buf_confirms_the_download_the_receiver_is_confirmed_indirectly_and_Bufdata_is_outside_the_verdict()
    {
        var (result, output, altinn) = await RunAsync(new StandInAltinn { ReadsBeforeConfirmed = 3 }, Report());

        result.Outcome.Should().Be(E2eOutcome.Passed, result.Message);
        result.Message.Should().Contain("Alle 4 observerbare stadier bestått").And.Contain("1 stadier er ikke implementert ennå, og dommen gjelder bare de implementerte stadiene");
        var last = Lines(output).GroupBy(l => l.Number).Select(g => g.Last()).ToList();
        last.Select(l => (l.Number, l.Outcome)).Should().Equal((1, E2eOutcome.Passed), (2, E2eOutcome.Passed), (3, E2eOutcome.Passed), (4, E2eOutcome.NotObservable),
            (5, E2eOutcome.Passed), (6, E2eOutcome.NotImplemented));
        E2eMarkers.ParseStageDetail(last[2].Detail.Replace('∕', '/')).Text.Should().Contain("«buf» har bekreftet nedlastingen").And.Contain("MU har hentet rapporten");
        last[3].Detail.Should().StartWith("Bekreftet indirekte av stadium 5 (Ikke vurdert alene)", "never green on its own");
        last[5].Detail.Should().StartWith("Ikke implementert: Ikke implementert ennå");
        altinn.Calls.Should().NotContain(c => c.Method != HttpMethod.Get && c.Uri.AbsolutePath.Contains("/complete"), "BirkNext never confirms a download itself");
    }

    [Fact]
    public async Task Without_bufs_confirmation_the_MU_stage_times_out_with_the_last_state_and_the_receiver_is_not_confirmed()
    {
        var (result, output, _) = await RunAsync(new StandInAltinn { ReadsBeforeConfirmed = null, OtherConfirmer = "annen-org" }, Report());

        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.Timeout);
        var last = Lines(output).GroupBy(l => l.Number).Select(g => g.Last()).ToList();
        E2eMarkers.ParseStageDetail(last[2].Detail.Replace('∕', '/')).Text.Should().StartWith("Tidsavbrudd etter 15 min.").And.Contain("ikke av «buf»").And.NotContain("antatt");
        last[3].Outcome.Should().Be(E2eOutcome.NotReached, "the chain stopped before it, so it is never confirmed");
        last[4].Outcome.Should().Be(E2eOutcome.NotReached);
        last[5].Outcome.Should().Be(E2eOutcome.NotImplemented);
    }

    [Fact]
    public async Task A_child_the_test_account_may_not_read_is_a_role_block_never_Feilet_or_Bestatt()
    {
        var (result, output, _) = await RunAsync(new StandInAltinn { ReadsBeforeConfirmed = 0 }, Report(readable: false));

        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.Role);
        var stage5 = Lines(output).Last(l => l.Number == 5);
        stage5.Outcome.Should().Be(E2eOutcome.Blocked);
        E2eMarkers.ParseStageDetail(stage5.Detail.Replace('∕', '/')).Text.Should().Contain("SkoleService:ViewReport for barnet").And.Contain("readable = false");
        Lines(output).Last(l => l.Number == 4).Detail.Should().StartWith("Ikke bekreftet: stadium 5 ble ikke bestått", "the receiver is confirmed only by a passed read");
    }

    [Fact]
    public void A_stage_confirmed_indirectly_must_point_to_a_later_stage_that_is_read()
    {
        var flow = IntegrationSetup.Flow(stages => [.. Chain(stages).Select(s => s.Number == 4 ? s with { ConfirmedBy = 3 - 1 } : s)]);
        E2eIntegrationRules.Violations(flow).Should().Contain(t => t.Contains("bekreftes indirekte"));
        E2eIntegrationRules.Violations(IntegrationSetup.Flow(Chain)).Should().BeEmpty();
    }

    [Fact]
    public void The_instance_parser_reads_the_download_confirmations()
    {
        var instance = E2eAltinnTt02Client.Parse("""{"id":"50001234/6a1b2c3d-0000-4000-8000-000000000001","completeConfirmations":[{"stakeholderId":"buf","confirmedOn":"2026-12-14T03:09:00Z"}]}""", "skjema")!;
        instance.ConfirmedBy("buf")!.ConfirmedOn.Should().Be(new DateTimeOffset(2026, 12, 14, 3, 9, 0, TimeSpan.Zero));
        instance.ConfirmedBy("annen").Should().BeNull();
    }
}
