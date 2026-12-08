using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services.DependencyReview;
using BirkNext.Dependencies;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>
/// 2026-12-08 gap #6: committed NuGet packages.lock.json files show which shared packages a source uses through other packages. Usage only;
/// «not known» (no lock file, or a snapshot analysed before) is never «not used». Files only.
/// </summary>
public sealed class LockFileUseTests
{
    private const string Lock = """
        {
          "version": 1,
          "dependencies": {
            "net8.0": {
              "Serilog": { "type": "Direct", "requested": "[3.1.1, )", "resolved": "3.1.1", "contentHash": "x" },
              "M2LB.Common.Core": { "type": "Transitive", "resolved": "2.1.0", "contentHash": "y" },
              "M2LB.Common.Logging": { "type": "CentralTransitive", "requested": "[2.1.0, )", "resolved": "2.1.0" },
              "m2lb.api": { "type": "Project" }
            },
            "net6.0": {
              "Serilog": { "type": "Transitive", "resolved": "3.1.1" }
            }
          }
        }
        """;

    [Fact]
    public void LockFilesAreReadAsResolvedPackages_ProjectsAreNotPackages()
    {
        var evidence = SourceDependencyEvidenceExtractor.FromFiles("M2LB", [new("Api/packages.lock.json", Lock), new("Broken/packages.lock.json", "{ not json")]);

        evidence.LockFiles.Should().Equal(["Api/packages.lock.json"], "an unreadable lock file is left out, so it reads as «not known»");
        evidence.ResolvedPackages.Select(p => $"{p.PackageId}|{p.Resolved}|{p.Transitive}").Should().Equal(
            "M2LB.Common.Core|2.1.0|True", "M2LB.Common.Logging|2.1.0|True", "Serilog|3.1.1|False");
    }

    [Fact]
    public void NoLockFileIsEmpty_NotNull()
    {
        SourceDependencyEvidenceExtractor.FromFiles("M2LB", [new("Api/Api.csproj", "<Project />")]).LockFiles.Should().NotBeNull().And.BeEmpty();
        System.Text.Json.JsonSerializer.Deserialize<SourceDependencyEvidence>("{}")!.LockFiles.Should().BeNull("snapshots analysed before are «not known»");
    }

    [Fact]
    public void ArchiveReadIncludesLockFiles()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("M2LB/Api/packages.lock.json").Open(), Encoding.UTF8)) w.Write(Lock);
            using (var w = new StreamWriter(zip.CreateEntry("M2LB/Api/Api.csproj").Open(), Encoding.UTF8)) w.Write("<Project Sdk=\"Microsoft.NET.Sdk\" />");
        }

        var (evidence, error) = SourceDependencyEvidenceExtractor.Extract("M2LB", stream.ToArray(), "M2LB.zip");

        error.Should().BeNull();
        evidence!.LockFiles.Should().Equal("Api/packages.lock.json");
        evidence.ResolvedPackages.Should().HaveCount(3);
    }

    [Fact]
    public void LockUsesKeepOnlyPackagesAnotherSelectedSourcePublishes()
    {
        var m2lb = SourceDependencyEvidenceExtractor.FromFiles("M2LB", [new("Api/packages.lock.json", Lock)]);
        var common = new SourceDependencyEvidence { LockFiles = [], PublishedPackages = [new("M2LB.Common.Core", "Core/Core.csproj", "2.1.0")] };
        RepositoryInput Input(string name) => new(name, "sha", []);

        var uses = DependencyReviewService.LockUses([(Input("M2LB"), m2lb), (Input("M2LB.Common"), common)]);

        uses.Single(u => u.Repository == "M2LB").Published.Select(p => p.PackageId).Should().Equal("M2LB.Common.Core");
        uses.Single(u => u.Repository == "M2LB.Common").LockFiles.Should().BeEmpty();
    }
}
