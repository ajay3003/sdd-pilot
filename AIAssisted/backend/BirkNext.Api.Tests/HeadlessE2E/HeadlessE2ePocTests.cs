using System.Security;
using System.Text;
using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.CriticalE2E;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using BirkNext.TestEvidence;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E proof of concept (scope 1–7), against stand-ins only: a Source Analysis snapshot built in the test (never an imported
/// ZIP), a local bare repository, a fake compiler. Flows from code and by hand, «Neste steg», «Sjekk oppsettet», the check before
/// «Godkjenn og send», named identities, expected refusals and the Azure DevOps links in errors.
/// </summary>
public sealed class HeadlessE2ePocTests : IDisposable
{
    private readonly HeadlessE2eFixture _f = new();
    private readonly FakeCompiler _compiler = new();
    private readonly HeadlessE2eService _service;

    public HeadlessE2ePocTests()
    {
        _service = new HeadlessE2eService(_f.Store, _f.Writer, _f.TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true),
            _f.Clock, _f.SavedCalls, null, _ => Task.FromResult<IqrSourceSnapshot?>(Snapshot()), _compiler);
    }

    public void Dispose() => _f.Dispose();

    private sealed class FakeCompiler : IHeadlessE2eCompiler
    {
        public bool Ok { get; set; } = true;
        public string? FailureText { get; set; }
        public int Calls { get; private set; }
        public Task<(bool Ok, string Text)> CompileAsync(IReadOnlyDictionary<string, string> files, string repository, CancellationToken ct)
        {
            Calls++;
            files.Should().ContainKey($"tests/{repository}.csproj");
            return Task.FromResult(Ok ? (true, "De genererte testene kompilerer.") : (false, FailureText ?? "tests/Flows/X.cs(3,1): error CS1002: ; expected"));
        }
    }

    /// <summary>A stand-in snapshot: the Person GraphQL schema (a query and a mutation), the frontend's query, and a page that calls /api/person.</summary>
    private static IqrSourceSnapshot Snapshot() => new()
    {
        IntegrationId = "source-analysis", Archive = new("M2LB.zip", "sha", 3), Commit = "abcdef1234", AnalyzedAt = new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero),
        EvidenceDomains = new SourceEvidenceDomainsSnapshot
        {
            Contracts = new ContractEvidence
            {
                Domain = SourceEvidenceDomain.Contracts,
                Contracts =
                [
                    new SourceContract
                    {
                        Type = SourceContractType.GraphQlSchema, File = "PersonService/src/Api/GraphQL/Person/schema.graphql", Name = "Person",
                        Operations =
                        [
                            new("query getBarn", "query", null, ["barnRegistreringId"])
                            { ParameterDetails = [new("barnRegistreringId", "argument", true, "UUID!")], ResultType = "Barn", Detailed = true },
                            new("mutation updateBarn", "mutation", null, ["input"])
                            { ParameterDetails = [new("input", "argument", true, "BarnInput!")], ResultType = "Barn", Detailed = true },
                        ],
                        Types = [new("Barn", "object", [new("barnRegistreringId", "UUID!", true), new("birkId", "String", false), new("navn", "String", false), new("saker", "[Sak]", false)])],
                    },
                    new SourceContract
                    {
                        Type = SourceContractType.GraphQlOperations, File = "Frontend/src/Web/GraphQL/Person/Queries.graphql", Name = "Person queries",
                        Operations = [new("query GetBarn", "query", null, ["barnRegistreringId"])],
                    },
                ],
            },
        },
        UiSurface = new SourceUiSurface { Pages = [new SourceUiPage { File = "Frontend/src/Web/Pages/BarnProfil.razor", ApiUses = [new("IPersonService", "/api/person", "BarnProfil.razor")] }] },
    };

    // ── Flows from code and by hand ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_source_lists_reads_and_refuses_the_mutation_with_its_reason()
    {
        var source = await _service.SourceAsync(default);
        source.Problem.Should().BeNull();
        source.SnapshotText.Should().StartWith("M2LB.zip · abcdef12");
        source.Operations.Should().HaveCount(2);
        source.Operations.Single(o => o.Id.EndsWith(":getBarn", StringComparison.Ordinal)).Refusal.Should().BeNull();
        source.Operations.Single(o => o.Id.EndsWith(":updateBarn", StringComparison.Ordinal)).Refusal.Should().Contain("mutation");
        source.Pages.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Name = "BarnProfil", Reads = 1, Refused = 0 });
    }

    [Fact]
    public async Task Without_an_imported_source_the_empty_state_says_what_to_do()
    {
        var service = new HeadlessE2eService(_f.Store, _f.Writer, _f.TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true), _f.Clock);
        (await service.SourceAsync(default)).Problem.Should().Contain("Importer M2LB under Prosjektkilder");
        (await service.ProposeFromCodeAsync(new("X", null, ["a"]), default)).Created.Should().BeFalse();
    }

    [Fact]
    public async Task A_page_becomes_a_proposed_flow_Forslag_fra_kode_with_Test_Data_bound_and_it_is_an_Utkast()
    {
        var result = await _service.ProposeFromCodeAsync(new("Barneprofil fra kode", "BarnProfil", null), default);

        result.Created.Should().BeTrue(result.Message);
        var flow = result.Flow!;
        flow.Should().BeEquivalentTo(new { Source = "SourceCode", SourceText = "Forslag fra kode", State = HeadlessE2eFlowState.Utkast, Seeded = false });
        flow.Steps.Should().ContainSingle().Which.OperationName.Should().Be("GetBarn");
        flow.Inputs.Should().ContainSingle().Which.Reference.Should().StartWith("{testdata:qa-testbarn/").And.EndWith("/barnRegistreringId}");
        flow.Problems.Should().BeEmpty();
        _service.Overview().SourceGroups.Should().Contain(g => g.SourceText == "Forslag fra kode" && g.Flows.Any(f => f.Name == "Barneprofil fra kode"
            && f.History.Any(h => h.Kind == "Laget" && h.Text.StartsWith("Forslag fra kode", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task A_manual_flow_picks_operations_and_a_mutation_alone_gives_no_flow()
    {
        var source = await _service.SourceAsync(default);
        var get = source.Operations.Single(o => o.Refusal is null).Id;
        var update = source.Operations.Single(o => o.Refusal is not null).Id;

        var refused = await _service.ProposeFromCodeAsync(new("Bare lagring", null, [update], Manual: true), default);
        refused.Created.Should().BeFalse();
        refused.Refused.Should().ContainSingle().Which.Reason.Should().Contain("mutation");

        var made = await _service.ProposeFromCodeAsync(new("Manuell lesing", null, [get], Manual: true), default);
        made.Flow!.Should().BeEquivalentTo(new { Source = "Manual", SourceText = "Manuell" });
    }

    [Fact]
    public async Task A_step_can_expect_a_refusal_choose_an_identity_and_get_checks_added_but_never_a_typed_value()
    {
        var flow = (await _service.ProposeFromCodeAsync(new("Redigert", "BarnProfil", null), default)).Flow!;
        HeadlessE2eFlowEdit Edit(HeadlessE2eStepEdit step) => new(flow.Name, flow.Description, "Hovedsaksbehandler", [step], [.. flow.Inputs.Select(i => new HeadlessE2eInputBinding(i.Key, i.Reference))]);
        var key = flow.Steps[0].Key;
        var checks = flow.Steps[0].CheckItems.Select(c => c.Enabled).ToList();

        _service.Edit(flow.FlowId, Edit(new(key, "GetBarn", checks, Identity: "testbruker-ukjent"))).Problems.Should().ContainSingle(p => p.Contains("System Settings › Azure DevOps › Pipelines"));
        _service.Edit(flow.FlowId, Edit(new(key, "GetBarn", checks, AddChecks: [new("EqualsValue", "data.getBarn.navn", "Ajay Barn Anand", null)])))
            .Problems.Should().ContainSingle(p => p.Contains("aldri en verdi skrevet inn"));

        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, _f.Store.Read().Target, true,
            Identities: [new("testbruker-begrenset", "testbruker-begrenset@example.no")])).Errors.Should().BeEmpty();
        var saved = _service.Edit(flow.FlowId, Edit(new(key, "GetBarn", checks, Expect: "Denied", ExpectStatus: 403, Identity: "testbruker-begrenset",
            AddChecks: [new("Present", "data.getBarn.birkId", null, null)])));
        saved.Ok.Should().BeTrue(string.Join(" ", saved.Problems));
        var step = saved.Flow!.Steps[0];
        step.Should().BeEquivalentTo(new { Expect = "Forventer nektet (403)", ExpectKind = "Denied", ExpectStatus = 403, Identity = "testbruker-begrenset" });
        step.CheckItems.Should().Contain(c => c.Kind == "Present" && c.Enabled);
        _service.Settings().Identities.Single(i => i.Name == "testbruker-begrenset").Should().BeEquivalentTo(new
        {
            PasswordVariable = "E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET", Primary = false, State = HeadlessE2ePrerequisiteState.NotConfirmed,
        });
    }

    // ── Identities ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Identities_are_missing_until_set_up_and_a_bad_name_or_a_password_is_refused()
    {
        // «Kode 6 og 7 synlighet» signs in as testbruker-begrenset: «mangler» until the identity has an account.
        var begrenset = _service.Settings().Identities.Single(i => i.Name == HeadlessE2eSeedFlows.RestrictedIdentity);
        begrenset.State.Should().Be(HeadlessE2ePrerequisiteState.Missing);
        _service.Settings().Identities[0].Should().BeEquivalentTo(new { Name = "testbruker01", Primary = true, PasswordVariable = "E2E_TEST_PASSWORD" });
        _service.Overview().Prerequisites.Single(p => p.Key == "identity-testbruker-begrenset").State.Should().Be(HeadlessE2ePrerequisiteState.Missing);

        var target = _f.Store.Read().Target;
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, target, true, Identities: [new("Testbruker Begrenset", "x@example.no")])).Errors
            .Should().ContainSingle(e => e.Contains("små bokstaver"));
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, target, true, Identities: [new("testbruker-begrenset", "hemmelig-passord")])).Errors
            .Should().ContainSingle(e => e.Contains("Passordet legges aldri inn her"));
        _service.SaveSettings(new(_f.Remote, "main", "M2lbE2eTests", null, target, true, Identities: [new("testbruker01", "testbruker01@example.no")])).Errors
            .Should().ContainSingle(e => e.Contains("er testkontoen"));
    }

    // ── Neste steg ────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Next_step_always_names_one_action_from_setup_to_results()
    {
        _f.Store.Update(s => s with { Target = null });
        _service.Overview().NextStep!.Should().BeEquivalentTo(new { Key = "setup", Number = 1, Href = "/admin/system-settings?section=target-environments", ActionText = "Åpne Target Environments" });
        _f.Store.Update(s => s with { Target = new HeadlessE2eTargetInput("qa", "M2LB QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no") });

        // Barneprofil is approved on delivery, so the next step is to send.
        _service.Overview().NextStep!.Should().BeEquivalentTo(new { Key = "send", Number = 4, Href = "/headless-e2e/review" });

        var prepared = await _service.PrepareAsync(default);
        (await _service.SendCheckAsync(prepared.PreviewId!, default)).Passed.Should().BeTrue();
        (await _service.SendAsync(new(prepared.PreviewId!, "Ajay", false), default)).Sent.Should().BeTrue();
        _service.Overview().NextStep!.Should().BeEquivalentTo(new { Key = "pipeline", Number = 5 });
        _service.Overview().SourceGroups.SelectMany(g => g.Flows).Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).History
            .Should().Contain(h => h.Kind == "Sendt" && h.Text.Contains("birknext/headless-e2e/"));

        _service.ConfirmPipeline(true);
        _service.Overview().Should().BeEquivalentTo(new { PipelineCreated = true });
        _service.Overview().NextStep!.Should().BeEquivalentTo(new { Key = "results", Number = 6, Href = "/headless-e2e/results" });
    }

    [Fact]
    public void Links_go_to_the_variable_groups_pipelines_and_repository_of_the_Azure_DevOps_project()
    {
        var links = HeadlessE2eService.Links("https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests");
        links.Should().BeEquivalentTo(new HeadlessE2eAzureLinks(
            "https://dev.azure.com/Smidig/Testdokumentasjon/_library?itemType=VariableGroups", "https://dev.azure.com/Smidig/Testdokumentasjon/_build",
            "https://dev.azure.com/Smidig/Testdokumentasjon/_settings/repositories?repo=M2lbE2eTests", "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests",
            "https://dev.azure.com/Smidig/Testdokumentasjon/_build?view=folders&newPipeline=true"));
        HeadlessE2eService.Links(@"C:\repo").VariableGroups.Should().BeNull();

        HeadlessE2eService.Fix("Kunne ikke sende grenen: kontoen din har ikke skrivetilgang (Contribute) til M2lbE2eTests.", links).Href.Should().Be(links.RepositorySettings);
        HeadlessE2eService.Fix("Kunne ikke sende grenen: git er ikke logget inn mot Azure DevOps.", links).Href.Should().Be(links.Repository);
    }

    // ── Sjekk oppsettet ───────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_setup_check_reads_only_what_it_can_without_asking_and_names_the_variables()
    {
        _f.Store.Update(s => s with { RepositoryUrl = "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests" });
        _service.SaveSettings(new("https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests", "main", "M2lbE2eTests", null, _f.Store.Read().Target, true,
            Identities: [new("testbruker-begrenset", "testbruker-begrenset@example.no")])).Errors.Should().BeEmpty();

        var items = _service.SetupCheck().Items.ToDictionary(i => i.Key);

        items["git"].State.Should().Be(HeadlessE2eCheckState.Ok);
        items["gcm"].Should().BeEquivalentTo(new { State = HeadlessE2eCheckState.Unknown, FixHref = "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests" });
        items["gcm"].Text.Should().Contain("Kan ikke leses uten å spørre");
        items["repository"].State.Should().Be(HeadlessE2eCheckState.Ok);
        items["testdata"].State.Should().Be(HeadlessE2eCheckState.Ok);
        items["variables"].Text.Should().Contain("E2E_TEST_PASSWORD,").And.Contain("E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET");
        items["variables"].FixHref.Should().Be("https://dev.azure.com/Smidig/Testdokumentasjon/_library?itemType=VariableGroups");
    }

    // ── Sjekk før «Godkjenn og send» ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Sending_is_closed_until_the_check_passed_for_exactly_this_preview()
    {
        var prepared = await _service.PrepareAsync(default);
        var refused = await _service.SendAsync(new(prepared.PreviewId!, "Ajay", false), default);
        refused.Sent.Should().BeFalse();
        refused.FixHref.Should().Be("/headless-e2e/review");

        var check = await _service.SendCheckAsync(prepared.PreviewId!, default);
        check.Passed.Should().BeTrue(string.Join(" ", check.Items.Select(i => $"{i.Key}:{i.State}:{i.Text}")));
        check.Items.Select(i => i.Key).Should().Equal("approved", "testdata", "secrets", "lock", "compile");
        _compiler.Calls.Should().Be(1);

        // A new preview needs a new check.
        var again = await _service.PrepareAsync(default);
        (await _service.SendAsync(new(again.PreviewId!, "Ajay", false), default)).Sent.Should().BeFalse();
    }

    /// <summary>Missing things 3.8: when dotnet or NuGet is the problem, the check says it is this machine, not the testflyt, and does not send the tester to the flows.</summary>
    [Fact]
    public async Task A_missing_dotnet_or_unreachable_NuGet_is_reported_as_this_machine_not_the_testflyt()
    {
        _compiler.Ok = false;
        _compiler.FailureText = HeadlessE2eDotnetCompiler.FailureText("error NU1301: Unable to load the service index for source https://api.nuget.org/v3/index.json.", 1);
        var prepared = await _service.PrepareAsync(default);

        var check = await _service.SendCheckAsync(prepared.PreviewId!, default);

        check.Passed.Should().BeFalse("a build that did not run is never shown as passed");
        var compile = check.Items.Single(i => i.Key == "compile");
        compile.State.Should().Be(HeadlessE2eCheckState.Problem);
        compile.Text.Should().StartWith(HeadlessE2eDotnetCompiler.NuGetUnreachable).And.Contain("NU1301", "the lines dotnet wrote are kept below the explanation");
        compile.FixText.Should().Contain("på denne maskinen").And.Contain("Testflytene trenger ingen endring");
        compile.FixHref.Should().BeNull("the flows are not where this is fixed");

        HeadlessE2eDotnetCompiler.IsMachineProblem(HeadlessE2eDotnetCompiler.DotnetMissing).Should().BeTrue();
        HeadlessE2eDotnetCompiler.FailureText("tests/Flows/X.cs(3,1): error CS1002: ; expected", 1).Should().Be("tests/Flows/X.cs(3,1): error CS1002: ; expected");
        HeadlessE2eDotnetCompiler.FailureText("", 3).Should().Be("dotnet build stoppet (kode 3).");
    }

    [Fact]
    public async Task A_compile_error_or_a_token_in_the_output_fails_the_check_and_says_where_to_fix_it()
    {
        _compiler.Ok = false;
        var prepared = await _service.PrepareAsync(default);
        var check = await _service.SendCheckAsync(prepared.PreviewId!, default);
        check.Passed.Should().BeFalse();
        check.Items.Single(i => i.Key == "compile").Should().BeEquivalentTo(new { State = HeadlessE2eCheckState.Problem, FixHref = "/headless-e2e/flows" });

        _compiler.Ok = true;
        // 2026-12-14 (missing things 3.1): Barneprofil is protected, so the token goes into its «Lag kopi» copy (generated as its own test).
        var flow = _service.Copy(HeadlessE2eSeedFlows.BarneprofilId).Flow!;
        var step = flow.Steps[0];
        var edit = new HeadlessE2eFlowEdit(flow.Name, flow.Description, flow.RequiredRole,
            [new(step.Key, step.Name, [.. step.CheckItems.Select(c => c.Enabled)], AddChecks: [new("Present", "data.barn.birkId", null, "Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJlLXZhbHVl")]),
             .. flow.Steps.Skip(1).Select(s => new HeadlessE2eStepEdit(s.Key, s.Name, [.. s.CheckItems.Select(c => c.Enabled)]))],
            [.. flow.Inputs.Select(i => new HeadlessE2eInputBinding(i.Key, i.Reference))]);
        _service.Edit(flow.FlowId, edit).Ok.Should().BeTrue();
        _service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();
        var withToken = await _service.PrepareAsync(default);
        var scanned = await _service.SendCheckAsync(withToken.PreviewId!, default);
        scanned.Passed.Should().BeFalse();
        scanned.Items.Single(i => i.Key == "secrets").Text.Should().Contain("tests/Flows/BarneprofilKopiTests.cs linje");
        scanned.Items.Should().OnlyContain(i => !i.Text.Contains("eyJhbGciOiJIUzI1NiJ9"), "a finding names the file and line, never the value");
    }

    // ── Resultater: a block names where to fix it ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_missing_identity_password_is_Blokkert_with_a_link_to_the_variable_group()
    {
        _f.Store.Update(s => s with { RepositoryUrl = "https://dev.azure.com/Smidig/Testdokumentasjon/_git/M2lbE2eTests" });
        const string fqn = "M2lbE2eTests.Flows.BarneprofilTests";
        var message = "BLOKKERT[sign-in] Identiteten «testbruker-begrenset» mangler passord: E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET er ikke satt i variabelgruppen.";
        var trx = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="1" name="pr" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Times creation="2026-12-15T03:00:00.0000000Z" start="2026-12-15T03:00:00.0000000Z" finish="2026-12-15T03:01:00.0000000Z" />
              <Results>
                <UnitTestResult executionId="e1" testId="t1" testName="{fqn}.Barneprofil" outcome="NotExecuted"><Output><ErrorInfo><Message>{SecurityElement.Escape(message)}</Message></ErrorInfo></Output></UnitTestResult>
              </Results>
              <TestDefinitions>
                <UnitTest name="{fqn}.Barneprofil" storage="m2lbe2etests.dll" id="t1"><Execution id="e1" /><TestMethod codeBase="M2lbE2eTests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="{fqn}" name="Barneprofil" /></UnitTest>
              </TestDefinitions>
              <ResultSummary outcome="Completed" />
            </TestRun>
            """;
        var import = new TestExecutionImportService([new TrxTestExecutionEvidenceProvider(TestEvidenceOptions.Default)], null!);
        var result = await _service.ImportAsync(new HeadlessE2eImportRequest("headless-e2e.trx", Convert.ToBase64String(Encoding.UTF8.GetBytes(trx))), import, default);
        result.Imported.Should().BeTrue(result.Message);

        var flow = _service.Runs()[0].Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Status.Should().Be(HeadlessE2eStatus.Blokkert);
        flow.FixHref.Should().Be("https://dev.azure.com/Smidig/Testdokumentasjon/_library?itemType=VariableGroups");
        flow.FixText.Should().Contain("variabelgruppen");
        _service.Overview().SourceGroups.SelectMany(g => g.Flows).Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).History
            .Should().Contain(h => h.Kind == "Resultat" && h.Text.Contains("Blokkert"));
    }
}
