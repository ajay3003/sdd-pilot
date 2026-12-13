using BirkNext.Ui;
using BirkNext.Web.Components.Admin;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-13 (user: «This page also needs an overhaul like System Diagnostics»): System Settings › Frontend Testing Capabilities in the
/// Diagnostics layout — one headline computed from the row counts, groups open only with a problem, kit CheckRows with the Diagnostics tones,
/// «Available» never plain green when the active target has it switched off, and the browser automation diagnostic last and collapsed.
/// </summary>
public sealed class FrontendTestingCapabilitiesPanelTests : BunitContext
{
    public FrontendTestingCapabilitiesPanelTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static FrontendQualityEngineStatusDto Engine(FrontendQualityEngineIdDto id, bool allowed = true, bool enabled = true, bool ready = true, string? reason = null) => new()
    {
        EngineId = id, Layer1Allowed = allowed, Layer2Enabled = enabled, Available = allowed && enabled && ready,
        Layer3Readiness = new() { EngineId = id, IsAvailable = ready, StatusReason = reason },
    };

    private static FrontendQualityEngineStatusReportDto AllReady() => new()
    {
        Engines =
        [
            Engine(FrontendQualityEngineIdDto.BrowserRuntime), Engine(FrontendQualityEngineIdDto.Accessibility),
            Engine(FrontendQualityEngineIdDto.Lighthouse), Engine(FrontendQualityEngineIdDto.PassiveSecurity),
        ],
    };

    private static FrontendQualityEngineStatusReportDto WithProblems() => new()
    {
        Engines =
        [
            Engine(FrontendQualityEngineIdDto.BrowserRuntime), Engine(FrontendQualityEngineIdDto.Accessibility),
            Engine(FrontendQualityEngineIdDto.Lighthouse, ready: false, reason: "Node runtime not found."),
            Engine(FrontendQualityEngineIdDto.PassiveSecurity, enabled: false),
        ],
    };

    /// <summary>A target with every review method switched on, so no row is qualified by the target.</summary>
    private static FrontendAnalysisProfile AllOn(string name = "M2LB QA") => new()
    {
        Id = "qa", Name = name,
        Features = new()
        {
            EnableSecurityEngine = true, EnablePerformanceEngine = true, EnableBrowserRuntimeEngine = true, EnableAccessibilityEngine = true,
            EnableLighthouseEngine = true, EnablePassiveSecurityEngine = true, EnableBrowserQualityEngine = true, EnablePerformanceQualityEngine = true,
        },
    };

    private IRenderedComponent<FrontendTestingCapabilitiesPanel> Panel(FrontendQualityEngineStatusReportDto? status, FrontendAnalysisProfile? target = null,
        bool loading = false, bool editMode = false) =>
        Render<FrontendTestingCapabilitiesPanel>(p => p
            .Add(x => x.Status, status).Add(x => x.Target, target).Add(x => x.IsLoading, loading).Add(x => x.IsEditMode, editMode)
            .Add(x => x.TechnicalDetails, b => b.AddMarkupContent(0, "<p data-testid=\"tech\">Layers</p>"))
            .Add(x => x.DeveloperDiagnostic, b => b.AddMarkupContent(0, "<p data-testid=\"diag\">Browser automation diagnostic</p>")));

    private static string Headline(IRenderedComponent<FrontendTestingCapabilitiesPanel> cut) => cut.Find("[data-testid=ftc-headline]").TextContent;

    // ── Headline from the counts ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_headline_is_computed_from_the_counts_when_everything_is_available()
    {
        var cut = Panel(AllReady(), AllOn());

        Headline(cut).Should().Be("All 5 local capabilities available · 2 set up per target");
        cut.Find("[data-testid=ftc-summary]").GetAttribute("data-status").Should().Be("Passed");
        cut.FindAll(".ui-status-summary-counts .ui-tag").Select(t => t.TextContent.Trim()).Should().Equal("5 available", "2 set up per target");
        cut.FindAll("[data-testid=ftc-capability][data-status=Passed]").Should().HaveCount(5, "the headline counts exactly the green rows");
    }

    [Fact]
    public void The_headline_names_the_problems_and_never_contradicts_the_rows()
    {
        var cut = Panel(WithProblems(), AllOn());

        Headline(cut).Should().Be("3 of 5 local capabilities available — 1 needs setup, 1 unavailable · 2 set up per target");
        cut.Find("[data-testid=ftc-summary]").GetAttribute("data-status").Should().Be("Failed");
        cut.FindAll("[data-testid=ftc-capability][data-status=Passed]").Should().HaveCount(3);
        cut.FindAll("[data-testid=ftc-capability][data-status=Warning]").Should().ContainSingle();
        cut.FindAll("[data-testid=ftc-capability][data-status=Failed]").Should().ContainSingle();
        cut.Find("[data-testid=ftc-count-setup]").TextContent.Trim().Should().Be("1 needs setup");
        cut.Find("[data-testid=ftc-count-unavailable]").TextContent.Trim().Should().Be("1 unavailable");
    }

    [Fact]
    public void An_unread_status_claims_nothing_available_and_says_why()
    {
        var cut = Panel(null);

        Headline(cut).Should().Be("Local capabilities could not be read — nothing is claimed available");
        cut.Find("[data-testid=ftc-summary]").GetAttribute("data-status").Should().Be("Unavailable");
        cut.FindAll("[data-testid=ftc-capability][data-status=Passed]").Should().BeEmpty();
    }

    [Fact]
    public void While_the_first_check_runs_only_the_checking_headline_shows_and_no_group_flashes_open()
    {
        var cut = Panel(null, loading: true);

        Headline(cut).Should().Be("Checking local capabilities…");
        cut.FindAll("[data-testid=ftc-group]").Should().BeEmpty("rows appear once there is an answer, so nothing opens and closes again");
    }

    [Fact]
    public void A_refresh_keeps_the_earlier_rows_and_marks_the_button_busy()
    {
        var cut = Panel(AllReady(), AllOn(), loading: true);

        Headline(cut).Should().StartWith("All 5 local capabilities available");
        cut.FindAll("[data-testid=ftc-group]").Should().NotBeEmpty();
        cut.Find("[data-testid=ftc-refresh]").GetAttribute("aria-busy").Should().Be("true");
    }

    [Fact]
    public void Refresh_sits_under_the_counts_beside_the_headline()
    {
        var refreshed = 0;
        var cut = Render<FrontendTestingCapabilitiesPanel>(p => p.Add(x => x.Status, AllReady()).Add(x => x.Target, AllOn())
            .Add(x => x.OnRefresh, () => refreshed++));

        var button = cut.Find(".ui-status-summary-text .ui-status-summary-actions-below [data-testid=ftc-refresh]");
        button.TextContent.Trim().Should().Be("Refresh local capabilities");
        button.GetAttribute("title").Should().NotBeNullOrWhiteSpace("a non-obvious action says what it does");
        button.Click();
        refreshed.Should().Be(1);
    }

    // ── Groups: problems open, healthy closed with a one-line summary ───────────────────────────────────────────────────────────

    [Fact]
    public void Groups_with_a_problem_are_open_and_healthy_groups_are_closed_with_a_summary_line()
    {
        var cut = Panel(WithProblems(), AllOn());

        IEnumerable<string> Groups(Func<AngleSharp.Dom.IElement, bool> open) =>
            cut.FindAll("[data-testid=ftc-group]").Where(open).Select(g => g.GetAttribute("data-group")!);

        Groups(g => g.HasAttribute("open")).Should().BeEquivalentTo("Performance", "Security");
        Groups(g => !g.HasAttribute("open")).Should().BeEquivalentTo("Browser", "Accessibility", "HTTP & network", "Authenticated testing", "Supporting runtime");
        var browser = cut.FindAll("[data-testid=ftc-group]").Single(g => g.GetAttribute("data-group") == "Browser");
        browser.QuerySelector("[data-testid=ftc-group-line]")!.TextContent.Should().Be("Available");
        cut.FindAll("[data-testid=ftc-group]").Should().OnlyContain(g => g.TagName == "DETAILS" && g.ClassList.Contains("ui-details"));
    }

    [Fact]
    public void A_group_the_person_opened_stays_open_after_a_new_status_arrives()
    {
        var cut = Panel(AllReady(), AllOn());
        var browser = () => cut.FindAll("[data-testid=ftc-group]").Single(g => g.GetAttribute("data-group") == "Browser");
        browser().HasAttribute("open").Should().BeFalse();

        browser().TriggerEvent("ondetailstoggle", new DetailsToggleEventArgs { Open = true });
        cut.Render(p => p.Add(x => x.Status, AllReady()));

        browser().HasAttribute("open").Should().BeTrue("the person's choice wins over the default");
    }

    // ── Rows: kit CheckRows, Diagnostics tones, plain name over the technical name ─────────────────────────────────────────────

    [Theory]
    [InlineData("browser-dom", "Passed", "Available", "ui-color-success")]
    [InlineData("zap", "Warning", "Needs setup", "ui-color-warning")]
    [InlineData("lighthouse", "Failed", "Unavailable", "ui-color-danger")]
    [InlineData("authenticated", "Info", "Set up per target", "ui-color-neutral")]
    public void Each_capability_is_a_kit_check_row_with_the_diagnostics_tone(string id, string status, string text, string colour)
    {
        var cut = Panel(WithProblems(), AllOn());

        var row = cut.Find($"[data-testid=ftc-capability][data-capability={id}]");
        row.ClassList.Should().Contain("ui-check-row");
        row.GetAttribute("data-status").Should().Be(status);
        var tag = row.QuerySelector(".ui-check-row-status .ui-tag")!;
        tag.TextContent.Trim().Should().Be(text);
        tag.ClassList.Should().Contain(colour);
        tag.GetAttribute("title").Should().NotBeNullOrWhiteSpace("every status says what it means here");
    }

    [Fact]
    public void A_row_shows_the_plain_name_over_the_technical_name_used_by_as_tags_and_why_as_the_detail()
    {
        var cut = Panel(AllReady(), AllOn());

        var row = cut.Find("[data-testid=ftc-capability][data-capability=browser-dom]");
        row.QuerySelector(".ui-check-row-label")!.TextContent.Should().Be("Browser DOM");
        row.QuerySelector(".ui-check-row-id")!.TextContent.Should().Be("Playwright");
        row.QuerySelector(".ui-check-row-tag-list")!.GetAttribute("aria-label").Should().Be("Used by");
        row.QuerySelectorAll(".ui-check-row-tag-list .ui-tag").Select(t => t.TextContent.Trim()).Should().Equal("Browser Runtime", "Accessibility");
        row.QuerySelector(".ui-check-row-detail")!.TextContent.Should().Be("The BirkNext browser can render pages and expose their DOM.");
    }

    [Fact]
    public void Set_up_per_target_links_to_the_target_setting_and_a_switched_off_engine_opens_technical_details()
    {
        var cut = Panel(WithProblems(), AllOn());

        var auth = cut.Find("[data-testid=ftc-capability][data-capability=authenticated] [data-testid=ftc-action]");
        auth.TagName.Should().Be("A");
        auth.GetAttribute("href").Should().Be(FrontendQualityTargetAccess.TargetEnvironmentsHref + "&tab=auth");

        cut.Find("[data-testid=ftc-technical]").HasAttribute("open").Should().BeFalse();
        cut.Find("[data-testid=ftc-capability][data-capability=zap] [data-testid=ftc-action]").Click();
        cut.Find("[data-testid=ftc-technical]").HasAttribute("open").Should().BeTrue();
    }

    // ── Status honesty: available here, not configured for the active target ───────────────────────────────────────────────────

    [Fact]
    public void Available_here_but_switched_off_for_the_active_target_is_info_with_the_target_named_never_plain_green()
    {
        var target = AllOn("M2LB DEV");
        target.Features.EnablePassiveSecurityEngine = false;
        var cut = Panel(AllReady(), target);

        var zap = cut.Find("[data-testid=ftc-capability][data-capability=zap]");
        zap.GetAttribute("data-status").Should().Be("Info");
        zap.QuerySelector(".ui-check-row-status .ui-tag")!.TextContent.Trim().Should().Be("Available here · not configured for M2LB DEV");
        zap.QuerySelector("[data-testid=ftc-action]")!.GetAttribute("href").Should().Be(FrontendQualityTargetAccess.FrontendReviewEnginesHref);
        Headline(cut).Should().Be("All 5 local capabilities available · 1 not configured for the active target · 2 set up per target");
        cut.Find("[data-testid=ftc-count-not-configured]").TextContent.Trim().Should().Be("1 not configured for the active target");
    }

    // ── Order: collapsed explanations, the developer diagnostic last and collapsed ─────────────────────────────────────────────

    [Fact]
    public void How_to_read_and_technical_details_are_collapsed_and_the_developer_diagnostic_is_last_and_collapsed()
    {
        var cut = Panel(AllReady(), AllOn());

        var section = cut.Find("[data-testid=ftc]");
        var tail = section.Children.Where(c => c.TagName == "DETAILS").Select(c => c.GetAttribute("data-testid")).TakeLast(3);
        tail.Should().Equal("ftc-how-to-read", "ftc-technical", "ftc-developer-diagnostic");
        section.Children.Last().GetAttribute("data-testid").Should().Be("ftc-developer-diagnostic", "the separate tool comes after everything else");
        foreach (var id in new[] { "ftc-how-to-read", "ftc-technical", "ftc-developer-diagnostic" })
            cut.Find($"[data-testid={id}]").HasAttribute("open").Should().BeFalse(id);
        cut.Find("[data-testid=ftc-developer-diagnostic] [data-testid=diag]").Should().NotBeNull();
        cut.Find("[data-testid=ftc-developer-diagnostic-summary]").GetAttribute("title").Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Technical_details_open_in_edit_mode_where_the_installation_switches_live()
    {
        var cut = Panel(AllReady(), AllOn(), editMode: true);

        cut.Find("[data-testid=ftc-technical]").HasAttribute("open").Should().BeTrue();
        cut.Find("[data-testid=ftc-developer-diagnostic]").HasAttribute("open").Should().BeFalse();
    }

    // ── No overlap markers: only kit rows, nothing positioned far right on its own ─────────────────────────────────────────────

    [Fact]
    public void The_page_uses_kit_rows_only_and_none_of_the_old_card_markup_that_spread_name_and_status_apart()
    {
        var cut = Panel(WithProblems(), AllOn());

        foreach (var old in new[] { ".ftc-item", ".ftc-state", ".ftc-item-head", ".ftc-facts", ".ftc-toolbar", "[data-testid=ftc-needs-setup]" })
            cut.FindAll(old).Should().BeEmpty(old);
        cut.FindAll("[data-testid=ftc-capability]").Should().HaveCount(7).And.OnlyContain(r =>
            r.QuerySelector(".ui-check-row-name") != null && r.QuerySelector(".ui-check-row-value") != null && r.QuerySelector(".ui-check-row-status") != null);
        cut.FindAll(".ui-check-list").Should().OnlyContain(l => l.GetAttribute("role") == "list" && !string.IsNullOrEmpty(l.GetAttribute("aria-label")));
        cut.Markup.Should().NotContain("style=\"", "layout comes from the kit and the scoped stylesheet");
    }

    [Fact]
    public void The_presentation_counts_match_the_rows_for_every_combination()
    {
        var reports = new[] { AllReady(), WithProblems(), null };
        foreach (var report in reports)
        {
            var rows = FrontendTestingCapabilitiesPresentation.Rows(FrontendTestingCapabilitiesPresentation.Build(report), AllOn());
            var counts = FrontendTestingCapabilitiesPresentation.Counts(rows);
            var available = rows.Count(r => r.Status == CheckState.Passed);
            counts[0].Text.Should().Be($"{available} available");
            var (_, status) = FrontendTestingCapabilitiesPresentation.Describe(rows);
            if (rows.Any(r => r.Status == CheckState.Failed)) status.Should().Be(CheckState.Failed);
            else if (rows.Any(r => r.Status == CheckState.Warning)) status.Should().Be(CheckState.Warning);
            else if (rows.Any(r => r.Status == CheckState.Unavailable)) status.Should().Be(CheckState.Unavailable);
            else status.Should().Be(CheckState.Passed);
        }
    }
}
