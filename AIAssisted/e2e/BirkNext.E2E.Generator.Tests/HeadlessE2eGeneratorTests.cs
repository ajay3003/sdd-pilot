using System.Runtime.CompilerServices;
using BirkNext.E2E.Generator;
using BirkNext.E2E.Runtime;
using FluentAssertions;

namespace BirkNext.E2E.Generator.Tests;

/// <summary>The input every golden file of M2lbE2eTests is made from: the shipped read flow «Barneprofil» and the QA child B022-0059 from Test Data «qa-testbarn».
/// The shipped integration flow has its own golden folder (<see cref="IntegrationGoldenInput"/>).</summary>
internal static class GoldenInput
{
    public static E2eTestDataFile TestData() => new()
    {
        Environments = new(StringComparer.Ordinal)
        {
            ["qa"] = new("QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no", "testbruker01@example.no"),
        },
        Inputs = new(StringComparer.Ordinal)
        {
            ["child.birkId"] = new("B022-0059", "Test Data qa-testbarn › anand-ordinaert › birkId"),
            ["child.barnRegistreringId"] = new("04cc7cef-923b-39a9-c5cc-e9b681bef83a", "Test Data qa-testbarn › anand-ordinaert › barnRegistreringId"),
            ["skole.rapportBarn"] = new("72386de9-a127-b606-488b-004e5b573b9e", "Test Data us51990-barn › barn-rapport › barnRegistreringId"),
            ["skole.rapportPeriode"] = new("2026-11", "Test Data us51990-barn › barn-rapport › periode"),
            ["skole.manglerBarn"] = new("2efb4448-d4d3-a56b-ad13-3770b2a9f2f5", "Test Data us51990-barn › barn-fire-anand › barnRegistreringId"),
            ["skole.manglerPeriode"] = new("2026-11", "Test Data us51990-barn › barn-fire-anand › periode"),
        },
    };

    public static HeadlessE2eGeneratorInput Input(IReadOnlyList<E2eFlow>? flows = null, E2eTestDataFile? data = null) =>
        new(flows ?? [HeadlessE2eSeedFlows.Barneprofil()], data ?? TestData(), HeadlessE2eGeneratorSettings.Default("2026.12.14"));

    public static string Folder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "Golden", "M2lbE2eTests");
    public static string RuntimeFolder([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "BirkNext.E2E.Runtime"));
}

public sealed class HeadlessE2eGeneratorGoldenTests
{
    /// <summary>
    /// The generated repository is compared byte for byte with the golden files (everything outside lib/; lib/ is compared with the library's
    /// own source below, and its hashes are in the golden lock file). To accept an intended change, run once with BIRKNEXT_UPDATE_GOLDEN=1
    /// and review the golden diff.
    /// </summary>
    [Fact]
    public void The_generated_repository_matches_the_golden_files()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var golden = GoldenInput.Folder();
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
    public void The_layout_is_tests_testdata_lib_lock_pipeline()
    {
        var files = HeadlessE2eGenerator.Generate(GoldenInput.Input()).Files.Keys.ToList();
        files.Should().Contain(["tests/Flows/BarneprofilTests.cs", "tests/M2lbE2eTests.csproj", "testdata/qa.json", "birknext.lock.json", "azure-pipelines.yml", "README.md",
            "lib/BirkNext.E2E.Runtime/BirkNext.E2E.Runtime.csproj", "lib/BirkNext.E2E.Runtime/E2eRunner.cs", "lib/BirkNext.E2E.Runtime/SignIn/E2eHiddenSignIn.cs"]);
        files.Should().NotContain(f => f.Contains("/bin/") || f.Contains("/obj/") || f.Contains("Tests/E2e") || f.EndsWith("nuget.config", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Generating_twice_gives_byte_identical_files()
    {
        var a = HeadlessE2eGenerator.Generate(GoldenInput.Input(HeadlessE2eSeedFlows.ReadFlows)).Files;
        var b = HeadlessE2eGenerator.Generate(GoldenInput.Input(HeadlessE2eSeedFlows.ReadFlows.Reverse().ToList())).Files;
        b.Should().Equal(a);
        a.Values.Should().OnlyContain(c => !c.Contains('\r') && c.EndsWith('\n'), "LF only, one final newline");
    }

    [Fact]
    public void Every_generated_file_starts_with_the_do_not_edit_marking()
    {
        foreach (var (path, content) in HeadlessE2eGenerator.Generate(GoldenInput.Input()).Files)
            content.Split('\n').Take(3).Should().Contain(l => l.Contains(HeadlessE2eGenerator.Header), path);
    }

    [Fact]
    public void Every_test_carries_its_flow_id_and_one_trait_per_step()
    {
        var test = HeadlessE2eGenerator.Generate(GoldenInput.Input()).Files["tests/Flows/BarneprofilTests.cs"];
        test.Should().Contain("[Trait(\"BirkNextFlowId\", \"hl-e2e:barneprofil\")]");
        foreach (var step in HeadlessE2eSeedFlows.Barneprofil().Steps) test.Should().Contain($"[Trait(\"BirkNextStep\", \"{step.Number} {step.Name}\")]");
        test.Should().Contain("Assert.Skip(result.SkipReason!)", "a blocked flow is a dynamic skip with its BLOKKERT[cause] reason");
    }

    [Fact]
    public void The_library_is_copied_as_source_with_a_hash_per_file_in_the_lock()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var runtime = GoldenInput.RuntimeFolder();
        var sources = Directory.EnumerateFiles(runtime, "*.cs", SearchOption.AllDirectories).Append(Path.Combine(runtime, "BirkNext.E2E.Runtime.csproj"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(f => (Path: HeadlessE2eGenerator.LibraryFolder + "/" + Path.GetRelativePath(runtime, f).Replace(Path.DirectorySeparatorChar, '/'), Text: HeadlessE2eGenerator.Lf(File.ReadAllText(f))))
            .ToList();

        repo.Lock.Library.Files.Keys.Should().BeEquivalentTo(sources.Select(s => s.Path), "exactly the library's own files: no tests, no bin/obj");
        foreach (var (path, text) in sources)
        {
            var copied = repo.Files[path];
            copied.Should().EndWith(text.TrimEnd('\n') + "\n", $"{path} is the library's own source");
            copied.Split('\n')[0].Should().Contain(HeadlessE2eGenerator.Header).And.Contain("Copied from BirkNext.E2E.Runtime 0.1.0 (BirkNext 2026.12.14)");
            repo.Lock.Library.Files[path].Should().Be(HeadlessE2eLock.Hash(copied));
        }
        repo.Lock.Library.Version.Should().Be("0.1.0 (BirkNext 2026.12.14)");
        repo.Files["tests/M2lbE2eTests.csproj"].Should().Contain("<ProjectReference Include=\"../lib/BirkNext.E2E.Runtime/BirkNext.E2E.Runtime.csproj\" />")
            .And.NotContain("PackageReference Include=\"BirkNext.E2E.Runtime\"", "no package feed in the proof of concept");
    }

    [Fact]
    public void The_test_project_uses_the_latest_xunit_v3_and_the_lock_records_the_versions()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var project = repo.Files["tests/M2lbE2eTests.csproj"];
        project.Should().Contain("<PackageReference Include=\"xunit.v3\" Version=\"4.0.4\" />")
            .And.Contain("<PackageReference Include=\"xunit.runner.visualstudio\" Version=\"4.0.2\" />")
            .And.Contain("<PackageReference Include=\"Microsoft.NET.Test.Sdk\" Version=\"18.13.0\" />")
            .And.NotContain("{{", "every template value is filled in");
        repo.Lock.TestPackages.Should().Equal(new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["Microsoft.NET.Test.Sdk"] = "18.13.0", ["xunit.runner.visualstudio"] = "4.0.2", ["xunit.v3"] = "4.0.4",
        });

        // GoldenCompile builds the golden tests with the same packages the generated project uses.
        var golden = File.ReadAllText(Path.Combine(GoldenInput.RuntimeFolder(), "..", "BirkNext.E2E.GoldenCompile", "BirkNext.E2E.GoldenCompile.csproj"));
        foreach (var (package, version) in HeadlessE2eGenerator.TestPackages)
            golden.Should().Contain($"<PackageReference Include=\"{package}\" Version=\"{version}\" />", $"GoldenCompile pins {package} like the generated project");
    }

    [Fact]
    public void The_lock_maps_the_flow_to_its_file_and_its_TRX_test_name()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var flow = repo.Lock.Flows.Single();
        flow.Should().BeEquivalentTo(new { FlowId = "hl-e2e:barneprofil", File = "tests/Flows/BarneprofilTests.cs", Test = "M2lbE2eTests.Flows.BarneprofilTests.Barneprofil" });
        flow.ContentHash.Should().Be(HeadlessE2eLock.Hash(repo.Files[flow.File]));
        repo.Lock.Files.Keys.Should().NotContain(HeadlessE2eLock.FileName).And.NotContain(k => k.StartsWith("lib/"));
        HeadlessE2eLock.Parse(repo.Files[HeadlessE2eLock.FileName]).Should().BeEquivalentTo(repo.Lock);
    }

    [Fact]
    public void The_pipeline_reads_the_password_only_from_the_secret_variable_and_publishes_the_TRX()
    {
        var files = HeadlessE2eGenerator.Generate(GoldenInput.Input()).Files;
        var yaml = files["azure-pipelines.yml"];
        yaml.Should().Contain("variables:\n  - group: M2lbE2eTests\n").And.Contain("E2E_TEST_PASSWORD: $(E2E_TEST_PASSWORD)").And.Contain("artifact: headless-e2e-trx").And.Contain("trx;LogFileName=headless-e2e.trx")
            .And.Contain("include: [ main ]").And.NotContain("NuGetAuthenticate").And.NotContain("nuget.config");
        foreach (var (path, content) in files) content.Should().NotContainEquivalentOf("password\":", $"{path} holds no password");
        files["testdata/qa.json"].Should().Contain("\"child.birkId\"").And.Contain("B022-0059").And.NotContainEquivalentOf("password");
    }
}

public sealed class HeadlessE2eGeneratorRefusalTests
{
    private static E2eFlow WithStep(Func<E2eStep, E2eStep> change)
    {
        var flow = HeadlessE2eSeedFlows.Barneprofil();
        return flow with { Steps = [change(flow.Steps[0]), .. flow.Steps.Skip(1)] };
    }

    [Fact]
    public void The_shipped_flow_is_valid() => HeadlessE2eGenerator.Validate(GoldenInput.Input()).Should().BeEmpty();

    [Fact]
    public void A_mutation_is_refused_while_the_flow_is_read_only() =>
        HeadlessE2eGenerator.Validate(GoldenInput.Input([WithStep(s => s with { Document = "mutation X { slett }" })])).Select(r => r.Text)
            .Should().Contain(t => t.Contains("mutation"));

    [Fact]
    public void A_REST_step_that_is_not_GET_is_refused() =>
        HeadlessE2eGenerator.Validate(GoldenInput.Input([WithStep(s => s with { Kind = E2eStepKind.Rest, Method = "DELETE" })])).Select(r => r.Text)
            .Should().Contain(t => t.Contains("DELETE"));

    [Fact]
    public void A_flow_that_changes_data_is_refused() =>
        HeadlessE2eGenerator.Validate(GoldenInput.Input([HeadlessE2eSeedFlows.Barneprofil() with { Classification = E2eClassification.ChangesData }])).Should().NotBeEmpty();

    [Theory]
    [InlineData("""{"criteria":{"birkId":"B022-0059"}}""", "BirkId")]
    [InlineData("""{"barnId":"04cc7cef-923b-39a9-c5cc-e9b681bef83a"}""", "GUID")]
    [InlineData("""{"fnr":"01017012345"}""", "fødselsnummer")]
    public void A_recorded_personal_identifier_is_refused(string variables, string named) =>
        HeadlessE2eGenerator.Validate(GoldenInput.Input([WithStep(s => s with { VariablesJson = variables })])).Select(r => r.Text)
            .Should().Contain(t => t.Contains(named));

    [Fact]
    public void A_variable_used_before_it_is_captured_is_refused() =>
        HeadlessE2eGenerator.Validate(GoldenInput.Input([WithStep(s => s with { VariablesJson = """{"barnId":"{var:barnId}"}""" })])).Select(r => r.Text)
            .Should().Contain(t => t.Contains("«barnId» før"));

    [Fact]
    public void An_input_missing_in_the_test_data_is_refused()
    {
        var data = GoldenInput.TestData();
        data.Inputs.Remove("child.barnRegistreringId");
        HeadlessE2eGenerator.Validate(GoldenInput.Input(data: data)).Select(r => r.Text).Should().Contain("Testdata mangler «child.barnRegistreringId». Sjekk Test Data-referansen.");
    }

    [Theory]
    [InlineData("Production", "https://m2lb-qa.example.no")]
    [InlineData("QA", "https://m2lb-prod.example.no")]
    [InlineData("Custom", "https://m2lb-qa.example.no")]
    [InlineData("", "https://m2lb-qa.example.no")]
    public void A_production_or_unknown_environment_is_refused_and_nothing_is_generated(string type, string url)
    {
        var data = GoldenInput.TestData();
        data.Environments["qa"] = new("X", type, url, url, "testbruker01@example.no");
        var input = GoldenInput.Input(data: data);

        HeadlessE2eGenerator.Validate(input).Should().Contain(r => r.FlowId == null && r.Text.StartsWith("Miljøet «qa» kan ikke brukes"));
        FluentActions.Invoking(() => HeadlessE2eGenerator.Generate(input)).Should().Throw<InvalidOperationException>();
    }
}

public sealed class HeadlessE2eDriftTests
{
    private static Dictionary<string, string> Checkout(HeadlessE2eGeneratedRepository repo) => repo.Files.ToDictionary(f => f.Key, f => f.Value.Replace("\n", "\r\n"));

    [Fact]
    public void An_untouched_repository_has_no_drift_even_with_CRLF_line_endings()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        HeadlessE2eChanges.Drift(Checkout(repo), repo.Lock).Should().BeEmpty();
    }

    [Fact]
    public void A_hand_edit_in_tests_is_Endret_utenfor_BirkNext()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var files = Checkout(repo);
        files["tests/Flows/BarneprofilTests.cs"] += "// a quick fix\n";

        HeadlessE2eChanges.Drift(files, repo.Lock).Should().Equal(new HeadlessE2eDrift("tests/Flows/BarneprofilTests.cs", HeadlessE2eDriftKind.ChangedOutsideBirkNext, false));
        HeadlessE2eChanges.Drift(files, repo.Lock)[0].Text.Should().Be("Endret utenfor BirkNext");
    }

    [Fact]
    public void A_hand_edit_in_the_copied_library_is_found_exactly_like_one_in_tests()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var files = Checkout(repo);
        files["lib/BirkNext.E2E.Runtime/E2eRunner.cs"] = files["lib/BirkNext.E2E.Runtime/E2eRunner.cs"].Replace("StepTimeout = TimeSpan.FromSeconds(30)", "StepTimeout = TimeSpan.FromSeconds(300)");
        files.Remove("lib/BirkNext.E2E.Runtime/E2eSession.cs");

        HeadlessE2eChanges.Drift(files, repo.Lock).Should().Equal(
            new HeadlessE2eDrift("lib/BirkNext.E2E.Runtime/E2eRunner.cs", HeadlessE2eDriftKind.ChangedOutsideBirkNext, true),
            new HeadlessE2eDrift("lib/BirkNext.E2E.Runtime/E2eSession.cs", HeadlessE2eDriftKind.RemovedOutsideBirkNext, true));
    }

    [Fact]
    public void The_teams_own_files_are_not_drift()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var files = Checkout(repo);
        files["docs/notes.md"] = "ours";
        HeadlessE2eChanges.Drift(files, repo.Lock).Should().BeEmpty();
    }

    [Fact]
    public void The_first_generation_has_no_lock_and_no_drift() =>
        HeadlessE2eChanges.Drift(new Dictionary<string, string> { ["README.md"] = "x" }, null).Should().BeEmpty();

    [Fact]
    public void Flow_changes_are_added_changed_removed_or_unchanged_by_content_hash()
    {
        var first = HeadlessE2eGenerator.Generate(GoldenInput.Input()).Lock;
        HeadlessE2eChanges.Flows(null, first).Single().Kind.Should().Be(HeadlessE2eChangeKind.Added);
        HeadlessE2eChanges.Flows(first, first).Single().Kind.Should().Be(HeadlessE2eChangeKind.Unchanged);

        var changed = HeadlessE2eGenerator.Generate(GoldenInput.Input([HeadlessE2eSeedFlows.Barneprofil() with { RequiredRole = "Saksbehandler" }])).Lock;
        HeadlessE2eChanges.Flows(first, changed).Single().Kind.Should().Be(HeadlessE2eChangeKind.Changed);

        var other = HeadlessE2eSeedFlows.Barneprofil() with { FlowId = "hl-e2e:annen", Name = "Annen" };
        var replaced = HeadlessE2eGenerator.Generate(GoldenInput.Input([other])).Lock;
        HeadlessE2eChanges.Flows(first, replaced).Select(c => (c.FlowId, c.Kind)).Should().Equal(("hl-e2e:annen", HeadlessE2eChangeKind.Added), ("hl-e2e:barneprofil", HeadlessE2eChangeKind.Removed));
    }

    [Fact]
    public void File_changes_list_removed_files_of_a_removed_flow_and_group_the_library()
    {
        var first = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        var other = HeadlessE2eGenerator.Generate(GoldenInput.Input([HeadlessE2eSeedFlows.Barneprofil() with { FlowId = "hl-e2e:annen", Name = "Annen" }]));

        var changes = HeadlessE2eChanges.Files(first.Files, first.Lock, other.Files);

        changes.Should().Contain(new HeadlessE2eFileChange("tests/Flows/BarneprofilTests.cs", HeadlessE2eChangeKind.Removed, false));
        changes.Should().Contain(new HeadlessE2eFileChange("tests/Flows/AnnenTests.cs", HeadlessE2eChangeKind.Added, false));
        changes.Where(c => c.InLibrary).Should().OnlyContain(c => c.Kind == HeadlessE2eChangeKind.Unchanged);
    }

    [Fact]
    public void The_pull_request_title_and_description_name_flows_versions_drift_and_the_approver()
    {
        var repo = HeadlessE2eGenerator.Generate(GoldenInput.Input());
        HeadlessE2eChanges.PullRequestTitle(1, "2026.12.14").Should().Be("Headless E2E: 1 flyt oppdatert (BirkNext 2026.12.14)");
        HeadlessE2eChanges.PullRequestTitle(3, "2026.12.14").Should().Be("Headless E2E: 3 flyter oppdatert (BirkNext 2026.12.14)");

        var text = HeadlessE2eChanges.PullRequestDescription(HeadlessE2eChanges.Flows(null, repo.Lock), repo.Lock,
            [new("tests/Flows/BarneprofilTests.cs", HeadlessE2eDriftKind.ChangedOutsideBirkNext, false)], HeadlessE2eChanges.Files(new Dictionary<string, string>(), null, repo.Files), "Ajay");

        text.Should().Contain("godkjent i BirkNext av Ajay").And.Contain("- Barneprofil (`hl-e2e:barneprofil`): lagt til").And.Contain("Generator: 0.1.0")
            .And.Contain("BirkNext.E2E.Runtime 0.1.0 (BirkNext 2026.12.14), kopiert til `lib/BirkNext.E2E.Runtime/`").And.Contain("`tests/Flows/BarneprofilTests.cs`: Endret utenfor BirkNext");
    }
}
