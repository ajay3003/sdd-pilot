using System.Runtime.CompilerServices;
using System.Text.Json;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Generator.Tests;

/// <summary>
/// Saved real calls as AQR «Real calls» keeps them for the QA child B022-0059 (Test Data qa-testbarn › anand-ordinaert). The response values are
/// what M2LB QA answers for that synthetic child; nothing here is called.
/// </summary>
internal static class SavedCallFixtures
{
    public const string BirkId = "B022-0059";

    /// <summary>A JSON fixture with @BIRKID@ / @BARNID@ filled in.</summary>
    public static string V(string text) => text.Replace("@BIRKID@", BirkId).Replace("@BARNID@", BarnId);
    public const string BarnId = "04cc7cef-923b-39a9-c5cc-e9b681bef83a";
    public static readonly DateTimeOffset SavedAt = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    public static HeadlessE2eRecordedCall Gql(string id, string op, string area, string document, string variables, string response, string type = "Query",
        int status = 200, bool values = true, DateTimeOffset? savedAt = null, string method = "POST") =>
        new(id, op, method, $"/api/{area}/graphql", $"/api/{area}", $"/api/{area}/graphql", $"{method} /api/{area}/graphql {op}", [], type, op, document, variables, status, response, values,
            savedAt ?? SavedAt, ["Hovedsaksbehandler", "Saksbehandler"]);

    public static HeadlessE2eRecordedCall Rest(string id, string method, string path, string template, string response, int status = 200, IReadOnlyList<HeadlessE2eRecordedField>? query = null) =>
        new(id, $"{method} {template}", method, path, "/api/" + path.Split('/')[2], template, $"{method} {template} ", query ?? [], "None", null, null, null, status, response, true,
            SavedAt, ["Hovedsaksbehandler"]);

    public const string SearchBarnDocument = """
        query SearchBarn($criteria: BarnSearchCriteriaInput!) {
          searchBarn(criteria: $criteria) {
            results {
              barnRegistreringId
              birkId
            }
            totalCount
          }
        }
        """;

    public const string GetBarnDocument = """
        query GetBarn($barnId: UUID!) {
          barn: getBarn(barnRegistreringId: $barnId) {
            barnRegistreringId
            birkId
            name
            barnStatusTypeId
            barnTypeId
          }
        }
        """;

    public const string TjenesterDocument = """
        query GetTjenesterForBarn($barnId: UUID!) {
          tjenesterForBarn: tjenesterForBarn(barnId: $barnId) {
            id
            tjenesteName
          }
        }
        """;

    public static HeadlessE2eRecordedCall SearchBarn(bool values = true) => Gql("call-search", "SearchBarn", "person", SearchBarnDocument,
        V("""{"criteria":{"birkId":"@BIRKID@"}}"""),
        V("""{"data":{"searchBarn":{"results":[{"barnRegistreringId":"@BARNID@","birkId":"@BIRKID@"}],"totalCount":1}}}"""), values: values);

    public static HeadlessE2eRecordedCall GetBarn() => Gql("call-barn", "GetBarn", "person", GetBarnDocument,
        V("""{"barnId":"@BARNID@"}"""),
        V("""{"data":{"barn":{"barnRegistreringId":"@BARNID@","birkId":"@BIRKID@","name":"M2LB Ajaybarn Anand","barnStatusTypeId":1,"barnTypeId":2}}}"""));

    public static HeadlessE2eRecordedCall Tjenester() => Gql("call-tjenester", "GetTjenesterForBarn", "tjeneste", TjenesterDocument,
        V("""{"barnId":"@BARNID@"}"""),
        """{"data":{"tjenesterForBarn":[{"id":"7d1c2a40-5b7e-4c1f-9e2a-0f3b6c8d9e10","tjenesteName":"Hjemmebasert tiltak"}]}}""");

    public static HeadlessE2eRecordedCall Mutation() => Gql("call-mutation", "LagreNotat", "person", "mutation LagreNotat($input: NotatInput!) { lagreNotat(input: $input) { id } }",
        V("""{"input":{"barnId":"@BARNID@","tekst":"x"}}"""), """{"data":{"lagreNotat":{"id":"1"}}}""", type: "Mutation");

    /// <summary>The Test Data candidates BirkNext offers for the child row «anand-ordinaert» of «qa-testbarn».</summary>
    public static IReadOnlyList<HeadlessE2eTestDataCandidate> TestData() =>
    [
        new("{testdata:qa-testbarn/anand-ordinaert/birkId}", "qa-testbarn/anand-ordinaert", "birkId", "Test Data qa-testbarn › anand-ordinaert › birkId", BirkId, true),
        new("{testdata:qa-testbarn/anand-ordinaert/navn}", "qa-testbarn/anand-ordinaert", "navn", "Test Data qa-testbarn › anand-ordinaert › navn", "M2LB Ajaybarn Anand", true),
        new("{testdata:qa-testbarn/anand-ordinaert/barnRegistreringId}", "qa-testbarn/anand-ordinaert", "barnRegistreringId", "Test Data qa-testbarn › anand-ordinaert › barnRegistreringId", BarnId, true),
    ];

    public static HeadlessE2eProposal BarnOgTjenester() =>
        HeadlessE2eFlowProposer.Propose("hl-e2e:barn-og-tjenester", "Barn og tjenester", [SearchBarn(), GetBarn(), Tjenester()], TestData());

    public static E2eTestDataFile DataFor(E2eFlow flow) => new()
    {
        Environments = GoldenInput.TestData().Environments,
        Inputs = new(GoldenInput.TestData().Inputs.Where(i => flow.Inputs.Any(f => f.Key == i.Key)).ToDictionary(i => i.Key, i => i.Value), StringComparer.Ordinal),
    };
}

public sealed class HeadlessE2eFlowProposerTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Saved_calls_become_ordered_steps_with_a_variable_from_an_earlier_response_and_a_Test_Data_input()
    {
        var proposal = SavedCallFixtures.BarnOgTjenester();

        proposal.Refused.Should().BeEmpty();
        var draft = proposal.Flow!;
        draft.Steps.Select(s => s.Step.OperationName).Should().Equal("SearchBarn", "GetBarn", "GetTjenesterForBarn");
        draft.Classification.Should().Be(E2eClassification.ReadOnly);
        draft.RequiredRole.Should().Be("Hovedsaksbehandler", "the role every chosen call was made with");

        draft.Inputs.Should().ContainSingle().Which.Should().Be(new E2eInput("child.birkId", "Test Data qa-testbarn › anand-ordinaert › birkId", "{testdata:qa-testbarn/anand-ordinaert/birkId}"));
        draft.Steps[0].Step.VariablesJson.Should().Be("""{"criteria":{"birkId":"{input:child.birkId}"}}""");
        draft.Steps[0].Step.Captures.Should().Equal(new E2eCapture("barnRegistreringId", "data.searchBarn.results[0].barnRegistreringId"));
        draft.Steps[1].Step.VariablesJson.Should().Be("""{"barnId":"{var:barnRegistreringId}"}""");
        draft.Steps[2].Step.VariablesJson.Should().Be("""{"barnId":"{var:barnRegistreringId}"}""");
        draft.Steps.Select(s => s.SourceCallId).Should().Equal("call-search", "call-barn", "call-tjenester");
        draft.Steps.Should().OnlyContain(s => s.Step.Origin == "SavedCall:" + s.SourceCallId && s.SourceFingerprint!.Length == 64 && s.SourceSavedAt == SavedCallFixtures.SavedAt);
    }

    [Fact]
    public void The_proposed_checks_are_status_errors_same_entity_and_shape_never_a_recorded_value()
    {
        var draft = SavedCallFixtures.BarnOgTjenester().Flow!;
        string Checks(int i) => string.Join(" | ", draft.Steps[i].Checks.Select(c => $"{(c.Enabled ? "+" : "-")}{c.Check.Kind}:{c.Check.Path}={c.Check.Expected}"));

        Checks(0).Should().Be("+Status:= | +NoGraphQlErrors:= | +NotEmpty:data.searchBarn.results= | +NotEmpty:data.searchBarn.results[0].barnRegistreringId= | "
            + "+EqualsValue:data.searchBarn.results[0].birkId={input:child.birkId} | +Present:data.searchBarn.totalCount=");
        Checks(1).Should().Be("+Status:= | +NoGraphQlErrors:= | +EqualsValue:data.barn.barnRegistreringId={var:barnRegistreringId} | +EqualsValue:data.barn.birkId={input:child.birkId} | "
            + "+Present:data.barn.name= | +Present:data.barn.barnStatusTypeId= | +Present:data.barn.barnTypeId=");
        Checks(2).Should().Be("+Status:= | +NoGraphQlErrors:= | +IsArray:data.tjenesterForBarn=");
        draft.Steps[1].Checks.Single(c => c.Check.Path == "data.barn.barnRegistreringId").Check.Describe().Should().Be("samme barnRegistreringId som i steg 1");

        var flow = draft.ToFlow();
        flow.Steps.SelectMany(s => s.Checks).Where(c => c.Expected is not null)
            .Should().OnlyContain(c => c.Expected!.StartsWith("{var:") || c.Expected.StartsWith("{input:"), "a check compares with a variable or Test Data, never a recorded value");
        var text = JsonSerializer.Serialize(flow, Json);
        text.Should().NotContain(SavedCallFixtures.BirkId).And.NotContain(SavedCallFixtures.BarnId).And.NotContain("M2LB Ajaybarn Anand").And.NotContain("Hjemmebasert",
            "recorded ids, names and other response values never enter the flow");
        HeadlessE2eGenerator.ValidateFlow(flow, SavedCallFixtures.DataFor(flow)).Should().BeEmpty("the proposal can be generated as it is");
    }

    [Fact]
    public void Calls_that_change_data_are_refused_with_the_reason_and_a_GraphQL_query_sent_as_POST_is_a_read()
    {
        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X",
        [
            SavedCallFixtures.SearchBarn(),
            SavedCallFixtures.Mutation(),
            SavedCallFixtures.Rest("rest-post", "POST", "/api/person/v1/barn", "/api/person/v1/barn", "{}"),
            SavedCallFixtures.Rest("rest-put", "PUT", "/api/person/v1/barn/1", "/api/person/v1/barn/{id}", "{}"),
            SavedCallFixtures.Rest("rest-patch", "PATCH", "/api/person/v1/barn/1", "/api/person/v1/barn/{id}", "{}"),
            SavedCallFixtures.Rest("rest-delete", "DELETE", "/api/person/v1/barn/1", "/api/person/v1/barn/{id}", "{}"),
            SavedCallFixtures.Gql("sneaky", "Hidden", "person", "mutation Hidden { slett { id } }", "{}", "{}", type: "Query"),
        ], SavedCallFixtures.TestData());

        proposal.Flow!.Steps.Should().ContainSingle().Which.Step.Method.Should().Be("POST", "a GraphQL query sent as POST only reads");
        proposal.Refused.Select(r => r.CallId).Should().Equal("call-mutation", "rest-post", "rest-put", "rest-patch", "rest-delete", "sneaky");
        proposal.Refused[0].Reason.Should().Contain("GraphQL-mutation endrer data");
        proposal.Refused[1].Reason.Should().Be("POST endrer data. Bare GET (og GraphQL query) kan være med i en testflyt som bare leser.");
        proposal.Refused[4].Reason.Should().StartWith("DELETE endrer data");
        proposal.Refused[5].Reason.Should().Contain("mutation", "a mutation in the document is refused whatever the capture said");
    }

    [Fact]
    public void A_call_that_failed_is_refused_and_no_flow_is_proposed_when_nothing_is_left()
    {
        var failed = SavedCallFixtures.Gql("call-403", "GetBarn", "person", SavedCallFixtures.GetBarnDocument, "{}", "{}", status: 403);
        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X", [failed], SavedCallFixtures.TestData());

        proposal.Flow.Should().BeNull();
        proposal.Refused.Should().ContainSingle().Which.Reason.Should().Be("Kallet svarte 403 da det ble lagret. Velg et kall som lyktes.");
    }

    [Fact]
    public void A_REST_path_id_from_an_earlier_response_is_a_variable_and_secrets_never_enter_the_flow()
    {
        var rest = SavedCallFixtures.Rest("rest-hendelser", "GET", $"/api/hendelse/v1/barn/{SavedCallFixtures.BarnId}/hendelser", "/api/hendelse/v1/barn/{id}/hendelser",
            SavedCallFixtures.V("""[{"id":"e1","barnId":"@BARNID@","opprettet":"2026-12-01T10:00:00Z"}]"""),
            query: [new("page", "1"), new("access_token", "abc"), new("sig", "x", true), new("q", "a b")]);
        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X", [SavedCallFixtures.SearchBarn(), rest], SavedCallFixtures.TestData());

        var step = proposal.Flow!.Steps[1].Step;
        step.Path.Should().Be("/api/hendelse/v1/barn/{var:barnRegistreringId}/hendelser?page=1&q={input:verdi.1}");
        step.Kind.Should().Be(E2eStepKind.Rest);
        proposal.Notes.Should().Contain(n => n.Contains("«access_token»")).And.Contain(n => n.Contains("«sig»"));
        proposal.Flow.Steps[1].Checks.Select(c => c.Check.Kind).Should().Contain(E2eCheckKind.IsArray, "the response was a list; its items' values are not checked");
        JsonSerializer.Serialize(proposal.Flow, Json).Should().NotContain("abc").And.NotContain("2026-12-01T10:00:00Z", "a recorded timestamp is never an expected value");
    }

    [Fact]
    public void A_token_typed_into_a_GraphQL_document_refuses_the_call()
    {
        var jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.c2lnbmF0dXJl";
        var call = SavedCallFixtures.Gql("call-token", "Who", "person", $"query Who {{ who(token: \"{jwt}\") {{ id }} }}", "{}", """{"data":{"who":{"id":"1"}}}""");

        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X", [call], SavedCallFixtures.TestData());

        proposal.Flow.Should().BeNull();
        proposal.Refused.Should().ContainSingle().Which.Reason.Should().Contain("token");
    }

    [Fact]
    public void An_id_that_comes_from_neither_an_earlier_answer_nor_Test_Data_is_dropped_and_must_be_bound()
    {
        var unknown = SavedCallFixtures.Gql("call-other", "GetBarn", "person", SavedCallFixtures.GetBarnDocument, """{"barnId":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"}""", """{"data":{"barn":null}}""");

        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X", [unknown], SavedCallFixtures.TestData());

        var draft = proposal.Flow!;
        draft.Steps[0].Step.VariablesJson.Should().Be("""{"barnId":"{input:verdi.1}"}""");
        draft.Inputs.Should().ContainSingle().Which.Should().Be(new E2eInput("verdi.1", "Verdi i steg 1 (variables.barnId) – velg Test Data", ""));
        proposal.Notes.Should().Contain(n => n.Contains("velg Test Data for «verdi.1»"));
        JsonSerializer.Serialize(draft, Json).Should().NotContain("aaaaaaaa-bbbb");
        HeadlessE2eGenerator.ValidateFlow(draft.ToFlow(), new E2eTestDataFile()).Should().Contain("Testdata mangler «verdi.1». Sjekk Test Data-referansen.");
    }

    [Fact]
    public void A_value_BirkNext_hid_when_capturing_is_never_kept_and_a_hidden_value_in_a_document_refuses_the_call()
    {
        var hiddenVariable = SavedCallFixtures.Gql("call-hidden", "GetBarn", "person", SavedCallFixtures.GetBarnDocument, """{"barnId":"•••••• secret"}""", """{"data":{"barn":null}}""");
        var hiddenInDocument = SavedCallFixtures.Gql("call-doc", "Who", "person", "query Who { who(key: \"[REDACTED]\") { id } }", "{}", """{"data":{"who":{"id":"1"}}}""");

        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X", [hiddenVariable, hiddenInDocument], SavedCallFixtures.TestData());

        proposal.Flow!.Steps.Should().ContainSingle().Which.Step.VariablesJson.Should().Be("""{"barnId":"{input:verdi.1}"}""");
        JsonSerializer.Serialize(proposal.Flow, Json).Should().NotContain("secret").And.NotContain("\\u2022");
        proposal.Refused.Should().ContainSingle().Which.Reason.Should().Contain("skjult verdi");
    }

    [Fact]
    public void Calls_saved_without_values_give_no_variables_and_say_why()
    {
        var proposal = HeadlessE2eFlowProposer.Propose("hl-e2e:x", "X", [SavedCallFixtures.SearchBarn(values: false)], SavedCallFixtures.TestData());

        proposal.Flow!.Steps[0].Step.Captures.Should().BeEmpty();
        proposal.Notes.Should().Contain(n => n.Contains("ble lagret uten verdier"));
        proposal.Flow.Steps[0].Step.VariablesJson.Should().Be("""{"criteria":{"birkId":"{input:verdi.1}"}}""", "an id is never kept, even when its source is unknown");
    }

    [Fact]
    public void The_fingerprint_ignores_values_and_spacing_but_sees_a_changed_operation()
    {
        var a = SavedCallFixtures.GetBarn();
        var spaced = a with { Document = a.Document!.Replace("\n", "\n\n  ") + " # a comment", VariablesJson = """{"barnId":"other"}""" };
        var literal = a with { Document = a.Document!.Replace("getBarn(barnRegistreringId: $barnId)", "getBarn(barnRegistreringId: \"x\")") };
        var literal2 = a with { Document = a.Document!.Replace("getBarn(barnRegistreringId: $barnId)", "getBarn(barnRegistreringId: \"y\")") };
        var changed = a with { Document = a.Document!.Replace("barnTypeId", "barnTypeId\n    kjonn") };

        HeadlessE2eFlowProposer.Fingerprint(spaced).Should().Be(HeadlessE2eFlowProposer.Fingerprint(a));
        HeadlessE2eFlowProposer.Fingerprint(literal).Should().Be(HeadlessE2eFlowProposer.Fingerprint(literal2));
        HeadlessE2eFlowProposer.Fingerprint(changed).Should().NotBe(HeadlessE2eFlowProposer.Fingerprint(a));
        HeadlessE2eFlowProposer.Fingerprint(a with { Query = [new("page", "1")] }).Should().NotBe(HeadlessE2eFlowProposer.Fingerprint(a));
    }

    [Fact]
    public void Proposing_twice_gives_the_same_flow()
    {
        JsonSerializer.Serialize(SavedCallFixtures.BarnOgTjenester(), Json).Should().Be(JsonSerializer.Serialize(SavedCallFixtures.BarnOgTjenester(), Json));
    }

    [Fact]
    public void A_draft_generates_only_its_enabled_checks_and_used_inputs_and_numbers_the_steps_in_order()
    {
        var draft = SavedCallFixtures.BarnOgTjenester().Flow!;
        var edited = draft with
        {
            Steps = [draft.Steps[2], draft.Steps[0] with { Checks = [.. draft.Steps[0].Checks.Select(c => c with { Enabled = c.Check.Kind == E2eCheckKind.Status })] }],
            Inputs = [.. draft.Inputs, new E2eInput("unused", "x", "{testdata:a/b/c}")],
        };

        var flow = edited.ToFlow();
        flow.Steps.Select(s => (s.Number, s.OperationName)).Should().Equal((1, "GetTjenesterForBarn"), (2, "SearchBarn"));
        flow.Steps[1].Checks.Should().Equal(new E2eCheck(E2eCheckKind.Status));
        flow.Inputs.Select(i => i.Key).Should().Equal("child.birkId");
        HeadlessE2eGenerator.ValidateFlow(flow, SavedCallFixtures.DataFor(flow)).Should().Contain("Steg 1 bruker variabelen «barnRegistreringId» før et steg har hentet den.",
            "moving a step before the one that captures its variable is caught");
        edited.ContentHash().Should().NotBe(draft.ContentHash());
    }
}

/// <summary>
/// The golden files for a flow made from saved calls («Barn og tjenester»: SearchBarn → GetBarn → GetTjenesterForBarn), compared byte for byte.
/// To accept an intended change, run once with BIRKNEXT_UPDATE_GOLDEN=1 and review the golden diff.
/// </summary>
public sealed class HeadlessE2eSavedCallGoldenTests
{
    public static string Folder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Golden", "FromSavedCalls");

    [Fact]
    public void A_flow_from_saved_calls_generates_the_golden_files()
    {
        var flow = SavedCallFixtures.BarnOgTjenester().Flow!.ToFlow();
        var repo = HeadlessE2eGenerator.Generate(new HeadlessE2eGeneratorInput([flow], SavedCallFixtures.DataFor(flow), HeadlessE2eGeneratorSettings.Default("2026.12.14")));
        var expected = repo.Files.Where(f => f.Key.StartsWith("tests/Flows/", StringComparison.Ordinal) || f.Key == HeadlessE2eGenerator.TestDataFile).ToList();
        var golden = Folder();

        if (Environment.GetEnvironmentVariable("BIRKNEXT_UPDATE_GOLDEN") == "1")
        {
            if (Directory.Exists(golden)) Directory.Delete(golden, true);
            foreach (var (path, content) in expected)
            {
                var file = Path.Combine(golden, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, System.Text.Encoding.UTF8.GetBytes(content));
            }
        }

        expected.Select(f => f.Key).Should().Equal(HeadlessE2eGenerator.TestDataFile, "tests/Flows/BarnOgTjenesterTests.cs");
        Directory.EnumerateFiles(golden, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(golden, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal).Should().Equal(expected.Select(f => f.Key));
        foreach (var (path, content) in expected)
            System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(golden, path))).Should().Be(content, $"{path} is byte-identical to its golden file");
        repo.Lock.Flows.Single().Should().BeEquivalentTo(new { FlowId = "hl-e2e:barn-og-tjenester", Test = "M2lbE2eTests.Flows.BarnOgTjenesterTests.BarnOgTjenester" });
        repo.Files["testdata/qa.json"].Should().Contain("\"child.birkId\"").And.NotContain("barnRegistreringId", "only the inputs the generated flows use are exported");
    }
}
