using BirkNext.Dependencies;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-08: the ⓘ «what is this package for» — local data only: own published packages, BirkNext's well-known list, else «not known».</summary>
public sealed class PackagePurposeTests
{
    [Theory]
    [InlineData("Serilog.Sinks.Console", "Logging")]
    [InlineData("Microsoft.Extensions.Http.Resilience", "Resilience for HttpClient")]
    [InlineData("Microsoft.Extensions.Http", "HttpClient factory")]
    [InlineData("Microsoft.EntityFrameworkCore.Design", "Entity Framework Core")]
    [InlineData("xunit.runner.visualstudio", "xUnit")]
    [InlineData("mcr.microsoft.com/dotnet/aspnet", ".NET runtime for web apps")]
    [InlineData("hashicorp/azurerm", "Azure resources")]
    public void WellKnownPackagesGetTheirPurpose_LongestPrefixWins(string package, string expected)
    {
        var purpose = PackagePurpose.For(package);

        purpose.Known.Should().BeTrue();
        purpose.Text.Should().Contain(expected).And.Contain("not looked up online");
    }

    [Fact]
    public void APrefixMustEndAtASeparator() => PackagePurpose.For("Pollyanna").Known.Should().BeFalse();

    [Fact]
    public void OwnPublishedPackagesSayWhoPublishesThem()
    {
        var result = new DependencyReviewResult { PublishedPackages = [new("M2LB.Common", "M2LB.Common.Logging", "2.1.0", "Logging/Logging.csproj")] };

        PackagePurpose.For("m2lb.common.logging", result).Text.Should().Be("Published by M2LB.Common (Logging/Logging.csproj) — one of the reviewed sources.");
    }

    [Fact]
    public void UnknownIsSaid_NeverGuessed() =>
        PackagePurpose.For("Bufdir.Internal.Thing").Should().Be(new PackagePurpose.Purpose("Purpose not known from local files.", false));
}
