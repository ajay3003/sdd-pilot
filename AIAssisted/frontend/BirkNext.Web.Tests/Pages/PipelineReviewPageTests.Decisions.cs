using BirkNext.FindingDecisions;
using BirkNext.PipelineReview;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-12: accept / dismiss on Pipeline Review → Findings over the Contoso.Shop review (13 findings, project «shop»): dismiss with a required
/// reason, the open counts leave the dismissed finding out (Findings, severity summary, Overview counts and metric), the decision filter shows it
/// under «Dismissed» with reason, comment, who and when, undo opens it again, accept keeps it counted, a changed finding is open again with why,
/// and the buttons say why when they cannot be used.
/// </summary>
public sealed partial class PipelineReviewPageTests
{
    private const string High = "TestGatingGap-1d2ca66645";
    private static string Control(string key) => $"[data-testid=pr-decision][data-key='{key}']";

    private (IRenderedComponent<BirkNext.Web.Pages.PipelineReview> Page, FakeFindingDecisionApi Api) WithDecisions(Action<FakeFindingDecisionApi>? seed = null)
    {
        var decisions = new FakeFindingDecisionApi();
        seed?.Invoke(decisions);
        Services.AddSingleton<IFindingDecisionApiService>(decisions);
        var decisionResult = ShopForDecisions();
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((decisionResult, (string?)null));
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=gaps]").Click();
        return (page, decisions);
    }

    [Fact]
    public void Dismissing_a_finding_needs_a_reason_drops_it_from_the_open_counts_and_lists_it_under_dismissed_until_undone()
    {
        var (page, decisions) = WithDecisions();
        decisions.Lists.Should().ContainSingle().Which.Should().Be((FindingDecisionTools.PipelineReview, "shop"));
        page.Find("[data-testid=pr-findings-open-count]").TextContent.Should().Be("13");
        page.FindAll("[data-testid=pr-decision-filter] [data-key]").Select(b => b.TextContent).Should()
            .Equal("Open & accepted (13)", "Open (13)", "Accepted (0)", "Dismissed (0)", "All (13)");
        page.Find($"{Control(High)} [data-testid=pr-decision-state]").TextContent.Should().Be("Open");
        page.Find($"{Control(High)} [data-testid=pr-decision-accept]").GetAttribute("title").Should().Be("The finding is real and will be followed up. It stays open.");

        page.Find($"{Control(High)} [data-testid=pr-decision-dismiss]").Click();
        var confirm = page.Find("[data-testid=pr-decision-confirm]");
        confirm.HasAttribute("disabled").Should().BeTrue("a dismissal needs a reason");
        confirm.GetAttribute("title").Should().Be("Choose a reason first");
        page.FindAll("[data-testid=pr-decision-reason] option").Select(o => o.TextContent).Should().Equal("Choose a reason", "Accepted risk", "Not relevant", "False positive");
        page.Find("[data-testid=pr-decision-reason]").Change(nameof(FindingDismissReason.AcceptedRisk));
        page.Find("[data-testid=pr-decision-note]").Input("PROD tests run in the release pipeline");
        page.Find("[data-testid=pr-decision-confirm]").HasAttribute("disabled").Should().BeFalse();
        page.Find("[data-testid=pr-decision-confirm]").Click();

        decisions.Requests.Should().ContainSingle().Which.Should().Match<FindingDecisionRequest>(r => r.Tool == FindingDecisionTools.PipelineReview && r.Scope == "shop"
            && r.FindingKey == High && r.Decision == FindingDecisionKind.Dismissed && r.Reason == FindingDismissReason.AcceptedRisk && r.Comment == "PROD tests run in the release pipeline");
        page.FindAll("[data-testid=pr-decision-dialog]").Should().BeEmpty();
        page.FindAll(Control(High)).Should().BeEmpty("the default filter shows open and accepted findings");
        page.Find("[data-testid=pr-findings-open-count]").TextContent.Should().Be("12");
        page.Find("[data-testid=pr-decision-dismissed-count]").TextContent.Should().Contain("1 dismissed");
        page.Find("[data-testid=pr-gap-severity-summary]").TextContent.Should().NotContain("High");
        page.FindAll("[data-testid=pr-decision-filter] [data-key]").Select(b => b.TextContent).Should()
            .Equal("Open & accepted (12)", "Open (12)", "Accepted (0)", "Dismissed (1)", "All (13)");

        // Under «Dismissed»: reason, comment, who and when.
        page.Find("[data-testid=pr-decision-filter] [data-key=Dismissed]").Click();
        page.FindAll("[data-testid=pr-finding]").Should().ContainSingle();
        page.Find($"{Control(High)} [data-testid=pr-decision-state]").TextContent.Should().Be("Dismissed");
        page.Find($"{Control(High)} [data-testid=pr-decision-summary]").TextContent.Should().Be("Dismissed (Accepted risk) on 2026-12-12 10:00 UTC by tester@birk.no");
        page.Find($"{Control(High)} [data-testid=pr-decision-comment]").TextContent.Should().Contain("PROD tests run in the release pipeline");
        page.FindAll($"{Control(High)} [data-testid=pr-decision-dismiss]").Should().BeEmpty();

        // Overview counts leave it out too.
        page.Find("[data-testid=pr-tabs] [data-key=overview]").Click();
        page.Find("[data-testid=pr-counts]").TextContent.Should().NotContain("High");
        page.Find("[data-testid=pr-summary-card][data-key=findings]").TextContent.Should().Contain("12");
        page.Find("[data-testid=pr-top-findings]").TextContent.Should().NotContain("PROD deployment is reachable without any detected test");

        // Undo: open again everywhere.
        page.Find("[data-testid=pr-tabs] [data-key=gaps]").Click();
        page.Find("[data-testid=pr-decision-filter] [data-key=Dismissed]").Click();
        page.Find($"{Control(High)} [data-testid=pr-decision-undo]").Click();
        decisions.Stored.Should().BeEmpty();
        page.Find("[data-testid=pr-decision-filter] [data-key=OpenAndAccepted]").Click();
        page.Find($"{Control(High)} [data-testid=pr-decision-state]").TextContent.Should().Be("Open");
        page.Find("[data-testid=pr-findings-open-count]").TextContent.Should().Be("13");
        page.FindAll("[data-testid=pr-decision-dismissed-count]").Should().BeEmpty();
    }

    [Fact]
    public void Accepting_keeps_the_finding_open_and_counted()
    {
        var (page, decisions) = WithDecisions();
        page.Find($"{Control(High)} [data-testid=pr-decision-accept]").Click();
        decisions.Requests.Should().ContainSingle().Which.Should().Match<FindingDecisionRequest>(r => r.Decision == FindingDecisionKind.Accepted && r.Reason == null);
        page.Find($"{Control(High)} [data-testid=pr-decision-state]").TextContent.Should().Be("Accepted");
        page.Find($"{Control(High)} [data-testid=pr-decision-summary]").TextContent.Should().StartWith("Accepted on 2026-12-12 10:00 UTC by tester@birk.no");
        page.Find("[data-testid=pr-findings-open-count]").TextContent.Should().Be("13");
        page.Find("[data-testid=pr-decision-filter] [data-key=Accepted]").Click();
        page.FindAll("[data-testid=pr-finding]").Should().ContainSingle();
        page.Find("[data-testid=pr-decision-filter] [data-key=Open]").Click();
        page.FindAll(Control(High)).Should().BeEmpty();
    }

    [Fact]
    public void A_dismissal_carries_over_when_the_finding_is_unchanged_and_a_changed_finding_is_open_again_with_why()
    {
        var finding = ShopForDecisions().Findings.Single(f => f.Id == High);
        var medium = ShopForDecisions().Findings.Single(f => f.Id == "TestGatingGap-823130eaae");
        var (page, _) = WithDecisions(d =>
        {
            d.Stored.Add(new(FindingDecisionTools.PipelineReview, "shop", High, FindingDecisionPresentation.PipelineFingerprint(finding), FindingDecisionKind.Dismissed,
                FindingDismissReason.NotRelevant, null, finding.Title, "anna@birk.no", new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero)));
            d.Stored.Add(new(FindingDecisionTools.PipelineReview, "shop", medium.Id, "content-before-the-change", FindingDecisionKind.Dismissed,
                FindingDismissReason.FalsePositive, null, medium.Title, "per@birk.no", new DateTimeOffset(2026, 12, 10, 14, 30, 0, TimeSpan.Zero)));
        });

        page.Find("[data-testid=pr-findings-open-count]").TextContent.Should().Be("12", "the unchanged dismissal carries over to this review");
        page.FindAll(Control(High)).Should().BeEmpty();
        var changed = page.Find(Control(medium.Id));
        changed.GetAttribute("data-state").Should().Be("open");
        changed.GetAttribute("data-stale").Should().Be("true");
        changed.QuerySelector("[data-testid=pr-decision-changed]")!.TextContent.Trim().Should()
            .Be("Changed since it was dismissed on 2026-12-10 14:30 UTC by per@birk.no: the earlier decision no longer applies, so it is open again.");
        changed.QuerySelector("[data-testid=pr-decision-accept]").Should().NotBeNull("a changed finding can be decided again");
    }

    [Fact]
    public void When_the_decisions_cannot_be_read_the_buttons_are_disabled_and_say_why()
    {
        var (page, _) = WithDecisions(d => d.ListError = "The decisions could not be read (HTTP 500).");
        page.Find("[data-testid=pr-decision-error]").TextContent.Should().Contain("could not be read");
        var accept = page.Find($"{Control(High)} [data-testid=pr-decision-accept]");
        accept.HasAttribute("disabled").Should().BeTrue();
        accept.GetAttribute("title").Should().Be("The stored decisions could not be read, so no decision can be changed now. Reload the page to try again.");
        page.Find($"{Control(High)} [data-testid=pr-decision-dismiss]").GetAttribute("title").Should().StartWith("The stored decisions could not be read");
    }

    [Fact]
    public void Without_the_decision_service_the_findings_show_no_decision_controls()
    {
        _api.Setup(a => a.ReviewAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).ReturnsAsync((ShopForDecisions(), (string?)null));
        var page = Page();
        page.Find("[data-testid=pr-tabs] [data-key=gaps]").Click();
        page.FindAll("[data-testid=pr-decision]").Should().BeEmpty();
        page.FindAll("[data-testid=pr-decision-filter]").Should().BeEmpty();
        page.Find("[data-testid=pr-findings-open-count]").TextContent.Should().Be("13");
    }
}
