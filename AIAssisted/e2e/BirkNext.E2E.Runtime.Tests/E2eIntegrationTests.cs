using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Runtime.Tests;

/// <summary>A clock the tests move: every wait advances it instead of sleeping.</summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; private set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>
/// A stand-in for ID-porten TEST and Altinn TT02 behind the library's own guard. It answers the headless sign-in (discovery, a 302 with a code,
/// the token with an id_token for the configured reporter, the Altinn exchange) and the app API (party, instance, form data, validate, one
/// process/next, instance reads). It records every request. Never a real environment.
/// </summary>
internal sealed class StandInAltinn : HttpMessageHandler
{
    public const string ClientId = "standin-client";
    public const string Redirect = "https://birknext.example.no/api/altinn-testing/sign-in/callback";
    public const string Reporter = "05859497324";     // a synthetic Test-Norge TestID person (month + 80)
    public const string Child = "04061076692";        // a synthetic test child (the pack's built-in default)
    private static readonly Guid Instance = Guid.Parse("6a1b2c3d-0000-4000-8000-000000000001");
    private string? _nonce;

    public List<(HttpMethod Method, Uri Uri, string? Body)> Calls { get; } = [];
    /// <summary>How many instance reads answer «not ended» before the process shows its end; null = never ends.</summary>
    public int? ReadsBeforeEnded { get; set; } = 1;
    public HttpStatusCode CreateStatus { get; set; } = HttpStatusCode.Created;
    public int ValidationErrors { get; set; }
    /// <summary>How many instance reads come before «buf» has confirmed the download (MU picked it up); null = never confirmed.</summary>
    public int? ReadsBeforeConfirmed { get; set; }
    /// <summary>Who else has confirmed the download (shown as the last state when «buf» has not).</summary>
    public string? OtherConfirmer { get; set; }
    /// <summary>The form data type the app's metadata names, and its JSON schema (missing things 3.12: read before Start).</summary>
    public string DataType { get; set; } = "skjema";
    public string FormSchema { get; set; } = XsdFixtures.SchemaJson(new E2eFormModel(
    [
        new("Klient", "object", null, true), new("Klient.Identifikator", "object", null, true), new("Klient.Identifikator.Fodselsnummer", "string", null, true),
        new("Periode", "object", null, true), new("Periode.StartDato", "string", "date-time", true), new("Periode.SluttDato", "string", "date", true),
        new("AntallTimerEtterPlanen", "number", null, true),
    ], "Skolenaervaer", "https://bufdir.no/test", true));
    public HttpStatusCode SchemaStatus { get; set; } = HttpStatusCode.OK;
    private int _reads;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Calls.Add((request.Method, request.RequestUri!, body));
        var uri = request.RequestUri!;
        var path = uri.AbsolutePath;
        switch (uri.Host)
        {
            case "test.idporten.no" when path == "/.well-known/openid-configuration":
                return Json("""{"issuer":"https://test.idporten.no","authorization_endpoint":"https://login.test.idporten.no/authorize","token_endpoint":"https://test.idporten.no/token","token_endpoint_auth_methods_supported":["client_secret_basic"]}""");
            case "login.test.idporten.no" when path == "/authorize":
                var query = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                _nonce = query["nonce"];
                var found = new HttpResponseMessage(HttpStatusCode.Found);
                found.Headers.Location = new Uri($"{Redirect}?code=standin-code&state={Uri.EscapeDataString(query["state"])}&iss={Uri.EscapeDataString("https://test.idporten.no")}");
                return found;
            case "test.idporten.no" when path == "/token":
                var claims = JsonSerializer.Serialize(new { iss = "https://test.idporten.no", aud = ClientId, nonce = _nonce, amr = new[] { "TestID" }, pid = Reporter });
                var idToken = $"eyJhbGciOiJub25lIn0.{Convert.ToBase64String(Encoding.UTF8.GetBytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_')}.sig";
                return Json(JsonSerializer.Serialize(new { access_token = "idporten-access", token_type = "Bearer", expires_in = 120, id_token = idToken }));
            case "platform.tt02.altinn.no" when path == "/authentication/api/v1/exchange/id-porten":
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("\"altinn-token\"") };
            case "buf.apps.tt02.altinn.no":
                return App(request.Method, path);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private HttpResponseMessage App(HttpMethod method, string path)
    {
        var instance = $"/buf/skolenaervaer/instances/50001234/{Instance:D}";
        if (method == HttpMethod.Get && path == "/buf/skolenaervaer/api/v1/applicationmetadata")
            return Json($$$"""{"id":"buf/skolenaervaer","dataTypes":[{"id":"ref-data-as-pdf"},{"id":"{{{DataType}}}","appLogic":{"classRef":"Altinn.App.Models.Skolenaervaer"}}]}""");
        if (method == HttpMethod.Get && path == $"/buf/skolenaervaer/api/jsonschema/{DataType}")
            return SchemaStatus == HttpStatusCode.OK ? Json(FormSchema) : new HttpResponseMessage(SchemaStatus);
        if (path.EndsWith("/api/authorization/parties/current", StringComparison.Ordinal)) return Json("""{"partyId":50001234}""");
        if (method == HttpMethod.Post && path == "/buf/skolenaervaer/instances")
            return CreateStatus == HttpStatusCode.Created ? Json(InstanceJson(ended: false), HttpStatusCode.Created) : new HttpResponseMessage(CreateStatus);
        if (method == HttpMethod.Post && path == instance + "/data") return Json("""{"id":"7a1b2c3d-0000-4000-8000-000000000002"}""", HttpStatusCode.Created);
        if (method == HttpMethod.Get && path == instance + "/validate")
            return Json(ValidationErrors == 0 ? "[]" : JsonSerializer.Serialize(Enumerable.Range(0, ValidationErrors).Select(_ => new { severity = 1, code = "required" })));
        if (method == HttpMethod.Put && path == instance + "/process/next") return Json("""{"ended":null}""");
        if (method == HttpMethod.Get && path == instance)
        {
            _reads++;
            var json = InstanceJson(ended: ReadsBeforeEnded is { } n && _reads > n);
            var confirmations = new List<string>();
            if (OtherConfirmer is { } other) confirmations.Add($$"""{"stakeholderId":"{{other}}","confirmedOn":"2026-12-14T03:02:00Z"}""");
            if (ReadsBeforeConfirmed is { } c && _reads > c) confirmations.Add("""{"stakeholderId":"buf","confirmedOn":"2026-12-14T03:09:00Z"}""");
            if (confirmations.Count > 0) json = json[..^1] + ",\"completeConfirmations\":[" + string.Join(",", confirmations) + "]}";
            return Json(json);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static string InstanceJson(bool ended) => ended
        ? $$$"""{"id":"50001234/{{{Instance:D}}}","process":{"ended":"2026-12-14T03:01:00Z","endEvent":"EndEvent_1"},"data":[]}"""
        : $$$"""{"id":"50001234/{{{Instance:D}}}","process":{"currentTask":{"elementId":"Task_1"}},"data":[]}""";

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal static class IntegrationSetup
{
    public static E2eFlow Flow(Func<IReadOnlyList<E2eStage>, IReadOnlyList<E2eStage>>? change = null)
    {
        var stages = new List<E2eStage>
        {
            new(1, "Send inn", E2eStageKind.Start, "Altinn TT02", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnSubmit, "Sendt inn", ChangesData: true),
            new(2, "Instansen er avsluttet", E2eStageKind.WaitUntil, "Altinn TT02", E2eIdentity.IdPortenTestReporter, E2eStageObserver.AltinnInstanceEnded, "Avsluttet",
                Wait: E2eWaitLimit.Default("standard")),
            new(3, "MU har mottatt", E2eStageKind.WaitUntil, "MU", E2eIdentity.None, E2eStageObserver.NotObservable, "Mottatt", Wait: E2eWaitLimit.Default("standard"),
                NotObservableReason: "MU har ikke noe lese-API."),
        };
        return new E2eFlow("hl-e2e:integrasjon", "Integrasjon", "Test", "PRIV", E2eClassification.ChangesData,
            [new("integration.child", "Barn", "{oppsett:integrasjonsbarn}"), new("integration.reporter", "Innsender", "{oppsett:innsender}")], [],
            Integration: new E2eIntegration(E2eCategories.Integration,
                new E2eAltinnStart("buf/skolenaervaer", "skjema", "application/xml", "Skolenaervaer", "https://bufdir.no/test",
                    [new("Klient.Identifikator.Fodselsnummer", E2eFormValue.ChildIdentifier), new("Periode.StartDato", E2eFormValue.PeriodFrom, DateFormat: "date-time"),
                     new("Periode.SluttDato", E2eFormValue.PeriodTo, DateFormat: "date"), new("AntallTimerEtterPlanen", E2eFormValue.Literal, "20")],
                    "integration.child", "integration.reporter"),
                change is null ? stages : change(stages), "Følges på instans-id."));
    }

    public static Dictionary<string, string?> Environment() => new()
    {
        ["E2E_ENVIRONMENT"] = "qa",
        [E2eIdPortenTestSettings.ClientIdVariable] = StandInAltinn.ClientId,
        [E2eIdPortenTestSettings.ClientSecretVariable] = "standin-secret-value",
        [E2eIdPortenTestSettings.RedirectUriVariable] = StandInAltinn.Redirect,
        [E2eIdPortenTestSettings.ScopesVariable] = "openid altinn:instances.read altinn:instances.write",
        [E2eIdPortenTestSettings.ReporterVariable] = StandInAltinn.Reporter,
        [E2eIdPortenTestSettings.ChildVariable] = StandInAltinn.Child,
    };

    public static string TestDataFile(E2eInputValue? child = null, E2eAltinnTarget? altinn = null)
    {
        var data = new E2eTestDataFile
        {
            Environments = new(StringComparer.Ordinal) { ["qa"] = new("QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no", Flows.Account) },
            Inputs = new(StringComparer.Ordinal)
            {
                ["integration.child"] = child ?? new("syntetisk-barn-1", "Test Data › Altinn syntetiske barn", true, E2eIdPortenTestSettings.ChildVariable),
                ["integration.reporter"] = new("innsender-a", "Test Data › Altinn syntetiske innsendere", true, E2eIdPortenTestSettings.ReporterVariable),
            },
            Altinn = altinn ?? new E2eAltinnTarget("TT02", ["buf/skolenaervaer"]),
        };
        var file = Path.Combine(Path.GetTempPath(), $"birknext-e2e-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(data, E2eTestDataFile.Json));
        return file;
    }

    public static async Task<(E2eFlowResult Result, List<string> Output, StandInAltinn Altinn, ManualClock Clock)> RunAsync(
        E2eFlow? flow = null, Dictionary<string, string?>? environment = null, StandInAltinn? altinn = null, E2eInputValue? child = null, E2eAltinnTarget? target = null)
    {
        var stand = altinn ?? new StandInAltinn();
        var env = environment ?? Environment();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero));
        var output = new List<string>();
        var file = TestDataFile(child, target);
        try
        {
            var result = await E2eIntegrationSession.RunAsync(flow ?? Flow(), name => env.GetValueOrDefault(name), new AdvancingClock(clock), stand, CancellationToken.None, output.Add, file);
            return (result, output, stand, clock);
        }
        finally { File.Delete(file); }
    }
}

/// <summary>The session waits with Task.Delay on its clock; this clock fires every timer at once and moves the time on, so waits take no real time.</summary>
internal sealed class AdvancingClock(ManualClock inner) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => inner.Now;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime > TimeSpan.Zero && dueTime != Timeout.InfiniteTimeSpan) inner.Advance(dueTime);
        var timer = new Fired();
        if (dueTime != Timeout.InfiniteTimeSpan) ThreadPool.QueueUserWorkItem(_ => callback(state));
        return timer;
    }

    private sealed class Fired : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

public sealed class E2eIntegrationRunTests
{
    private static List<(int Number, E2eOutcome Outcome, string Detail)> Lines(IEnumerable<string> output) =>
        [.. output.Select(E2eMarkers.ParseStepLine).OfType<(string FlowId, int Number, E2eOutcome Outcome, string Detail)>().Select(l => (l.Number, l.Outcome, l.Detail))];

    [Fact]
    public async Task The_chain_starts_in_Altinn_TT02_waits_for_the_end_and_shows_unobservable_stages_as_Ikke_observerbar()
    {
        var (result, output, altinn, _) = await IntegrationSetup.RunAsync();

        result.Outcome.Should().Be(E2eOutcome.Passed, result.Message);
        result.Message.Should().Contain("Alle 2 observerbare stadier bestått").And.Contain("1 stadier er ikke observerbare");
        Lines(output).Select(l => (l.Number, l.Outcome)).Should().Equal((1, E2eOutcome.Passed), (2, E2eOutcome.Passed), (3, E2eOutcome.NotObservable));
        var stage1 = E2eMarkers.ParseStageDetail(Lines(output)[0].Detail.Replace('∕', '/'));
        stage1.Reference.Should().Be("inst-6a1b2c3d");
        stage1.Elapsed.Should().EndWith(" s");
        Lines(output)[2].Detail.Should().StartWith("Ikke observerbar (Ikke vurdert): MU har ikke noe lese-API.");

        altinn.Calls.Count(c => c.Method == HttpMethod.Post && c.Uri.AbsolutePath == "/buf/skolenaervaer/instances").Should().Be(1, "Start is never resent");
        altinn.Calls.Count(c => c.Uri.AbsolutePath.EndsWith("/process/next", StringComparison.Ordinal)).Should().Be(1);
        altinn.Calls.Count(c => c.Method == HttpMethod.Get && c.Uri.AbsolutePath.EndsWith("6a1b2c3d-0000-4000-8000-000000000001", StringComparison.Ordinal)).Should().Be(2, "it polled until the end");
        altinn.Calls.Select(c => c.Uri.Host).Distinct().Should().BeSubsetOf(["test.idporten.no", "login.test.idporten.no", "platform.tt02.altinn.no", "buf.apps.tt02.altinn.no"]);
    }

    [Fact]
    public async Task The_form_carries_the_child_and_the_period_in_its_namespace_and_never_reaches_the_output()
    {
        var (_, output, altinn, _) = await IntegrationSetup.RunAsync();
        var form = altinn.Calls.Single(c => c.Uri.AbsolutePath.EndsWith("/data", StringComparison.Ordinal)).Body!;
        form.Should().Contain("<Skolenaervaer xmlns=\"https://bufdir.no/test\"><Klient><Identifikator><Fodselsnummer>04061076692</Fodselsnummer></Identifikator></Klient>")
            .And.Contain("<Periode><StartDato>2026-12-01T00:00:00</StartDato><SluttDato>2026-12-14</SluttDato></Periode><AntallTimerEtterPlanen>20</AntallTimerEtterPlanen>");
        var all = string.Join("\n", output);
        foreach (var secret in new[] { StandInAltinn.Child, StandInAltinn.Reporter, "standin-secret-value", "altinn-token", "idporten-access", "standin-code" })
            all.Should().NotContain(secret, "identifiers, secrets, codes and tokens are never written");
    }

    [Theory]
    [InlineData(XsdFixtures.V200, "<SkolenaervaerRegistrering><AntallTimerEtterPlanen>20</AntallTimerEtterPlanen></SkolenaervaerRegistrering>", "2026-12-01T00:00:00")]
    [InlineData(XsdFixtures.V201, "</Periode><AntallTimerEtterPlanen>20</AntallTimerEtterPlanen>", "2026-12-01")]
    public async Task The_form_follows_the_apps_data_model_whichever_version_it_is(string xsd, string hours, string startDate)
    {
        // Missing things 3.12: the app's model is read before Start and the form is written after it; the flow names no version.
        var model = XsdFixtures.Model(xsd);
        var stand = new StandInAltinn { DataType = "skjema_ny_versjon", FormSchema = XsdFixtures.SchemaJson(model) };

        var (result, output, altinn, _) = await IntegrationSetup.RunAsync(altinn: stand);

        result.Outcome.Should().Be(E2eOutcome.Passed, result.Message);
        var form = altinn.Calls.Single(c => c.Uri.AbsolutePath.EndsWith("/data", StringComparison.Ordinal));
        form.Uri.Query.Should().Contain("dataType=skjema_ny_versjon", "the data type is the app's, not the flow's");
        form.Body.Should().Contain($"<Skolenaervaer xmlns=\"{model.Namespace}\">").And.Contain(hours).And.Contain($"<StartDato>{startDate}</StartDato>");
        XsdFixtures.AssertFitsXsd(form.Body!, xsd);
        Lines(output)[0].Detail.Replace('∕', '/').Should().Contain($"Appens skjemaversjon er {model.Namespace}");
        altinn.Calls.Take(2).Select(c => (c.Method, c.Uri.AbsolutePath)).Should().Equal(
            (HttpMethod.Get, "/buf/skolenaervaer/api/v1/applicationmetadata"), (HttpMethod.Get, "/buf/skolenaervaer/api/jsonschema/skjema_ny_versjon"));
    }

    [Fact]
    public async Task A_field_the_apps_data_model_does_not_have_is_Blokkert_naming_the_field_and_the_version_and_nothing_is_sent()
    {
        var model = XsdFixtures.Model(XsdFixtures.V201);
        var stand = new StandInAltinn { FormSchema = XsdFixtures.SchemaJson(model, "AntallTimerEtterPlanen") };

        var (result, output, altinn, _) = await IntegrationSetup.RunAsync(altinn: stand);

        result.Outcome.Should().Be(E2eOutcome.Blocked, "a schema mismatch is never Feilet");
        result.Cause.Should().Be(E2eBlockCause.Environment);
        result.Message.Should().Contain("Feltet «AntallTimerEtterPlanen» finnes ikke i datamodellen")
            .And.Contain($"skjemaversjon {model.Namespace}").And.Contain("Ingenting ble sendt");
        Lines(output).Select(l => l.Outcome).Should().Equal(E2eOutcome.Blocked, E2eOutcome.NotReached, E2eOutcome.NotReached);
        altinn.Calls.Select(c => c.Uri.AbsolutePath).Should().Equal(["/buf/skolenaervaer/api/v1/applicationmetadata", "/buf/skolenaervaer/api/jsonschema/skjema"],
            "only the two reads: no sign-in, no instance, no form");
        altinn.Calls.Should().OnlyContain(c => c.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task A_value_that_does_not_fit_the_models_type_is_Blokkert_and_an_unreadable_model_blocks_before_anything_is_sent()
    {
        var model = XsdFixtures.Model(XsdFixtures.V201);
        var flow = IntegrationSetup.Flow();
        var start = flow.Integration!.Altinn;
        flow = flow with { Integration = flow.Integration with { Altinn = start with { Fields = [.. start.Fields.Select(f => f.Path == "AntallTimerEtterPlanen" ? f with { Literal = "20.5" } : f)] } } };
        var (typed, _, a1, _) = await IntegrationSetup.RunAsync(flow, altinn: new StandInAltinn { FormSchema = XsdFixtures.SchemaJson(model) });
        typed.Outcome.Should().Be(E2eOutcome.Blocked);
        typed.Message.Should().Contain("Feltet «AntallTimerEtterPlanen» er et heltall i datamodellen (AntallTimerEtterPlanen); verdien «20.5» passer ikke.");
        a1.Calls.Should().HaveCount(2);

        var (unread, _, a2, _) = await IntegrationSetup.RunAsync(altinn: new StandInAltinn { SchemaStatus = HttpStatusCode.ServiceUnavailable });
        unread.Outcome.Should().Be(E2eOutcome.Blocked);
        unread.Cause.Should().Be(E2eBlockCause.QaUnreachable);
        unread.Message.Should().Contain("Datamodellen til buf/skolenaervaer ble ikke lest").And.Contain("Ingenting ble sendt");
        a2.Calls.Should().OnlyContain(c => c.Method == HttpMethod.Get).And.HaveCount(2);
    }

    [Fact]
    public async Task A_wait_that_runs_out_of_time_is_BLOKKERT_timeout_with_the_last_state_and_later_stages_are_not_reached()
    {
        var (result, output, altinn, _) = await IntegrationSetup.RunAsync(altinn: new StandInAltinn { ReadsBeforeEnded = null });

        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.Timeout);
        result.SkipReason.Should().StartWith("BLOKKERT[timeout: Instansen er avsluttet, 10 min] Siste tilstand: prosessen står på Task_1.");
        E2eMarkers.ParseBlocked(result.SkipReason)!.Value.Cause.Should().Be(E2eBlockCause.Timeout);
        Lines(output).Select(l => (l.Number, l.Outcome)).Should().Equal((1, E2eOutcome.Passed), (2, E2eOutcome.Blocked), (3, E2eOutcome.NotReached));
        Lines(output)[2].Detail.Should().Be("Ikke nådd: stadium 2 stoppet kjeden.");
        altinn.Calls.Count(c => c.Method == HttpMethod.Post && c.Uri.AbsolutePath == "/buf/skolenaervaer/instances").Should().Be(1, "a wait never resends");
        altinn.Calls.Count(c => c.Method == HttpMethod.Get && c.Uri.AbsolutePath.EndsWith("000000000001", StringComparison.Ordinal)).Should().Be(41, "once at once, then every 15 s up to and including the 10 min limit");
    }

    [Fact]
    public async Task An_ordinary_QA_child_is_refused_before_anything_is_sent()
    {
        var (result, output, altinn, _) = await IntegrationSetup.RunAsync(child: new E2eInputValue("B022-0059", "Test Data qa-testbarn › anand-ordinaert › birkId"));
        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.TestData);
        result.SkipReason.Should().StartWith("BLOKKERT[test-data] «B022-0059» er et vanlig QA-barn.");
        altinn.Calls.Should().BeEmpty();
        Lines(output).Select(l => l.Outcome).Should().Equal(E2eOutcome.NotReached, E2eOutcome.NotReached, E2eOutcome.NotObservable);
    }

    [Fact]
    public async Task A_child_not_marked_for_integration_flows_or_without_a_synthetic_identifier_is_refused()
    {
        (await IntegrationSetup.RunAsync(child: new E2eInputValue("syntetisk-barn-1", "Test Data", false, E2eIdPortenTestSettings.ChildVariable))).Result.Message
            .Should().Contain("ikke merket for integrasjonsflyter");
        var env = IntegrationSetup.Environment();
        env[E2eIdPortenTestSettings.ChildVariable] = "12345678901";
        var (result, _, altinn, _) = await IntegrationSetup.RunAsync(environment: env);
        result.Cause.Should().Be(E2eBlockCause.TestData);
        result.Message.Should().Be("E2E_INTEGRATION_CHILD_PID er ikke en syntetisk testperson (11 siffer med gyldige kontrollsiffer).");
        altinn.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task The_child_may_not_be_the_reporter_itself()
    {
        var env = IntegrationSetup.Environment();
        env[E2eIdPortenTestSettings.ChildVariable] = StandInAltinn.Reporter;
        var (result, _, altinn, _) = await IntegrationSetup.RunAsync(environment: env);
        result.Cause.Should().Be(E2eBlockCause.TestData);
        result.Message.Should().Contain("innsenderens egen syntetiske person");
        altinn.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(E2eIdPortenTestSettings.ClientSecretVariable, null)]
    [InlineData(E2eIdPortenTestSettings.ClientSecretVariable, "$(IDPORTEN_TEST_CLIENT_SECRET)")]
    [InlineData(E2eIdPortenTestSettings.ReporterVariable, null)]
    public async Task A_missing_IdPorten_variable_blocks_the_sign_in_and_names_only_the_variable(string variable, string? value)
    {
        var env = IntegrationSetup.Environment();
        env[variable] = value;
        var (result, _, altinn, _) = await IntegrationSetup.RunAsync(environment: env);
        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.SignIn);
        result.Message.Should().Contain($"{variable} er ikke satt").And.NotContain(StandInAltinn.ClientId).And.NotContain(StandInAltinn.Reporter);
        altinn.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_reporter_who_may_not_create_an_instance_is_Blokkert_role_and_the_rest_is_not_reached()
    {
        var (result, output, _, _) = await IntegrationSetup.RunAsync(altinn: new StandInAltinn { CreateStatus = HttpStatusCode.Forbidden });
        result.Outcome.Should().Be(E2eOutcome.Blocked);
        result.Cause.Should().Be(E2eBlockCause.Role);
        result.SkipReason.Should().StartWith("BLOKKERT[role] Stadium 1 «Send inn»:");
        Lines(output).Select(l => l.Outcome).Should().Equal(E2eOutcome.Blocked, E2eOutcome.NotReached, E2eOutcome.NotReached);
    }

    [Fact]
    public async Task Validation_errors_fail_the_Start_stage_and_the_process_is_never_advanced()
    {
        var (result, _, altinn, _) = await IntegrationSetup.RunAsync(altinn: new StandInAltinn { ValidationErrors = 2 });
        result.Outcome.Should().Be(E2eOutcome.Failed);
        result.FailureMessage.Should().Contain("Altinn-appen fant 2 valideringsfeil (required)");
        altinn.Calls.Should().NotContain(c => c.Uri.AbsolutePath.EndsWith("/process/next", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_app_that_is_not_approved_or_an_environment_that_is_not_TT02_is_refused_before_any_call()
    {
        var (other, _, a1, _) = await IntegrationSetup.RunAsync(target: new E2eAltinnTarget("TT02", ["annen/app"]));
        other.Cause.Should().Be(E2eBlockCause.Environment);
        other.Message.Should().Contain("Appen buf/skolenaervaer er ikke godkjent");
        a1.Calls.Should().BeEmpty();
        var (production, _, a2, _) = await IntegrationSetup.RunAsync(target: new E2eAltinnTarget("Production", ["buf/skolenaervaer"]));
        production.Message.Should().Contain("bare inn i Altinn TT02");
        a2.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task An_M2LB_stage_reads_as_the_test_account_until_its_checks_hold()
    {
        var reads = 0;
        var qa = new StandInQa((_, _) => StandInQa.Json(++reads < 3 ? """{"data":{"rapporter":[]}}""" : """{"data":{"rapporter":[{"status":"Mottatt"}]}}"""));
        var flow = IntegrationSetup.Flow(stages => [.. stages, new E2eStage(4, "M2LB viser rapporten", E2eStageKind.WaitUntil, "M2LB", E2eIdentity.TestAccount, E2eStageObserver.M2lbApi,
            "Status Mottatt", Wait: new E2eWaitLimit(120, false, "Målt i Messaging Review", 10),
            Read: new E2eStep(1, "Les rapporten", "/api/skole", E2eStepKind.GraphQl, "POST", "/api/skole/graphql", "Rapporter", "query Rapporter { rapporter { status } }", null, [],
                [new(E2eCheckKind.Status), new(E2eCheckKind.NoGraphQlErrors), new(E2eCheckKind.EqualsValue, "data.rapporter[0].status", "Mottatt")], "Manual"))]);
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 14, 3, 0, 0, TimeSpan.Zero));
        var target = new E2eAltinnTarget("TT02", ["buf/skolenaervaer"]);
        var inputs = new Dictionary<string, E2eInputValue>
        {
            ["integration.child"] = new("syntetisk-barn-1", "Test Data", true, E2eIdPortenTestSettings.ChildVariable),
            ["integration.reporter"] = new("innsender-a", "Test Data", true, E2eIdPortenTestSettings.ReporterVariable),
        };
        var settings = E2eIdPortenTestSettings.FromEnvironment(n => IntegrationSetup.Environment().GetValueOrDefault(n), out _)!;
        using var guarded = E2eAltinnGuardHandler.CreateClient(target, new StandInAltinn());
        var output = new List<string>();
        var runner = new E2eIntegrationRunner(new E2eAltinnTt02Client(guarded), new E2eIdPortenTestSignIn(guarded, settings),
            new E2eRunner(new HttpClient(qa), new FixedTokens(), Flows.Qa, inputs, output.Add), null,
            new E2eIntegrationContext(Flows.Qa, target, inputs, StandInAltinn.Child, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14), "bn-test"),
            clock, (d, _) => { clock.Advance(d); return Task.CompletedTask; }, output.Add);

        var result = await runner.RunAsync(flow);

        result.Outcome.Should().Be(E2eOutcome.Passed, result.Message);
        reads.Should().Be(3, "the read is polled until the report shows");
        Lines(output).Single(l => l.Number == 4).Detail.Should().StartWith("M2LB viser det som ventes: Status Mottatt");
    }

    [Fact]
    public void Integration_flows_are_refused_by_the_read_runner_and_need_their_own_rules()
    {
        E2eReadOnlyRule.Violations(IntegrationSetup.Flow()).Should().BeEmpty("an integration flow follows the integration rules");
        var flow = IntegrationSetup.Flow(stages => [stages[1], stages[0] with { Number = 2 }, stages[2]]);
        E2eIntegrationRules.Violations(flow with { Integration = flow.Integration! with { Stages = [.. flow.Integration.Stages.Select((s, i) => s with { Number = i + 1 })] } })
            .Should().Contain(t => t.StartsWith("Første stadium må være Start"));
        E2eIntegrationRules.Violations(IntegrationSetup.Flow() with { Classification = E2eClassification.ReadOnly }).Should().Contain(t => t.Contains("«Endrer data»"));
    }
}

public sealed class E2eAltinnGuardTests
{
    private static readonly E2eAltinnTarget Target = new("TT02", ["buf/skolenaervaer"]);

    [Theory]
    [InlineData("https://buf.apps.tt02.altinn.no/buf/skolenaervaer/instances", null)]
    [InlineData("https://platform.tt02.altinn.no/authentication/api/v1/exchange/id-porten", null)]
    [InlineData("https://test.idporten.no/token", null)]
    [InlineData("https://login.test.idporten.no/authorize", null)]
    [InlineData("https://buf.apps.altinn.no/buf/skolenaervaer/instances", "produksjonsadresse")]
    [InlineData("https://platform.altinn.no/authentication/api/v1/exchange/id-porten", "produksjonsadresse")]
    [InlineData("https://login.idporten.no/authorize", "produksjonsadresse")]
    [InlineData("https://annen.apps.tt02.altinn.no/annen/app/instances", "ikke en godkjent")]
    [InlineData("https://example.no/", "ikke en godkjent")]
    [InlineData("http://buf.apps.tt02.altinn.no/", "https")]
    [InlineData("https://buf.apps.tt02.altinn.no:8443/", "standardporten")]
    [InlineData("https://user:pw@buf.apps.tt02.altinn.no/", "Brukernavn")]
    public void Only_TT02_and_ID_porten_TEST_hosts_of_approved_apps_are_called(string url, string? refusal)
    {
        var block = E2eAltinnGuard.RequestBlock(new Uri(url), Target);
        if (refusal is null) block.Should().BeNull();
        else block.Should().Contain(refusal);
    }

    [Fact]
    public async Task The_guard_handler_stops_a_refused_request_before_it_leaves_the_process()
    {
        var stand = new StandInAltinn();
        using var client = E2eAltinnGuardHandler.CreateClient(Target, stand);
        await FluentActions.Awaiting(() => client.GetAsync("https://buf.apps.altinn.no/buf/skolenaervaer/")).Should().ThrowAsync<E2eAltinnRefusedException>();
        stand.Calls.Should().BeEmpty();
    }

    [Fact]
    public void An_app_must_have_the_org_app_shape_and_be_approved()
    {
        E2eAltinnGuard.ApprovedApp("buf/skolenaervaer", Target, out _).Should().Be(("buf", "skolenaervaer"));
        E2eAltinnGuard.ApprovedApp("buf/annen", Target, out var r1).Should().BeNull();
        r1.Should().Contain("ikke godkjent");
        E2eAltinnGuard.ApprovedApp("https://buf.apps.altinn.no/buf/skolenaervaer", Target, out var r2).Should().BeNull();
        r2.Should().Contain("org/app");
    }
}

public sealed class E2eIntegrationMarkerTests
{
    [Fact]
    public void The_timeout_marker_carries_the_stage_and_the_limit_and_parses_back_as_Tidsavbrudd()
    {
        var reason = E2eMarkers.TimeoutReason("Altinn-instansen er avsluttet", "10 min", "prosessen står på Task_1.");
        reason.Should().Be("BLOKKERT[timeout: Altinn-instansen er avsluttet, 10 min] Siste tilstand: prosessen står på Task_1.");
        var parsed = E2eMarkers.ParseBlocked(reason)!.Value;
        parsed.Cause.Should().Be(E2eBlockCause.Timeout);
        parsed.Sentence.Should().Be("Tidsavbrudd i «Altinn-instansen er avsluttet, 10 min». Siste tilstand: prosessen står på Task_1.");
    }

    [Theory]
    [InlineData(E2eOutcome.NotReached, "IkkeNadd")]
    [InlineData(E2eOutcome.NotObservable, "IkkeObserverbar")]
    public void The_new_stage_outcomes_round_trip_through_a_step_line(E2eOutcome outcome, string key)
    {
        var line = E2eMarkers.StepLine("hl-e2e:x", new E2eStepResult(3, "MU", outcome, "Ikke observerbar (Ikke vurdert): MU har ikke noe lese-API."));
        line.Should().Contain($"|3|{key}|");
        E2eMarkers.ParseStepLine(line)!.Value.Outcome.Should().Be(outcome);
    }

    [Fact]
    public void A_stage_detail_keeps_the_followed_reference_and_the_time_used()
    {
        var detail = E2eMarkers.StageDetail("Sendt inn", "inst-1a2b3c4d", TimeSpan.FromSeconds(12.4));
        detail.Should().Be("Sendt inn · referanse inst-1a2b3c4d · tid 12 s");
        E2eMarkers.ParseStageDetail(detail).Should().Be(("Sendt inn", "inst-1a2b3c4d", "12 s"));
        E2eMarkers.ParseStageDetail("Bare tekst").Should().Be(("Bare tekst", (string?)null, (string?)null));
    }

    [Fact]
    public void The_wait_limit_reads_as_minutes_and_the_default_is_ten_minutes_antatt()
    {
        E2eWaitLimit.Default("x").Describe().Should().Be("10 min");
        E2eWaitLimit.Default("x").Assumed.Should().BeTrue();
        new E2eWaitLimit(90, false, "x").Describe().Should().Be("1 min 30 s");
        new E2eWaitLimit(5400, false, "x").Describe().Should().Be("1 t 30 min");
    }

    [Fact]
    public async Task One_run_at_a_time_per_child_and_period()
    {
        await using (var first = await E2eRunLock.AcquireAsync("barn|2026-12", CancellationToken.None))
        {
            E2eRunLock.IsHeld("barn|2026-12").Should().BeTrue();
            var second = E2eRunLock.AcquireAsync("barn|2026-12", CancellationToken.None);
            await Task.Delay(50);
            second.IsCompleted.Should().BeFalse("a second run for the same child and period waits");
            (await E2eRunLock.AcquireAsync("barn|2027-01", CancellationToken.None)).Should().NotBeNull("another period is not held up");
            await first.DisposeAsync();
            await (await second).DisposeAsync();
        }
    }

    [Fact]
    public void The_IdPorten_settings_never_show_their_values()
    {
        var settings = E2eIdPortenTestSettings.FromEnvironment(n => IntegrationSetup.Environment().GetValueOrDefault(n), out var problems);
        problems.Should().BeEmpty();
        settings!.ToString().Should().NotContain(StandInAltinn.ClientId).And.NotContain("standin-secret-value").And.NotContain(StandInAltinn.Reporter);
    }
}
