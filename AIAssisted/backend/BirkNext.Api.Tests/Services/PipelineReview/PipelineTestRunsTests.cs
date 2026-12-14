using BirkNext.Api.Services.PipelineReview;
using BirkNext.Api.Services.SourceAnalysis.Evidence;
using BirkNext.PipelineReview;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.PipelineReview.PipelineReviewFixtures;

namespace BirkNext.Api.Tests.Services.PipelineReview;

/// <summary>
/// 2026-12-14 (test-lead audit: Pipeline Review only said «runs unit tests (dotnet test)»; an Aspire validation pipeline failed with exit code 5
/// because «dotnet test --report-trx» over the .slnx also ran the E2E project, which has no TRX extension). Which tests each pipeline really runs,
/// on a synthetic module shaped like that one: Aspire.slnx with Aspire.Tests (TRX extension), Aspire.E2ETests (no TRX extension, opt-in
/// M2LB_RUN_E2E=1 in its test code), an AppHost and a library; global.json selects Microsoft.Testing.Platform.
/// </summary>
public sealed class PipelineTestRunsTests
{
    private const string TestsProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" />
            <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="2.0.0" />
            <PackageReference Include="xunit.v3" Version="3.0.0" />
          </ItemGroup>
        </Project>
        """;

    private const string E2EProject = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" />
            <PackageReference Include="xunit.v3" Version="3.0.0" />
          </ItemGroup>
        </Project>
        """;

    private const string E2ETest = """
        namespace Demo.E2E;
        /// The whole stack starts here, so it is opt-in: <c>M2LB_RUN_E2E=1</c>.
        public sealed class ChainTests
        {
            [Fact]
            public async Task Chain()
            {
                Assert.SkipUnless(Environment.GetEnvironmentVariable("M2LB_RUN_E2E") == "1",
                    "Starts the whole stack. Set M2LB_RUN_E2E=1 to run it.");
                if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOT") == "1") { }
                await Task.CompletedTask;
            }
        }
        """;

    private const string Slnx = """
        <Solution>
          <Project Path="Aspire.Extensions/Aspire.Extensions.csproj" />
          <Project Path="Aspire.Tests/Aspire.Tests.csproj" />
          <Project Path="Aspire/Aspire.csproj" />
          <Project Path="Aspire.E2ETests/Aspire.E2ETests.csproj" />
          <Folder Name="/Elsewhere/">
            <Project Path="../Other/src/Other.Web/Other.Web.csproj" />
          </Folder>
        </Solution>
        """;

    /// <summary>The validation pipeline: restore + build the solution, then <paramref name="testStep"/>, then (optionally) publish the results.</summary>
    private static string Pipeline(string testStep, string? publish = PublishStep, string extraVariables = "") => $$"""
        trigger:
          branches:
            include:
              - main
          paths:
            include:
              - Aspire/**
              - nuget.config
        pr: none
        pool:
          vmImage: ubuntu-latest
        variables:
          - name: moduleDir
            value: 'Aspire'
          - name: solution
            value: 'Aspire.slnx'
        {{extraVariables}}
        steps:
          - script: |
              set -euo pipefail
              dotnet restore $(solution)
              dotnet build $(solution) --no-restore --configuration Release
            displayName: Restore and build
            workingDirectory: $(moduleDir)
        {{testStep}}
        {{publish ?? ""}}
        """;

    private const string PublishStep = """
          - task: PublishTestResults@2
            displayName: Publish test results
            condition: succeededOrFailed()
            inputs:
              testResultsFormat: VSTest
              testResultsFiles: '$(Agent.TempDirectory)/TestResults/*.trx'
        """;

    /// <summary>Before the fix: «dotnet test» with no target in the module folder — the .slnx, so both test projects.</summary>
    private const string WholeSolution = """
          - script: |
              set -euo pipefail
              dotnet test \
                --no-build \
                --configuration Release \
                --report-trx --report-trx-filename "Aspire.Tests.trx" \
                --results-directory $(Agent.TempDirectory)/TestResults
            displayName: Run tests
            workingDirectory: $(moduleDir)
        """;

    /// <summary>After the fix: only Aspire.Tests.</summary>
    private const string ProjectOnly = """
          - script: |
              set -euo pipefail
              dotnet test --project Aspire.Tests/Aspire.Tests.csproj \
                --no-build \
                --configuration Release \
                --report-trx --report-trx-filename "Aspire.Tests.trx" \
                --results-directory $(Agent.TempDirectory)/TestResults
            displayName: Run tests
            workingDirectory: $(moduleDir)
        """;

    private static (string Path, string Content)[] Module(string pipeline, params (string Path, string Content)[] extra) =>
    [
        ("Aspire/global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }"""),
        ("Aspire/Aspire.slnx", Slnx),
        ("Aspire/Aspire/Aspire.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"""),
        ("Aspire/Aspire/AppHost.cs", "var builder = DistributedApplication.CreateBuilder(args);\nbuilder.Build().Run();\n"),
        ("Aspire/Aspire.Extensions/Aspire.Extensions.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"""),
        ("Aspire/Aspire.Tests/Aspire.Tests.csproj", TestsProject),
        ("Aspire/Aspire.Tests/ScenarioTests.cs", "namespace Demo.Tests;\npublic sealed class ScenarioTests { [Fact] public void Works() { var path = Environment.GetEnvironmentVariable(\"DCP_PATH\"); } }\n"),
        ("Aspire/Aspire.E2ETests/Aspire.E2ETests.csproj", E2EProject),
        ("Aspire/Aspire.E2ETests/ChainTests.cs", E2ETest),
        ("Aspire/.pipeline/validation.yml", pipeline),
        .. extra,
    ];

    private static PipelineReviewResult Review(params (string Path, string Content)[] files) => PipelineReviewBuilder.Build(Snapshot(files));

    private static PipelineTestRunSummary Only(PipelineReviewResult review) => review.TestRuns.Should().ContainSingle().Subject;

    private static string Plain(string text) => text.Replace("`", "");

    [Fact]
    public void The_evidence_lists_test_projects_with_framework_trx_extension_runner_and_opt_ins()
    {
        var cicd = Snapshot(Module(Pipeline(ProjectOnly))).EvidenceDomains!.CiCd;
        cicd.AnalyzerVersion.Should().Be(PipelineAnalyzer.Version).And.BeGreaterThanOrEqualTo(PipelineTestRunText.RequiredCiCdVersion);
        var tests = cicd.Projects.Single(p => p.Name == "Aspire.Tests");
        var e2e = cicd.Projects.Single(p => p.Name == "Aspire.E2ETests");
        tests.IsTest.Should().BeTrue();
        tests.Framework.Should().Be("xUnit v3");
        tests.TrxReport.Should().BeTrue();
        tests.Runner.Should().Be("Microsoft.Testing.Platform");
        tests.RunnerBasis.Should().Contain("Aspire/global.json");
        tests.OptIns.Should().BeEmpty("a variable read outside a skip is not an opt-in");
        e2e.TrxReport.Should().BeFalse();
        e2e.OptIns.Should().ContainSingle().Which.Should().Match<BirkNext.SourceDomains.TestOptInSwitch>(o => o.Variable == "M2LB_RUN_E2E" && o.Value == "1" && o.Line > 0);
        cicd.Projects.Single(p => p.Name == "Aspire").IsTest.Should().BeFalse();
        cicd.Solutions.Should().ContainSingle().Which.Projects.Should().Contain(["Aspire/Aspire.Tests/Aspire.Tests.csproj", "Aspire/Aspire.E2ETests/Aspire.E2ETests.csproj", "Other/src/Other.Web/Other.Web.csproj"]);
        var definition = cicd.Pipelines.Single();
        definition.PathVariables.Should().Contain("solution", "Aspire.slnx").And.Contain("moduleDir", "Aspire");
        var test = definition.Steps.Single(s => s.Selection?.Command == "dotnet test").Selection!;
        test.Targets.Should().Equal("Aspire.Tests/Aspire.Tests.csproj");
        test.WorkingDirectory.Should().Be("$(moduleDir)");
        test.ResultFormats.Should().Equal("trx");
        test.ResultsOption.Should().Be("--report-trx");
        test.NoBuild.Should().BeTrue();
        definition.Steps.Single(s => s.ResultsPublish is not null).ResultsPublish!.Format.Should().Be("VSTest");
    }

    [Fact]
    public void Dotnet_test_over_the_slnx_runs_both_test_projects_and_is_a_likely_exit_code_5()
    {
        var run = Only(Review(Module(Pipeline(WholeSolution))));
        run.Runs.Should().Equal("Aspire.Tests", "Aspire.E2ETests");
        run.BuiltNotRun.Should().BeEmpty();
        run.SolutionsBuilt.Should().Equal("Aspire.slnx");
        var step = run.Steps.Should().ContainSingle().Subject;
        step.TargetKind.Should().Be("Solution");
        step.Solutions.Should().Equal("Aspire.slnx");
        step.Unresolved.Should().BeNull();
        var risk = run.Observations.Should().ContainSingle(o => o.Id == PipelineTestObservationIds.ReporterMissing).Subject;
        risk.Level.Should().Be(PipelineTestObservationLevel.Attention);
        risk.Title.Should().Be("Likely failure (exit code 5): Aspire.E2ETests has no TRX report extension");
        risk.Detail.Should().Contain("runs Aspire.slnx, which includes Aspire.E2ETests without Microsoft.Testing.Extensions.TrxReport")
            .And.Contain("Microsoft.Testing.Platform runner (test.runner in Aspire/global.json)").And.Contain("exit code 5");
        risk.Evidence!.Line.Should().BeGreaterThan(0);
        run.OptIns.Should().ContainSingle().Which.Text.Should().Be("Opt-in: set M2LB_RUN_E2E=1");
    }

    [Fact]
    public void The_project_form_runs_only_Aspire_Tests_and_the_E2E_project_is_built_but_not_run()
    {
        var run = Only(Review(Module(Pipeline(ProjectOnly))));
        run.Runs.Should().Equal("Aspire.Tests");
        run.BuiltNotRun.Should().Equal("Aspire.E2ETests");
        run.NotBuiltOrRun.Should().BeEmpty();
        run.Steps.Single().TargetKind.Should().Be("Project");
        run.Observations.Should().NotContain(o => o.Id == PipelineTestObservationIds.ReporterMissing, "Aspire.Tests has the TRX extension");
        var optIn = run.OptIns.Should().ContainSingle().Subject;
        optIn.Should().Match<PipelineTestOptIn>(o => o.Variable == "M2LB_RUN_E2E" && o.TestProject == "Aspire.E2ETests" && !o.SetByPipeline && o.File.EndsWith("ChainTests.cs"));
        run.ResultsReporting.Should().Be("Published");
        run.Steps.Single().Results.Should().Be("Published by «Publish test results»");
        run.Summary.Should().Be("Builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).");
    }

    /// <summary>
    /// 2026-12-14: the Playwright journey's archive (PipelineTestRunsArchive, journey-data/pipeline-test-runs): one-line commands, the module
    /// inside a top folder. «dotnet test --project Aspire.Tests/…» runs only Aspire.Tests; Aspire.E2ETests is built by the solution build only.
    /// The old form («dotnet test» in the working directory «Aspire») runs the solution — before the fix the working directory was taken for
    /// the AppHost folder «PwPrTests/Aspire/Aspire» (longest common prefix with the pipeline file) and the step «found no test project».
    /// </summary>
    [Fact]
    public void The_journey_archive_form_runs_only_Aspire_Tests_and_the_E2E_project_is_built_but_not_run()
    {
        const string head = """
            trigger:
              branches:
                include:
                  - main
              paths:
                include:
                  - Aspire/**
            pool:
              vmImage: ubuntu-latest
            variables:
              - name: moduleDir
                value: 'Aspire'
              - name: solution
                value: 'Aspire.slnx'
            steps:
              - script: |
                  dotnet restore $(solution)
                  dotnet build $(solution) --no-restore --configuration Release
                displayName: Restore and build
                workingDirectory: $(moduleDir)

            """;
        const string validation = head + """
              - script: |
                  dotnet test --project Aspire.Tests/Aspire.Tests.csproj --no-build --report-trx --results-directory $(Agent.TempDirectory)/TestResults
                displayName: Run tests
                workingDirectory: $(moduleDir)
              - task: PublishTestResults@2
                displayName: Publish test results
                condition: succeededOrFailed()
                inputs:
                  testResultsFormat: VSTest
                  testResultsFiles: '$(Agent.TempDirectory)/TestResults/*.trx'
            """;
        // The old form next to it, as in the journey: the whole solution, no publish step.
        const string nightly = head + """
              - script: |
                  dotnet test --no-build --report-trx --results-directory $(Agent.TempDirectory)/TestResults
                displayName: Run all tests
                workingDirectory: $(moduleDir)
            """;
        const string slnx = """
            <Solution>
              <Project Path="Aspire/Aspire.csproj" />
              <Project Path="Aspire.Tests/Aspire.Tests.csproj" />
              <Project Path="Aspire.E2ETests/Aspire.E2ETests.csproj" />
            </Solution>
            """;
        var review = Review(
            ("PwPrTests/README.md", "# Aspire module (synthetic)\n"),
            ("PwPrTests/Aspire/global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }"""),
            ("PwPrTests/Aspire/Aspire.slnx", slnx),
            ("PwPrTests/Aspire/Aspire/Aspire.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"""),
            ("PwPrTests/Aspire/Aspire/AppHost.cs", "var builder = DistributedApplication.CreateBuilder(args);\nbuilder.Build().Run();\n"),
            ("PwPrTests/Aspire/Aspire.Tests/Aspire.Tests.csproj", TestsProject),
            ("PwPrTests/Aspire/Aspire.Tests/ScenarioTests.cs", "namespace Demo.Tests;\npublic sealed class ScenarioTests { [Fact] public void Works() => Assert.True(true); }\n"),
            ("PwPrTests/Aspire/Aspire.E2ETests/Aspire.E2ETests.csproj", E2EProject),
            ("PwPrTests/Aspire/Aspire.E2ETests/ChainTests.cs", E2ETest),
            ("PwPrTests/Aspire/.pipeline/aspire-validation.yml", validation),
            ("PwPrTests/Aspire/.pipeline/aspire-nightly.yml", nightly));
        review.TestRuns.Should().HaveCount(2);
        var old = review.TestRuns.Single(r => r.Pipeline.Contains("nightly", StringComparison.Ordinal));
        // The working directory «Aspire» is the module folder under the top folder, not the AppHost folder «PwPrTests/Aspire/Aspire».
        old.Steps.Single().Solutions.Should().Equal("Aspire.slnx");
        old.Runs.Should().Equal("Aspire.Tests", "Aspire.E2ETests");
        old.Observations.Should().Contain(o => o.Id == PipelineTestObservationIds.ReporterMissing);
        var run = review.TestRuns.Single(r => r.Pipeline.Contains("validation", StringComparison.Ordinal));
        run.Runs.Should().Equal("Aspire.Tests");
        run.BuiltNotRun.Should().Equal("Aspire.E2ETests");
        run.Summary.Should().Be("Builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).");
    }

    [Fact]
    public void The_story_says_what_is_built_run_and_opt_in()
    {
        var review = Review(Module(Pipeline(ProjectOnly)));
        var sentence = review.Story.Should().ContainSingle(s => s.Text.Contains("built but not run")).Subject;
        Plain(sentence.Text).Should().Be("validation builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).");
        sentence.Section.Should().Be(FlowSection.Validation);
        sentence.Evidence.Should().ContainSingle().Which.Line.Should().BeGreaterThan(0);

        var before = Review(Module(Pipeline(WholeSolution))).Story.Single(s => s.Text.Contains("Aspire.Tests"));
        Plain(before.Text).Should().Be("validation builds the Aspire solution and runs Aspire.Tests and Aspire.E2ETests (opt-in M2LB_RUN_E2E=1). Likely failure (exit code 5): Aspire.E2ETests has no TRX report extension.");
    }

    [Fact]
    public void An_opt_in_the_pipeline_sets_is_marked()
    {
        var withEnv = WholeSolution.Replace("    workingDirectory: $(moduleDir)", "    workingDirectory: $(moduleDir)\n    env:\n      M2LB_RUN_E2E: 1");
        var run = Only(Review(Module(Pipeline(withEnv))));
        run.OptIns.Single().SetByPipeline.Should().BeTrue();
        run.Summary.Should().Contain("(opt-in M2LB_RUN_E2E=1, set by this pipeline)");
    }

    [Fact]
    public void Results_that_are_written_but_not_published_or_not_written_need_attention()
    {
        var unpublished = Only(Review(Module(Pipeline(ProjectOnly, publish: null))));
        unpublished.ResultsReporting.Should().Be("Not published");
        unpublished.Observations.Should().ContainSingle(o => o.Id == PipelineTestObservationIds.ResultsNotPublished)
            .Which.Title.Should().Be("«Run tests» writes TRX results that no step publishes");

        var noFile = ProjectOnly.Replace("--report-trx --report-trx-filename \"Aspire.Tests.trx\"", "--verbosity normal");
        var none = Only(Review(Module(Pipeline(noFile))));
        none.ResultsReporting.Should().Be("No result file");
        none.Observations.Should().ContainSingle(o => o.Id == PipelineTestObservationIds.ResultsNotProduced).Which.Detail.Should().Contain("«Publish test results» has no result of this step to publish");

        var onSuccess = Only(Review(Module(Pipeline(ProjectOnly, PublishStep.Replace("condition: succeededOrFailed()", "enabled: true")))));
        onSuccess.ResultsReporting.Should().Be("Published");
        onSuccess.Observations.Should().ContainSingle(o => o.Id == PipelineTestObservationIds.ResultsOnlyOnSuccess);

        var logger = Only(Review(Module(Pipeline(ProjectOnly.Replace("--report-trx --report-trx-filename \"Aspire.Tests.trx\"", "--logger \"trx;LogFileName=a.trx\"")))));
        logger.Steps.Single().ResultsOption.Should().Be("--logger trx");
        logger.ResultsReporting.Should().Be("Published");
    }

    [Fact]
    public void VSTest_assembly_patterns_select_test_projects_by_assembly_name()
    {
        const string vstest = """
              - task: VSTest@2
                displayName: Run tests (VSTest)
                inputs:
                  testSelector: testAssemblies
                  testAssemblyVer2: |
                    **\*Tests.dll
                    !**\*E2ETests.dll
                    !**\obj\**
                  searchFolder: $(System.DefaultWorkingDirectory)/$(moduleDir)
            """;
        var run = Only(Review(Module(Pipeline(vstest, publish: null))));
        run.Runs.Should().Equal("Aspire.Tests");
        run.BuiltNotRun.Should().Equal("Aspire.E2ETests");
        var step = run.Steps.Single();
        step.Command.Should().Be("VSTest");
        step.TargetKind.Should().Be("Pattern");
        step.Targets.Should().Equal("**/*Tests.dll", "!**/*E2ETests.dll", "!**/obj/**");
        step.Results.Should().Be("Published by the task");
        run.Observations.Should().NotContain(o => o.Id == PipelineTestObservationIds.ReporterMissing);
    }

    [Fact]
    public void DotNetCoreCLI_globs_publish_by_default_and_a_filter_is_said()
    {
        const string cli = """
              - task: DotNetCoreCLI@2
                displayName: Unit tests
                inputs:
                  command: test
                  projects: '**/*.Tests.csproj'
                  arguments: '--configuration Release --filter "Category!=Slow"'
            """;
        var run = Only(Review(Module(Pipeline(cli, publish: null))));
        run.Runs.Should().Equal("Aspire.Tests");
        var step = run.Steps.Single();
        step.Results.Should().Be("Published by the task");
        step.Filter.Should().Be("Category!=Slow");
        run.Observations.Should().ContainSingle(o => o.Id == PipelineTestObservationIds.Filtered).Which.Level.Should().Be(PipelineTestObservationLevel.Info);
    }

    [Fact]
    public void A_solution_with_no_test_project_runs_no_tests_and_a_variable_without_value_is_not_resolved()
    {
        const string sln = """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Aspire.Extensions", "Aspire.Extensions\Aspire.Extensions.csproj", "{11111111-1111-1111-1111-111111111111}"
            EndProject
            """;
        var noTests = Only(Review(Module(Pipeline(WholeSolution.Replace("dotnet test \\", "dotnet test Library.sln \\")), ("Aspire/Library.sln", sln))));
        noTests.Runs.Should().BeEmpty();
        noTests.Steps.Single().Solutions.Should().Equal("Library.sln");
        noTests.Observations.Should().ContainSingle(o => o.Id == PipelineTestObservationIds.SolutionWithoutTests).Which.Detail.Should().Contain("Library.sln lists no test project");

        var unknown = Only(Review(Module(Pipeline(ProjectOnly.Replace("Aspire.Tests/Aspire.Tests.csproj", "$(testProject)")))));
        unknown.Steps.Single().Unresolved.Should().Contain("$(testProject)");
        unknown.Resolved.Should().BeFalse();
        unknown.Observations.Should().Contain(o => o.Id == PipelineTestObservationIds.TargetUnresolved);
    }

    [Fact]
    public void Test_projects_in_the_pipeline_folders_that_are_neither_built_nor_run_are_listed()
    {
        var run = Only(Review(Module(Pipeline(ProjectOnly), ("Aspire/Loose.Tests/Loose.Tests.csproj", TestsProject), ("Elsewhere/Far.Tests/Far.Tests.csproj", TestsProject))));
        run.NotBuiltOrRun.Should().Equal("Loose.Tests");
        run.Summary.Should().EndWith("; Loose.Tests is neither built nor run.");
    }

    [Fact]
    public void Readiness_facts_name_what_runs_what_does_not_and_the_likely_failure()
    {
        var after = PipelineTestRunReadiness.Facts(Only(Review(Module(Pipeline(ProjectOnly)))));
        after.Select(f => (f.Kind.ToString(), f.Text)).Should().Equal(
            ("Ok", "Runs: Aspire.Tests (validation)"),
            ("Limit", "Built but not run: Aspire.E2ETests (validation)"),
            ("Info", "Opt-in: set M2LB_RUN_E2E=1 (Aspire.E2ETests)"));
        after.Should().OnlyContain(f => f.Area == PipelineTestRunReadiness.Area);

        var before = PipelineTestRunReadiness.Evaluate([Only(Review(Module(Pipeline(WholeSolution))))]);
        before.State.ToString().Should().Be("NotReady", "the Readiness types are compiled into both BirkNext.Api and BirkNext.Ui");
        before.Blockers.Should().ContainSingle().Which.Label.Should().Be(PipelineTestRunFactLabels.LikelyFailure);
    }

    [Fact]
    public void Older_evidence_says_to_analyze_again_instead_of_showing_nothing_runs()
    {
        var snapshot = Snapshot(Module(Pipeline(ProjectOnly)));
        var old = snapshot with { EvidenceDomains = snapshot.EvidenceDomains! with { CiCd = snapshot.EvidenceDomains.CiCd with { AnalyzerVersion = 4 } } };
        var review = PipelineReviewBuilder.Build(old);
        review.State.Should().Be("Reviewed");
        review.TestRuns.Should().BeEmpty();
        review.TestRunsNote.Should().Be(PipelineTestRunText.NeedsReanalysis);
    }

    [Theory]
    [InlineData("dotnet test", "--project a/A.Tests.csproj --no-build -c Release --report-trx", "a/A.Tests.csproj", "trx", "--report-trx", true)]
    [InlineData("dotnet test", "Mod.slnx --filter \"Category=Unit\" --logger trx", "Mod.slnx", "trx", "--logger trx", false)]
    [InlineData("dotnet test", "--configuration Release --results-directory out | tee log.txt", null, null, null, false)]
    [InlineData("dotnet build", "src/App.sln --no-restore -p:Version=1.0", "src/App.sln", null, null, false)]
    public void A_command_line_is_read_into_targets_formats_and_options(string command, string arguments, string? target, string? format, string? option, bool noBuild)
    {
        var sel = DotNetTestInventory.Parse(command, arguments, "mod");
        sel.Targets.Should().Equal(target is null ? [] : [target]);
        sel.ResultFormats.Should().Equal(format is null ? [] : [format]);
        sel.ResultsOption.Should().Be(option);
        sel.NoBuild.Should().Be(noBuild);
        sel.WorkingDirectory.Should().Be("mod");
    }
}
