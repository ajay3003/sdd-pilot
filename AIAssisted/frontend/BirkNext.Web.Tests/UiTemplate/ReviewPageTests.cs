using System.Text.RegularExpressions;
using BirkNext.Readiness;
using BirkNext.Reviews;
using BirkNext.Ui;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>
/// 2026-12-15 (user: «Similarly, a review template common to all review pages»; AIAssisted/docs/ui-rules.md rule 0): the kit ReviewPage. It composes
/// ReadinessPage (one pill, one card, the action's disabled reason), and adds the review layout: «What was reviewed» (the kit Diagram; a node
/// click filters the findings), scope, folded advanced settings, the summary from the SAME findings as the cards (never greener: G-RV2), findings by
/// severity and area with duplicates merged across environments, extras as tabs, and the earlier runs. G-RV1 holds every page in
/// AIAssisted/docs/review-inventory.md to the template.
/// </summary>
[Trait("Category", "UiTemplate")]
public sealed class ReviewPageTests : BunitContext
{
    /// <summary>G-RV1: the review pages not on ReviewPage yet (the `next` rows of review-inventory.md). Only ever lowered.</summary>
    internal const int NotMigratedCeiling = 10;

    public ReviewPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddBirkNextUi();
    }

    private static readonly IReadOnlyList<Diagram.DiagramNode> Nodes = [new("gw", "Gateway"), new("orders", "Orders API"), new("billing", "Billing API")];
    private static readonly IReadOnlyList<Diagram.DiagramEdge> Edges = [new("gw", "orders"), new("gw", "billing")];

    private static readonly IReadOnlyList<ReviewFinding> Findings =
    [
        new("t-qa", "Route has no timeout", ReviewSeverity.High, "Routes") { Environments = ["qa"], Fix = "Set a timeout", Nodes = ["orders"], Evidence = [new("Route /orders", "src/gateway/appsettings.QA.json", 12)] },
        new("t-test", "Route has no timeout", ReviewSeverity.High, "Routes") { Environments = ["test", "prod"], Fix = "Set a timeout", Nodes = ["orders"] },
        new("retry", "Retries without back-off", ReviewSeverity.Medium, "Resilience") { Environments = ["qa"], Fix = "Add back-off", Nodes = ["billing"] },
    ];

    private static RenderFragment Text(string testId, string text) => b =>
    {
        b.OpenElement(0, "p");
        b.AddAttribute(1, "data-testid", testId);
        b.AddContent(2, text);
        b.CloseElement();
    };

    private sealed record Data(IReadOnlyList<ReviewFinding>? Findings, ReviewCoverage? Coverage, IReadOnlyList<Diagram.DiagramEdge> Edges);

    private static readonly Data Default = new(Findings, new ReviewCoverage(3, 3) { Unit = "routes" }, Edges);

    private IRenderedComponent<ReviewPage> Page(Action<ComponentParameterCollectionBuilder<ReviewPage>>? more = null, Data? data = null, ReadinessReport? report = null) =>
        Render<ReviewPage>(p =>
        {
            p.Add(x => x.Title, "Example review").Add(x => x.TestIdPrefix, "rv").Add(x => x.Purpose, "Checks routes and timeouts before a release.")
             .Add(x => x.GuideHref, "/user-guide#reviews").Add(x => x.Evidence, ["YARP"]).Add(x => x.EvidenceLimits, ["Bicep"])
             .Add(x => x.Report, report ?? ReadinessReport.From([], "Ready to run.", null))
             .Add(x => x.DiagramNodes, Nodes).Add(x => x.DiagramEdges, (data ?? Default).Edges)
             .Add(x => x.Scope, Text("scope", "Environment filter"))
             .Add(x => x.Advanced, Text("advanced", "Threshold"))
             .Add(x => x.Action, (RenderFragment<ReadinessActionContext>)(_ => Text("action", "Run review")))
             .Add(x => x.Findings, (data ?? Default).Findings).Add(x => x.Coverage, (data ?? Default).Coverage)
             .Add(x => x.ExtraTabs, [new Tabs.TabItem("plans", "Testplans")]).Add(x => x.SelectedExtra, "plans").Add(x => x.Extras, Text("extras", "Plans"))
             .Add(x => x.History, Text("history-list", "Earlier"));
            more?.Invoke(p);
        });

    [Fact]
    public void It_composes_ReadinessPage_one_pill_one_card_and_the_review_layout_in_order()
    {
        var cut = Page();
        cut.FindAll("[data-ui-readiness-page]").Should().ContainSingle("ReviewPage renders through ReadinessPage");
        cut.FindAll("[data-ui-readiness-pill]").Should().ContainSingle();
        cut.FindAll("[data-ui-readiness]").Should().ContainSingle("one readiness card, never one per tab");
        cut.Find("[data-testid=rv-readiness-pill]").Should().NotBeNull();
        cut.Find("[data-testid=rv-lead]").TextContent.Should().Be("Checks routes and timeouts before a release.");
        cut.Find("[data-testid=rv-evidence] [data-ui-evidence=YARP]").Should().NotBeNull("a detected product is an evidence badge, never a title word");
        cut.Find("[data-ui-evidence-limit=Bicep]").Should().NotBeNull("a type that cannot be read is a limit badge");
        cut.Find("h1").TextContent.Should().Be("Example review");

        var order = cut.FindAll("[data-testid=rv-what-reviewed], [data-testid=scope], [data-testid=rv-advanced], [data-ui-readiness], [data-testid=action], [data-testid=rv-summary], [data-testid=rv-findings], [data-testid=rv-extras], [data-testid=rv-history]")
            .Select(e => e.GetAttribute("data-testid") ?? "card").ToList();
        order.Should().Equal("rv-readiness-card", "scope", "rv-advanced", "rv-what-reviewed", "action", "rv-summary", "rv-findings", "rv-extras", "rv-history");
        cut.Find("[data-testid=rv-advanced]").HasAttribute("open").Should().BeFalse("advanced settings start folded");
        cut.Find("[data-testid=rv-history]").HasAttribute("open").Should().BeFalse("the earlier runs are a fold-out");
    }

    [Fact]
    public void A_high_finding_makes_the_pill_Not_ready_but_never_disables_the_action()
    {
        // 2026-12-15 user rule for every ReviewPage: findings feed the pill's state, never RunDisabledReason; only prerequisites disable the action.
        ReadinessActionContext? seen = null;
        var cut = Page(p => p.Add(x => x.Action, (RenderFragment<ReadinessActionContext>)(ctx => { seen = ctx; return Text("action", "Run review"); })));

        cut.Find("[data-testid=rv-summary]").GetAttribute("data-state").Should().Be("NotReady");
        cut.Find("[data-testid=rv-readiness-pill]").GetAttribute("data-state").Should().Be("NotReady", "the pill says the same as the findings summary");
        cut.Find("[data-testid=rv-readiness-card]").GetAttribute("data-state").Should().Be("NotReady");
        seen!.DisabledReason.Should().BeNull("a finding is a result, not a missing prerequisite: Check again stays enabled");
        seen.CanRun.Should().BeTrue();

        var blocked = Page(p => p.Add(x => x.Action, (RenderFragment<ReadinessActionContext>)(ctx => { seen = ctx; return Text("action", "Run review"); })),
            report: ReadinessReport.From([new ReadinessNeed("No analysed source")], "Ready to run.", null));
        seen!.DisabledReason.Should().Be("No analysed source", "a real prerequisite still disables the action");
        blocked.Find("[data-testid=rv-readiness-pill]").GetAttribute("data-state").Should().Be("NotReady");

        Page(data: Default with { Findings = [.. Findings.Where(f => f.Severity == ReviewSeverity.Medium)] })
            .Find("[data-testid=rv-readiness-pill]").GetAttribute("data-state").Should().Be("ReadyWithLimits", "Medium and Low findings are limits and the pill must match the summary");
    }

    [Fact]
    public void Identical_findings_across_environments_are_one_card_with_environment_badges_and_production_is_never_shown()
    {
        var cut = Page();
        var cards = cut.FindAll("[data-testid=rv-finding]");
        cards.Should().HaveCount(2, "the QA and TEST timeouts are one finding");
        var timeout = cards.Single(c => c.GetAttribute("data-finding") == "t-qa");
        timeout.QuerySelectorAll("[data-testid=rv-finding-environment]").Select(e => e.TextContent.Trim()).Should().Equal("QA", "TEST");
        cut.Markup.Should().NotContain("PROD");
        timeout.QuerySelector("[data-testid=rv-finding-fix]")!.TextContent.Should().Contain("Set a timeout");
        timeout.QuerySelector("[data-testid=rv-finding-evidence] [data-ui-source-ref]")!.TextContent.Should().Be("appsettings.QA.json:12", "the evidence is in «Where this comes from», through SourceRef");
    }

    [Fact]
    public void Findings_are_grouped_by_severity_then_area_and_an_empty_group_is_one_muted_line()
    {
        var cut = Page();
        cut.FindAll("[data-testid=rv-severity-group]").Select(g => g.GetAttribute("data-severity")).Should().Equal("High", "Medium");
        cut.FindAll("[data-testid=rv-empty-group]").Select(g => g.GetAttribute("data-severity")).Should().Equal("Critical", "Low");
        cut.Find("[data-testid=rv-severity-group][data-severity=High] [data-testid=rv-area]").GetAttribute("data-area").Should().Be("Routes");
        cut.Find("[data-testid=rv-finding][data-severity=High]").ClassList.Should().Contain("ui-color-danger", "severity colours come from the kit");
        cut.Find("[data-testid=rv-finding][data-severity=Medium]").ClassList.Should().Contain("ui-color-warning");
    }

    [Fact]
    public void The_summary_comes_from_the_same_findings_as_the_cards()
    {
        var cut = Page();
        var metrics = cut.FindAll("[data-testid=rv-metric]").ToDictionary(m => m.GetAttribute("data-severity")!, m => m.QuerySelector(".ui-metric-value")!.TextContent);
        metrics["High"].Should().Be("1", "the merged card counts once");
        metrics["Medium"].Should().Be("1");
        metrics["Critical"].Should().Be("0");
        cut.Find("[data-testid=rv-summary]").GetAttribute("data-state").Should().Be(nameof(ReadinessState.NotReady), "a high finding is a blocker in the shared engine");
        cut.Find("[data-testid=rv-coverage-value]").TextContent.Should().Be("3 / 3");
    }

    [Theory]
    [InlineData(ReviewSeverity.High)]
    [InlineData(ReviewSeverity.Critical)]
    public void High_or_critical_findings_make_the_shared_pill_not_ready_without_disabling_a_rerun(ReviewSeverity severity)
    {
        var finding = new ReviewFinding("blocker", "A blocking issue", severity, "Review") { Fix = "Fix the issue" };
        var cut = Render<ReviewPage>(p => p.Add(x => x.Title, "Example review")
            .Add(x => x.TestIdPrefix, "rv")
            .Add(x => x.Purpose, "Checks routes and timeouts before a release.")
            .Add(x => x.Report, ReadinessReport.From([], "Ready to run.", null))
            .Add(x => x.Findings, [finding])
            .Add(x => x.Coverage, new ReviewCoverage(3, 3) { Unit = "routes" })
            .Add(x => x.Action, (RenderFragment<ReadinessActionContext>)(ctx => b =>
            {
                b.OpenComponent<Button>(0);
                b.AddAttribute(1, "data-testid", "rerun");
                b.AddAttribute(2, "Disabled", ctx.DisabledReason is not null);
                b.AddAttribute(3, "DisabledReason", ctx.DisabledReason);
                b.AddAttribute(4, "ChildContent", (RenderFragment)(child => child.AddContent(0, "Run review")));
                b.CloseComponent();
            })));

        cut.Find("[data-testid=rv-readiness-pill]").GetAttribute("data-state").Should().Be("NotReady");
        cut.Find("[data-testid=rerun]").HasAttribute("disabled").Should().BeFalse("findings do not prevent checking a fix");
        cut.Find("[data-testid=rerun]").HasAttribute("data-disabled-reason").Should().BeFalse();
    }

    [Fact]
    public void A_decision_filter_changes_visible_cards_but_keeps_the_summary_on_all_findings()
    {
        var cut = Page(more: p => p.Add(x => x.FindingFilter, finding => finding.Id == "t-qa"));

        cut.FindAll("[data-testid=rv-finding]").Should().ContainSingle();
        cut.Find("[data-testid=rv-summary]").GetAttribute("data-state").Should().Be("NotReady");
        cut.Find("[data-testid=rv-metric][data-severity=Medium]").TextContent.Should().Contain("1");
    }
    [Fact]
    public void G_RV2_no_findings_with_partial_coverage_is_ready_with_limits_never_green()
    {
        var cut = Page(data: Default with { Findings = [], Coverage = new ReviewCoverage(2, 4) { Unit = "routes", NotChecked = [new("Route /legacy", "its configuration could not be read")] } });
        var summary = cut.Find("[data-testid=rv-summary]");
        summary.GetAttribute("data-state").Should().Be(nameof(ReadinessState.ReadyWithLimits));
        cut.Find("[data-testid=rv-summary-state]").TextContent.Should().Contain("Ready with limits");
        cut.Find("[data-testid=rv-summary-state]").ClassList.Should().NotContain("ui-color-success");
        cut.Find("[data-testid=rv-not-checked-item]").TextContent.Should().Contain("Route /legacy").And.Contain("could not be read");
        cut.Find("[data-testid=rv-no-findings]").TextContent.Should().Be("No findings.");
    }

    [Theory]
    [InlineData(0, 4, 4, ReadinessState.Ready)]
    [InlineData(0, 3, 4, ReadinessState.ReadyWithLimits)]
    [InlineData(1, 4, 4, ReadinessState.ReadyWithLimits)]
    public void G_RV2_the_summary_is_green_only_without_findings_and_with_full_coverage(int lowFindings, int checkedCount, int total, ReadinessState expected)
    {
        var findings = Enumerable.Range(0, lowFindings).Select(i => new ReviewFinding($"f{i}", "Old package", ReviewSeverity.Low, "Packages"));
        var summary = ReviewFindings.Summarize(findings, new ReviewCoverage(checkedCount, total));
        summary.State.Should().Be(expected);
        summary.IsGreen.Should().Be(expected == ReadinessState.Ready);
        if (expected != ReadinessState.Ready) summary.Line.Should().NotContain("everything was checked");
    }

    [Fact]
    public void G_RV2_only_informational_findings_with_a_framework_not_reviewed_is_partly_reviewed_never_green()
    {
        // 2026-12-15 (Messaging Review BLOCKER): «Azure Service Bus SDK: detected, not reviewed» under a green «Nothing to check».
        var findings = new[] { new ReviewFinding("sdk", "Azure Service Bus SDK: detected, not reviewed", ReviewSeverity.Info, "Frameworks") };
        var summary = ReviewFindings.Summarize(findings, new ReviewCoverage(8, 8) { NotChecked = [new("Azure Service Bus SDK", "detected, not reviewed")] });
        summary.State.Should().Be(ReadinessState.ReadyWithLimits);
        summary.IsGreen.Should().BeFalse();
        summary.Line.Should().Contain("Partly reviewed").And.Contain("Azure Service Bus SDK").And.NotContain("No findings");
    }

    [Fact]
    public async Task A_click_on_a_diagram_node_filters_the_findings_and_Show_all_clears_it()
    {
        var cut = Page();
        cut.Find("[data-testid=rv-what-reviewed]").HasAttribute("open").Should().BeFalse("the diagram starts folded so the scope and findings stay in view");
        await cut.Find("[data-testid=rv-what-reviewed]").TriggerEventAsync("ondetailstoggle", new DetailsToggleEventArgs { Open = true });
        cut.Find("[data-testid=rv-what-reviewed]").HasAttribute("open").Should().BeTrue("the reader can open the diagram on demand");
        cut.Find("[data-testid=rv-diagram-node][data-node=billing]").Click();
        cut.FindAll("[data-testid=rv-finding]").Select(c => c.GetAttribute("data-finding")).Should().Equal("retry");
        cut.Find("[data-testid=rv-node-filter]").TextContent.Should().Contain("Billing API");
        cut.Find("[data-testid=rv-summary]").GetAttribute("data-state").Should().Be(nameof(ReadinessState.NotReady), "the summary stays the whole result");
        cut.Find("[data-testid=rv-node-filter-clear]").Click();
        cut.FindAll("[data-testid=rv-finding]").Should().HaveCount(2);
    }

    [Fact]
    public void Without_relations_What_was_reviewed_is_folded_and_without_a_result_there_is_no_summary()
    {
        var cut = Page(data: Default with { Edges = [], Findings = null });
        cut.Find("[data-testid=rv-what-reviewed]").HasAttribute("open").Should().BeFalse();
        cut.Find("[data-testid=rv-what-reviewed]").GetAttribute("data-relations").Should().Be("false");
        cut.FindAll("[data-testid=rv-summary], [data-testid=rv-findings]").Should().BeEmpty("nothing was reviewed yet");
    }

    [Fact]
    public void Compare_is_shown_only_where_the_review_has_a_compare_view()
    {
        Page().FindAll("[data-testid=rv-compare]").Should().BeEmpty();
        Page(p => p.Add(x => x.CompareHref, "compare/reviews/1")).Find("[data-testid=rv-compare]").GetAttribute("href").Should().Be("compare/reviews/1");
    }

    [Fact]
    public void Norwegian_texts_come_from_the_Language_parameter()
    {
        var cut = Page(p => p.Add(x => x.Language, "nb"));
        cut.Find("[data-testid=rv-guide-link]").TextContent.Should().Contain("Slik gjør du");
        cut.Find("[data-testid=rv-what-reviewed-toggle]").TextContent.Should().Contain("Hva som ble gjennomgått");
        cut.Find("[data-testid=rv-severity-group][data-severity=High]").TextContent.Should().Contain("Høy");
    }

#if DEBUG
    [Fact]
    public void A_purpose_longer_than_the_text_budget_is_a_developer_error()
    {
        var act = () => Render<ReviewPage>(p => p.Add(x => x.Title, "x").Add(x => x.Purpose, string.Join(' ', Enumerable.Repeat("word", 16))));
        act.Should().Throw<InvalidOperationException>().WithMessage("*at most 15*");
    }
#endif

    // ── G-RV1: the review inventory ──────────────────────────────────────────────────────────────────────────────────────────────

    internal static string InventoryPath => Path.Combine(UiTemplatePaths.RepositoryRoot, "AIAssisted", "docs", "review-inventory.md");

    internal sealed record ReviewRow(string Review, string Source, string Status, string Job);

    /// <summary>The rows of review-inventory.md (columns: Review · Source · Status · Migrated by).</summary>
    internal static IReadOnlyList<ReviewRow> Inventory() =>
        [.. File.ReadAllLines(InventoryPath)
            .Select(l => l.StartsWith('|')
                ? l.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray()
                : Regex.Split(l.Trim(), @"\s{3,}"))
            .Where(c => c.Length >= 4 && Regex.IsMatch(c[1], "`[^`]+`"))
            .Select(c => new ReviewRow(c[0], Regex.Match(c[1], "`([^`]+)`").Groups[1].Value, c[2], c[3]))];

    private static readonly Regex ReviewName = new("(?:Review|Analysis|Auditor|Drift|Alignment|Suggestions)", RegexOptions.Compiled);

    [Fact]
    public void G_RV1_every_migrated_review_renders_through_ReviewPage_once()
    {
        var rows = Inventory();
        rows.Should().HaveCountGreaterThanOrEqualTo(20);
        rows.Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)).Should().NotBeEmpty("Dependency Review is the model page");
        foreach (var row in rows)
        {
            File.Exists(Path.Combine(UiTemplatePaths.Web, row.Source)).Should().BeTrue($"«{row.Review}» names an existing file ({row.Source})");
            row.Status.Should().MatchRegex(@"^(?:migrated|next|other: (?:ReadinessPage|ExplorerPage|DashboardPage) — .{12,})", $"«{row.Review}»: migrated, next (with the job) or other: <template> — <reason>");
            if (row.Status.StartsWith("next", StringComparison.Ordinal)) row.Job.Should().NotBeNullOrWhiteSpace($"«{row.Review}» is migrated by a job");
        }
        foreach (var row in rows.Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, row.Source));
            Regex.Matches(text, @"<ReviewPage\b").Count.Should().Be(1, $"«{row.Review}» is marked migrated, so it renders one <ReviewPage>");
            text.Should().NotContain("<ReadinessCard").And.NotContain("<ReadinessPill").And.NotContain("<PageHeader", $"«{row.Review}» gets its title row and readiness from the template");
        }
    }

    [Fact]
    public void G_RV1_a_new_review_page_must_be_in_the_inventory_and_the_queue_only_shrinks()
    {
        var listed = Inventory().Select(r => r.Source).ToHashSet(StringComparer.Ordinal);
        var reviews = Directory.EnumerateFiles(Path.Combine(UiTemplatePaths.Web, "Pages"), "*.razor", SearchOption.AllDirectories)
            .Where(f => ReviewName.IsMatch(Path.GetFileNameWithoutExtension(f)))
            .Select(f => (File: f, Text: File.ReadAllText(f)))
            .Where(p => Regex.IsMatch(p.Text, @"(?m)^@page\b") && !p.Text.Contains("RedirectOnlyPage", StringComparison.Ordinal))
            .Select(p => Path.GetRelativePath(UiTemplatePaths.Web, p.File).Replace('\\', '/')).ToList();
        reviews.Should().NotBeEmpty();
        reviews.Where(r => !listed.Contains(r)).Should().BeEmpty("every review page is listed in AIAssisted/docs/review-inventory.md and renders through ReviewPage (or says which template it uses instead)");
        Inventory().Count(r => r.Status.StartsWith("next", StringComparison.Ordinal)).Should().BeLessThanOrEqualTo(NotMigratedCeiling,
            "the review pages not on ReviewPage yet may only shrink; a new review page renders through ReviewPage from the start");
    }

    [Fact]
    public void The_migrated_reviews_files_hold_no_page_built_readiness_or_summary()
    {
        foreach (var row in Inventory().Where(r => r.Status.StartsWith("migrated", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(Path.Combine(UiTemplatePaths.Web, row.Source));
            text.Should().NotMatchRegex(@"data-testid=""\w+-(?:kpis|steps|ready-details|readiness-state)""", $"«{row.Review}»: no page-built KPI tiles, step list or readiness table");
            if (row.Source == "Pages/PerformanceTestReview.razor")
            {
                text.Should().Contain("data-testid=\"ptp-run-results\"", "PTR keeps the separate automated test-plan execution result in its extra view");
                text.Should().Contain("Findings=", "the review summary is supplied to ReviewPage from the finding adapter");
            }
            else
            {
                text.Should().NotContain("AlertSeverity.Success", $"«{row.Review}»: a green summary comes from ReviewFindings.Summarize, never a hand-coded success alert");
            }
        }
    }
}
