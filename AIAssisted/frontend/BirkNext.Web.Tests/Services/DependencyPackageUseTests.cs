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
}
