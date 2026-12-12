using Bunit;
using BirkNext.Integrations;
using BirkNext.TestPlanning;
using BirkNext.Ui;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-11 (Skolenærvær Testing merged into Integration Quality Review → Skolenærvær): one history in one vocabulary that can be registered in
/// testplaner, the badge «Sjekkes av Integration review», and one owner per value (Connected Systems → Altinn, Integration Catalog).
/// </summary>
public sealed class SkoleNaervaerMergeTests : BunitContext
{
    private static SkoleNaervaerDryRunScenario Scenario(bool ready) => new("rapportmottak", "Rapportmottak", "s", "Scenario", ready, ready, ready ? [] : ["Mangler Altinn-app."]);

    [Fact]
    public void The_history_is_one_list_newest_first_and_each_row_says_what_it_proves()
    {
        var older = new SkoleNaervaerDryRun(Guid.NewGuid(), "dev", new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), [Scenario(true), Scenario(true)]);
        var blocked = new SkoleNaervaerDryRun(Guid.NewGuid(), "dev", new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero), [Scenario(true), Scenario(false)]);
        var lockRun = new LocalPeriodLockRun(Guid.NewGuid(), "dev", "2026-10", LocalPeriodLockOutcome.AlreadyLocked, 409, "Perioden 2026-10 er allerede låst.",
            new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero));

        var rows = SkoleNaervaerHistory.Build([older, blocked], [lockRun], [], []);

        rows.Select(r => r.Kind).Should().Equal(SkoleNaervaerHistory.DryRunKind, SkoleNaervaerHistory.LockKind, SkoleNaervaerHistory.DryRunKind);
        rows[0].Should().Match<SkoleNaervaerHistory.Row>(r => r.Passed == false && r.Tone == UiColor.Warning && r.Result == "1 mangler" && r.RunId == $"dry-{blocked.Id:N}");
        rows[1].Should().Match<SkoleNaervaerHistory.Row>(r => r.Passed == true && r.CheckId == IntegrationReviewCaseChecks.PeriodLock, "an existing lock is not a failure");
        rows[2].Passed.Should().BeTrue();
        rows[2].ToResult().Should().Match<IntegrationReviewRunResult>(r => r.CheckId == IntegrationReviewCaseChecks.DryRun && r.Passed == true);
    }

    [Fact]
    public void A_row_says_why_it_cannot_be_registered()
    {
        // 2026-12-12 (final hardening): a dry run is never registrable; a period lock is.
        var dry = SkoleNaervaerHistory.Build([new SkoleNaervaerDryRun(Guid.NewGuid(), "dev", DateTimeOffset.UnixEpoch, [Scenario(true)])], [], [], []).Single();
        SkoleNaervaerHistory.CannotRecord(dry, "import:m").Should().Be(IntegrationReviewCaseChecks.DryRunNotRecorded)
            .And.Be("En tørrkjøring sender ingenting og registreres ikke som testresultat.");
        var row = SkoleNaervaerHistory.Build([], [new LocalPeriodLockRun(Guid.NewGuid(), "dev", "2026-10", LocalPeriodLockOutcome.Locked, 200, "Låst.", DateTimeOffset.UnixEpoch)], [], []).Single();
        SkoleNaervaerHistory.CannotRecord(row, null).Should().Be("Velg et prosjekt først.");
        SkoleNaervaerHistory.CannotRecord(row, "import:m").Should().BeNull();
        SkoleNaervaerHistory.CannotRecord(row with { Passed = null }, "import:m").Should().Contain("ikke et resultat");
        SkoleNaervaerHistory.CannotRecord(row with { CheckId = "periodeavslutning" }, "import:m").Should().Contain("Ingen testplan");
    }

    [Fact]
    public void The_record_summary_counts_written_already_written_and_open_cases()
    {
        SkoleNaervaerHistory.RecordSummary([]).Should().Contain("Sjekk i Integration review");
        var plan = Guid.NewGuid();
        SkoleNaervaerHistory.RecordSummary([
            new(plan, "P", "c1", "C1", ReviewCaseVerdictKind.Passed, true, "Recorded."),
            new(plan, "P", "c2", "C2", ReviewCaseVerdictKind.Failed, true, "Recorded."),
            new(plan, "P", "c3", "C3", ReviewCaseVerdictKind.Passed, false, "Already recorded from this run."),
            new(plan, "P", "c4", "C4", ReviewCaseVerdictKind.PartlyChecked, false, "Partly checked."),
        ]).Should().Be("Registrert 2: 1 bestått, 1 feilet · 1 var allerede registrert for denne kjøringen · 1 ikke registrert (kjøringen viser ikke alt testtilfellet navngir).");
    }

    /// <summary>2026-12-12 (final hardening): a write-back that wrote nothing is a warning with the reason and does not mark the run registered.</summary>
    [Fact]
    public void Only_a_written_or_already_written_run_counts_as_registered_and_nothing_written_says_why()
    {
        var plan = Guid.NewGuid();
        ReviewCaseWrite notChecked = new(plan, "P", "c1", "C1", ReviewCaseVerdictKind.NotChecked, false, IntegrationReviewCaseChecks.DryRunNotRecorded);
        SkoleNaervaerHistory.RecordedOrAlready([]).Should().BeFalse();
        SkoleNaervaerHistory.RecordedOrAlready([notChecked]).Should().BeFalse();
        SkoleNaervaerHistory.RecordSummary([notChecked]).Should().Be($"Ingenting ble registrert: {IntegrationReviewCaseChecks.DryRunNotRecorded}");
        SkoleNaervaerHistory.RecordedOrAlready([notChecked, new(plan, "P", "c2", "C2", ReviewCaseVerdictKind.Passed, true, "Recorded.")]).Should().BeTrue();
        SkoleNaervaerHistory.RecordedOrAlready([new(plan, "P", "c3", "C3", ReviewCaseVerdictKind.Passed, false, "Already recorded from this run.")]).Should().BeTrue();
    }

    [Fact]
    public void The_badge_shows_only_for_a_plan_checked_by_Integration_review_and_explains_itself()
    {
        Render<IntegrationReviewCheckedPlanBadge>(p => p.Add(b => b.Show, false)).Markup.Trim().Should().BeEmpty();
        var badge = Render<IntegrationReviewCheckedPlanBadge>(p => p.Add(b => b.Show, true).Add(b => b.TestId, "mt-plan-integration-review"));
        var tag = badge.Find("[data-testid=mt-plan-integration-review]");
        tag.ClassList.Should().Contain("ui-tag");
        tag.TextContent.Should().Be("Sjekkes av Integration review");
        tag.GetAttribute("title").Should().Contain("Integration Quality Review → Skolenærvær");
    }

    [Fact]
    public void Link_tabs_carry_test_ids_and_report_a_click_so_a_page_can_move_focus()
    {
        string? clicked = null;
        var tabs = Render<Tabs>(p => p.Add(t => t.Label, "Views").Add(t => t.Selected, "a").Add(t => t.TestIdPrefix, "v-")
            .Add(t => t.OnLinkClick, (string key) => clicked = key)
            .Add(t => t.Items, new Tabs.TabItem[] { new("a", "A", Href: "x?tab=a"), new("b", "B", Href: "x?tab=b") }));
        tabs.FindAll("a").Select(a => a.GetAttribute("data-testid")).Should().Equal("v-a", "v-b");
        tabs.Find("[data-testid=v-b]").Click();
        clicked.Should().Be("b");
    }

    [Fact]
    public void Each_value_has_one_owner_and_the_other_places_only_link_to_it()
    {
        var web = Path.Combine(TestPaths.FrontendDirectory, "BirkNext.Web");
        Directory.Exists(web).Should().BeTrue("a source-level check reads the repository sources (TestPaths)");
        var external = File.ReadAllText(Path.Combine(web, "Components", "ExternalIntegrationsPane.razor"));
        external.Should().Contain("TestId=\"ei-altinn-seed\"", "the Skolenærvær default setup can be re-applied where the Altinn values live");
        external.Should().Contain("data-testid=\"ei-platform-owner\"").And.Contain("IntegrationCatalogHref", "Event Hub / Service Bus are owned by the Integration Catalog");
        File.ReadAllText(Path.Combine(web, "Components", "IntegrationsPane.razor")).Should().Contain("ip-row-owned-contract", "the catalog row links to the report contract");
        BirkNext.Web.Services.IntegrationContractOwners.For(new BirkNext.Integrations.IntegrationDefinition { Id = "i", SourceSystem = "Altinn" }, "qa")!.Href
            .Should().Be(AltinnEnvironmentPresentation.ContractHref("qa"), "the Altinn report contract is owned by Connected Systems → Altinn");
        var flow = File.ReadAllText(Path.Combine(web, "Components", "MessageFlowReviewPanel.razor"));
        flow.Should().Contain("Edit in Connected Systems");
        File.Exists(Path.Combine(web, "Pages", "SkoleNaervaerTesting.razor")).Should().BeFalse("the page is merged into Integration Quality Review");
        File.ReadAllText(Path.Combine(web, "Components", "SkoleNaervaerPack.razor")).Should().NotContain("@page");
    }
}
