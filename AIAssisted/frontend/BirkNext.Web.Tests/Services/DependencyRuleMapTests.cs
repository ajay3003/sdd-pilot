using BirkNext.Dependencies;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-08 (user: «Make UI for dependency review stylish and user friendly … visualize all information in a non-tech readable form … a picture
/// flow … dynamic, if we reimport common with changes it should handle»): the Rule map and «How updates flow» are computed from the stored
/// review's packageRules alone, so a changed configuration in a new import gives a changed picture.
/// </summary>
public sealed class DependencyRuleMapTests
{
    private static RenovateRule Rule(int index, string scope, string manager, string[] types, string? group = null, Dictionary<string, string>? settings = null, string? packages = null)
    {
        var matchers = new Dictionary<string, List<string>> { ["matchFileNames"] = [scope], ["matchManagers"] = [manager], ["matchUpdateTypes"] = [.. types] };
        if (packages is not null) matchers["matchPackageNames"] = [packages];
        return new RenovateRule { Index = index, GroupName = group, Matchers = matchers, Settings = settings ?? [] };
    }

    /// <summary>The M2LB rules of US 52393: four rules per module (Docker minor/patch/digest, Docker major, NuGet minor/patch, NuGet major).</summary>
    private static RepositoryDependencyReview M2lb(params string[] modules) => new()
    {
        Repository = "M2LB",
        RepositorySettings = new() { ["schedule"] = "before 3am on Monday" },
        IgnoreDeps = ["Parquet.Net"],
        Rules = [.. modules.SelectMany((m, i) => new[]
        {
            Rule(i * 4 + 1, $"{m}/**", "dockerfile", ["minor", "patch", "digest"], $"{m} Docker (non-major)"),
            Rule(i * 4 + 2, $"{m}/**", "dockerfile", ["major"], $"{m} Docker (MAJOR)", new() { ["addLabels"] = "major-update", ["prBodyNotes"] = "⚠ MAJOR" }),
            Rule(i * 4 + 3, $"{m}/**", "nuget", ["minor", "patch"], $"{m} NuGet (non-major)"),
            Rule(i * 4 + 4, $"{m}/**", "nuget", ["major"], $"{m} NuGet (MAJOR)", new() { ["addLabels"] = "major-update", ["prBodyNotes"] = "⚠ MAJOR" }),
        })],
    };

    [Fact]
    public void Every_module_and_ecosystem_is_a_row_and_each_update_type_shows_its_group()
    {
        var map = DependencyRuleMap.For(M2lb("MeldingsutvekslerReceiver", "SkoleService", "SkoleAdapter"))!;
        map.Rules.Should().Be(12);
        map.Scopes.Should().Be(3);
        map.Types.Should().Equal(DependencyUpdateType.Patch, DependencyUpdateType.Minor, DependencyUpdateType.Major, DependencyUpdateType.Digest);
        map.Rows.Select(r => (r.Scope, r.Ecosystem)).Should().BeEquivalentTo(new[]
        {
            ("MeldingsutvekslerReceiver/**", "Docker"), ("MeldingsutvekslerReceiver/**", "NuGet"), ("SkoleAdapter/**", "Docker"), ("SkoleAdapter/**", "NuGet"),
            ("SkoleService/**", "Docker"), ("SkoleService/**", "NuGet"),
        });
        var nuget = map.Rows.Single(r => r.Scope == "SkoleService/**" && r.Ecosystem == "NuGet");
        nuget.Cells[DependencyUpdateType.Patch].Group.Should().Be("SkoleService NuGet (non-major)");
        nuget.Cells[DependencyUpdateType.Minor].Group.Should().Be("SkoleService NuGet (non-major)");
        nuget.Cells[DependencyUpdateType.Major].Group.Should().Be("SkoleService NuGet (MAJOR)");
        nuget.Cells[DependencyUpdateType.Major].Labels.Should().Equal("major-update");
        nuget.Cells[DependencyUpdateType.Major].Notes.Should().BeTrue();
        nuget.Cells[DependencyUpdateType.Digest].Empty.Should().BeTrue("no NuGet rule covers digests");
        nuget.Cells[DependencyUpdateType.Patch].Schedule.Should().Be("before 3am on Monday", "the repository schedule applies");
        map.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void The_flow_is_one_card_per_module_in_words_with_patch_and_minor_in_one_lane_and_major_marked()
    {
        var flow = DependencyRuleMap.Flow(DependencyRuleMap.For(M2lb("SkoleService", "SkoleAdapter"))!);
        flow.Select(a => a.Name).Should().Equal("SkoleAdapter", "SkoleService");
        var area = flow.Single(a => a.Name == "SkoleService");
        area.Schedule.Should().Be("before 3am on Monday", "said once for the module");
        area.Ecosystems.Select(e => e.Words).Should().Equal("Container images (Docker)", ".NET packages (NuGet)");
        var nuget = area.Ecosystems.Single(e => e.Ecosystem == "NuGet");
        nuget.Lanes.Should().HaveCount(2, "a .NET package has no digest lane");
        var small = nuget.Lanes[0];
        small.Types.Should().Equal(DependencyUpdateType.Patch, DependencyUpdateType.Minor);
        small.Steps.Select(s => s.Title).Should().Equal("New patch + minor version", "Collected in one pull request", "A person reviews and merges it");
        small.Steps[0].Detail.Should().Be("small fixes, new features");
        small.Steps[1].Detail.Should().Be("«SkoleService NuGet (non-major)»");
        var major = nuget.Lanes[1];
        major.Risky.Should().BeTrue();
        major.Steps.Select(s => s.Kind).Should().Equal("kind", "group", "labels", "merge");
        major.Steps[2].Title.Should().Be("Marked «major-update»");
        major.Steps[2].Detail.Should().Contain("note for the reviewer");
        var docker = area.Ecosystems.Single(e => e.Ecosystem == "Docker");
        docker.Lanes[0].Types.Should().Equal(DependencyUpdateType.Patch, DependencyUpdateType.Minor, DependencyUpdateType.Digest);
    }

    [Fact]
    public void A_changed_configuration_in_a_new_import_changes_the_picture()
    {
        var before = DependencyRuleMap.Flow(DependencyRuleMap.For(M2lb("SkoleService"))!);
        var changed = M2lb("SkoleService", "NyModul") with
        {
            Rules = [.. M2lb("SkoleService", "NyModul").Rules.Select(r => r.Index == 3 ? r with { Settings = new() { ["automerge"] = "true" } } : r)],
        };
        var after = DependencyRuleMap.Flow(DependencyRuleMap.For(changed)!);

        before.Select(a => a.Name).Should().Equal("SkoleService");
        after.Select(a => a.Name).Should().Equal("NyModul", "SkoleService");
        after.Single(a => a.Name == "SkoleService").Ecosystems.Single(e => e.Ecosystem == "NuGet").Lanes[0].Steps.Last().Title.Should().Be("Merged automatically");
    }

    [Fact]
    public void A_later_whole_repository_rule_that_replaces_a_module_group_is_warned_about()
    {
        var repo = M2lb("SkoleService") with
        {
            Rules = [.. M2lb("SkoleService").Rules, new RenovateRule { Index = 9, GroupName = "all non-major", Matchers = new() { ["matchUpdateTypes"] = ["minor", "patch"] } }],
        };
        var map = DependencyRuleMap.For(repo)!;
        map.Warnings.Should().Contain(w => w.Contains("Rule #9") && w.Contains("SkoleService NuGet (non-major)"));
        map.Rows.Single(r => r.Scope == "SkoleService/**" && r.Ecosystem == "NuGet").Cells[DependencyUpdateType.Patch].Group.Should().Be("all non-major");
    }

    [Fact]
    public void A_rule_for_named_packages_is_an_exception_and_never_changes_the_picture_of_the_module()
    {
        // M2LB: Parquet.Net in SkoleService is switched off by a package rule (enabled: false), last in packageRules — ADR-028.
        var repo = M2lb("SkoleService") with
        {
            Rules = [.. M2lb("SkoleService").Rules, new RenovateRule { Index = 9, Matchers = new() { ["matchPackageNames"] = ["Parquet.Net"] }, Settings = new() { ["enabled"] = "false" } }],
        };
        var map = DependencyRuleMap.For(repo)!;
        map.Exceptions.Should().ContainSingle().Which.Should().Match<DependencyRuleMap.PackageRule>(e => e.NeverUpdated && e.Packages.Single() == "Parquet.Net" && e.Rule == 9);
        map.Rows.SelectMany(r => r.Cells.Values).Should().NotContain(c => c.Disabled, "one package switched off does not stop the module's updates");
        map.Rules.Should().Be(5);
    }

    [Fact]
    public void A_disabled_rule_stops_the_lane_and_no_rules_gives_no_map()
    {
        var repo = new RepositoryDependencyReview { Repository = "R", Rules = [Rule(1, "Legacy/**", "nuget", [], settings: new() { ["enabled"] = "false" })] };
        var lane = DependencyRuleMap.Flow(DependencyRuleMap.For(repo)!).Single().Ecosystems.Single().Lanes.Single();
        lane.Stopped.Should().BeTrue();
        lane.Steps.Select(s => s.Kind).Should().Equal("kind", "stopped");
        DependencyRuleMap.For(new RepositoryDependencyReview { Repository = "R" }).Should().BeNull();
    }
}
