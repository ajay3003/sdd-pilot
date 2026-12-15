using BirkNext.MessagingReview;
using BirkNext.TestPlanning;
using BirkNext.Ui;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using P = BirkNext.Web.Services.MessagingReviewPresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Messaging Review page (2026-12-14; 2026-12-15 kit ReviewPage): hidden by Feature Visibility (shows nothing, says why), setup above the views, one readiness (pill and card
/// from the same report; never greener than the details), handlers with file:line and the default-policy text, the Terraform match without
/// production, the stand-in checks (never QA) and the testplans view. Kit components only.
/// </summary>
public sealed class MessagingReviewPageTests : BunitContext
{
    private static readonly Guid SnapshotId = Guid.Parse("3e550000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-12-14T09:00:00Z");
    private readonly Mock<IMessagingReviewApiService> _api = new();
    private readonly FeatureVisibilityService _features = new();
    private MessagingReviewSources _sources = new(true, [new(SnapshotId, "shop.zip", "abc", At, "shop", true, 2, 5, "Wolverine")], SnapshotId, null);
    private MessagingReviewResult? _review = Review();

    public MessagingReviewPageTests()
    {
        _api.Setup(a => a.SourcesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => _sources);
        _api.Setup(a => a.ReviewAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (_review, (string?)null));
        _api.Setup(a => a.ChangesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((MessagingReviewComparison?)null);
        _api.Setup(a => a.LatestChecksAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((MessagingCheckRun?)null);
        _api.Setup(a => a.RunChecksAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Run(), (string?)null));
        _api.Setup(a => a.TestplansAsync(It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new MessagingTestplansView([], SnapshotId, "shop.zip", null, true, "«Meldinger røyktest» is added once for this application."), (string?)null));
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(_features);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static MessagingEvidenceRef Ref(int line) => new("OrderService/src/Shop.OrderService.Api/Handlers.cs", line);

    internal static MessagingReviewResult Review() => new()
    {
        SourceSnapshotId = SnapshotId, ArchiveName = "shop.zip", SourceAnalyzedAt = At, State = MessagingReviewText.Reviewed, Title = "Wolverine + Azure Service Bus",
        Frameworks = [new(MessagingFrameworkKind.Wolverine, "Wolverine", MessagingFrameworkSupport.Reviewed, "package WolverineFx.AzureServiceBus", [Ref(1)])],
        Broker = "Azure Service Bus", Services = ["OrderService"],
        Handlers =
        [
            new() { Id = "h1", Service = "OrderService", Class = "PaymentReceivedHandler", Method = "Handle", MessageType = "PaymentReceived", Outbox = "Transactional outbox",
                Concurrency = "Sequential", Idempotency = "Reads first (FindAsync)", Evidence = Ref(12),
                Policy = new() { Configured = true, MaxAttempts = 3, Cooldowns = ["100ms", "1s"], AfterFailures = MessagingReviewText.DeadLetterQueue, Basis = "service", Summary = "3 attempts (100ms, 1s) → Dead-letter queue" } },
            new() { Id = "h2", Service = "OrderService", Class = "InvoiceCreatedHandler", Method = "Handle", MessageType = "InvoiceCreated", Outbox = "Sends nothing",
                Concurrency = "framework default", Idempotency = "Changes nothing", Evidence = Ref(40) },
        ],
        Messages = [new("PaymentReceived", [], ["← queue payments (OrderService)"], [new("OrderService", "PaymentReceivedHandler.Handle", Ref(12))])],
        Findings = [new("no-policy:h2", MessagingFindingKind.NoErrorPolicy, MessagingFindingSeverity.Medium, "InvoiceCreatedHandler.Handle: handler without an error policy",
            $"On failure it gets the {MessagingReviewText.DefaultPolicy}.", "InvoiceCreatedHandler.Handle", [Ref(40)])],
        BrokerMatch = new()
        {
            TerraformAvailable = true, Environments = ["TT02", "QA"], ProductionHidden = 1, Note = MessagingReviewText.ProductionHidden,
            Rows = [new() { Entity = "payments", Type = MessagingEndpointType.Queue, State = BrokerMatchState.Matches, Services = ["OrderService"], Evidence = [Ref(5)],
                Environments = [new("TT02", BrokerMatchState.Matches, "payments", "infra/servicebus.tf:20"), new("QA", BrokerMatchState.Matches, "payments", "infra/servicebus.tf:20")] }],
        },
    };

    private static MessagingCheckRun Run() => new()
    {
        SourceSnapshotId = SnapshotId, ArchiveName = "shop.zip", RanAt = At,
        Checks = [.. MessagingCheckIds.All.Select(id => new MessagingCheck(id, MessagingReviewCaseChecks.Known.First(k => k.Id == id).Label,
            id == MessagingCheckIds.Retry ? MessagingCheckResult.NotChecked : MessagingCheckResult.Passed, "1 passed.",
            [new MessagingCheckLine("PaymentReceivedHandler.Handle", "OrderService", MessagingCheckResult.Passed, "Delivered once.", 1, 1)
                { Lifecycle = [new("sent", "Sent", MessagingStageState.Done, "Sent"), new("received", "Received", MessagingStageState.Done, "Received")] }]))],
    };

    private IRenderedComponent<BirkNext.Web.Pages.MessagingReview> Page(string? view = null)
    {
        if (view is not null) Services.GetRequiredService<NavigationManager>().NavigateTo($"/messaging-review?view={view}");
        return Render<BirkNext.Web.Pages.MessagingReview>();
    }

    [Fact]
    public void A_hidden_feature_shows_nothing_and_says_why_with_a_link_to_Feature_Visibility()
    {
        _features.ApplyLocalFlags(new FeatureVisibilityDto { MessagingReview = false });
        var page = Page();

        page.Find("[data-testid=mr-hidden]").TextContent.Should().Contain(P.HiddenTitle).And.Contain("Feature Visibility");
        page.Find("[data-testid=mr-hidden-settings]").GetAttribute("href").Should().Be(P.FeatureVisibilityHref);
        page.FindAll("[data-testid=mr-views]").Should().BeEmpty();
        _api.Verify(a => a.SourcesAsync(It.IsAny<CancellationToken>()), Times.Never, "a hidden feature reads nothing");
    }

    [Fact]
    public void The_title_is_generic_the_framework_is_evidence_and_setup_sits_above_the_tabs()
    {
        var page = Page();

        page.Find("h1").TextContent.Trim().Should().Be("Messaging Review", "products are evidence badges, never title words (rule 5)");
        page.FindAll("[data-ui-evidence]").Select(e => e.GetAttribute("data-ui-evidence")).Should().Contain(["Wolverine", "Azure Service Bus", "2 handlers", "1 message type"]);
        page.Find("[data-testid=mr-lead]").TextContent.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.Should().BeLessThanOrEqualTo(15);
        page.FindAll("[data-ui-review-page]").Should().ContainSingle("the page renders through the kit ReviewPage");
        var markup = page.Markup;
        markup.IndexOf("data-testid=\"mr-setup\"", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("data-testid=\"mr-run\"", StringComparison.Ordinal));
        markup.IndexOf("data-testid=\"mr-run\"", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("data-testid=\"mr-handlers\"", StringComparison.Ordinal));
        page.FindAll("[data-testid^=mr-extra-]").Select(t => t.GetAttribute("data-testid")).Should().Contain(["mr-extra-handlers", "mr-extra-checks", "mr-extra-queues", "mr-extra-testplans"]);
        page.FindAll("[data-testid=mr-snapshot]").Should().ContainSingle("the analysed source is chosen once, not per tab");
        page.Find("[data-testid=mr-snapshot-trigger]").TextContent.Should().Contain("shop · ").And.NotContain(".zip");
    }

    [Fact]
    public void The_summary_is_never_greener_than_a_framework_detected_but_not_reviewed()
    {
        // 2026-12-15 BLOCKER: a green «Nothing to check» over «Azure Service Bus SDK: detected, not reviewed».
        _review = Review() with
        {
            Frameworks = [.. Review().Frameworks, new(MessagingFrameworkKind.AzureServiceBusSdk, "Azure Service Bus SDK", MessagingFrameworkSupport.DetectedNotReviewed, "client", [Ref(3)])],
            Findings = [new("not-reviewed:AzureServiceBusSdk", MessagingFindingKind.DetectedNotReviewed, MessagingFindingSeverity.Info, "Azure Service Bus SDK: detected, not reviewed", "Review by hand.", "Azure Service Bus SDK", [Ref(3)])],
            NotChecked = [new("Azure Service Bus SDK", "detected, not reviewed: its routes, retries and dead-lettering are not read")],
        };
        var page = Page();

        page.Find("[data-testid=mr-summary]").GetAttribute("data-state").Should().Be(nameof(BirkNext.Readiness.ReadinessState.ReadyWithLimits));
        page.Find("[data-testid=mr-summary-line]").TextContent.Should().Contain("Partly reviewed").And.Contain("Azure Service Bus SDK");
        page.Find("[data-ui-evidence-limit]").GetAttribute("data-ui-evidence-limit").Should().Be("Azure Service Bus SDK");
    }

    [Fact]
    public void A_publish_before_commit_finding_makes_the_pill_Not_ready_and_Run_stays_enabled()
    {
        _review = Review() with
        {
            Findings = [.. Review().Findings, new("publish-before-commit:OrderService:Create:20", MessagingFindingKind.PublishBeforeCommit, MessagingFindingSeverity.High,
                "OrderService.Create: sends before the data is saved", MessagingReviewText.PublishBeforeCommitText, "OrderService.Create", [Ref(18), Ref(20)])],
        };
        var page = Page();

        page.Find("[data-testid=mr-summary]").GetAttribute("data-state").Should().Be("NotReady");
        page.Find("[data-testid=mr-readiness-pill]").GetAttribute("data-state").Should().Be("NotReady", "the pill says the same as the findings summary");
        var run = page.Find("[data-testid=mr-run]");
        run.HasAttribute("disabled").Should().BeFalse("findings never disable Run: only prerequisites do");
        run.GetAttribute("aria-disabled").Should().NotBe("true");
    }

    [Fact]
    public void The_message_flow_diagram_is_built_from_the_analysed_handlers()
    {
        var page = Page();
        var nodes = page.FindAll("[data-testid=mr-diagram-node]").Select(n => n.GetAttribute("data-node")).ToList();
        nodes.Should().Contain(["msg:PaymentReceived", "handler:h1"]);

        _review = Review() with
        {
            Handlers = [.. Review().Handlers, new() { Id = "h3", Service = "OrderService", Class = "RefundHandler", Method = "Handle", MessageType = "PaymentReceived", Outbox = "Sends nothing", Evidence = Ref(60) }],
        };
        Page().FindAll("[data-testid=mr-diagram-node]").Select(n => n.GetAttribute("data-node")).Should().Contain("handler:h3", "a new handler is a new node");
    }

    [Fact]
    public void The_default_view_stays_within_the_text_budget()
    {
        var page = Page();
        VisibleWords(page.Find("[data-testid=mr-page]")).Should().BeLessThanOrEqualTo(TextBudget, "«Too much text» (BLOCKER): long explanations live in tooltips, fold-outs and the guide");
    }

    /// <summary>The words a reader sees on the default view (closed fold-outs, tooltips and hidden parts not counted). Only ever lowered.</summary>
    internal const int TextBudget = 300;

    private static IEnumerable<AngleSharp.Dom.IText> Texts(AngleSharp.Dom.INode node)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child is AngleSharp.Dom.IText text) yield return text;
            foreach (var inner in Texts(child)) yield return inner;
        }
    }

    private static int VisibleWords(AngleSharp.Dom.IElement root)
    {
        var words = 0;
        foreach (var text in Texts(root))
        {
            var hidden = false;
            for (var e = text.ParentElement; e is not null && !hidden; e = e.ParentElement)
            {
                if (e.LocalName is "title" or "style" or "script" || e.HasAttribute("hidden")) hidden = true;
                else if (e.LocalName == "details" && !e.HasAttribute("open"))
                {
                    var inSummary = false;
                    for (var s = text.ParentElement; s is not null && s != e; s = s.ParentElement) if (s.LocalName == "summary") inSummary = true;
                    hidden = !inSummary;
                }
            }
            if (!hidden) words += text.Data.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        }
        return words;
    }

    [Fact]
    public void Readiness_is_one_report_never_greener_than_the_details()
    {
        var page = Page();

        var report = P.Readiness(new P.ReadinessInput(true, true, 1, _review, null, null, null));
        report.State.Should().Be(ToolReadinessState.ReadyWithLimits, "a handler without a policy and stand-in-only checks are limits");
        report.Limits.Select(l => l.Text).Should().Contain(t => t.Contains("stand-in", StringComparison.OrdinalIgnoreCase));
        page.Find("[data-testid=mr-readiness-pill]").TextContent.Should().Contain("Ready with limits");
        page.Find("[data-testid=mr-readiness-card]").TextContent.Should().Contain("Ready with limits");

        P.Readiness(new P.ReadinessInput(true, true, 0, null, null, null, null)).State.Should().Be(ToolReadinessState.NotReady);
        P.Readiness(new P.ReadinessInput(true, false, 1, null, null, null, null)).State.Should().Be(ToolReadinessState.NotReady);
        P.Readiness(new P.ReadinessInput(true, true, 1, _review! with { State = MessagingReviewText.NeedsReanalysis }, null, null, null)).State.Should().Be(ToolReadinessState.NotReady);
    }

    [Fact]
    public void Handlers_are_cards_with_badges_and_the_code_names_behind_Where_this_comes_from()
    {
        var page = Page();

        page.FindAll("[data-testid=mr-handler]").Should().HaveCount(2);
        var missing = page.Find("[data-testid=mr-policy-default]");
        missing.TextContent.Should().Contain("No error policy");
        missing.GetAttribute("title").Should().Contain(MessagingReviewText.DefaultPolicy);
        page.FindAll("[data-testid=mr-handler-evidence] [data-source-ref]").Should().NotBeEmpty("file:line is behind «Where this comes from»");
        page.Find("[data-testid=mr-handler][data-handler='PaymentReceivedHandler.Handle'] h4").TextContent.Should().NotContain(".cs");
        page.Find("[data-testid=mr-findings]").TextContent.Should().Contain("Handler without an error policy");
        page.Find("[data-testid=mr-finding-fix]").TextContent.Should().NotBeNullOrWhiteSpace("each finding card says what to do");
    }

    [Fact]
    public void The_Terraform_match_shows_environments_and_never_production()
    {
        var page = Page(P.ViewQueues);

        page.FindAll("[data-testid=mr-broker-env]").Select(e => e.TextContent.Trim()).Should().Contain(["TT02", "QA"]);
        page.Find("[data-testid=mr-broker]").TextContent.Should().NotContainEquivalentOf("prod ").And.NotContain("PROD");
        page.Find("[data-testid=mr-broker-note]").GetAttribute("title").Should().Contain(MessagingReviewText.ProductionHidden);
        page.Find("[data-testid=mr-broker-row][data-entity=payments]").GetAttribute("data-state").Should().Be("Matches");
    }

    [Fact]
    public void Checks_say_never_QA_above_the_run_button_and_show_the_run()
    {
        var page = Page(P.ViewChecks);

        var markup = page.Markup;
        markup.IndexOf("data-testid=\"mr-never-qa\"", StringComparison.Ordinal).Should().BeLessThan(markup.IndexOf("data-testid=\"mr-run\"", StringComparison.Ordinal));
        page.Find("[data-testid=mr-never-qa]").GetAttribute("title").Should().Contain("QA");
        page.Find("[data-testid=mr-not-run]");
        page.Find("[data-testid=mr-run]").Click();
        page.WaitForAssertion(() => page.FindAll("[data-testid=mr-check]").Should().HaveCount(MessagingCheckIds.All.Count));
        page.Find("[data-testid=mr-run-summary]").TextContent.Should().Contain("Passed what could be checked", "one check was not checked: never greener than the details");
    }

    [Fact]
    public void Running_is_disabled_with_a_reason_when_nothing_is_reviewed()
    {
        _review = Review() with { State = MessagingReviewText.NoMessaging, StateReason = "No messaging framework was found." };
        var page = Page(P.ViewChecks);

        page.FindAll("[data-testid=mr-run]").Should().OnlyContain(b => b.HasAttribute("disabled"));
    }

    [Fact]
    public void Testplans_show_the_seed_note_and_say_why_recording_is_disabled()
    {
        var page = Page(P.ViewTestplans);

        page.WaitForAssertion(() => page.Find("[data-testid=mr-tp-seed]").GetAttribute("title").Should().Contain("Meldinger røyktest"));
        page.Find("[data-testid=mr-tp-seed]").TextContent.Should().Contain("Fra BirkNext");
        page.Find("[data-testid=mr-tp-record]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-testid=mr-tp-why]").TextContent.Should().NotBeNullOrWhiteSpace("a disabled button says why");
    }

    [Fact]
    public void Without_source_analysis_or_a_snapshot_the_page_says_what_to_do()
    {
        _sources = new(true, [], null, null);
        _review = null;
        Page().Find("[data-testid=mr-no-source]").TextContent.Should().NotBeNullOrWhiteSpace();
        _sources = new(false, [], null, null);
        Page().Find("[data-testid=mr-no-source-analysis]").TextContent.Should().Contain("Source Analysis");
    }
}
