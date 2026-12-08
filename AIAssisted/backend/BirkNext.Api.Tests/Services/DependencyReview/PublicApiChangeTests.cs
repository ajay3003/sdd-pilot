using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BirkNext.Api.Services.DependencyReview;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Dependencies;
using BirkNext.Integrations;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>
/// 2026-12-08 gap #7 «M2LB.Common API changes»: the public API of each published package is read from its C# (syntax only) when the source is
/// imported, and compared with the previous import. Removed and changed members are «possible breaking»; what cannot be compared is named.
/// </summary>
public sealed class PublicApiChangeTests
{
    private const string Csproj = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <PackageId>M2LB.Common.Logging</PackageId>\n    <Version>2.1.0</Version>\n    <IsPackable>true</IsPackable>\n  </PropertyGroup>\n</Project>";

    private const string V1 = """
        namespace M2LB.Common.Logging;

        public interface ILogService
        {
            void Log(string message);
            void Log(string message, int level);
        }

        public sealed class LogService : ILogService
        {
            public LogService(string name) { }
            public void Log(string message) { }
            public void Log(string message, int level) { }
            public string Name { get; private set; } = "";
            internal void Hidden() { }
            private int _count;
            protected void NotVisibleOnSealed() { }
        }

        internal class Internal { public void Nope() { } }

        public enum Level { Info, Warning }
        """;

    private const string V2 = """
        namespace M2LB.Common.Logging;

        public interface ILogService
        {
            void Log(string message);
            void Log(string message, Level level);
        }

        public sealed class LogService : ILogService
        {
            public LogService(string name) { }
            public void Log(string message) { }
            public void Log(string message, Level level) { }
            public string Name { get; private set; } = "";
            public void Flush() { }
        }

        public enum Level { Info }
        """;

    private static byte[] Zip(params (string Path, string Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var (path, content) in files)
                using (var w = new StreamWriter(zip.CreateEntry(path).Open(), Encoding.UTF8)) w.Write(content);
        return stream.ToArray();
    }

    private static IqrSourceSnapshot Snapshot(byte[] bytes, DateTimeOffset at, bool withApi = true)
    {
        var identity = SourceDependencyEvidenceExtractor.Identity("M2LB.Common.zip", bytes);
        var evidence = SourceDependencyEvidenceExtractor.Extract(identity.DisplayName, bytes, "M2LB.Common.zip").Evidence!;
        return new IqrSourceSnapshot
        {
            Id = Guid.NewGuid(), IntegrationId = "source-analysis", AnalyzedAt = at, Status = SourceAnalysisStatus.Partial,
            Archive = new SourceArchive("M2LB.Common.zip", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), 5), Repository = identity,
            DependencyEvidence = withApi ? evidence : evidence with { PublicApi = null },
        };
    }

    private static SourceScopeEntry Entry(IqrSourceSnapshot s) => new() { SnapshotId = s.Id, Repository = s.Repository!.DisplayName, RepositoryKey = s.Repository.Key };

    [Fact]
    public void PublicSurfaceIsReadAsWritten_InternalPrivateAndSealedProtectedAreNot()
    {
        var members = PublicApiExtractor.Members(V1).ToList();

        members.Should().Contain("type M2LB.Common.Logging.ILogService");
        members.Should().Contain("M2LB.Common.Logging.ILogService: void Log(string, int)");
        members.Should().Contain("type M2LB.Common.Logging.LogService : ILogService");
        members.Should().Contain("M2LB.Common.Logging.LogService: LogService(string)");
        members.Should().Contain("M2LB.Common.Logging.LogService: string Name { get; }");
        members.Should().Contain("M2LB.Common.Logging.Level: Warning");
        members.Should().NotContain(m => m.Contains("Hidden") || m.Contains("_count") || m.Contains("Internal") || m.Contains("NotVisibleOnSealed"));
    }

    [Fact]
    public void ImportReadsThePublishedPackagesApi_ObjAndOtherProjectsAreNot()
    {
        var bytes = Zip(("M2LB.Common/Logging/Logging.csproj", Csproj), ("M2LB.Common/Logging/LogService.cs", V1),
            ("M2LB.Common/Logging/obj/Generated.cs", "public class Generated { }"),
            ("M2LB.Common/Logging/Tests/Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />"), ("M2LB.Common/Logging/Tests/LogTests.cs", "public class LogTests { public void A() { } }"));

        var api = SourceDependencyEvidenceExtractor.Extract("M2LB.Common", bytes, "M2LB.Common.zip").Evidence!.PublicApi!.Single();

        api.PackageId.Should().Be("M2LB.Common.Logging");
        api.Complete.Should().BeTrue();
        api.Files.Should().Be(1);
        api.Members.Should().NotContain(m => m.Contains("Generated") || m.Contains("LogTests"));
    }

    [Fact]
    public void ChangedRemovedAndAddedMembersSinceThePreviousImport()
    {
        var before = Snapshot(Zip(("M2LB.Common/Logging/Logging.csproj", Csproj), ("M2LB.Common/Logging/LogService.cs", V1)), DateTimeOffset.Parse("2026-11-01T10:00:00Z"));
        var now = Snapshot(Zip(("M2LB.Common/Logging/Logging.csproj", Csproj), ("M2LB.Common/Logging/LogService.cs", V2)), DateTimeOffset.Parse("2026-12-08T10:00:00Z"));

        var report = DependencyReviewSourceScopeService.ApiChanges([Entry(now)], [before, now]);

        var change = report.Changes.Single();
        change.PackageId.Should().Be("M2LB.Common.Logging");
        change.PossiblyBreaking.Should().BeTrue();
        change.Removed.Should().Equal("M2LB.Common.Logging.Level: Warning");
        change.Added.Should().Equal("M2LB.Common.Logging.LogService: void Flush()");
        change.Changed.Select(c => c.Key).Should().Equal("M2LB.Common.Logging.ILogService: Log", "M2LB.Common.Logging.LogService: Log");
        change.Changed[0].Before.Should().Contain("M2LB.Common.Logging.ILogService: void Log(string, int)");
        change.Changed[0].Now.Should().Contain("M2LB.Common.Logging.ILogService: void Log(string, Level)");
        report.NotKnown.Should().BeEmpty();
    }

    [Fact]
    public void WhatCannotBeComparedIsNamed_NeverNoChange()
    {
        var bytes = Zip(("M2LB.Common/Logging/Logging.csproj", Csproj), ("M2LB.Common/Logging/LogService.cs", V1));
        var only = Snapshot(bytes, DateTimeOffset.Parse("2026-12-08T10:00:00Z"));
        var old = Snapshot(bytes, DateTimeOffset.Parse("2026-11-01T10:00:00Z"), withApi: false);
        var oldNow = Snapshot(bytes, DateTimeOffset.Parse("2026-12-08T10:00:00Z"), withApi: false);

        DependencyReviewSourceScopeService.ApiChanges([Entry(only)], [only]).NotKnown.Single().Reason.Should().Contain("no earlier import");
        DependencyReviewSourceScopeService.ApiChanges([Entry(only)], [old, only]).NotKnown.Single().Reason.Should().Contain("earlier import").And.Contain("before the public API was read");
        DependencyReviewSourceScopeService.ApiChanges([Entry(oldNow)], [old, oldNow]).NotKnown.Single().Reason.Should().Contain("import it again");
        DependencyReviewSourceScopeService.ApiChanges([Entry(only)], [Snapshot(bytes, DateTimeOffset.Parse("2026-11-01T10:00:00Z")), only])
            .Changes.Single().PossiblyBreaking.Should().BeFalse("the same code gives no change");
    }
}
