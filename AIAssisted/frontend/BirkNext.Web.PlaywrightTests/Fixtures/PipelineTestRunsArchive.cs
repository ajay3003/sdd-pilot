using System.IO.Compression;
using System.Text;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-14: the journey data of Pipeline Review → Tests → «Which tests each pipeline runs» (journey-data/pipeline-test-runs/README.md).
/// A small synthetic module, built in memory at test time (never written to disk, never cut from M2LB.zip): <c>Aspire/Aspire.slnx</c> with
/// <c>Aspire.Tests</c> (TRX report extension) and <c>Aspire.E2ETests</c> (no TRX extension; its test code skips unless M2LB_RUN_E2E=1),
/// <c>global.json</c> selecting Microsoft.Testing.Platform, and two pipelines:
/// <list type="bullet">
/// <item><c>aspire-validation.yml</c> — the fixed form: builds the solution, runs <c>dotnet test --project Aspire.Tests/…</c> with
/// <c>--report-trx</c> and publishes the TRX (Aspire.E2ETests is built but not run).</item>
/// <item><c>aspire-nightly.yml</c> — the old form: <c>dotnet test --report-trx</c> with no target in the module folder (the whole solution,
/// so the E2E project without the TRX extension: likely exit code 5) and no publish step.</item>
/// </list>
/// </summary>
public static class PipelineTestRunsArchive
{
    public const string Validation = "aspire-validation";
    public const string Nightly = "aspire-nightly";

    public static byte[] Build(string project)
    {
        var files = Files();
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"{project}/{path}").Open(), new UTF8Encoding(false));
                writer.Write(text.ReplaceLineEndings("\n"));
            }
        return buffer.ToArray();
    }

    public static IReadOnlyList<(string Path, string Text)> Files() =>
    [
        ("README.md", "# Aspire module (synthetic)\n\nA test module for BirkNext's Pipeline Review journey.\n"),
        ("Aspire/global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }"""),
        ("Aspire/Aspire.slnx", """
            <Solution>
              <Project Path="Aspire/Aspire.csproj" />
              <Project Path="Aspire.Tests/Aspire.Tests.csproj" />
              <Project Path="Aspire.E2ETests/Aspire.E2ETests.csproj" />
            </Solution>
            """),
        ("Aspire/Aspire/Aspire.csproj", """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>"""),
        ("Aspire/Aspire/AppHost.cs", "var builder = DistributedApplication.CreateBuilder(args);\nbuilder.Build().Run();\n"),
        ("Aspire/Aspire.Tests/Aspire.Tests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><IsPackable>false</IsPackable></PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" />
                <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="2.0.0" />
                <PackageReference Include="xunit.v3" Version="3.0.0" />
              </ItemGroup>
            </Project>
            """),
        ("Aspire/Aspire.Tests/ScenarioTests.cs", "namespace Demo.Tests;\npublic sealed class ScenarioTests { [Fact] public void Works() => Assert.True(true); }\n"),
        ("Aspire/Aspire.E2ETests/Aspire.E2ETests.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.0.0" />
                <PackageReference Include="xunit.v3" Version="3.0.0" />
              </ItemGroup>
            </Project>
            """),
        ("Aspire/Aspire.E2ETests/ChainTests.cs", """
            namespace Demo.E2E;
            public sealed class ChainTests
            {
                [Fact]
                public void Chain()
                {
                    Assert.SkipUnless(Environment.GetEnvironmentVariable("M2LB_RUN_E2E") == "1", "Starts the whole stack. Set M2LB_RUN_E2E=1 to run it.");
                }
            }
            """),
        ($"Aspire/.pipeline/{Validation}.yml", Pipeline("""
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
            """)),
        ($"Aspire/.pipeline/{Nightly}.yml", Pipeline("""
              - script: |
                  dotnet test --no-build --report-trx --results-directory $(Agent.TempDirectory)/TestResults
                displayName: Run all tests
                workingDirectory: $(moduleDir)
            """)),
    ];

    private static string Pipeline(string testSteps) => $$"""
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
        {{testSteps}}
        """;
}
