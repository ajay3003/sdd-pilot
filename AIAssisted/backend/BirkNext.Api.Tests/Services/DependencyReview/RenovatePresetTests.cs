using System.Text.Json.Nodes;
using BirkNext.Api.Services.DependencyReview;
using BirkNext.Dependencies;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>
/// 2026-12-08 gap #2: a hand-written subset of Renovate's built-in presets is expanded offline. The repository's own values always win, its rule
/// numbers stay the same, and everything outside the subset stays «not expanded». Files only, nothing fetched.
/// </summary>
public sealed class RenovatePresetTests
{
    private static RepositoryFile F(string path, string content) => new(path, content);

    private static readonly RepositoryFile Csproj = F("Common/Common.csproj",
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Serilog\" Version=\"3.1.1\" />\n  </ItemGroup>\n</Project>");

    private static RepositoryDependencyReview Review(string renovate, params RepositoryFile[] files) =>
        DependencyReviewBuilder.Build(new RepositoryInput("M2LB.Common", "sha", [F("renovate.json", renovate), Csproj, .. files]), null);

    private static RenovatePolicyEvaluator Evaluator(RepositoryDependencyReview review) =>
        new(JsonNode.Parse(review.NormalizedConfig!)!.AsObject(), review.UnresolvedPresets);

    [Fact]
    public void ConfigRecommendedIsExpandedPartly_TheRestIsNamedAsNotExpanded()
    {
        var review = Review("""{ "extends": ["config:recommended", "github>bufdir/renovate-config"] }""", F("tests/Common.Tests/Common.Tests.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"xunit\" Version=\"2.9.0\" />\n  </ItemGroup>\n</Project>"));

        review.ExpandedPresets.Should().Equal("config:recommended (partly)");
        review.UnresolvedPresets.Should().Contain(["group:monorepos", "group:recommended", "replacements:all", "workarounds:all", "github>bufdir/renovate-config"]);
        review.Dependencies.Single(d => d.PackageName == "xunit").IgnoredBy.Should().Contain("**/tests/**", ":ignoreModulesAndTests is part of config:recommended");
        review.Findings.Should().Contain(f => f.RuleId == "preset-expanded" && f.Detail.Contains("hand-written"));
        review.Findings.Should().Contain(f => f.RuleId == "preset-unresolved" && f.Detail.Contains("github>bufdir/renovate-config"));
    }

    [Fact]
    public void RepositoryValuesWin_OverPresetTopLevelValues()
    {
        var review = Review("""{ "extends": ["config:recommended"], "ignorePaths": ["legacy/**"] }""", F("tests/T/T.csproj",
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"xunit\" Version=\"2.9.0\" />\n  </ItemGroup>\n</Project>"));

        review.Dependencies.Single(d => d.PackageName == "xunit").IgnoredBy.Should().BeNull("the repository's ignorePaths replaces the preset's");
    }

    [Fact]
    public void AutomergePatchApplies_UnlessARepositoryRuleSaysOtherwise_AndRuleNumbersStay()
    {
        var withPreset = Review("""{ "extends": [":automergePatch"] }""");
        var serilog = withPreset.Dependencies.Single(d => d.PackageName == "Serilog");
        var (policy, _, _) = Evaluator(withPreset).Effective(serilog, DependencyUpdateType.Patch);
        policy.Automerge.Should().BeTrue();
        policy.Sources["automerge"].Should().Be("preset :automergePatch");

        var overridden = Review("""{ "extends": [":automergePatch"], "packageRules": [ { "matchUpdateTypes": ["patch"], "automerge": false } ] }""");
        var (kept, _, _) = Evaluator(overridden).Effective(serilog, DependencyUpdateType.Patch);
        kept.Automerge.Should().BeFalse("a preset's rules come before the repository's");
        kept.Sources["automerge"].Should().StartWith("rule #1");
        overridden.Rules.Select(r => (r.Index, r.Preset)).Should().Equal((1, (string?)null), (2, ":automergePatch"));
        overridden.Findings.Should().NotContain(f => f.RuleId == "rule-duplicate-conflict");
    }

    [Fact]
    public void SchedulePresetsAndArgumentsExpand()
    {
        var review = Review("""{ "extends": ["schedule:weekly", ":timezone(Europe/Oslo)", ":label(deps)"] }""");
        var (policy, _, _) = Evaluator(review).Effective(review.Dependencies.Single(), DependencyUpdateType.Minor);

        policy.Schedule.Should().Equal("* 0-3 * * 1");
        policy.Labels.Should().Equal("deps");
        review.UnresolvedPresets.Should().BeEmpty();
        var own = Review("""{ "extends": ["schedule:weekly"], "schedule": ["every weekend"] }""");
        Evaluator(own).Effective(own.Dependencies.Single(), DependencyUpdateType.Minor).Policy.Schedule.Should().Equal("every weekend");
    }

    [Fact]
    public void UnknownBuiltInPresetsAreNeverGuessed()
    {
        var expansion = RenovatePresets.Expand(JsonNode.Parse("""{ "extends": ["group:allNonMajor", "helpers:pinGitHubActionDigests"] }""")!.AsObject());

        expansion.Expanded.Should().BeEmpty();
        expansion.NotExpanded.Should().Equal("group:allNonMajor", "helpers:pinGitHubActionDigests");
        expansion.Config["packageRules"].Should().BeNull();
    }
}
