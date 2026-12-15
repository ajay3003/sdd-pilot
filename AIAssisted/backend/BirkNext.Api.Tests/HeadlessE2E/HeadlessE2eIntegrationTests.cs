using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using BirkNext.Api.Services.AltinnTesting;
using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.Integrations;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E integration flows: the contract between BirkNext's Altinn testing rules and the library's own copy (it runs in the
/// pipeline without BirkNext), and the seeded «Skolenærvær rapport» flow through Flyter, Oppsett, Generer og gjennomgå, Resultater and the
/// prerequisites. Nothing here calls Altinn, ID-porten or M2LB: the repository is a local bare repository and results are TRX text.
/// </summary>
public sealed class HeadlessE2eIntegrationContractTests
{
    [Theory]
    [InlineData("altinn.no")]
    [InlineData("www.altinn.no")]
    [InlineData("platform.altinn.no")]
    [InlineData("buf.apps.altinn.no")]
    [InlineData("login.idporten.no")]
    [InlineData("idporten.no")]
    [InlineData("maskinporten.no")]
    [InlineData("platform.tt02.altinn.no")]
    [InlineData("buf.apps.tt02.altinn.no")]
    [InlineData("test.idporten.no")]
    [InlineData("login.test.idporten.no")]
    [InlineData("example.no")]
    public void Production_hosts_are_the_same_in_BirkNext_and_the_library(string host) =>
        E2eAltinnGuard.IsProductionHost(host).Should().Be(AltinnTestingPolicy.IsProductionHost(host), host);

    [Theory]
    [InlineData("https://test.idporten.no/token")]
    [InlineData("https://login.test.idporten.no/authorize")]
    [InlineData("https://login.idporten.no/authorize")]
    [InlineData("http://test.idporten.no/token")]
    [InlineData("https://test.idporten.no:8443/token")]
    [InlineData("https://platform.tt02.altinn.no/")]
    public void ID_porten_TEST_hosts_are_the_same_in_BirkNext_and_the_library(string url) =>
        E2eAltinnGuard.IsIdPortenTestHost(new Uri(url)).Should().Be(AltinnTestingPolicy.IsIdPortenTestHost(new Uri(url)), url);

    [Theory]
    [InlineData("04061076692")]
    [InlineData("05859497324")]
    [InlineData("12345678901")]
    [InlineData("01017012345")]
    [InlineData("4406107669")]
    [InlineData("44061076692")]
    [InlineData("")]
    [InlineData(null)]
    public void Synthetic_persons_are_recognised_the_same_way(string? value)
    {
        E2eSyntheticPerson.IsTestPerson(value).Should().Be(SyntheticPersonIdentifier.IsTestPerson(value));
        E2eSyntheticPerson.IsSynthetic(value).Should().Be(SyntheticPersonIdentifier.IsSynthetic(value));
    }

    [Fact]
    public void Generated_synthetic_persons_are_accepted_by_the_library()
    {
        for (var i = 0; i < 50; i++)
        {
            var generated = SyntheticPersonIdentifier.Generate();
            E2eSyntheticPerson.IsSynthetic(generated).Should().BeTrue();
            E2eSyntheticPerson.IsTestPerson(generated).Should().Be(SyntheticPersonIdentifier.IsTestPerson(generated));
        }
    }

    public static TheoryData<string?, string, string, string> IdTokens() => new()
    {
        { Token(new { iss = "https://test.idporten.no", aud = "client", nonce = "n1", amr = new[] { "TestID" }, pid = "05859497324" }), "client", "n1", "05859497324" },
        { Token(new { iss = "https://test.idporten.no/", aud = new[] { "client" }, nonce = "n1", amr = "TestID", pid = "05859497324" }), "client", "n1", "05859497324" },
        { Token(new { iss = "https://idporten.no", aud = "client", nonce = "n1", amr = new[] { "TestID" }, pid = "05859497324" }), "client", "n1", "05859497324" },
        { Token(new { iss = "https://test.idporten.no", aud = "other", nonce = "n1", amr = new[] { "TestID" }, pid = "05859497324" }), "client", "n1", "05859497324" },
        { Token(new { iss = "https://test.idporten.no", aud = "client", nonce = "n2", amr = new[] { "TestID" }, pid = "05859497324" }), "client", "n1", "05859497324" },
        { Token(new { iss = "https://test.idporten.no", aud = "client", nonce = "n1", amr = new[] { "BankID" }, pid = "05859497324" }), "client", "n1", "05859497324" },
        { Token(new { iss = "https://test.idporten.no", aud = "client", nonce = "n1", amr = new[] { "TestID" }, pid = "04061076692" }), "client", "n1", "05859497324" },
        { "not-a-token", "client", "n1", "05859497324" },
        { "a.!!!.c", "client", "n1", "05859497324" },
        { null, "client", "n1", "05859497324" },
    };

    [Theory]
    [MemberData(nameof(IdTokens))]
    public void The_id_token_is_checked_the_same_way(string? token, string clientId, string nonce, string pid) =>
        (E2eIdPortenTestSignIn.IdTokenProblem(token, clientId, nonce, pid) is null).Should().Be(UnattendedIdPortenTestAuthentication.IdTokenProblem(token, clientId, nonce, pid) is null);

    [Fact]
    public void The_token_exchange_is_BirkNexts_TT02_exchange() =>
        E2eAltinnGuard.TokenExchange.Should().Be(new Uri("https://platform.tt02.altinn.no/authentication/api/v1/exchange/id-porten"));

    /// <summary>
    /// Missing things 3.12: the pack and the library place the same field map (<see cref="SkolenaervaerFormMap"/>) in the same data model and
    /// write the same XML, for every real schema version — the hours at the root (v2.0.1) or under SkolenaervaerRegistrering (v0.8.2, v2.0.0).
    /// </summary>
    [Theory]
    [InlineData(BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Skolenaervaer082)]
    [InlineData(BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Skolenaervaer200)]
    [InlineData(BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Skolenaervaer201)]
    public void The_form_XML_is_the_same_as_BirkNexts_Skolenaervaer_submission(string xsd)
    {
        var schema = E2eAltinnFormSchema.FromXsd(BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Read(xsd));
        var start = HeadlessE2eSeedFlows.Skolenaervaer().Integration!.Altinn;
        var context = new E2eIntegrationContext(new E2eTarget("QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no", "testbruker01@example.no"),
            new E2eAltinnTarget("TT02", ["buf/skolenaervaer"]), new Dictionary<string, E2eInputValue>(), "04061076692", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14), "bn-test");
        var runner = new E2eIntegrationRunner(null!, null!, null, null, context, TimeProvider.System, (_, _) => Task.CompletedTask);
        var (library, problems) = runner.FormXml(start, schema);
        problems.Should().BeEmpty();

        var fields = schema.Fields.Select(field => new AltinnSchemaField(field.Path, field.Type, field.Format, field.Required)).ToList();
        var input = new SkoleNaervaerReportInput(SkoleNaervaerReportInput.Supplied, "04061076692", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14), 20, 18);
        var (model, problem) = SkoleNaervaerAltinnExecutor.BuildModel(input, fields);
        problem.Should().BeNull();
        var birkNext = SkoleNaervaerAltinnExecutor.ToXml(model!, fields, schema.RootElement!, schema.Namespace!, schema.Qualified);

        XNode.DeepEquals(XDocument.Parse(library!).Root, XDocument.Parse(birkNext).Root).Should().BeTrue($"library {library} vs BirkNext {birkNext}");
        new SkoleNaervaerAltinnForm().Fields.Select(field => field.Path).Should().Equal(start.Fields.Select(field => field.Path), "one field map for both");
        XDocument.Parse(birkNext).Descendants().Single(e => e.Name.LocalName == "AntallTimerEtterPlanen").Parent!.Name.LocalName
            .Should().Be(xsd == BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Skolenaervaer201 ? "Skolenaervaer" : "SkolenaervaerRegistrering");
    }

    [Fact]
    public void A_field_the_apps_schema_does_not_have_keeps_the_pack_from_building_the_form_and_names_it()
    {
        var schema = E2eAltinnFormSchema.FromXsd(BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Read(BirkNext.Api.Tests.Services.Schemas.RealSchemaFixtures.Skolenaervaer201));
        var fields = schema.Fields.Where(field => field.Path != "AntallTimerFaktiskNaervaer")
            .Select(field => new AltinnSchemaField(field.Path, field.Type, field.Format, field.Required)).ToList();
        var input = new SkoleNaervaerReportInput(SkoleNaervaerReportInput.Supplied, "04061076692", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 14), 20, 18);

        var (model, problem) = SkoleNaervaerAltinnExecutor.BuildModel(input, fields);

        model.Should().BeNull();
        problem.Should().Be("AntallTimerFaktiskNaervaer is not in the app's schema.");
    }

    private static string Token(object claims) =>
        $"eyJhbGciOiJub25lIn0.{Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(claims))).TrimEnd('=').Replace('+', '-').Replace('/', '_')}.sig";
}

public sealed class HeadlessE2eIntegrationFlowTests : IDisposable
{
    private const string Child = "nattlig-barn";
    /// <summary>A placeholder barnRegistreringId (version-4 shape, not a real registration).</summary>
    private const string Registrering = "00000000-0000-4000-8000-000000000001";
    private readonly HeadlessE2eFixture _f = new();
    private readonly TestExecutionImportService _import = new([new TrxTestExecutionEvidenceProvider(TestEvidenceOptions.Default)], null!);
    private readonly HeadlessE2eService _service;

    public HeadlessE2eIntegrationFlowTests()
    {
        var facts = new HeadlessE2eAltinnFacts(["buf/skolenaervaer"],
            [new(SkoleNaervaerTestIdentityDefaults.ChildAlias, "Skolenærvær default child"), new(Child, "Nattlig integrasjonsbarn")],
            [new(SkoleNaervaerTestIdentityDefaults.ReporterAlias, "Skolenærvær default reporter")]);
        _service = new HeadlessE2eService(_f.Store, _f.Writer, _f.TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true),
            _f.Clock, _f.SavedCalls, () => facts);
    }

    public void Dispose() => _f.Dispose();

    private HeadlessE2eFlowView Flow() => _service.FlowView(HeadlessE2eSeedFlows.SkolenaervaerId)!;

    private void ChooseChild(bool marked = true) =>
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, _f.Store.Read().Target, true, Child, marked, IntegrationChildRegistrering: Registrering)).Errors.Should().BeEmpty();

    [Fact]
    public void The_seeded_integration_flow_is_an_Utkast_with_its_stages_identities_wait_limits_and_what_it_changes()
    {
        var flow = Flow();
        flow.Should().BeEquivalentTo(new
        {
            IsIntegration = true, Seeded = true, State = HeadlessE2eFlowState.Utkast, ApprovedBy = "Ikke godkjent", Classification = "Endrer data",
            Coverage = "4 av 7 stadier kan observeres; 1 er ikke implementert ennå og er utenfor dommen",
        });
        flow.Steps.Should().BeEmpty();
        flow.ChangesDataText.Should().StartWith("Endrer data i TT02/QA:").And.Contain("bare om natten");
        flow.RunReference.Should().Contain("Altinn-instansen");
        // 2026-12-14 (evidence from Terraform and the M2LB/MU source): MU is seen as Altinn's download confirmation, the receiver only indirectly
        // (by stage 6), the Service Bus event is not observable, the report is read through reportMonth, Bufdata is not implemented yet.
        flow.Stages.Select(s => (s.Number, s.Kind, s.Observable, s.Implemented)).Should().Equal(
            (1, "Start", true, true), (2, "Vent til", true, true), (3, "Vent til", true, true), (4, "Vent til", false, true), (5, "Vent til", false, true),
            (6, "Vent til", true, true), (7, "Vent til", false, false));
        flow.Stages[0].Should().BeEquivalentTo(new { ChangesData = true, Identity = "Syntetisk innsender «skolenaervaer-reporter-default» (ID-porten TEST)", Covers = "SN-API-01 steg 1" });
        flow.Stages[1].Should().BeEquivalentTo(new { WaitLimit = "10 min", WaitAssumed = true });
        flow.Stages[2].Should().BeEquivalentTo(new { WaitLimit = "15 min", WaitAssumed = false, WaitSource = HeadlessE2eSeedFlows.MuPollEvidence, Covers = "SN-API-02 steg 1" });
        flow.Stages[2].WaitSource.Should().StartWith("Fra Terraform");
        flow.Stages[3].ConfirmedBy.Should().Be(6, "the receiver has no read API and is confirmed only indirectly by the report read");
        flow.Stages[5].Identity.Should().Be("Testkontoen testbruker01");
        flow.Stages[6].NotObservableReason.Should().StartWith("Ikke implementert ennå (bekreftet av produkteier 2026-12-14)");
        flow.Stages.Where(s => !s.Observable).Should().OnlyContain(s => !string.IsNullOrWhiteSpace(s.NotObservableReason) && !s.NotObservableReason!.Contains("finnes ikke"));
    }

    [Fact]
    public void Without_a_child_marked_for_integration_flows_it_cannot_be_approved()
    {
        Flow().Problems.Should().Contain(p => p.Contains("Velg det syntetiske barnet for integrasjonsflyter i Test Data › Messages & XML"));
        ChooseChild(marked: false);
        Flow().Problems.Should().Contain($"Barnet «{Child}» er ikke merket for integrasjonsflyter. Merk det i Test Data › Messages & XML.");
        Flow().ApproveBlockedReason.Should().NotBeNull();
        _service.Approve(HeadlessE2eSeedFlows.SkolenaervaerId, new("Ajay", true)).Ok.Should().BeFalse();
    }

    [Fact]
    public void An_ordinary_QA_child_or_an_unknown_alias_is_refused_on_Oppsett()
    {
        var target = _f.Store.Read().Target;
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, target, true, "B022-0059", true)).Errors.Should().ContainSingle(e => e.Contains("finnes ikke blant de syntetiske barna"));
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, target, true, null, null, "ukjent-innsender")).Errors.Should().ContainSingle(e => e.Contains("ukjent-innsender"));
        _service.Settings().IntegrationChild.Should().BeEmpty();
    }

    [Fact]
    public void A_new_child_must_be_marked_again()
    {
        ChooseChild();
        _service.Settings().IntegrationChildMarked.Should().BeTrue();
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, _f.Store.Read().Target, true, SkoleNaervaerTestIdentityDefaults.ChildAlias)).Errors.Should().BeEmpty();
        _service.Settings().Should().BeEquivalentTo(new { IntegrationChild = SkoleNaervaerTestIdentityDefaults.ChildAlias, IntegrationChildMarked = false });
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, _f.Store.Read().Target, true)).Errors.Should().BeEmpty();
        _service.Settings().IntegrationChild.Should().Be(SkoleNaervaerTestIdentityDefaults.ChildAlias, "an update without integration values keeps them");
    }

    [Fact]
    public void Approval_needs_the_confirmation_that_the_flow_creates_data()
    {
        ChooseChild();
        Flow().Problems.Should().BeEmpty();
        var refused = _service.Approve(HeadlessE2eSeedFlows.SkolenaervaerId, new("Ajay"));
        refused.Ok.Should().BeFalse();
        refused.Problems.Should().Equal("Kryss av for «Denne testflyten oppretter data» for å godkjenne en integrasjonsflyt.");
        _service.Approve(HeadlessE2eSeedFlows.SkolenaervaerId, new("Ajay", ConfirmCreatesData: true)).Flow!.State.Should().Be(HeadlessE2eFlowState.Godkjent);
    }

    [Fact]
    public async Task The_approved_flow_is_generated_nightly_only_with_aliases_and_variable_names_never_identifiers()
    {
        ChooseChild();
        _service.Approve(HeadlessE2eSeedFlows.SkolenaervaerId, new("Ajay", ConfirmCreatesData: true)).Ok.Should().BeTrue();

        var prepared = await _service.PrepareAsync(default);

        prepared.State.Should().Be(HeadlessE2ePrepareState.Ready, string.Join(" ", prepared.Refusals));
        prepared.Flows.Should().ContainSingle(f => f.FlowId == HeadlessE2eSeedFlows.SkolenaervaerId && f.IsIntegration);
        prepared.Flows.Should().ContainSingle(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId && !f.IsIntegration);
        var test = prepared.Files.Single(f => f.Path == "tests/Flows/SkolenaervaerRapportTests.cs").Diff;
        test.Should().Contain("[Trait(\"Category\", \"Integrasjon\")]").And.Contain("E2eIntegrationSession.RunAsync");
        var data = prepared.Files.Single(f => f.Path == "testdata/qa.json").Diff;
        data.Should().Contain(Child).And.Contain("\"integrationFlows\": true").And.Contain("E2E_INTEGRATION_CHILD_PID").And.Contain("\"environment\": \"TT02\"");
        prepared.Files.Single(f => f.Path == "azure-pipelines.yml").Diff.Should().Contain("--filter \"Category!=Integrasjon\"").And.Contain("IDPORTEN_TEST_CLIENT_SECRET: $(IDPORTEN_TEST_CLIENT_SECRET)");
        foreach (var file in prepared.Files)
            file.Diff.Should().NotContain("04061076692").And.NotContain("05859497324", $"{file.Path} holds no built-in identifier");
    }

    [Fact]
    public async Task An_app_that_is_not_approved_for_this_BirkNext_is_not_generated()
    {
        var service = new HeadlessE2eService(_f.Store, _f.Writer, _f.TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true),
            _f.Clock, _f.SavedCalls, () => new HeadlessE2eAltinnFacts([], [new(Child, "Barn")], [new(SkoleNaervaerTestIdentityDefaults.ReporterAlias, "Innsender")]));
        service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, _f.Store.Read().Target, true, Child, true)).Errors.Should().BeEmpty();
        service.FlowView(HeadlessE2eSeedFlows.SkolenaervaerId)!.Problems.Should().Contain(p => p.Contains("Ingen Altinn-app er godkjent"));
        service.Overview().Prerequisites.Single(p => p.Key == "integration-app").State.Should().Be(HeadlessE2ePrerequisiteState.Missing);
        (await service.PrepareAsync(default)).NotGenerated.Should().Contain(t => t.StartsWith("Skolenærvær rapport: Utkast"));
    }

    [Fact]
    public void The_identity_prerequisites_are_never_ready_before_a_run_proves_them()
    {
        ChooseChild();
        var rows = _service.Overview().Prerequisites.Where(p => p.Key.StartsWith("integration-", StringComparison.Ordinal)).ToDictionary(p => p.Key);
        rows.Keys.Should().BeEquivalentTo(["integration-client", "integration-reporter", "integration-child", "integration-app", "integration-viewreport"]);
        rows["integration-viewreport"].State.Should().Be(HeadlessE2ePrerequisiteState.NotConfirmed, "SkoleService evaluates ViewReport per child; only a run proves it");
        rows["integration-client"].State.Should().Be(HeadlessE2ePrerequisiteState.NotConfirmed);
        rows["integration-reporter"].State.Should().Be(HeadlessE2ePrerequisiteState.NotConfirmed);
        rows["integration-child"].State.Should().Be(HeadlessE2ePrerequisiteState.UserConfirmed, "marking the child is the user's word");
        rows["integration-app"].State.Should().Be(HeadlessE2ePrerequisiteState.Found);
        rows.Values.Should().OnlyContain(p => !p.Detail.Contains("04061076692") && !p.Title.Contains("05859497324"));
    }

    // ── Resultater ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private const string Fqn = "M2lbE2eTests.Flows.SkolenaervaerRapportTests";

    private static string Line(int n, E2eOutcome outcome, string detail) =>
        E2eMarkers.StepLine(HeadlessE2eSeedFlows.SkolenaervaerId, new E2eStepResult(n, $"Stadium {n}", outcome, detail));

    private static string Trx(string outcome, string? message, params string[] stdout)
    {
        var output = $"<Output>{(stdout.Length == 0 ? "" : $"<StdOut>{SecurityElement.Escape(string.Join("\n", stdout))}</StdOut>")}{(message is null ? "" : $"<ErrorInfo><Message>{SecurityElement.Escape(message)}</Message></ErrorInfo>")}</Output>";
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="1" name="nightly" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Times creation="2026-12-15T03:00:00.0000000Z" start="2026-12-15T03:00:00.0000000Z" finish="2026-12-15T03:12:00.0000000Z" />
              <Results>
                <UnitTestResult executionId="e1" testId="t1" testName="{Fqn}.SkolenaervaerRapport" outcome="{outcome}">{output}</UnitTestResult>
              </Results>
              <TestDefinitions>
                <UnitTest name="{Fqn}.SkolenaervaerRapport" storage="m2lbe2etests.dll" id="t1"><Execution id="e1" /><TestMethod codeBase="M2lbE2eTests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="{Fqn}" name="SkolenaervaerRapport" /></UnitTest>
              </TestDefinitions>
              <ResultSummary outcome="Completed" />
            </TestRun>
            """;
    }

    private async Task<HeadlessE2eFlowResultView> Import(string trx)
    {
        var result = await _service.ImportAsync(new HeadlessE2eImportRequest("headless-e2e.trx", Convert.ToBase64String(Encoding.UTF8.GetBytes(trx))), _import, default);
        result.Imported.Should().BeTrue(result.Message);
        return result.Run!.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.SkolenaervaerId);
    }

    [Fact]
    public async Task A_passed_run_shows_the_chain_with_references_and_time_and_unobservable_stages_are_never_green()
    {
        var flow = await Import(Trx("Passed", null,
            Line(1, E2eOutcome.Passed, E2eMarkers.StageDetail("Rapporten er sendt inn", "inst-6a1b2c3d", TimeSpan.FromSeconds(4))),
            Line(2, E2eOutcome.Passed, E2eMarkers.StageDetail("Instansen er avsluttet", "inst-6a1b2c3d", TimeSpan.FromSeconds(31))),
            Line(3, E2eOutcome.Passed, E2eMarkers.StageDetail("buf har bekreftet nedlastingen", "inst-6a1b2c3d", TimeSpan.FromMinutes(7))),
            Line(4, E2eOutcome.NotObservable, "Bekreftet indirekte av stadium 6 (Ikke vurdert alene): mottaket har ikke noe lese-API."),
            Line(5, E2eOutcome.NotObservable, "Ikke observerbar (Ikke vurdert): hendelsen går på Service Bus."),
            Line(6, E2eOutcome.Passed, E2eMarkers.StageDetail("Rapporten finnes for barnet", null, TimeSpan.FromSeconds(2))),
            Line(7, E2eOutcome.NotImplemented, "Ikke implementert ennå (bekreftet av produkteier 2026-12-14).")));

        flow.Should().BeEquivalentTo(new { Status = HeadlessE2eStatus.Bestatt, IsIntegration = true, Coverage = "4 av 7 stadier kan observeres; 1 er ikke implementert ennå og er utenfor dommen" });
        flow.Message.Should().Be("Bestått for de 4 stadiene som kan observeres. 2 stadier er ikke observerbare (Ikke vurdert). 1 stadium er ikke implementert ennå; dommen gjelder bare de implementerte stadiene.");
        flow.Steps.Select(s => s.Status).Should().Equal(HeadlessE2eStatus.Bestatt, HeadlessE2eStatus.Bestatt, HeadlessE2eStatus.Bestatt,
            HeadlessE2eStatus.IkkeObserverbar, HeadlessE2eStatus.IkkeObserverbar, HeadlessE2eStatus.Bestatt, HeadlessE2eStatus.IkkeImplementert);
        flow.Steps[0].Should().BeEquivalentTo(new { Detail = "Rapporten er sendt inn", Reference = "inst-6a1b2c3d", Elapsed = "4 s" });
        flow.Steps[1].Elapsed.Should().Be("31 s");
        flow.Steps[3].Detail.Should().StartWith("Bekreftet indirekte av stadium 6", "the receiver is never green on its own");
        flow.Steps[6].Status.Should().NotBe(HeadlessE2eStatus.Bestatt).And.NotBe(HeadlessE2eStatus.Feilet);

        _service.Overview().Prerequisites.Where(p => p.Key is "integration-client" or "integration-reporter").Should().OnlyContain(p => p.State == HeadlessE2ePrerequisiteState.Verified);
    }

    [Fact]
    public async Task A_line_that_claims_an_unobservable_stage_passed_is_still_not_green()
    {
        var flow = await Import(Trx("Passed", null, Line(1, E2eOutcome.Passed, "ok"), Line(2, E2eOutcome.Passed, "ok"), Line(4, E2eOutcome.Passed, "MU svarte")));
        flow.Steps[3].Status.Should().Be(HeadlessE2eStatus.IkkeObserverbar);
    }

    [Fact]
    public async Task A_timeout_is_Blokkert_Tidsavbrudd_with_the_last_state_and_later_stages_are_not_reached()
    {
        var reason = E2eMarkers.TimeoutReason("Altinn-instansen er avsluttet", "10 min", "prosessen står på Task_1.");
        var flow = await Import(Trx("NotExecuted", reason,
            Line(1, E2eOutcome.Passed, E2eMarkers.StageDetail("Sendt inn", "inst-6a1b2c3d", TimeSpan.FromSeconds(4))),
            Line(2, E2eOutcome.Blocked, E2eMarkers.StageDetail("Tidsavbrudd etter 10 min. Siste tilstand: prosessen står på Task_1.", "inst-6a1b2c3d", TimeSpan.FromMinutes(10))),
            Line(3, E2eOutcome.NotReached, "Ikke nådd: stadium 2 stoppet kjeden.")));

        flow.Should().BeEquivalentTo(new { Status = HeadlessE2eStatus.Blokkert, Cause = "Tidsavbrudd" });
        flow.Message.Should().Be("Tidsavbrudd i «Altinn-instansen er avsluttet, 10 min». Siste tilstand: prosessen står på Task_1.");
        flow.Steps.Select(s => s.Status).Take(3).Should().Equal(HeadlessE2eStatus.Bestatt, HeadlessE2eStatus.Blokkert, HeadlessE2eStatus.IkkeNadd);
        flow.Steps[1].Elapsed.Should().Be("600 s");
    }

    [Fact]
    public async Task A_child_refused_by_the_test_data_guard_turns_the_child_prerequisite_red()
    {
        ChooseChild();
        await Import(Trx("NotExecuted", "BLOKKERT[test-data] E2E_INTEGRATION_CHILD_PID er ikke en syntetisk testperson (11 siffer med gyldige kontrollsiffer)."));
        _service.Overview().Prerequisites.Single(p => p.Key == "integration-child").State.Should().Be(HeadlessE2ePrerequisiteState.Missing);
    }
}
