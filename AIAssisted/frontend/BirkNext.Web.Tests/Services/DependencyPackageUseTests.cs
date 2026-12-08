using BirkNext.Dependencies;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-08: «Who uses M2LB.Common's packages?» — consumers among the selected sources, and packages no selected source uses.</summary>
public sealed class DependencyPackageUseTests
{
    private static DependencyReviewResult Result(params SourceRelationship[] relationships) => new()
    {
        PublishedPackages =
        [
            new("M2LB.Common", "M2LB.Common.Logging", "2.1.0", "Logging/Logging.csproj"),
            new("M2LB.Common", "M2LB.Common.Altinn", "2.1.0", "Altinn/Altinn.csproj"),
            new("M2LB.Common", "M2LB.Common.Unused", "2.1.0", "Unused/Unused.csproj"),
        ],
        SourceRelationships = [.. relationships],
    };

    [Fact]
    public void ConsumersAndNotUsedPackagesPerProducer()
    {
        var use = DependencySourceResultPresentation.PackageUses(Result(
            new("M2LB", "M2LB.Common.Logging", ["2.1.0"], 3, "M2LB.Common", "2.1.0"),
            new("M2LB", "M2LB.Common.Altinn", ["2.0.0"], 1, "M2LB.Common", "2.1.0"),
            new("Tiltak 2", "M2LB.Common.Logging", ["2.1.0"], 2, "M2LB.Common", "2.1.0"))).Single();

        use.Producer.Should().Be("M2LB.Common");
        use.Published.Should().Be(3);
        use.Consumers.Select(c => c.Repository).Should().Equal("M2LB", "Tiltak 2");
        use.Consumers[0].Packages.Should().Equal("M2LB.Common.Altinn", "M2LB.Common.Logging");
        use.Consumers[0].Projects.Should().Be(4);
        use.NotUsed.Select(p => p.PackageId).Should().Equal("M2LB.Common.Unused");
    }

    [Fact]
    public void NothingSelectedUsesThem_AllAreNotUsed()
    {
        var use = DependencySourceResultPresentation.PackageUses(Result()).Single();

        use.Consumers.Should().BeEmpty();
        use.NotUsed.Should().HaveCount(3);
    }

    [Fact]
    public void RunsStoredBeforeHaveNoPackageUse() =>
        DependencySourceResultPresentation.PackageUses(new DependencyReviewResult()).Should().BeEmpty();

    // ── Gap #6: use through other packages, from committed packages.lock.json ───────────────────────────────────

    private static RepositoryDependencyReview Repo(string name) => new() { Repository = name };

    [Fact]
    public void TransitiveUseFromLockFilesCountsAsUse_NotKnownIsNamedWithItsReason()
    {
        var result = Result(new SourceRelationship("M2LB", "M2LB.Common.Logging", ["2.1.0"], 3, "M2LB.Common", "2.1.0")) with
        {
            Repositories = [Repo("M2LB.Common"), Repo("M2LB"), Repo("Tiltak 2"), Repo("Old")],
            LockUses =
            [
                new("M2LB", ["Api/packages.lock.json"],
                [
                    new("Api/packages.lock.json", "M2LB.Common.Logging", "2.1.0", true),
                    new("Api/packages.lock.json", "M2LB.Common.Altinn", "2.1.0", true),
                ]),
                new("M2LB.Common", [], []),
                new("Tiltak 2", [], []),
                new("Old", null, []),
            ],
        };

        var use = DependencySourceResultPresentation.PackageUses(result).Single();

        var m2lb = use.Consumers.Single();
        m2lb.Packages.Should().Equal("M2LB.Common.Logging");
        m2lb.Transitive.Should().Equal(["M2LB.Common.Altinn"], "Logging is referenced directly, so it is not listed twice");
        use.NotUsed.Select(p => p.PackageId).Should().Equal("M2LB.Common.Unused");
        use.TransitiveNotKnown.Select(g => $"{g.Repository}: {g.Reason}").Should().Equal(
            "Tiltak 2: no packages.lock.json committed",
            "Old: its snapshot was analysed before lock files were read — import it again");
    }

    [Fact]
    public void ASourceUsingOnlyThroughOtherPackagesIsAConsumer()
    {
        var result = Result() with
        {
            Repositories = [Repo("M2LB.Common"), Repo("Tiltak 2")],
            LockUses = [new("Tiltak 2", ["packages.lock.json"], [new("packages.lock.json", "M2LB.Common.Logging", "2.0.0", true)])],
        };

        var consumer = DependencySourceResultPresentation.PackageUses(result).Single().Consumers.Single();

        consumer.Repository.Should().Be("Tiltak 2");
        consumer.Packages.Should().BeEmpty();
        consumer.Transitive.Should().Equal("M2LB.Common.Logging");
    }

    [Fact]
    public void RunsStoredBeforeLockFilesSayNotKnown()
    {
        var use = DependencySourceResultPresentation.PackageUses(Result() with { Repositories = [Repo("M2LB.Common"), Repo("M2LB")] }).Single();

        use.TransitiveNotKnown.Single().Reason.Should().Contain("ran before lock files were read");
    }
}
