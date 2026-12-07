using BirkNext.BrowserCompanion;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-07 (user: Browser Discovery «Analyze»): the two numbers that were wrong on the page.</summary>
public sealed class BrowserDiscoveryEvidenceTruthTests
{
    [Fact]
    public void A_rule_reported_both_as_a_finding_and_as_a_check_is_one_flag_not_two()
    {
        var overview = BrowserDiscoveryPresentation.Accessibility(new BrowserAccessibilitySummary
        {
            Engine = "BirkNext Accessibility Checks",
            Findings = [new() { RuleId = "a11y-hidden-focusable", Wcag = "2.4.3", Title = "Focusable element inside hidden content", Count = 2 }],
            Checks = [new() { CheckId = "a11y-hidden-focusable", Outcome = "Fail", Tested = 5, Failed = 2 }, new() { CheckId = "text-contrast", Outcome = "Fail", Tested = 9, Failed = 1 }],
        });
        overview.Flagged.Should().Be(2, "hidden-focusable once, text-contrast once");
        overview.Principles.SelectMany(p => p.Observations).Count(o => o.Key.EndsWith("a11y-hidden-focusable", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public void A_page_left_open_after_its_capture_says_how_old_its_evidence_is()
    {
        var captured = new DateTimeOffset(2026, 12, 7, 8, 59, 45, TimeSpan.Zero);
        var snapshot = new EndpointDiscoverySnapshot();
        snapshot.Pages.Add(new() { PageOrigin = "https://app.test", PagePath = "/admin/general-roles", BrowserEvidence = new()
        {
            PageOrigin = "https://app.test", PagePath = "/admin/general-roles", CapturedAt = captured, VisitStartedAt = captured.AddSeconds(-3),
            Dom = new() { NodeCount = 470 },
        } });
        snapshot.PageVisits.Add(new() { Origin = "https://app.test", Path = "/admin/general-roles", FirstVisitedAt = captured, LastVisitedAt = captured.AddMinutes(35), VisitsBySession = { ["s1"] = 1 } });

        var row = BrowserDiscoveryPresentation.Rows(snapshot).Single();
        row.LastSeen.Should().Be(captured.AddMinutes(35));
        row.EvidenceCapturedAt.Should().Be(captured);
        row.EvidenceOlderThanVisit.Should().BeTrue();
    }
}
