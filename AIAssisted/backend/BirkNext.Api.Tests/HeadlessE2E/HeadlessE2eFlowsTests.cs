using System.Security;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.Seeding;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using BirkNext.HeadlessE2E;
using BirkNext.LocalHttpsProxy;
using BirkNext.Seeding;
using FluentAssertions;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// 2026-12-14 Headless E2E phase 2 «Flyter»: saved real calls (AQR › Real calls, written to a local store here — nothing is sent anywhere) become a
/// proposed flow with variables, Test Data inputs (B022-0059 from «qa-testbarn») and checks; flows are edited, approved and only approved flows
/// are generated (to the fixture's local bare repository); a newer saved call with another operation makes a flow «Utdatert»; «Barneprofil» is a
/// seeded flow under the seeding rule; results are mapped for every flow.
/// </summary>
public sealed class HeadlessE2eFlowsTests : IDisposable
{
    private const string BirkId = "B022-0059";
    private const string BarnId = "04cc7cef-923b-39a9-c5cc-e9b681bef83a";
    private static readonly DateTimeOffset Saved = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
    private readonly HeadlessE2eFixture _f = new();

    public void Dispose() => _f.Dispose();

    // ── Saved calls as the proxy keeps them (values on; the sign-in masked, a cookie kept as a masked header) ─────────────────────

    private static ObservedBody Body(string json) => new() { Kind = ObservedBodyKind.Json, Text = json, ValuesShown = true, JsonValid = true };

    private static SavedCall Gql(string id, string op, string area, string document, string variables, string response, GraphQlOperationType type = GraphQlOperationType.Query,
        DateTimeOffset? at = null) => new()
    {
        Id = id, ProfileId = "qa", Name = op, SavedAt = at ?? Saved, Group = RealCallGrouping.GraphQl, SubGroup = RealCallGrouping.ApiName($"/api/{area}"),
        Call = new ObservedCall
        {
            Id = "obs-" + id, Method = "POST", Host = "m2lb-qa.example.no", Path = $"/api/{area}/graphql", Url = $"https://m2lb-qa.example.no/api/{area}/graphql", ValuesShown = true,
            RequestHeaders = [new("Authorization", "Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0.c2ln", true), new("Cookie", "session=abc123", true)], BearerSent = true,
            GraphQlOperationType = type, GraphQlOperationName = op, GraphQlQuery = document, GraphQlVariables = Body(variables),
            StatusCode = 200, ResponseBody = Body(response), SignedInRoles = ["Hovedsaksbehandler"],
        },
    };

    private static SavedCall SearchBarn() => Gql("s-search", "SearchBarn", "person",
        "query SearchBarn($criteria: BarnSearchCriteriaInput!) { searchBarn(criteria: $criteria) { results { barnRegistreringId birkId } totalCount } }",
        "{\"criteria\":{\"birkId\":\"" + BirkId + "\"}}", "{\"data\":{\"searchBarn\":{\"results\":[{\"barnRegistreringId\":\"" + BarnId + "\",\"birkId\":\"" + BirkId + "\"}],\"totalCount\":1}}}");

    private const string GetBarnDocument = "query GetBarn($barnId: UUID!) { barn: getBarn(barnRegistreringId: $barnId) { barnRegistreringId birkId name } }";

    private static SavedCall GetBarn(string id = "s-barn", string document = GetBarnDocument, DateTimeOffset? at = null) => Gql(id, "GetBarn", "person", document,
        $$"""{"barnId":"{{BarnId}}"}""", "{\"data\":{\"barn\":{\"barnRegistreringId\":\"" + BarnId + "\",\"birkId\":\"" + BirkId + "\",\"name\":\"M2LB Ajaybarn Anand\"}}}", at: at);

    private static SavedCall Tjenester() => Gql("s-tjenester", "GetTjenesterForBarn", "tjeneste",
        "query GetTjenesterForBarn($barnId: UUID!) { tjenesterForBarn(barnId: $barnId) { id tjenesteName } }",
        $$"""{"barnId":"{{BarnId}}"}""", """{"data":{"tjenesterForBarn":[]}}""");

    private static SavedCall Mutation() => Gql("s-mutation", "LagreNotat", "person", "mutation LagreNotat($input: NotatInput!) { lagreNotat(input: $input) { id } }",
        """{"input":{"tekst":"x"}}""", """{"data":{"lagreNotat":{"id":"1"}}}""", GraphQlOperationType.Mutation);

    private static SavedCall StaticFile() => new()
    {
        Id = "s-js", ProfileId = "qa", Name = "GET /_framework/blazor.webassembly.js", SavedAt = Saved,
        Call = new ObservedCall { Id = "obs-js", Method = "GET", Path = "/_framework/blazor.webassembly.js", StatusCode = 200 },
    };

    /// <summary>A service over <paramref name="calls"/> saved for «qa» (a fresh store, so the saved times are exactly the ones given).</summary>
    private HeadlessE2eService With(params SavedCall[] calls)
    {
        var folder = Path.Combine(_f.Root, "app-data", "api-quality-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "saved-calls.json"), JsonSerializer.Serialize(calls.ToList(), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        return new HeadlessE2eService(_f.Store, _f.Writer, _f.TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true), _f.Clock,
            new SavedCallStore(folder));
    }

    private static HeadlessE2eFlowView Propose(HeadlessE2eService service, string name = "Barn og tjenester", params string[] ids)
    {
        var result = service.Propose(new HeadlessE2eProposeRequest(name, ids.Length > 0 ? ids : ["s-search", "s-barn", "s-tjenester"]));
        result.Created.Should().BeTrue(result.Message);
        return result.Flow!;
    }

    private static HeadlessE2eFlowEdit EditOf(HeadlessE2eFlowView flow) =>
        new(flow.Name, flow.Description, flow.RequiredRole, [.. flow.Steps.Select(s => new HeadlessE2eStepEdit(s.Key, s.Name, [.. s.CheckItems.Select(c => c.Enabled)]))],
            [.. flow.Inputs.Select(i => new HeadlessE2eInputBinding(i.Key, i.Reference))]);

    // ── Seeded Barneprofil ────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Barneprofil_is_a_protected_seeded_approved_flow_that_cannot_be_edited_or_deleted_and_Lag_kopi_gives_an_editable_draft()
    {
        var flow = _f.Service.FlowViews().Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId);
        flow.Should().BeEquivalentTo(new { FlowId = HeadlessE2eSeedFlows.BarneprofilId, Seeded = true, Protected = true, State = HeadlessE2eFlowState.Godkjent, Source = "SourceCode", SourceText = "Forslag fra kode" });
        flow.ApprovedBy.Should().Be(HeadlessE2eFlowSeeds.ApprovedBy);
        flow.ApproveBlockedReason.Should().Contain("felles");

        var edit = EditOf(flow) with { Name = "Barneprofil (lest)" };
        _f.Service.Edit(flow.FlowId, edit).Problems.Should().ContainSingle().Which.Should().Contain("Lag kopi");
        _f.Service.Approve(flow.FlowId, new HeadlessE2eApproveRequest("Testeren")).Ok.Should().BeFalse("a protected flow keeps BirkNext's approval");
        _f.Service.Delete(flow.FlowId).Should().BeFalse("a protected flow is never deleted");
        var source = new HeadlessE2eFlowSeedSource(_f.Store, _f.Clock);
        var set = (await source.SetsAsync(new SeedScope(), default)).Single();
        set.Should().BeEquivalentTo(new { Source = SeedSources.HeadlessE2eFlows, Items = 4, Missing = 0, Edited = 0 }, "Barneprofil, Skolenærvær lesing, Kode 6 og 7 synlighet and Skolenærvær rapport are shipped");

        var copy = _f.Service.Copy(flow.FlowId);
        copy.Flow!.Should().BeEquivalentTo(new { Name = "Barneprofil (kopi)", Protected = false, Seeded = false, State = HeadlessE2eFlowState.Utkast });
        _f.Service.Edit(copy.Flow.FlowId, EditOf(copy.Flow) with { RequiredRole = "Leder" }).Ok.Should().BeTrue("the copy is the person's own flow");
        _f.Service.FlowView(HeadlessE2eSeedFlows.BarneprofilId)!.RequiredRole.Should().Be("Hovedsaksbehandler", "the protected flow is unchanged");
    }

    [Fact]
    public void A_protected_flow_missing_from_the_store_comes_back_on_the_next_read()
    {
        _f.Service.FlowViews();
        _f.Store.Update(s => s with { Flows = [.. s.Flows.Where(f => f.SeedId != HeadlessE2eSeedFlows.BarneprofilId)] });

        _f.Service.FlowViews().Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).Should().BeEquivalentTo(new { Protected = true, State = HeadlessE2eFlowState.Godkjent },
            "a protected flow is always there, like a protected testplan (add missing)");
    }

    [Fact]
    public void A_Barneprofil_from_before_it_was_protected_becomes_protected_and_a_persons_changes_are_kept_as_their_own_flow()
    {
        _f.Service.FlowViews();
        _f.Store.Update(s => s with
        {
            Flows = [.. s.Flows.Select(f => f.SeedId == HeadlessE2eSeedFlows.BarneprofilId ? f with { Protected = false, Draft = f.Draft with { RequiredRole = "Leder" } } : f)],
        });

        var flows = _f.Service.FlowViews();
        flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).Should().BeEquivalentTo(new { Name = "Barneprofil", RequiredRole = "Hovedsaksbehandler", Protected = true, State = HeadlessE2eFlowState.Godkjent });
        flows.Single(f => f.Name == "Barneprofil (egen versjon)").Should().BeEquivalentTo(new { RequiredRole = "Leder", Protected = false, Seeded = false, State = HeadlessE2eFlowState.Utkast },
            "the person's edit is kept, never approved silently under another name");
        _f.Service.FlowViews().Should().HaveCount(flows.Count, "the upgrade happens once");
    }

    [Fact]
    public async Task Reset_puts_the_shipped_flows_back_and_keeps_the_flows_a_person_made()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        Propose(service);
        var read = service.FlowView(HeadlessE2eSeedFlows.SkolenaervaerReadId)!;
        service.Edit(read.FlowId, EditOf(read) with { RequiredRole = "Leder" }).Ok.Should().BeTrue();
        var copy = service.Copy(HeadlessE2eSeedFlows.BarneprofilId).Flow!;

        await new HeadlessE2eFlowSeedSource(_f.Store, _f.Clock).RunAsync(HeadlessE2eFlowSeedSource.Key, SeedAction.ResetToDefault, new SeedScope(), "tester", default);

        var flows = service.FlowViews();
        flows.Select(f => f.Name).Should().BeEquivalentTo(["Barneprofil", "Skolenærvær lesing", "Kode 6 og 7 synlighet", "Skolenærvær rapport", "Barn og tjenester", "Barneprofil (kopi)"]);
        flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.SkolenaervaerReadId).RequiredRole.Should().Be(read.RequiredRole);
        flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).Should().BeEquivalentTo(new { RequiredRole = "Hovedsaksbehandler", Protected = true, State = HeadlessE2eFlowState.Godkjent });
        flows.Single(f => f.FlowId == copy.FlowId).Protected.Should().BeFalse();
    }

    // ── Saved calls → proposed flow ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_saved_calls_of_the_QA_environment_are_offered_without_the_apps_own_files_and_a_mutation_says_why_it_cannot_be_used()
    {
        var view = With(SearchBarn(), Mutation(), StaticFile()).SavedCalls();

        view.EnvironmentName.Should().Be("M2LB QA");
        view.Calls.Select(c => c.Id).Should().BeEquivalentTo(["s-search", "s-mutation"]);
        view.Calls.Single(c => c.Id == "s-search").Should().BeEquivalentTo(new { Group = "GraphQL", SubGroup = "Person", Method = "POST", Refusal = (string?)null });
        view.Calls.Single(c => c.Id == "s-mutation").Refusal.Should().Contain("GraphQL-mutation endrer data");

        _f.Store.Update(s => s with { Target = null });
        With(SearchBarn()).SavedCalls().Problem.Should().Contain("Velg et QA-miljø som aktivt i Target Environments");
    }

    [Fact]
    public void Saved_calls_become_a_draft_with_a_variable_a_Test_Data_input_and_checks_and_no_token_cookie_or_recorded_value_is_kept()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester(), Mutation());

        var result = service.Propose(new HeadlessE2eProposeRequest("Barn og tjenester", ["s-search", "s-mutation", "s-barn", "s-tjenester"]));

        result.Created.Should().BeTrue(result.Message);
        result.Refused.Should().ContainSingle().Which.Should().BeEquivalentTo(new { CallId = "s-mutation", Name = "LagreNotat" });
        var flow = result.Flow!;
        flow.Should().BeEquivalentTo(new { FlowId = "hl-e2e:barn-og-tjenester", Source = "SavedCalls", SourceText = "Lagrede kall", State = HeadlessE2eFlowState.Utkast, Seeded = false,
            RequiredRole = "Hovedsaksbehandler", ApprovedBy = "Ikke godkjent" });
        flow.Steps.Select(s => s.Name).Should().Equal("SearchBarn", "GetBarn", "GetTjenesterForBarn");
        flow.Inputs.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Key = "child.birkId", Reference = "{testdata:qa-testbarn/anand-ordinaert/birkId}", Value = BirkId });
        flow.Variables.Should().ContainSingle().Which.Should().BeEquivalentTo(new HeadlessE2eVariableView("barnRegistreringId", 1, "SearchBarn",
            "data.searchBarn.results[0].barnRegistreringId",
            ["Steg 2 «GetBarn»: variables.barnId, sjekken «samme barnRegistreringId som i steg 1»", "Steg 3 «GetTjenesterForBarn»: variables.barnId"]));
        flow.Steps[1].CheckItems.Should().Contain(c => c.Text == "samme barnRegistreringId som i steg 1" && c.Enabled);
        flow.Steps[0].SourceCall.Should().StartWith("SearchBarn (lagret ");
        flow.Problems.Should().BeEmpty();
        flow.ApproveBlockedReason.Should().BeNull();

        var state = File.ReadAllText(Path.Combine(_f.Store.Folder, "state.json"));
        state.Should().NotContain(BarnId).And.NotContain("Bearer").And.NotContain("eyJ").And.NotContain("session=").And.NotContain("Authorization").And.NotContain("M2LB Ajaybarn",
            "the stored flow keeps no sign-in, cookie, header or recorded value");
    }

    [Fact]
    public void When_every_call_changes_data_no_flow_is_made_and_the_reason_is_given()
    {
        var result = With(Mutation()).Propose(new HeadlessE2eProposeRequest("Lagre", ["s-mutation"]));

        result.Created.Should().BeFalse();
        result.Message.Should().Contain("Ingen av kallene");
        result.Refused.Single().Reason.Should().Contain("Bare spørringer (query)");
        _f.Service.FlowViews().Select(f => f.FlowId).Should().BeEquivalentTo([HeadlessE2eSeedFlows.BarneprofilId, HeadlessE2eSeedFlows.SkolenaervaerReadId, HeadlessE2eSeedFlows.Kode67Id, HeadlessE2eSeedFlows.SkolenaervaerId], "only the seeded flows");
    }

    [Fact]
    public void A_name_that_gives_the_same_test_name_as_another_flow_is_refused()
    {
        With(SearchBarn()).Propose(new HeadlessE2eProposeRequest("barneprofil", ["s-search"])).Message.Should().Contain("finnes allerede");
    }

    // ── Edit and approve ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Steps_can_be_renamed_reordered_and_removed_checks_turned_off_and_an_input_bound_to_other_Test_Data()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        var flow = Propose(service);
        var edit = EditOf(flow);
        var search = edit.Steps[0] with { Name = "Finn barnet", Checks = [.. edit.Steps[0].Checks.Select((_, i) => i == 0)] };
        var other = service.TestDataOptions().Single(o => o.Reference == "{testdata:qa-testbarn/anand-k1/birkId}");

        var result = service.Edit(flow.FlowId, edit with { Name = "Barn og tjenester (kort)", Steps = [search, edit.Steps[2]], Inputs = [new("child.birkId", other.Reference)] });

        result.Ok.Should().BeTrue(string.Join(" ", result.Problems));
        var view = result.Flow!;
        view.Steps.Select(s => (s.Number, s.Name)).Should().Equal((1, "Finn barnet"), (2, "GetTjenesterForBarn"));
        view.Steps[0].Checks.Should().Equal("HTTP-status er 2xx");
        view.Steps[0].CheckItems.Count(c => !c.Enabled).Should().BeGreaterThan(0, "a check turned off is still listed and can be turned on again");
        view.Inputs.Single().Value.Should().Be("B026-0791", "the input now reads another child in Test Data");
        view.Name.Should().Be("Barn og tjenester (kort)");
        view.FlowId.Should().Be("hl-e2e:barn-og-tjenester", "the FlowId stays when the flow is renamed (it carries to the TRX result)");

        service.Edit(flow.FlowId, edit with { Steps = [] }).Problems.Should().Contain("En testflyt må ha minst ett steg. Slett testflyten i stedet.");
        service.Edit(flow.FlowId, edit with { Steps = [new("ukjent", "x", [])] }).Ok.Should().BeFalse();
        service.Edit(flow.FlowId, edit with { Inputs = [new("child.birkId", "{testdata:finnes/ikke/her}")] }).Problems.Should().Contain("Velg en verdi fra Test Data for «child.birkId».");
    }

    [Fact]
    public void A_step_moved_before_the_step_that_captures_its_variable_cannot_be_approved()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        var flow = Propose(service);
        var edit = EditOf(flow);

        var moved = service.Edit(flow.FlowId, edit with { Steps = [edit.Steps[1], edit.Steps[0], edit.Steps[2]] }).Flow!;

        moved.Problems.Should().Contain(p => p.Contains("bruker variabelen «barnRegistreringId» før et steg har hentet den"));
        moved.ApproveBlockedReason.Should().NotBeNull();
        service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeFalse();
    }

    [Fact]
    public void An_input_without_Test_Data_blocks_approval_until_it_is_bound()
    {
        var unknown = Gql("s-other", "GetBarn", "person", GetBarnDocument, """{"barnId":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"}""", """{"data":{"barn":null}}""");
        var service = With(unknown);
        var flow = Propose(service, "Annet barn", "s-other");

        flow.Inputs.Single().Should().BeEquivalentTo(new { Key = "verdi.1", Reference = "", Value = (string?)null });
        flow.Problems.Should().Contain("Velg Test Data for «verdi.1» (Verdi i steg 1 (variables.barnId) – velg Test Data).");
        flow.Notes.Should().Contain(n => n.Contains("velg Test Data for «verdi.1»"));
        service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeFalse();

        var bound = service.Edit(flow.FlowId, EditOf(flow) with { Inputs = [new("verdi.1", "{testdata:qa-testbarn/anand-ordinaert/barnRegistreringId}")] }).Flow!;
        bound.Problems.Should().BeEmpty();
        service.Approve(flow.FlowId, new("Ajay")).Flow!.State.Should().Be(HeadlessE2eFlowState.Godkjent);
    }

    [Fact]
    public async Task Only_approved_flows_are_generated_and_the_others_are_named_with_the_reason()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        var flow = Propose(service);

        var draftOnly = await service.PrepareAsync(default);
        draftOnly.Files.Select(f => f.Path).Should().Contain("tests/Flows/BarneprofilTests.cs").And.NotContain("tests/Flows/BarnOgTjenesterTests.cs");
        draftOnly.NotGenerated.Should().Equal("Skolenærvær lesing: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Kode 6 og 7 synlighet: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Skolenærvær rapport: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Barn og tjenester: Utkast – godkjenn testflyten under Testflyter for å generere den.");

        service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();
        var approved = await service.PrepareAsync(default);
        approved.State.Should().Be(HeadlessE2ePrepareState.Ready, approved.Message);
        approved.NotGenerated.Should().Equal(["Skolenærvær lesing: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Kode 6 og 7 synlighet: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Skolenærvær rapport: Utkast – godkjenn testflyten under Testflyter for å generere den."], "only Barneprofil is approved on delivery");
        var test = approved.Files.Single(f => f.Path == "tests/Flows/BarnOgTjenesterTests.cs");
        test.Diff.Should().Contain("[Trait(\"BirkNextFlowId\", \"hl-e2e:barn-og-tjenester\")]").And.Contain("{var:barnRegistreringId}").And.NotContain(BarnId);
        approved.Files.Single(f => f.Path == "testdata/qa.json").Diff.Should().Contain("child.birkId").And.Contain(BirkId);
    }

    // ── Utdatert ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_newer_saved_call_with_another_operation_makes_the_flow_Utdatert_until_it_is_approved_again()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        var flow = Propose(service);
        service.Approve(flow.FlowId, new("Ajay")).Ok.Should().BeTrue();

        // Same values, other spacing: not a change. Another field in the document: a change.
        With(SearchBarn(), GetBarn(), Tjenester(), GetBarn("s-barn-2", GetBarnDocument.Replace("{ ", "{\n  "), Saved.AddHours(2)))
            .FlowView(flow.FlowId)!.State.Should().Be(HeadlessE2eFlowState.Godkjent);
        var later = With(SearchBarn(), GetBarn(), Tjenester(), GetBarn("s-barn-3", GetBarnDocument.Replace("name", "name kjonn"), Saved.AddDays(1)));

        var outdated = later.FlowView(flow.FlowId)!;
        outdated.State.Should().Be(HeadlessE2eFlowState.Utdatert);
        outdated.StateReason.Should().Contain("Steg 2 «GetBarn»: operasjonen er endret i et nyere lagret kall");
        later.NotGenerated().Should().Equal("Skolenærvær lesing: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Kode 6 og 7 synlighet: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Skolenærvær rapport: Utkast – godkjenn testflyten under Testflyter for å generere den.", "Barn og tjenester: Utdatert – godkjenn testflyten under Testflyter for å generere den.");

        // Never approved silently over a changed operation: refused until «Oppdater fra nyeste kall» has shown the difference.
        later.Approve(flow.FlowId, new("Ajay")).Message.Should().Be("Oppdater fra nyeste kall først.");
        var diff = later.RefreshPreview(flow.FlowId);
        diff.CanRefresh.Should().BeTrue();
        diff.Steps.Should().ContainSingle(st => st.Changed).Which.NewText.Should().Contain("kjonn");
        diff.Steps.Single(st => st.Changed).OldText.Should().NotContain("kjonn");
        var refreshed = later.Refresh(flow.FlowId);
        refreshed.Flow!.State.Should().Be(HeadlessE2eFlowState.Utkast, "a refreshed flow is a draft until it is approved again");
        refreshed.Flow.Notes.Should().Contain(n => n.StartsWith("Oppdatert fra nyeste kall", StringComparison.Ordinal) && n.Contains("«GetBarn»"));
        later.Approve(flow.FlowId, new("Ajay")).Flow!.State.Should().Be(HeadlessE2eFlowState.Godkjent);
    }

    // ── Resultater for every flow ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Results_are_mapped_per_flow_and_step_for_a_flow_made_from_saved_calls()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        var flow = Propose(service);
        service.Approve(flow.FlowId, new("Ajay"));
        string Line(int n, E2eOutcome o) => E2eMarkers.StepLine(flow.FlowId, new E2eStepResult(n, $"Steg {n}", o, "200 OK"));
        var trx = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="1" name="agent" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Times creation="2026-12-15T03:00:00.0000000Z" start="2026-12-15T03:00:00.0000000Z" finish="2026-12-15T03:00:09.0000000Z" />
              <Results>
                <UnitTestResult executionId="e1" testId="t1" testName="M2lbE2eTests.Flows.BarnOgTjenesterTests.BarnOgTjenester" outcome="Failed"><Output><StdOut>{SecurityElement.Escape(string.Join("\n", Line(1, E2eOutcome.Passed), Line(2, E2eOutcome.Failed), Line(3, E2eOutcome.NotRun)))}</StdOut><ErrorInfo><Message>Steg 2 feilet.</Message></ErrorInfo></Output></UnitTestResult>
              </Results>
              <TestDefinitions>
                <UnitTest name="M2lbE2eTests.Flows.BarnOgTjenesterTests.BarnOgTjenester" storage="m2lbe2etests.dll" id="t1"><Execution id="e1" /><TestMethod codeBase="M2lbE2eTests.dll" adapterTypeName="executor://xunit/VsTestRunner3/netcore/" className="M2lbE2eTests.Flows.BarnOgTjenesterTests" name="BarnOgTjenester" /></UnitTest>
              </TestDefinitions>
              <ResultSummary outcome="Completed" />
            </TestRun>
            """;
        var import = new TestExecutionImportService([new TrxTestExecutionEvidenceProvider(TestEvidenceOptions.Default)], null!);

        var result = await service.ImportAsync(new HeadlessE2eImportRequest("headless-e2e.trx", Convert.ToBase64String(Encoding.UTF8.GetBytes(trx))), import, default);

        result.Imported.Should().BeTrue(result.Message);
        var mapped = result.Run!.Flows.Single(f => f.FlowId == flow.FlowId);
        mapped.Status.Should().Be(HeadlessE2eStatus.Feilet);
        mapped.Steps.Select(s => s.Status).Should().Equal(HeadlessE2eStatus.Bestatt, HeadlessE2eStatus.Feilet, HeadlessE2eStatus.IkkeKjort);
        result.Run.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).Message.Should().Be(HeadlessE2eResultMapper.NotInFile);

        var listed = service.FlowViews();
        listed.Single(f => f.FlowId == flow.FlowId).LastResult.Should().Be(HeadlessE2eStatus.Feilet);
        listed.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).LastResult.Should().BeNull("a flow that is not in any imported file was never run — never shown greener");
    }

    [Fact]
    public void A_stored_flow_survives_a_restart()
    {
        var service = With(SearchBarn(), GetBarn(), Tjenester());
        var flow = Propose(service);

        var again = new HeadlessE2eStore(_f.Store.Folder).Read().Flows.Single(f => f.Draft.FlowId == flow.FlowId);

        again.Draft.ToFlow().Should().BeEquivalentTo(_f.Store.Read().Flows.Single(f => f.Draft.FlowId == flow.FlowId).Draft.ToFlow());
        again.Draft.Steps[0].Checks.Should().HaveCount(flow.Steps[0].CheckItems.Count);
        again.Origin.Should().Be(HeadlessE2eFlowOrigin.SavedCalls);
    }
}
