using BirkNext.Dependencies;
using BirkNext.FindingDecisions;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-12: accept / dismiss on Dependency Review → Findings over the scoped M2LB + M2LB.Common review (project «m2lb», two findings needing
/// review): dismiss with a reason, the «need review» KPI, section count, Findings badge and Summary leave the dismissed finding out, it is listed
/// under «Dismissed» with reason, comment, who and when, a new page visit keeps it, undo opens it again, a changed finding is open again with why,
/// and the buttons say why when they cannot be used.
/// </summary>
public sealed partial class DependencyReviewPageTests
{
    private const string ScopeKey = "M2LB|rule-scope-inconsistent|#38";
    private const string CommonKey = "M2LB.Common|renovate-missing|#-";
    private static string DrControl(string key) => $"[data-testid=dr-decision][data-key='{key}']";

    private FakeFindingDecisionApi RegisterDecisions(Action<FakeFindingDecisionApi>? seed = null)
    {
        var decisions = new FakeFindingDecisionApi();
        seed?.Invoke(decisions);
        Services.AddSingleton<IFindingDecisionApiService>(decisions);
        _api.Result = Scoped();
        return decisions;
    }

    private IRenderedComponent<DependencyReview> FindingsView()
    {
        var cut = RunReview();
        Open(cut, "findings");
        return cut;
    }

    [Fact]
    public void Dismissing_a_dependency_finding_drops_it_from_every_open_count_and_lists_it_under_dismissed_until_undone()
    {
        var decisions = RegisterDecisions();
        var cut = FindingsView();
        cut.WaitForAssertion(() => decisions.Lists.Should().Contain((FindingDecisionTools.DependencyReview, "m2lb")));
        cut.Find("[data-testid='dr-findings-count']").TextContent.Should().Be("2 findings");
        cut.FindAll("[data-testid='dr-decision']").Select(d => d.GetAttribute("data-key")).Should().Equal(ScopeKey, CommonKey);
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-dismiss']").GetAttribute("title").Should().Be("Stop counting it as open. You give a reason, and you can undo it.");

        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-dismiss']").Click();
        cut.Find("[data-testid='dr-decision-confirm']").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid='dr-decision-reason']").Change(nameof(FindingDismissReason.FalsePositive));
        cut.Find("[data-testid='dr-decision-note']").Input("The rule text is old; the matcher is right");
        cut.Find("[data-testid='dr-decision-confirm']").Click();

        decisions.Requests.Should().ContainSingle().Which.Should().Match<FindingDecisionRequest>(r => r.Tool == FindingDecisionTools.DependencyReview && r.Scope == "m2lb"
            && r.FindingKey == ScopeKey && r.Reason == FindingDismissReason.FalsePositive && r.Comment == "The rule text is old; the matcher is right");
        cut.Find("[data-testid='dr-findings-count']").TextContent.Should().Be("1 finding");
        cut.Find("[data-testid='dr-decision-dismissed-count']").TextContent.Should().Contain("1 dismissed");
        cut.FindAll("[data-testid='dr-finding-group']").Select(g => g.GetAttribute("data-rule")).Should().Equal("renovate-missing");
        cut.Find("[data-testid='dr-kpi-findings']").TextContent.Should().StartWith("1");
        cut.Find("[data-testid='dr-section'][data-section='findings']").TextContent.Should().Contain("1");

        cut.Find("[data-testid='dr-decision-filter'] [data-key='Dismissed']").Click();
        cut.FindAll("[data-testid='dr-finding-group']").Select(g => g.GetAttribute("data-rule")).Should().Equal("rule-scope-inconsistent");
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-summary']").TextContent.Should().Be("Dismissed (False positive) on 2026-12-12 10:00 UTC by tester@birk.no");
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-comment']").TextContent.Should().Contain("The rule text is old");

        Open(cut, "summary");
        cut.Find("[data-testid='dr-summary-needs-review']").TextContent.Should().Be("1");
        cut.Find("[data-testid='dr-headline']").TextContent.Should().Contain("1 policy observation needs review");

        // Undo → open again.
        Open(cut, "findings");
        cut.Find("[data-testid='dr-decision-filter'] [data-key='Dismissed']").Click();
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-undo']").Click();
        decisions.Stored.Should().BeEmpty();
        cut.Find("[data-testid='dr-findings-count']").TextContent.Should().Be("2 findings");
        cut.Find("[data-testid='dr-decision-filter'] [data-key='All']").Click();
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-state']").TextContent.Should().Be("Open");
    }

    [Fact]
    public void A_stored_dismissal_still_applies_on_the_next_visit_and_a_changed_finding_is_open_again_with_why()
    {
        var review = Scoped();
        var scopeFinding = review.Repositories[0].Findings.Single(f => f.RuleId == "rule-scope-inconsistent");
        var decisions = RegisterDecisions(d =>
        {
            d.Stored.Add(new(FindingDecisionTools.DependencyReview, "m2lb", ScopeKey, FindingDecisionPresentation.DependencyFingerprint(scopeFinding), FindingDecisionKind.Dismissed,
                FindingDismissReason.AcceptedRisk, null, scopeFinding.Title, "anna@birk.no", new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero)));
            d.Stored.Add(new(FindingDecisionTools.DependencyReview, "m2lb", CommonKey, "renovate-config-before", FindingDecisionKind.Accepted,
                null, null, "Renovate is not configured", "per@birk.no", new DateTimeOffset(2026, 12, 10, 7, 15, 0, TimeSpan.Zero)));
        });
        var cut = FindingsView();
        cut.WaitForAssertion(() => cut.Find("[data-testid='dr-findings-count']").TextContent.Should().Be("1 finding"));
        cut.FindAll(DrControl(ScopeKey)).Should().BeEmpty("unchanged → the dismissal carries over");
        var changed = cut.Find(DrControl(CommonKey));
        changed.GetAttribute("data-state").Should().Be("open");
        changed.QuerySelector("[data-testid='dr-decision-changed']")!.TextContent.Trim().Should()
            .Be("Changed since it was accepted on 2026-12-10 07:15 UTC by per@birk.no: the earlier decision no longer applies, so it is open again.");
        cut.Find("[data-testid='dr-kpi-findings']").TextContent.Should().StartWith("1");
        decisions.Requests.Should().BeEmpty("reading never writes a decision");
    }

    [Fact]
    public void Dependency_decision_buttons_say_why_they_are_disabled()
    {
        RegisterDecisions(d => d.ListError = "The decisions could not be read (HTTP 503).");
        var cut = FindingsView();
        cut.WaitForAssertion(() => cut.Find("[data-testid='dr-decision-error']").TextContent.Should().Contain("HTTP 503"));
        var accept = cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-accept']");
        accept.HasAttribute("disabled").Should().BeTrue();
        accept.GetAttribute("title").Should().StartWith("The stored decisions could not be read");
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-accept']").GetAttribute("title").Should().NotBe("The finding is real and will be followed up. It stays open.");
        cut.Find($"{DrControl(ScopeKey)} [data-testid='dr-decision-state']").GetAttribute("title").Should().Be("Open: no decision yet.");
    }
}
