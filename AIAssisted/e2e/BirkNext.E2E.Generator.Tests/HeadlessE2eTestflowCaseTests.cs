using System.Runtime.CompilerServices;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Generator.Tests;

/// <summary>
/// 2026-12-14 (Testflyt, D1/D2): a testflyt whose steps refer to Technical Testing cases («steg 1 = US51990-01»). The generated test names the
/// case of each step, the lock records the case ids and their content hashes, and the step kinds a case can give (an expected 403, «ikke 5xx»,
/// «felt fraværende») are generated. Golden files: <c>Golden/FromTestplanCases</c>; to accept an intended change, run once with
/// BIRKNEXT_UPDATE_GOLDEN=1 and review the golden diff.
/// </summary>
public sealed class HeadlessE2eTestflowCaseTests
{
    public static string Folder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Golden", "FromTestplanCases");

    private const string Plan = "US 51990 – Skoletjeneste via API Quality Review";
    private const string Hash1 = "1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f708192a3b4c5d6e7f809";
    private const string Hash2 = "9f8e7d6c5b4a39281706f5e4d3c2b1a09f8e7d6c5b4a39281706f5e4d3c2b1a0";

    internal static E2eFlow Flow() => new(
        FlowId: "hl-e2e:skoletjeneste-fra-testplan",
        Name: "Skoletjeneste fra testplan",
        Description: "Steg 1 er testtilfellet US51990-01 og steg 2 SN-API-11 fra testplanene; testflyten legger bare til rekkefølgen.",
        RequiredRole: "Saksbehandler med SkoleService:ViewReport",
        Classification: E2eClassification.ReadOnly,
        Inputs: [new("us51990-barn.barn-fire-anand.barnRegistreringId", "barnRegistreringId fra testtilfellet US51990-01", "{testdata:us51990-barn/barn-fire-anand/barnRegistreringId}")],
        Steps:
        [
            new(1, "US51990-01 Utdanningsforholdet er mottatt", "/api/skole", E2eStepKind.GraphQl, "POST", "/api/skole/graphql", "GetReportMonth",
                "query GetReportMonth($barnRegistreringId: UUID!, $period: String!) {\n  reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) {\n    readable\n    periodState\n  }\n}",
                """{"barnRegistreringId":"{input:us51990-barn.barn-fire-anand.barnRegistreringId}","period":"2026-11"}""",
                [],
                [
                    new(E2eCheckKind.Status, Label: "HTTP-status er 2xx"),
                    new(E2eCheckKind.NoGraphQlErrors, Label: "GraphQL-svaret har ingen feil"),
                    new(E2eCheckKind.Readable, "data.reportMonth.readable", Label: "data.reportMonth.readable er true (tilgang til posten)"),
                    new(E2eCheckKind.EqualsValue, "data.reportMonth.periodState", "LOCKED", "data.reportMonth.periodState = \"LOCKED\""),
                    new(E2eCheckKind.Absent, "data.reportMonth.personnummer", Label: "data.reportMonth.personnummer er fraværende"),
                ],
                "Testtilfelle:US51990-01"),
            new(2, "SN-API-11 Kodelistene nektes uten app-rolle", "/api/skole", E2eStepKind.Rest, "GET", "/api/skole/v1/utdanning/code-lists", null, null, null,
                [], [], "Testtilfelle:SN-API-11", Expect: new E2eExpect(E2eExpectKind.Denied, 403)),
            new(3, "Ukjent kodeliste gir aldri serverfeil", "/api/skole", E2eStepKind.Rest, "GET", "/api/skole/v1/utdanning/code-lists/ukjent", null, null, null,
                [], [], "Manual", Expect: new E2eExpect(E2eExpectKind.NotServerError)),
        ]);

    internal static IReadOnlyDictionary<string, IReadOnlyList<HeadlessE2eCaseReference>> Cases() => new Dictionary<string, IReadOnlyList<HeadlessE2eCaseReference>>
    {
        ["hl-e2e:skoletjeneste-fra-testplan"] =
        [
            new HeadlessE2eCaseReference { Step = 2, CaseId = "SN-API-11", Plan = "Skolenærvær – API-kall ende til ende", ContentHash = Hash2 },
            new HeadlessE2eCaseReference { Step = 1, CaseId = "US51990-01", Plan = Plan, ContentHash = Hash1 },
        ],
    };

    private static E2eTestDataFile Data() => new()
    {
        Environments = GoldenInput.TestData().Environments,
        Inputs = new(StringComparer.Ordinal)
        {
            ["us51990-barn.barn-fire-anand.barnRegistreringId"] = new("2efb4448-d4d3-a56b-ad13-3770b2a9f2f5", "Test Data us51990-barn › barn-fire-anand › barnRegistreringId"),
        },
    };

    private static HeadlessE2eGeneratorInput Input() => new([Flow()], Data(), HeadlessE2eGeneratorSettings.Default("2026.12.14"), Cases());

    [Fact]
    public void A_testflyt_from_testplan_cases_generates_the_golden_files()
    {
        HeadlessE2eGenerator.Validate(Input()).Should().BeEmpty("an expected refusal or «ikke 5xx» is the step's own assertion");
        var repo = HeadlessE2eGenerator.Generate(Input());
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
        expected.Select(f => f.Key).Should().Equal(HeadlessE2eGenerator.TestDataFile, "tests/Flows/SkoletjenesteFraTestplanTests.cs");
        Directory.EnumerateFiles(golden, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(golden, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal).Should().Equal(expected.Select(f => f.Key));
        foreach (var (path, content) in expected)
            System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(golden, path))).Should().Be(content, $"{path} is byte-identical to its golden file");
    }

    [Fact]
    public void The_generated_test_keeps_the_case_of_each_step()
    {
        var test = HeadlessE2eGenerator.Generate(Input()).Files["tests/Flows/SkoletjenesteFraTestplanTests.cs"];
        test.Should().Contain("// Steg 1 = testtilfelle US51990-01 (testplan «US 51990 – Skoletjeneste via API Quality Review», innhold 1a2b3c4d5e6f)")
            .And.Contain("// Steg 2 = testtilfelle SN-API-11 (testplan «Skolenærvær – API-kall ende til ende», innhold 9f8e7d6c5b4a)")
            .And.Contain("\"Testtilfelle:US51990-01\"")
            .And.Contain("Expect: new(E2eExpectKind.Denied, 403)")
            .And.Contain("Expect: new(E2eExpectKind.NotServerError)")
            .And.Contain("new(E2eCheckKind.Absent, Path: \"data.reportMonth.personnummer\"");
        test.IndexOf("// Steg 1 =", StringComparison.Ordinal).Should().BeLessThan(test.IndexOf("// Steg 2 =", StringComparison.Ordinal), "the steps are named in order");
    }

    [Fact]
    public void The_lock_records_the_referenced_case_ids_and_content_hashes_and_flows_without_references_write_nothing_new()
    {
        var repo = HeadlessE2eGenerator.Generate(Input());
        repo.Lock.Flows.Single().Cases.Should().BeEquivalentTo(
            [
                new HeadlessE2eCaseReference { Step = 1, CaseId = "US51990-01", Plan = Plan, ContentHash = Hash1 },
                new HeadlessE2eCaseReference { Step = 2, CaseId = "SN-API-11", Plan = "Skolenærvær – API-kall ende til ende", ContentHash = Hash2 },
            ], o => o.WithStrictOrdering());
        var json = repo.Files[HeadlessE2eLock.FileName];
        json.Should().Contain("\"cases\": [").And.Contain($"\"contentHash\": \"{Hash1}\"").And.Contain("\"caseId\": \"US51990-01\"");
        HeadlessE2eLock.Parse(json)!.Flows.Single().Cases!.Select(c => c.CaseId).Should().Equal("US51990-01", "SN-API-11");

        var plain = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        plain.Files[HeadlessE2eLock.FileName].Should().NotContain("\"cases\"", "a flow without case references keeps its lock bytes");
        plain.Files["tests/Flows/BarneprofilTests.cs"].Should().NotContain("= testtilfelle");
    }

    [Fact]
    public void A_flow_that_leaves_the_repository_is_shown_as_flyt_fjernet()
    {
        var before = HeadlessE2eGenerator.Generate(Input()).Lock;
        var after = HeadlessE2eGenerator.Generate(GoldenInput.Input()).Lock;
        var changes = HeadlessE2eChanges.Flows(before, after);
        changes.Should().ContainSingle(c => c.FlowId == "hl-e2e:skoletjeneste-fra-testplan").Which.Text.Should().Be("flyt fjernet");
        HeadlessE2eChanges.PullRequestDescription(changes, after, [], [], "Ajay").Should().Contain("- Skoletjeneste fra testplan (`hl-e2e:skoletjeneste-fra-testplan`): flyt fjernet");
    }

    [Fact]
    public void A_step_without_checks_and_without_an_expectation_is_still_refused()
    {
        var flow = Flow() with { Steps = [Flow().Steps[1] with { Expect = null }] };
        HeadlessE2eGenerator.ValidateFlow(flow, Data()).Should().Contain("Steg 2 har ingen sjekker.");
    }
}
