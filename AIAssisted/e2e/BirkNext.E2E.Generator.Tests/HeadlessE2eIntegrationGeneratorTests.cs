using System.Runtime.CompilerServices;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Generator.Tests;

/// <summary>
/// The input of the integration golden files: both shipped flows, the QA environment, Altinn TT02 with the approved app, and the synthetic child
/// and reporter marked for integration flows — by alias, with the names of the variables that hold their identifiers (never the identifiers).
/// </summary>
internal static class IntegrationGoldenInput
{
    public static E2eTestDataFile TestData()
    {
        var data = GoldenInput.TestData();
        return data with
        {
            Altinn = new E2eAltinnTarget("TT02", ["buf/skolenaervaer"]),
            Environments = new(StringComparer.Ordinal)
            {
                ["qa"] = data.Environments["qa"] with { Identities = new(StringComparer.Ordinal) { [HeadlessE2eSeedFlows.RestrictedIdentity] = new("testbruker-begrenset@example.no") } },
            },
            Inputs = new(data.Inputs, StringComparer.Ordinal)
            {
                [HeadlessE2eSeedFlows.ChildInput] = new("skolenaervaer-child-default", "Test Data › Altinn syntetiske barn › skolenaervaer-child-default", true, E2eIdPortenTestSettings.ChildVariable),
                [HeadlessE2eSeedFlows.ChildRegistrationInput] = new("00000000-0000-4000-8000-000000000001", "Oppsett › integrasjonsbarnets barnRegistreringId"),
                ["kode7.barnRegistreringId"] = new("f16d5680-e4f6-d899-b8fd-41e8e04e04fc", "Test Data kode67-barn › kode7 › barnRegistreringId"),
                ["kode6.barnRegistreringId"] = new("89a50460-128d-637f-4442-0a9f0ea79f25", "Test Data kode67-barn › kode6 › barnRegistreringId"),
                ["negativ.birkId"] = new("B000-0000", "Test Data negative-verdier › ukjent-barn › birkId"),
                [HeadlessE2eSeedFlows.ReporterInput] = new("skolenaervaer-reporter-default", "Test Data › Altinn syntetiske innsendere › skolenaervaer-reporter-default", true, E2eIdPortenTestSettings.ReporterVariable),
            },
        };
    }

    public static HeadlessE2eGeneratorInput Input(IReadOnlyList<E2eFlow>? flows = null, E2eTestDataFile? data = null) =>
        new(flows ?? HeadlessE2eSeedFlows.All, data ?? TestData(), HeadlessE2eGeneratorSettings.Default("2026.12.14"));

    public static string Folder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Golden", "Integration");
}

public sealed class HeadlessE2eIntegrationGeneratorTests
{
    private const string TestFile = "tests/Flows/SkolenaervaerRapportTests.cs";

    /// <summary>Byte for byte with Golden/Integration (everything outside lib/). Accept an intended change with BIRKNEXT_UPDATE_GOLDEN=1 and review the diff.</summary>
    [Fact]
    public void The_generated_repository_with_the_integration_flow_matches_the_golden_files()
    {
        var repo = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input());
        var golden = IntegrationGoldenInput.Folder();
        var expected = repo.Files.Where(f => !f.Key.StartsWith(HeadlessE2eGenerator.LibraryFolder + "/", StringComparison.Ordinal)).ToList();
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
        var onDisk = Directory.EnumerateFiles(golden, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(golden, f).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal).ToList();
        onDisk.Should().Equal(expected.Select(f => f.Key), "no golden file is missing or left over");
        foreach (var (path, content) in expected)
            System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(golden, path))).Should().Be(content, $"{path} is byte-identical to its golden file");
    }

    [Fact]
    public void The_shipped_integration_flow_is_valid_and_generates_next_to_the_read_flow()
    {
        HeadlessE2eGenerator.Validate(IntegrationGoldenInput.Input()).Should().BeEmpty();
        var files = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input()).Files;
        files.Keys.Should().Contain(["tests/Flows/BarneprofilTests.cs", TestFile, "lib/BirkNext.E2E.Runtime/Integration/E2eIntegrationRunner.cs"]);
    }

    [Fact]
    public void The_integration_test_is_category_Integrasjon_one_at_a_time_and_runs_through_the_integration_session()
    {
        var test = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input()).Files[TestFile];
        test.Should().Contain("[Trait(\"Category\", \"Integrasjon\")]").And.Contain("[Collection(\"Integrasjon\")]")
            .And.Contain("await E2eIntegrationSession.RunAsync(Flow,").And.Contain("Assert.Skip(result.SkipReason!)")
            .And.Contain("Classification: E2eClassification.ChangesData").And.Contain("Integration: new E2eIntegration(");
        foreach (var stage in HeadlessE2eSeedFlows.Skolenaervaer().Integration!.Stages)
            test.Should().Contain($"[Trait(\"BirkNextStep\", \"{stage.Number} {stage.Name}\")]");
        var read = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input()).Files["tests/Flows/BarneprofilTests.cs"];
        read.Should().NotContain("Integrasjon").And.Contain("await E2eSession.RunAsync(Flow,");
    }

    [Fact]
    public void Pull_requests_and_runs_by_hand_filter_integration_out_and_only_the_nightly_run_runs_it_with_the_IdPorten_variables()
    {
        var yaml = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input()).Files["azure-pipelines.yml"];
        yaml.Should().Contain("--filter \"Category!=Integrasjon\"").And.Contain("condition: ne(variables['Build.Reason'], 'Schedule')")
            .And.Contain("condition: eq(variables['Build.Reason'], 'Schedule')").And.Contain("cron: \"0 3 * * *\"");
        var nightly = yaml[yaml.IndexOf("Run headless E2E nightly", StringComparison.Ordinal)..];
        foreach (var variable in new[] { "IDPORTEN_TEST_CLIENT_ID", "IDPORTEN_TEST_CLIENT_SECRET", "IDPORTEN_TEST_REDIRECT_URI", "IDPORTEN_TEST_SCOPES", "IDPORTEN_TEST_REPORTER_PID", "E2E_INTEGRATION_CHILD_PID" })
            nightly.Should().Contain($"      {variable}: $({variable})");
        var pr = yaml[yaml.IndexOf("Run headless E2E (read flows", StringComparison.Ordinal)..yaml.IndexOf("Run headless E2E nightly", StringComparison.Ordinal)];
        pr.Should().NotContain("IDPORTEN_TEST_", "a PR run never gets the ID-porten TEST client");
    }

    [Fact]
    public void Even_a_repository_with_only_read_flows_gets_the_nightly_only_filter() =>
        HeadlessE2eGenerator.Generate(GoldenInput.Input()).Files["azure-pipelines.yml"].Should().Contain("--filter \"Category!=Integrasjon\"");

    [Fact]
    public void No_identifier_client_secret_or_password_reaches_any_generated_file()
    {
        var repo = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input());
        foreach (var (path, content) in repo.Files.Where(f => f.Key != HeadlessE2eLock.FileName)) // the lock holds SHA-256 hex only
        {
            content.Should().NotMatchRegex(@"(?<!\d)\d{11}(?!\d)", $"{path} holds no national identifier");
            content.Should().NotContainEquivalentOf("client_secret\":", $"{path} holds no client secret");
        }
        var data = repo.Files["testdata/qa.json"];
        data.Should().Contain("\"altinn\"").And.Contain("\"environment\": \"TT02\"").And.Contain("\"integrationFlows\": true")
            .And.Contain("\"identifierVariable\": \"E2E_INTEGRATION_CHILD_PID\"").And.Contain("skolenaervaer-child-default");
    }

    [Fact]
    public void The_lock_marks_the_integration_flow_and_lists_its_stages()
    {
        var flow = HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input()).Lock.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.SkolenaervaerId);
        flow.Category.Should().Be("Integrasjon");
        flow.Steps.Should().HaveCount(7).And.StartWith("1 Send inn rapporten i Altinn TT02");
        flow.Test.Should().Be("M2lbE2eTests.Flows.SkolenaervaerRapportTests.SkolenaervaerRapport");
        HeadlessE2eGenerator.Generate(IntegrationGoldenInput.Input()).Lock.Flows.Single(f => f.FlowId == HeadlessE2eSeedFlows.BarneprofilId).Category.Should().BeNull();
    }

    [Fact]
    public void An_ordinary_QA_child_is_refused_for_the_Start_step()
    {
        var data = IntegrationGoldenInput.TestData();
        data.Inputs[HeadlessE2eSeedFlows.ChildInput] = new("B022-0059", "Test Data qa-testbarn › anand-ordinaert › birkId");
        HeadlessE2eGenerator.Validate(IntegrationGoldenInput.Input(data: data)).Select(r => r.Text)
            .Should().Contain(t => t.Contains("«B022-0059» er et vanlig QA-barn"));
    }

    [Fact]
    public void A_child_not_marked_for_integration_flows_is_refused()
    {
        var data = IntegrationGoldenInput.TestData();
        data.Inputs[HeadlessE2eSeedFlows.ChildInput] = new("noen-andre", "Test Data", false, E2eIdPortenTestSettings.ChildVariable);
        HeadlessE2eGenerator.Validate(IntegrationGoldenInput.Input(data: data)).Select(r => r.Text)
            .Should().Contain(t => t.Contains("ikke merket for integrasjonsflyter"));
    }

    [Theory]
    [InlineData("TT02", "annen/app", "ikke godkjent")]
    [InlineData("Production", "buf/skolenaervaer", "bare inn i Altinn TT02")]
    [InlineData("AT22", "buf/skolenaervaer", "bare inn i Altinn TT02")]
    public void Only_an_approved_app_in_TT02_is_accepted(string environment, string approved, string named)
    {
        var data = IntegrationGoldenInput.TestData() with { Altinn = new E2eAltinnTarget(environment, [approved]) };
        HeadlessE2eGenerator.Validate(IntegrationGoldenInput.Input(data: data)).Select(r => r.Text).Should().Contain(t => t.Contains(named));
    }

    [Fact]
    public void Test_data_without_an_Altinn_target_refuses_an_integration_flow() =>
        HeadlessE2eGenerator.Validate(IntegrationGoldenInput.Input(data: IntegrationGoldenInput.TestData() with { Altinn = null })).Select(r => r.Text)
            .Should().Contain(t => t.Contains("ikke noe Altinn-mål"));

    [Fact]
    public void A_second_stage_that_changes_data_or_a_wait_without_limit_is_refused()
    {
        var flow = HeadlessE2eSeedFlows.Skolenaervaer();
        var stages = flow.Integration!.Stages.ToList();
        stages[1] = stages[1] with { ChangesData = true, Wait = null };
        var changed = flow with { Integration = flow.Integration with { Stages = stages } };
        var texts = HeadlessE2eGenerator.Validate(IntegrationGoldenInput.Input([changed])).Select(r => r.Text).ToList();
        texts.Should().Contain(t => t.Contains("bare det første stadiet kan starte kjeden og endre data")).And.Contain(t => t.Contains("trenger en tidsgrense"));
    }

    [Fact]
    public void The_shipped_flow_says_which_stages_cannot_be_observed_and_why()
    {
        var stages = HeadlessE2eSeedFlows.Skolenaervaer().Integration!.Stages;
        stages.Where(s => s.Observable).Select(s => s.Number).Should().Equal(1, 2, 3, 6);
        stages.Where(s => !s.Observable).Should().OnlyContain(s => !string.IsNullOrWhiteSpace(s.NotObservableReason));
        // Every reason that something is not read cites where it was checked (file:line), never a bare «finnes ikke».
        stages.Where(s => !s.Observable).Should().OnlyContain(s => System.Text.RegularExpressions.Regex.IsMatch(s.NotObservableReason!, @"\.(cs|tf|tfvars|md):\d+"));
        stages.Where(s => !s.Observable).Should().OnlyContain(s => !s.NotObservableReason!.Contains("finnes ikke"));
        // Each stage names the case of «Skolenærvær – API-kall ende til ende» it covers, in the plan's order.
        stages.Select(s => s.Covers).Should().Equal("SN-API-01 steg 1", "SN-API-01 steg 2", "SN-API-02 steg 1", "SN-API-02 steg 2", "SN-API-05", "SN-API-06 steg 2", "SN-API-08 steg 3");
    }

    [Fact]
    public void MU_is_seen_as_the_download_confirmation_on_the_Altinn_instance_with_the_Terraform_poll_interval_as_its_limit()
    {
        var mu = HeadlessE2eSeedFlows.Skolenaervaer().Integration!.Stages.Single(s => s.Number == 3);
        mu.Observer.Should().Be(E2eStageObserver.AltinnDownloadConfirmed);
        mu.Identity.Should().Be(E2eIdentity.IdPortenTestReporter);
        mu.Wait!.Assumed.Should().BeFalse("the limit comes from Terraform, not a guess");
        mu.Wait.Seconds.Should().Be(900, "the 10-minute poll in QA plus 5 minutes margin");
        mu.Wait.Source.Should().StartWith("Fra Terraform (pollingintervall)").And.Contain("vars_samhandling_qa.tfvars:52");
    }

    [Fact]
    public void The_receiver_is_confirmed_only_indirectly_by_the_report_read_and_Bufdata_is_not_implemented()
    {
        var stages = HeadlessE2eSeedFlows.Skolenaervaer().Integration!.Stages;
        stages.Single(s => s.Number == 4).ConfirmedBy.Should().Be(6);
        var bufdata = stages.Single(s => s.Number == 7);
        bufdata.Observer.Should().Be(E2eStageObserver.NotImplemented);
        bufdata.Implemented.Should().BeFalse();
        bufdata.NotObservableReason.Should().StartWith("Ikke implementert ennå (bekreftet av produkteier 2026-12-14)").And.Contain("qa.tfvars:264").And.Contain("ADR-028");
    }

    [Fact]
    public void The_report_read_is_reportMonth_as_the_test_account_and_an_unreadable_child_is_a_role_block()
    {
        var read = HeadlessE2eSeedFlows.Skolenaervaer().Integration!.Stages.Single(s => s.Number == 6);
        read.Observer.Should().Be(E2eStageObserver.M2lbApi);
        read.Identity.Should().Be(E2eIdentity.TestAccount);
        read.Read!.OperationName.Should().Be("GetReportMonth");
        read.Read.Checks.Should().Contain(c => c.Kind == E2eCheckKind.Readable && c.Path == "data.reportMonth.readable");
        read.Read.Checks.Should().Contain(c => c.Kind == E2eCheckKind.NotEmpty && c.Path == "data.reportMonth.reports");
        E2eReadOnlyRule.Violation(read.Read).Should().BeNull();
    }

    [Fact]
    public void The_read_part_of_the_plan_is_an_ordinary_read_flow_on_the_US_51990_children()
    {
        var flow = HeadlessE2eSeedFlows.SkolenaervaerLesing();
        flow.Classification.Should().Be(E2eClassification.ReadOnly);
        flow.Integration.Should().BeNull();
        flow.Inputs.Should().OnlyContain(i => i.TestDataReference.StartsWith("{testdata:us51990-barn/"));
        HeadlessE2eSeedFlows.ReadFlows.Select(f => f.FlowId).Should().Contain(HeadlessE2eSeedFlows.SkolenaervaerReadId);
    }
}
