using System.Text.RegularExpressions;
using BirkNext.Dependencies;
using BirkNext.Readiness;
using BirkNext.Ui;
using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 Dependency Review › Build &amp; supply chain: kit components only (Alert, Card, CheckList/CheckRow, Details, FactRow, EmptyState), the
/// headline is the shared readiness engine's evaluation of <see cref="DependencySupplyChainFacts"/> (never greener than the rows), «not known» is
/// never «none», ignored advisories and overrides are said in plain words, and a NuGet code explains itself in a tooltip.
/// </summary>
public sealed class DependencySupplyChainPanelTests : BunitContext
{
    private static RepositoryDependencyReview Repo(bool lockFile = false, bool ignoreEntries = true) => new()
    {
        Repository = "M2LB",
        InSourceVersionDifferences =
        [
            new("M2LB", "nuget", "M2LB.Common",
            [
                new("6.6.0", 16, [new("Api", ["Api/src/A/A.csproj"])]),
                new("6.3.0", 2, [new("PersonService", ["PersonService/src/P.Api/P.Api.csproj", "PersonService/src/P.Domain/P.Domain.csproj"])]),
                new("6.2.0", 2, [new("MeldingsutvekslerReceiver", ["MeldingsutvekslerReceiver/src/M.Core/M.Core.csproj", "MeldingsutvekslerReceiver/src/M.Host/M.Host.csproj"])]),
            ]),
        ],
        IndirectCoverage = lockFile ? new(IndirectCheckState.Checked, ["Api/packages.lock.json"], 1, 1, 2) : new(IndirectCheckState.NotChecked, [], 0, 20, 0),
        IndirectPackages = lockFile ? [new("System.Text.Encodings.Web", "4.5.0", ["Api/packages.lock.json"], false)] : [],
        PrivatePackages = [new("M2LB.Common", lockFile)],
        Overrides = [new("Microsoft.Bcl.Cryptography", "11.0.1", "Aspire/Aspire/Aspire.csproj", 21, DirectReferenceRole.OverrideOfIndirect, "A comment next to the reference says so.")],
        BuildSettings =
        [
            new() { Project = "Proxy/tests/M2LB.Proxy.Integration/M2LB.Proxy.Integration.csproj", Name = "M2LB.Proxy.Integration", Module = "Proxy", TestProject = true, NoWarn = ["NU1608"], TreatWarningsAsErrors = true },
            new() { Project = "PersonService/src/P.Api/P.Api.csproj", Name = "M2LB.PersonService.Api", Module = "PersonService", NoWarn = ["NU1903"] },
        ],
        BuildSettingFindings =
        [
            new("Proxy/tests/M2LB.Proxy.Integration/M2LB.Proxy.Integration.csproj", "M2LB.Proxy.Integration", true, "NU1608", "NoWarn", BuildSettingConcern.Info, DependencySupplyChainText.CodeMeaning("NU1608"), "Proxy/tests/M2LB.Proxy.Integration/M2LB.Proxy.Integration.csproj"),
            new("PersonService/src/P.Api/P.Api.csproj", "M2LB.PersonService.Api", false, "NU1903", "NoWarn", BuildSettingConcern.Attention, DependencySupplyChainText.CodeMeaning("NU1903"), "PersonService/src/P.Api/P.Api.csproj"),
        ],
        IgnoreFiles = new([new(".vulnerable-packages-ignore", "Vulnerable-packages ignore file", ignoreEntries ? 1 : 0)],
            ignoreEntries ? [new(".vulnerable-packages-ignore", 18, "GHSA-ghhp-997w-qr28", "System.Text.Encodings.Web", "2027-01-15", "Not reachable", "Vulnerable-packages ignore file")] : []),
    };

    private static DependencyReviewResult Result(params RepositoryDependencyReview[] repos) => new() { RunId = Guid.NewGuid(), CompletedAt = DateTimeOffset.Parse("2026-12-14T10:00:00Z"), Repositories = [.. repos] };

    [Fact]
    public void The_headline_is_the_engines_evaluation_of_the_facts_and_names_every_limit()
    {
        var result = Result(Repo());
        var cut = Render<DependencySupplyChainPanel>(p => p.Add(x => x.Result, result));

        var evaluation = DependencySupplyChainFacts.Evaluate(result);
        var headline = cut.Find("[data-testid=dr-sc-headline]");
        headline.GetAttribute("data-state").Should().Be(nameof(ReadinessState.ReadyWithLimits));
        headline.ClassList.Should().Contain("ui-alert", "the kit's Alert");
        cut.Find("[data-testid=dr-sc-summary]").TextContent.Should().Be(evaluation.Summary);
        headline.TextContent.Should().Contain($"{evaluation.Limits.Count} things to look at");
        cut.Find("[data-testid=dr-sc-summary]").TextContent.Should().Contain("Indirect packages not checked: no lock file in source")
            .And.Contain("M2LB.Common's own dependencies are not checked").And.Contain("NU1903 suppressed in M2LB.PersonService.Api");
    }

    [Fact]
    public void Each_gap_is_a_kit_card_with_rows_in_plain_words()
    {
        var cut = Render<DependencySupplyChainPanel>(p => p.Add(x => x.Result, Result(Repo())));

        foreach (var id in new[] { "dr-sc-in-source", "dr-sc-indirect", "dr-sc-build", "dr-sc-ignore" })
            cut.Find($"[data-testid={id}]").ClassList.Should().Contain("ui-card", $"{id} is a kit Card");
        cut.FindAll("[data-testid=dr-sc-in-source-row]").Should().ContainSingle().Which.TextContent
            .Should().Contain("M2LB.Common: 6.6.0 in 16 projects · 6.3.0 in PersonService (2) · 6.2.0 in MeldingsutvekslerReceiver (2)");
        cut.Find("[data-testid=dr-sc-in-source]").TextContent.Should().Contain("Older modules may still carry what the newer version fixed.");
        cut.Find("[data-testid=dr-sc-indirect-coverage]").GetAttribute("data-state").Should().Be("NotChecked");
        cut.Find("[data-testid=dr-sc-indirect-coverage]").TextContent.Should().Contain("Indirect packages not checked: no lock file in source").And.NotContain("no advisories found");
        cut.Find("[data-testid=dr-sc-override]").TextContent.Should().Contain("Override of an indirect version");
        cut.Find("[data-testid=dr-sc-override]").GetAttribute("data-status").Should().Be(nameof(CheckState.Info), "an override is neutral");

        var nu1608 = cut.Find("[data-testid=dr-sc-build-finding][data-code=NU1608]");
        nu1608.QuerySelector(".ui-check-row-label")!.GetAttribute("title").Should().StartWith("Dependency version outside the declared range", "the code explains itself in a tooltip");
        nu1608.TextContent.Should().Contain("Test project").And.Contain("Context");
        cut.Find("[data-testid=dr-sc-build-finding][data-code=NU1903]").GetAttribute("data-status").Should().Be(nameof(CheckState.Warning));
        cut.Find("[data-testid=dr-sc-ignore-entry]").GetAttribute("data-id").Should().Be("GHSA-ghhp-997w-qr28");
    }

    [Fact]
    public void An_ignore_file_without_entries_says_no_active_exceptions_and_a_full_lock_file_is_checked()
    {
        var cut = Render<DependencySupplyChainPanel>(p => p.Add(x => x.Result, Result(Repo(lockFile: true, ignoreEntries: false))));

        cut.Find("[data-testid=dr-sc-ignore-file]").TextContent.Should().Contain("No active exceptions");
        cut.Find("[data-testid=dr-sc-ignore-file]").GetAttribute("data-status").Should().Be(nameof(CheckState.Passed));
        cut.Find("[data-testid=dr-sc-indirect-coverage]").GetAttribute("data-status").Should().Be(nameof(CheckState.Passed));
        cut.Find("[data-testid=dr-sc-private]").TextContent.Should().Contain("its own dependencies are read from the lock files");
        cut.FindAll("[data-testid=dr-sc-indirect-package]").Should().ContainSingle();
    }

    [Fact]
    public void A_review_stored_before_says_not_known_and_is_never_green()
    {
        var old = new RepositoryDependencyReview { Repository = "Old" };
        var cut = Render<DependencySupplyChainPanel>(p => p.Add(x => x.Result, Result(old)));

        cut.Find("[data-testid=dr-sc-headline]").GetAttribute("data-state").Should().NotBe(nameof(ReadinessState.Ready));
        cut.Find("[data-testid=dr-sc-in-source-unknown]").TextContent.Should().Contain("Not known");
        cut.Find("[data-testid=dr-sc-build-unknown]").TextContent.Should().Contain("Not known");
        cut.Find("[data-testid=dr-sc-ignore-unknown]").TextContent.Should().Contain("Not known");
        cut.Find("[data-testid=dr-sc-indirect-coverage]").GetAttribute("data-state").Should().Be("NotKnown");
    }

    [Fact]
    public void A_clean_source_reads_nothing_to_look_at()
    {
        var clean = new RepositoryDependencyReview
        {
            Repository = "Clean", InSourceVersionDifferences = [], IndirectCoverage = new(IndirectCheckState.Checked, ["App/packages.lock.json"], 1, 1, 0), IndirectPackages = [],
            PrivatePackages = [], Overrides = [], BuildSettings = [], BuildSettingFindings = [], IgnoreFiles = new([new(".trivyignore", "Trivy ignore file", 0)], []),
        };
        var cut = Render<DependencySupplyChainPanel>(p => p.Add(x => x.Result, Result(clean)));

        cut.Find("[data-testid=dr-sc-headline]").GetAttribute("data-state").Should().Be(nameof(ReadinessState.Ready));
        cut.Find("[data-testid=dr-sc-headline]").TextContent.Should().Contain("Nothing to look at");
        cut.Find("[data-testid=dr-sc-in-source-none]").Should().NotBeNull();
        cut.Find("[data-testid=dr-sc-build-none]").Should().NotBeNull();
    }

    [Fact]
    public void The_panel_uses_only_kit_markup()
    {
        var markup = Render<DependencySupplyChainPanel>(p => p.Add(x => x.Result, Result(Repo(lockFile: true)))).Markup;
        Regex.Matches(markup, "<button\\b").Should().BeEmpty("no raw buttons: the disclosures are kit Details");
        Regex.Matches(markup, "<table\\b").Should().BeEmpty();

        var source = File.ReadAllText(Path.Combine(UiTemplate.UiTemplatePaths.Web, "Components", "DependencySupplyChainPanel.razor"));
        foreach (var rule in UiTemplate.UiTemplateSourceScanTests.Rules)
            rule.Count(Regex.Replace(source, @"@\*.*?\*@", "", RegexOptions.Singleline)).Should().Be(0, $"the panel breaks {rule.Id}: {rule.Fix}");
    }
}
