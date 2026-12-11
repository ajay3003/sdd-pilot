using System.Net;
using System.Text;
using BirkNext.Api.Services.IntegrationJourneys;
using BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;
using BirkNext.Integrations;
using BirkNext.SourceArchitecture;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.IntegrationJourneys;

/// <summary>
/// 2026-12-06 Skolenærvær one-click: «Kjør alle tester» (a stored dry run of every supported runner scenario; the trust check never blocks a dry
/// run), the local-only period lock (only a Local Target Environment and a SkoleService on this computer; 409 = already locked, not a failure)
/// and the default setup values per environment type. Fakes only: nothing is sent anywhere.
/// </summary>
public sealed class SkoleNaervaerOneClickTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "birknext-skolenaervaer-oneclick-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); } catch (IOException) { }
    }

    // ── SkoleNaervaerDryRunner.Scenario ────────────────────────────────────────────────────────────────────────────────

    private static readonly IntegrationJourneyDefinition Journey = new() { PackId = "pack", JourneyId = "rapportmottak", DisplayName = "Rapportmottak", ExecutionMode = JourneyExecutionMode.JourneyRunner };
    private static readonly JourneyScenarioDescriptor Happy = new("gyldig-rapport", "Gyldig rapport", "En gyldig rapport.", JourneyScenarioSupport.Supported);

    private static JourneyRunValidation Validation(bool payload = true, params JourneyValidationCheck[] checks) =>
        new() { Checks = checks, PayloadFlow = payload ? new PayloadFlowView() : null };

    [Fact]
    public void The_trusted_environment_check_never_blocks_a_dry_run_and_yields_the_real_send_note()
    {
        var scenario = SkoleNaervaerDryRunner.Scenario(Journey, Happy, Validation(true,
            new(SkoleNaervaerDryRunner.RealSendOnlyCheck, "Godkjent målmiljø", false, "Ikke i TargetEnvironments:Trusted."),
            new("inputs", "Inndata", true, "")));

        scenario.Ready.Should().BeTrue();
        scenario.Blockers.Should().BeEmpty();
        scenario.RealSendNote.Should().Contain("Ekte innsending til TT02").And.Contain("Tørrkjøringen påvirkes ikke");
        (scenario.JourneyId, scenario.JourneyName, scenario.ScenarioId, scenario.ScenarioName).Should().Be(("rapportmottak", "Rapportmottak", "gyldig-rapport", "Gyldig rapport"));
        scenario.PayloadGenerated.Should().BeTrue();
    }

    [Fact]
    public void A_passed_trust_check_gives_no_note()
    {
        var scenario = SkoleNaervaerDryRunner.Scenario(Journey, Happy, Validation(true, new JourneyValidationCheck(SkoleNaervaerDryRunner.RealSendOnlyCheck, "Godkjent målmiljø", true, "")));
        scenario.Ready.Should().BeTrue();
        scenario.RealSendNote.Should().BeNull();
    }

    [Fact]
    public void Other_failed_blocking_checks_are_blockers_in_their_own_words()
    {
        var scenario = SkoleNaervaerDryRunner.Scenario(Journey, Happy, Validation(false,
            new("configuration", "Konfigurasjon", false, "Altinn-app mangler."),
            new("payload", "Payload", false, "  "),
            new("advice", "Råd", false, "Bare et råd.", Blocking: false),
            new("inputs", "Inndata", true, "")));

        scenario.Ready.Should().BeFalse();
        scenario.Blockers.Should().Equal("Konfigurasjon: Altinn-app mangler.", "Payload");
        scenario.PayloadGenerated.Should().BeFalse();
        scenario.RealSendNote.Should().BeNull();
    }

    [Fact]
    public void A_failed_non_blocking_check_alone_does_not_block()
    {
        var scenario = SkoleNaervaerDryRunner.Scenario(Journey, Happy, Validation(true, new JourneyValidationCheck("advice", "Råd", false, "Bare et råd.", Blocking: false)));
        scenario.Ready.Should().BeTrue();
        scenario.Blockers.Should().BeEmpty();
    }

    // ── SkoleNaervaerDryRunner.RunAsync / History / Forget ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task RunAsync_validates_every_supported_runner_scenario_with_its_default_inputs_and_stores_the_batch()
    {
        var runner = new SkoleNaervaerDryRunner(_directory);
        var journeys = new FakeJourneyService();

        var result = await runner.RunAsync("dev-1", new QuickPack(), journeys, default);

        result.Refused.Should().BeNull();
        var run = result.Run!;
        run.EnvironmentId.Should().Be("dev-1");
        journeys.Requests.Select(r => $"{r.PackId}/{r.JourneyId}/{r.ScenarioId}").Should().Equal("quick/runner/s1", "quick/runner/s3", "quick/second/s4");
        journeys.Requests.Should().OnlyContain(r => r.EnvironmentId == "dev-1" && !r.Confirmed, "a dry run is never a confirmed start");
        journeys.Requests[0].Inputs.Should().BeEquivalentTo(new Dictionary<string, string> { ["periode"] = "2026-11" }, "only inputs with a default are passed");
        run.Scenarios.Select(s => s.ScenarioId).Should().Equal("s1", "s3", "s4");
        run.Scenarios[0].Ready.Should().BeTrue();
        run.Scenarios[0].RealSendNote.Should().NotBeNull("the fake reports the trust check as failed");
        run.Scenarios[1].Should().Match<SkoleNaervaerDryRunScenario>(s => !s.Ready && !s.PayloadGenerated && s.Blockers.Single() == "Ukjent scenario s3.",
            "a refused validation is a blocked scenario, not an aborted batch");
        (run.ReadyCount, run.BlockedCount).Should().Be((2, 1));

        var stored = runner.History("dev-1").Should().ContainSingle().Which;
        stored.Id.Should().Be(run.Id);
        stored.Scenarios.Should().BeEquivalentTo(run.Scenarios);
        new SkoleNaervaerDryRunner(_directory).History("dev-1").Should().ContainSingle("the batch is stored on disk");
        runner.History("qa-1").Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task RunAsync_without_an_environment_is_refused_and_stores_nothing(string environmentId)
    {
        var runner = new SkoleNaervaerDryRunner(_directory);
        var journeys = new FakeJourneyService();

        var result = await runner.RunAsync(environmentId, new QuickPack(), journeys, default);

        result.Run.Should().BeNull();
        result.Refused.Should().Be("Velg et målmiljø før du kjører testene.");
        journeys.Requests.Should().BeEmpty();
        File.Exists(Path.Combine(_directory, "skolenaervaer-dry-runs.json")).Should().BeFalse();
    }

    [Fact]
    public async Task Each_click_is_a_new_batch_and_only_the_newest_20_per_environment_are_kept()
    {
        var runner = new SkoleNaervaerDryRunner(_directory);
        var ids = new List<Guid>();
        for (var i = 0; i < 22; i++) ids.Add((await runner.RunAsync("dev-1", new QuickPack(), new FakeJourneyService(), default)).Run!.Id);
        var qa = (await runner.RunAsync("qa-1", new QuickPack(), new FakeJourneyService(), default)).Run!.Id;

        ids.Should().OnlyHaveUniqueItems();
        var history = runner.History("dev-1");
        history.Should().HaveCount(20);
        history.Select(r => r.Id).Should().BeEquivalentTo(ids.Skip(2), "the two oldest batches were pushed out");
        history.Select(r => r.At).Should().BeInDescendingOrder("the newest batch is listed first");
        runner.History("qa-1").Select(r => r.Id).Should().Equal(qa);
    }

    [Fact]
    public async Task Forget_removes_one_environments_batches_only()
    {
        var runner = new SkoleNaervaerDryRunner(_directory);
        runner.Forget("dev-1").Should().Be(0, "nothing stored yet");
        await runner.RunAsync("dev-1", new QuickPack(), new FakeJourneyService(), default);
        await runner.RunAsync("dev-1", new QuickPack(), new FakeJourneyService(), default);
        await runner.RunAsync("qa-1", new QuickPack(), new FakeJourneyService(), default);

        runner.Forget("dev-1").Should().Be(2);
        runner.History("dev-1").Should().BeEmpty();
        runner.History("qa-1").Should().ContainSingle();
        runner.Forget("dev-1").Should().Be(0);
    }

    // ── SkoleNaervaerLocalPeriodLock.Refusal ───────────────────────────────────────────────────────────────────────────

    private static LocalPeriodLockRequest LockRequest(string? type = "Local", string url = "http://localhost:5050", string period = "2026-11", string? user = null,
        string environmentId = "local-1") => new(environmentId, type, url, period, user);

    [Theory]
    [InlineData("http://localhost:5050")]
    [InlineData("https://localhost:5051/")]
    [InlineData("http://127.0.0.1:5050/skole")]
    [InlineData("http://[::1]:5050")]
    public void A_local_SkoleService_and_a_valid_period_are_accepted(string url)
    {
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(url: url)).Should().BeNull();
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(type: " local ", url: url, user: "22222222-2222-2222-2222-222222222222")).Should().BeNull();
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("QA")]
    [InlineData("Production")]
    [InlineData("")]
    [InlineData(null)]
    public void Only_a_Local_Target_Environment_may_lock(string? type) =>
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(type: type)).Should().StartWith("Periodelås kjøres bare mot en lokal M2LB");

    [Theory]
    [InlineData("https://skole.dev.example.no")]
    [InlineData("http://192.168.1.10:5050")]
    [InlineData("ftp://localhost/x")]
    [InlineData("localhost:5050")]
    [InlineData("")]
    public void The_SkoleService_address_must_be_on_this_computer(string url) =>
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(url: url)).Should().Be("SkoleService-adressen må være på denne maskinen (localhost eller 127.0.0.1).");

    [Theory]
    [InlineData("http://user:secret@localhost:5050")]
    [InlineData("http://localhost:5050/?token=x")]
    public void The_address_may_not_carry_user_info_or_a_query(string url) =>
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(url: url)).Should().Be("SkoleService-adressen kan ikke inneholde brukernavn eller spørring.");

    [Theory]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("26-11")]
    [InlineData("2026-1")]
    [InlineData("2026/11")]
    [InlineData("2026-11-01")]
    [InlineData("")]
    public void A_bad_period_is_refused(string period) =>
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(period: period)).Should().StartWith("Perioden skrives som åååå-mm");

    [Fact]
    public void A_development_user_must_be_a_GUID() =>
        SkoleNaervaerLocalPeriodLock.Refusal(LockRequest(user: "ola.nordmann")).Should().Be("Utviklingsbrukeren er en id (GUID).");

    // ── SkoleNaervaerLocalPeriodLock.Interpret ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Interpret_200_is_Locked_with_the_effective_lock_time()
    {
        var run = SkoleNaervaerLocalPeriodLock.Interpret("local-1", "2026-11", 200, """{"period":"2026-11","effectiveLockAt":"2026-12-06T10:00:00Z"}""");

        (run.EnvironmentId, run.Period, run.Outcome, run.Status).Should().Be(("local-1", "2026-11", LocalPeriodLockOutcome.Locked, (int?)200));
        run.EffectiveLockAt.Should().Be("2026-12-06T10:00:00Z");
        run.Message.Should().Contain("Perioden 2026-11 er låst (låst 2026-12-06T10:00:00Z)").And.Contain("SkolenaervaerPeriodClosed");
    }

    [Fact]
    public void Interpret_200_without_a_lock_time_is_still_Locked()
    {
        var run = SkoleNaervaerLocalPeriodLock.Interpret("local-1", "2026-11", 200, "");
        run.Outcome.Should().Be(LocalPeriodLockOutcome.Locked);
        run.EffectiveLockAt.Should().BeNull();
        run.Message.Should().StartWith("Perioden 2026-11 er låst.");
    }

    [Theory]
    [InlineData(409, LocalPeriodLockOutcome.AlreadyLocked, "LOCK_ALREADY_RUN")]
    [InlineData(404, LocalPeriodLockOutcome.NotFound, "Ingen åpen periode 2026-11")]
    [InlineData(500, LocalPeriodLockOutcome.Failed, "SkoleService svarte HTTP 500.")]
    [InlineData(401, LocalPeriodLockOutcome.Failed, "SkoleService svarte HTTP 401.")]
    public void Interpret_maps_the_status(int status, LocalPeriodLockOutcome outcome, string message)
    {
        var run = SkoleNaervaerLocalPeriodLock.Interpret("local-1", "2026-11", status, """{"code":"LOCK_ALREADY_RUN"}""");
        run.Outcome.Should().Be(outcome);
        run.Status.Should().Be(status);
        run.Message.Should().Contain(message);
        run.EffectiveLockAt.Should().BeNull();
    }

    [Theory]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("\"locked\"")]
    [InlineData("42")]
    public void Interpret_tolerates_a_body_that_is_not_a_JSON_object(string body)
    {
        var run = SkoleNaervaerLocalPeriodLock.Interpret("local-1", "2026-11", 200, body);
        run.Outcome.Should().Be(LocalPeriodLockOutcome.Locked);
        run.EffectiveLockAt.Should().BeNull();
    }

    // ── SkoleNaervaerLocalPeriodLock.LockAsync / History / Forget ──────────────────────────────────────────────────────

    [Fact]
    public async Task LockAsync_posts_lock_now_with_the_default_development_user_and_records_the_attempt()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, """{"effectiveLockAt":"2026-12-06T10:00:00Z"}""");
        var locker = new SkoleNaervaerLocalPeriodLock(new HttpClient(handler), _directory);

        var run = await locker.LockAsync(LockRequest(), default);

        var request = handler.Requests.Should().ContainSingle().Which;
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri.Should().Be(new Uri("http://localhost:5050/api/skole/v1/local/periods/2026-11/lock-now"));
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be(SkoleNaervaerLocalPeriodLock.DefaultDevelopmentUser);
        run.Outcome.Should().Be(LocalPeriodLockOutcome.Locked);
        run.EffectiveLockAt.Should().Be("2026-12-06T10:00:00Z");
        locker.History("local-1").Should().ContainSingle().Which.Should().BeEquivalentTo(run);
        new SkoleNaervaerLocalPeriodLock(new HttpClient(handler), _directory).History("local-1").Should().ContainSingle("attempts are stored on disk");
    }

    [Fact]
    public async Task LockAsync_keeps_a_base_path_and_uses_the_chosen_development_user()
    {
        var handler = new FakeHandler(HttpStatusCode.Conflict, """{"code":"LOCK_ALREADY_RUN"}""");
        var locker = new SkoleNaervaerLocalPeriodLock(new HttpClient(handler), _directory);

        var run = await locker.LockAsync(LockRequest(url: " http://127.0.0.1:5050/skole/ ", period: " 2026-10 ", user: " 22222222-2222-2222-2222-222222222222 "), default);

        handler.Requests.Single().RequestUri.Should().Be(new Uri("http://127.0.0.1:5050/skole/api/skole/v1/local/periods/2026-10/lock-now"));
        handler.Requests.Single().Headers.Authorization!.Parameter.Should().Be("22222222-2222-2222-2222-222222222222");
        run.Outcome.Should().Be(LocalPeriodLockOutcome.AlreadyLocked, "a second lock is expected when the test runs again");
        run.Period.Should().Be("2026-10");
    }

    [Fact]
    public async Task A_refused_lock_is_recorded_and_never_sent()
    {
        var handler = new FakeHandler(HttpStatusCode.OK, "{}");
        var locker = new SkoleNaervaerLocalPeriodLock(new HttpClient(handler), _directory);

        var run = await locker.LockAsync(LockRequest(type: "QA", url: "https://skole.qa.example.no"), default);

        run.Outcome.Should().Be(LocalPeriodLockOutcome.Refused);
        run.Status.Should().BeNull();
        run.Message.Should().StartWith("Periodelås kjøres bare mot en lokal M2LB");
        handler.Requests.Should().BeEmpty();
        locker.History("local-1").Should().ContainSingle().Which.Outcome.Should().Be(LocalPeriodLockOutcome.Refused);
    }

    [Fact]
    public async Task An_unreachable_SkoleService_is_Failed_not_thrown()
    {
        var locker = new SkoleNaervaerLocalPeriodLock(new HttpClient(new FakeHandler(new HttpRequestException("refused"))), _directory);

        var run = await locker.LockAsync(LockRequest(), default);

        run.Outcome.Should().Be(LocalPeriodLockOutcome.Failed);
        run.Status.Should().BeNull();
        run.Message.Should().Contain("Fikk ikke kontakt med SkoleService");
        locker.History("local-1").Should().ContainSingle();
    }

    [Fact]
    public async Task Forget_removes_one_environments_attempts_and_History_lists_the_newest_first()
    {
        var locker = new SkoleNaervaerLocalPeriodLock(new HttpClient(new FakeHandler(HttpStatusCode.NotFound, "")), _directory);
        var first = await locker.LockAsync(LockRequest(period: "2026-09"), default);
        var second = await locker.LockAsync(LockRequest(period: "2026-10"), default);
        await locker.LockAsync(LockRequest(environmentId: "local-2"), default);

        locker.History("local-1").Select(r => r.Id).Should().Equal(second.Id, first.Id);
        locker.History("local-1").Should().OnlyContain(r => r.Outcome == LocalPeriodLockOutcome.NotFound);
        locker.Forget("local-1").Should().Be(2);
        locker.History("local-1").Should().BeEmpty();
        locker.History("local-2").Should().ContainSingle();
        locker.Forget("local-1").Should().Be(0);
    }

    [Fact]
    public async Task Only_the_newest_50_attempts_are_kept()
    {
        var locker = new SkoleNaervaerLocalPeriodLock(new HttpClient(new FakeHandler(HttpStatusCode.OK, "{}")), _directory);
        for (var i = 0; i < 52; i++) await locker.LockAsync(LockRequest(type: "QA"), default);
        locker.History("local-1").Should().HaveCount(50);
    }

    // ── SkoleNaervaerDefaultSetup.Values ───────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Development", "https://meldingsutvekslerdev.bufetat.no/api/altinn/webhook")]
    [InlineData(" development ", "https://meldingsutvekslerdev.bufetat.no/api/altinn/webhook")]
    [InlineData("QA", "https://meldingsutvekslerqa.bufetat.no/api/altinn/webhook")]
    [InlineData("Test", "https://meldingsutvekslerqa.bufetat.no/api/altinn/webhook")]
    public void Values_for_DEV_QA_and_Test_are_the_Altinn_TT02_values_only(string type, string webhook)
    {
        // 2026-12-11 (one owner per value): the report-intake webhook lives on its Integration Catalog record, never in the default setup.
        SkoleNaervaerDefaultSetup.Values(type).Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["altinn-environment"] = "Test",
            ["altinn-app-route"] = SkoleNaervaerAltinnReference.AppScope,
            ["altinn-base-url"] = "https://buf.apps.tt02.altinn.no",
        });
        SkoleNaervaerDefaultSetup.Values(type).Values.Should().NotContain(webhook);
    }

    [Theory]
    [InlineData("Local")]
    [InlineData("RC")]
    [InlineData(null)]
    public void Values_without_a_known_webhook_have_only_the_Altinn_TT02_values(string? type)
    {
        var values = SkoleNaervaerDefaultSetup.Values(type);
        values.Keys.Should().BeEquivalentTo(["altinn-environment", "altinn-app-route", "altinn-base-url"]);
        values["altinn-base-url"].Should().Be(SkoleNaervaerDefaultSetup.AppHost);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("prod")]
    public async Task Production_never_receives_the_default_setup(string type)
    {
        var result = await new SkoleNaervaerDefaultSetup(_directory).EnsureAsync("prod-1", type, new QuickPack(), null!, default);
        result.Should().BeEquivalentTo(new SkoleNaervaerDefaultSetupResult("prod-1", [], [], "Production never receives the Skolenærvær default setup; configure it deliberately."));
    }

    // ── Fakes ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Two runner journeys (one NotAssessed scenario, one the fake service refuses) and a delegated journey that a dry run skips.</summary>
    private sealed class QuickPack : IIntegrationJourneyPack
    {
        public string PackId => "quick";
        public string PackVersion => "1";
        public string DisplayName => "Quick";
        public string Description => "Test pack.";
        public IReadOnlyList<string> Limitations => [];
        public IReadOnlyList<ArchitectureResponsibilityRule> Rules => [];

        public IReadOnlyList<IntegrationJourneyDefinition> Journeys { get; } =
        [
            new()
            {
                PackId = "quick", JourneyId = "runner", DisplayName = "Runner", ExecutionMode = JourneyExecutionMode.JourneyRunner,
                Scenarios =
                [
                    new("s1", "Scenario 1", "", JourneyScenarioSupport.Supported, Inputs:
                    [
                        new("periode", "Periode", JourneyScenarioInputKind.Choice, true, Default: "2026-11"),
                        new("person", "Person", JourneyScenarioInputKind.SyntheticPersonIdentifier, false),
                        new("blank", "Blank", JourneyScenarioInputKind.Reference, false, Default: "  "),
                    ]),
                    new("s2", "Scenario 2", "", JourneyScenarioSupport.NotAssessed, "Not assessed."),
                    new("s3", "Scenario 3", "", JourneyScenarioSupport.Supported),
                ],
            },
            new()
            {
                PackId = "quick", JourneyId = "delegated", DisplayName = "Delegated", ExecutionMode = JourneyExecutionMode.DelegatedToActiveEvent,
                Scenarios = [new("d1", "Delegated 1", "", JourneyScenarioSupport.Supported)],
            },
            new()
            {
                PackId = "quick", JourneyId = "second", DisplayName = "Second", ExecutionMode = JourneyExecutionMode.JourneyRunner,
                Scenarios = [new("s4", "Scenario 4", "", JourneyScenarioSupport.Supported), new("s5", "Scenario 5", "", JourneyScenarioSupport.Unsupported)],
            },
        ];

        public bool Matches(JourneyIntegrationRequirement requirement, IntegrationDefinition integration) => false;

        public Task<IReadOnlyList<JourneyPrerequisite>> PrerequisitesAsync(IntegrationJourneyDefinition journey, JourneyPackContext context, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<JourneyPrerequisite>>([]);
    }

    /// <summary>Validates s1 and s4 (trust check failed, payload generated) and refuses s3 like the real service refuses an unknown scenario.</summary>
    private sealed class FakeJourneyService : IIntegrationJourneyService
    {
        public List<IntegrationJourneyRunRequest> Requests { get; } = [];

        public Task<JourneyRunValidation> ValidateAsync(IntegrationJourneyRunRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            if (request.ScenarioId == "s3") throw new IntegrationJourneyRequestException("Ukjent scenario s3.");
            return Task.FromResult(new JourneyRunValidation
            {
                PackId = request.PackId, JourneyId = request.JourneyId, ScenarioId = request.ScenarioId, EnvironmentId = request.EnvironmentId, Valid = false,
                Checks = [new(SkoleNaervaerDryRunner.RealSendOnlyCheck, "Godkjent målmiljø", false, "Ikke konfigurert."), new("inputs", "Inndata", true, "")],
                PayloadFlow = new PayloadFlowView(),
            });
        }

        public Task<IReadOnlyList<IntegrationJourneyPackView>> PacksAsync(string environmentId, CancellationToken ct) => throw new NotSupportedException();
        public Task<ArchitectureRuleReport> RulesAsync(string environmentId, string packId, Guid? snapshotId, CancellationToken ct) => throw new NotSupportedException();
        public IReadOnlyList<IntegrationJourneyCatalogEntry> Catalog() => throw new NotSupportedException();
        public Task<IntegrationJourneyRun> StartAsync(IntegrationJourneyRunRequest request, string? initiator, CancellationToken ct) => throw new NotSupportedException("A dry run never starts a run.");
        public Task<IntegrationJourneyRun?> GetAsync(Guid runId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<IntegrationJourneyRunSummary>> HistoryAsync(IntegrationJourneyHistoryQuery query, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;
        private readonly Exception? _failure;

        public FakeHandler(HttpStatusCode status, string body) { _status = status; _body = body; }
        public FakeHandler(Exception failure) { _failure = failure; _body = ""; }

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (_failure is not null) throw _failure;
            return Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(_body, Encoding.UTF8, "application/json") });
        }
    }
}
