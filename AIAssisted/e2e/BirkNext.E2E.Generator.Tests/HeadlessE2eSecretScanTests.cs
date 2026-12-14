using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using FluentAssertions;
using Xunit;

namespace BirkNext.E2E.Generator.Tests;

public sealed class HeadlessE2eSecretScanTests
{
    private static IEnumerable<string> Accounts(E2eTestDataFile data) => HeadlessE2eSecretScan.TestAccounts(data);

    [Fact]
    public void The_generated_repositories_have_no_findings()
    {
        var read = HeadlessE2eGenerator.Generate(GoldenInput.Input(HeadlessE2eSeedFlows.ReadFlows));
        HeadlessE2eSecretScan.Scan(read.Files, Accounts(GoldenInput.TestData())).Should().BeEmpty();
        var all = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input());
        HeadlessE2eSecretScan.Scan(all.Files, Accounts(IntegrationGoldenInput.TestData())).Should().BeEmpty();
    }

    [Theory]
    [InlineData("var t = \"eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJ4In0.c2lnbmF0dXJl\";", "token (JWT)")]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz012345", "token (Bearer)")]
    [InlineData("password = Hemmelig123!", "passord eller hemmelighet")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----", "privat nøkkel")]
    [InlineData("\"fnr\": \"05859497324\"", "fødselsnummer (11 siffer)")]
    [InlineData("// ring ola.nordmann@example.org", "e-postadresse som ikke er en testkonto")]
    [InlineData("new(\"B022-0059\")", "BirkId utenfor testdata/qa.json")]
    [InlineData("\"04cc7cef-923b-39a9-c5cc-e9b681bef83a\"", "id (GUID) utenfor testdata/qa.json")]
    public void Each_kind_is_found_and_the_finding_never_carries_the_value(string line, string kind)
    {
        var findings = HeadlessE2eSecretScan.Scan(new Dictionary<string, string> { ["tests/Flows/XTests.cs"] = "// header\n" + line + "\n" }, ["testbruker01@example.no"]);
        findings.Should().ContainSingle(f => f.Kind == kind && f.Line == 2 && f.File == "tests/Flows/XTests.cs");
        findings.Select(f => f.File + f.Kind).Should().NotContain(t => t.Contains(line.Trim()));
    }

    [Fact]
    public void Test_data_may_hold_BirkIds_and_GUIDs_and_variable_references_are_not_secrets()
    {
        var files = new Dictionary<string, string>
        {
            [HeadlessE2eGenerator.TestDataFile] = "\"value\": \"B022-0059\",\n\"value\": \"04cc7cef-923b-39a9-c5cc-e9b681bef83a\"\n",
            ["azure-pipelines.yml"] = "      E2E_TEST_PASSWORD: $(E2E_TEST_PASSWORD)\n      E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET: $(E2E_TEST_PASSWORD_TESTBRUKER_BEGRENSET)\n",
            ["README.md"] = "testbruker01@example.no\n",
        };
        HeadlessE2eSecretScan.Scan(files, ["testbruker01@example.no"]).Should().BeEmpty();
    }
}
