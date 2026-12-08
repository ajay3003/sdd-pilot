using BirkNext.Dependencies;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-08: the ⓘ «what is this package for» — plain words without AI: own packages, BirkNext's list, the author's words from the local
/// nuget.org copy, else «not known yet»; plus license badge, newer version vs replaced, and where it is used.</summary>
public sealed class PackagePurposeTests
{
    [Theory]
    [InlineData("Serilog.Sinks.Console", "log messages")]
    [InlineData("Microsoft.Extensions.Http.Resilience", "Tries calls to other systems again")]
    [InlineData("Microsoft.Extensions.Http", "call other systems over the web")]
    [InlineData("Microsoft.EntityFrameworkCore.Design", "database")]
    [InlineData("xunit.runner.visualstudio", "automatic tests")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet", "Docker image")]
    [InlineData("hashicorp/azurerm", "Azure")]
    public void WellKnownPackagesGetAPlainPurpose_LongestPrefixWins(string package, string expected)
    {
        var purpose = PackagePurpose.For(package);

        purpose.Known.Should().BeTrue();
        purpose.Source.Should().Be(PackagePurpose.PurposeSource.BirkNextList);
        purpose.Text.Should().Contain(expected);
    }

    [Fact]
    public void APrefixMustEndAtASeparator() => PackagePurpose.For("Pollyanna").Known.Should().BeFalse();

    [Fact]
    public void OwnPublishedPackagesSayWhoPublishesThem()
    {
        var result = new DependencyReviewResult { PublishedPackages = [new("M2LB.Common", "M2LB.Common.Logging", "2.1.0", "Logging/Logging.csproj")] };

        var purpose = PackagePurpose.For("m2lb.common.logging", result);

        purpose.Text.Should().Be("Published by M2LB.Common (Logging/Logging.csproj) — one of the reviewed sources.");
        purpose.Source.Should().Be(PackagePurpose.PurposeSource.OwnPackage);
    }

    [Fact]
    public void TheAuthorsWordsComeFromTheLocalCopy_ElseNotKnownYet()
    {
        var info = new PackageInfo { PackageId = "Contoso.Widgets", Description = "Widgets for everything. Second sentence. Third sentence." };

        PackagePurpose.For("Contoso.Widgets", null, info).Should().Be(new PackagePurpose.Purpose("Widgets for everything. Second sentence.", true) { Source = PackagePurpose.PurposeSource.Author });
        PackagePurpose.For("Contoso.Widgets").Known.Should().BeFalse();
    }

    [Theory]
    [InlineData("MIT", PackagePurpose.LicenseKind.Free)]
    [InlineData("MIT OR GPL-3.0-only", PackagePurpose.LicenseKind.Free)]
    [InlineData("Apache-2.0 AND LGPL-2.1-only", PackagePurpose.LicenseKind.Conditions)]
    [InlineData("AGPL-3.0-only", PackagePurpose.LicenseKind.Conditions)]
    [InlineData("Elastic-2.0", PackagePurpose.LicenseKind.Check)]
    public void LicenseBadgesInPlainWords(string expression, PackagePurpose.LicenseKind kind) =>
        PackagePurpose.License(new PackageInfo { LicenseExpression = expression }).Kind.Should().Be(kind);

    [Fact]
    public void LicenseOnlyAsALinkMeansCheckIt() =>
        PackagePurpose.License(new PackageInfo { LicenseUrl = "https://example.org/license" }).Kind.Should().Be(PackagePurpose.LicenseKind.Check);

    [Fact]
    public void NewVersionAndReplacedAreDifferentThings()
    {
        var info = new PackageInfo { LatestVersion = "4.0.0", Replacement = new(["Legacy"], null, "Azure.Messaging.ServiceBus", null) };

        PackagePurpose.NewerVersion("3.1.1", info).Should().Be("4.0.0");
        PackagePurpose.NewerVersion("4.0.0", info).Should().BeNull();
        PackagePurpose.NewerVersion("[3.0,4.0)", info).Should().BeNull("a range is not one version");
        PackagePurpose.Replaced(info).Should().Be("The author says: stop using this package because it is no longer maintained — use Azure.Messaging.ServiceBus instead.");
        PackagePurpose.Replaced(new PackageInfo()).Should().BeNull();
    }

    [Theory]
    [InlineData("mcr.microsoft.com/azure-storage/azurite", "Azure Storage")]
    [InlineData("mcr.microsoft.com/azure-messaging/servicebus-emulator", "Service Bus")]
    [InlineData("mcr.microsoft.com/mssql/server", "SQL Server")]
    [InlineData("redis", "Redis")]
    public void LocalStandInImagesHaveAPurpose(string image, string expected) => PackagePurpose.For(image).Text.Should().Contain(expected);

    [Fact]
    public void AnOwnPackageComparesWithTheVersionItsSourcePublishes()
    {
        var result = new DependencyReviewResult { PublishedPackages = [new("M2LB.Common", "M2LB.Common", "6.3.0", "src/M2LB.Common/M2LB.Common.csproj")] };
        var published = PackagePurpose.Published("m2lb.common", result);

        published!.Version.Should().Be("6.3.0");
        PackagePurpose.NewerOwnVersion("6.2.0", published).Should().Be("6.3.0");
        PackagePurpose.NewerOwnVersion("6.3.0", published).Should().BeNull();
        PackagePurpose.NewerOwnVersion("6.2.0", published with { Version = "$(Version)" }).Should().BeNull("a build variable is not a version");
    }

    [Fact]
    public void WhereUsedInPlainWords()
    {
        var repo = new RepositoryDependencyReview
        {
            CodeUse = [new("Serilog", "Api/Api.csproj", 5, 1, 2, false), new("Serilog.AspNetCore", "Api/Api.csproj", 0, 0, 0, false)],
        };

        PackagePurpose.WhereUsed("Serilog", repo).Should().Equal("Api: used when the app starts, in 2 web endpoint files, in 2 other files.");
        PackagePurpose.WhereUsed("Serilog.AspNetCore", repo).Single().Should().Contain("no direct use found");
        PackagePurpose.WhereUsed("Serilog", new RepositoryDependencyReview()).Should().BeEmpty("an older import does not know");
    }
}
