using BirkNext.DeliveryReporting;
using DeliveryReportingPage = BirkNext.Web.Pages.DeliveryReporting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>Delivery Reporting page: its own projects, snapshots and frozen reports only; management-first overview; default story filter.</summary>
public sealed class DeliveryReportingPageTests : BunitContext
{
    internal static readonly Guid ProjectId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    internal static readonly Guid ReportId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Monday = new(2026, 10, 26, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Friday = new(2026, 10, 30, 15, 0, 0, TimeSpan.Zero);
    private readonly FakeApi _api = new();
    private readonly BirkNext.Web.Tests.Components.DeliveryAzureDevOpsImportTests.FakeApi _ado = new();

    public DeliveryReportingPageTests()
    {
        Services.AddSingleton<IDeliveryReportingApiService>(_api);
        Services.AddSingleton<IDeliveryAzureDevOpsApiService>(_ado);
        Services.AddSingleton(new BirkNext.Web.Services.Operations.BackgroundOperationService());
        Services.AddSingleton(new DeliveryReportingSession());
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    internal sealed class FakeApi : IDeliveryReportingApiService
    {
        public TaskCompletionSource? GenerateGate { get; set; }
        public int Generated { get; private set; }
        public int Exports { get; private set; }
        public List<DeliveryProject> Projects { get; } = [new(ProjectId, "M2LB", null, Monday, Friday, 2, 1)];
        public List<DeliverySnapshotSummary> Snapshots { get; } =
        [
            new() { Id = Guid.NewGuid(), ProjectId = ProjectId, Label = "Friday", EffectiveAt = Friday, ImportedAt = Friday, Role = DeliverySnapshotRole.Current, SourceType = DeliverySourceType.ZipUpload, SourceFileName = "m2lb.zip", FeatureCount = 2, TaskCount = 12, CompletedTaskCount = 8, Coverage = DeliveryCoverage.Complete },
            new() { Id = Guid.NewGuid(), ProjectId = ProjectId, Label = "Monday", EffectiveAt = Monday, ImportedAt = Friday, Role = DeliverySnapshotRole.Baseline, SourceType = DeliverySourceType.GitArchive, SourceFileName = "m2lb-mon.zip", FeatureCount = 2, TaskCount = 12, CompletedTaskCount = 4, Coverage = DeliveryCoverage.Complete, ReportCount = 1 },
        ];
        public WeeklyDeliveryReport Report { get; set; } = SampleReport();
        public List<Guid> Deleted { get; } = [];

        /// <summary>A failure of the project list (cleared to let a retry succeed).</summary>
        public string? ProjectsError { get; set; }
        public Task<(List<DeliveryProject> Projects, string? Error)> ProjectsAsync(CancellationToken ct = default) =>
            Task.FromResult(ProjectsError is { } error ? (new List<DeliveryProject>(), (string?)error) : (Projects, (string?)null));
        public Task<(DeliveryProject? Project, string? Error)> CreateProjectAsync(string name, string? description, CancellationToken ct = default) =>
            Task.FromResult<(DeliveryProject?, string?)>((new(Guid.NewGuid(), name, description, Friday, Friday, 0, 0), null));
        /// <summary>What the next ZIP preview / confirmation returns (default: not used).</summary>
        public DeliveryImportPreview? NextPreview { get; set; }
        public DeliveryImportCommitResult NextCommit { get; set; } = new(null, null, "not used");
        public Task<(DeliveryImportPreview? Preview, string? Error)> PreviewAsync(Guid? projectId, string fileName, Stream content, CancellationToken ct = default) =>
            Task.FromResult<(DeliveryImportPreview?, string?)>(NextPreview is { } next ? (next, null) : (null, "not used"));
        public Task<DeliveryImportCommitResult> CommitAsync(Guid stagingId, DeliveryImportCommitRequest request, CancellationToken ct = default) => Task.FromResult(NextCommit);
        public Task DiscardAsync(Guid stagingId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<List<DeliverySnapshotSummary>> SnapshotsAsync(Guid projectId, CancellationToken ct = default) => Task.FromResult(Snapshots.ToList());
        public Task<DeliverySnapshotDetail?> SnapshotAsync(Guid projectId, Guid snapshotId, CancellationToken ct = default) => Task.FromResult<DeliverySnapshotDetail?>(null);
        public Task<(DeliverySnapshotSummary? Snapshot, string? Error)> UpdateSnapshotAsync(Guid projectId, Guid snapshotId, UpdateDeliverySnapshotRequest request, CancellationToken ct = default) =>
            Task.FromResult<(DeliverySnapshotSummary?, string?)>((null, null));
        public Task<string?> DeleteSnapshotAsync(Guid projectId, Guid snapshotId, CancellationToken ct = default)
        {
            Deleted.Add(snapshotId);
            Snapshots.RemoveAll(s => s.Id == snapshotId);
            return Task.FromResult<string?>(null);
        }
        public Task<DeliveryBaselineSuggestion?> SuggestBaselineAsync(Guid projectId, Guid currentId, CancellationToken ct = default) =>
            Task.FromResult<DeliveryBaselineSuggestion?>(new(Snapshots[^1].Id, "Earliest snapshot in the week of the current snapshot (2026-10-26).", false, [Snapshots[^1].Id]));
        /// <summary>The saved reports of the project (null = the one sample report).</summary>
        public List<DeliveryReportSummaryRow>? ReportRows { get; set; }
        public Task<List<DeliveryReportSummaryRow>> ReportsAsync(Guid projectId, CancellationToken ct = default) =>
            Task.FromResult(ReportRows ?? new List<DeliveryReportSummaryRow> { new(ReportId, Report.Title, Report.WeekLabel, Monday, Friday, Friday, Report.Coverage, "Monday", "Friday", 1, Report.Attention.Count) });
        public DeliveryComparisonPreview? Comparison { get; set; }
        public List<(Guid Baseline, Guid Current)> PreviewRequests { get; } = [];
        public GenerateWeeklyReportRequest? LastGenerate { get; private set; }
        public Task<(DeliveryComparisonPreview? Preview, string? Error)> ComparisonPreviewAsync(Guid projectId, Guid baselineId, Guid currentId, CancellationToken ct = default)
        {
            PreviewRequests.Add((baselineId, currentId));
            return Task.FromResult<(DeliveryComparisonPreview?, string?)>((Comparison, Comparison is null ? "no preview" : null));
        }
        public async Task<(WeeklyDeliveryReport? Report, string? Error)> GenerateAsync(GenerateWeeklyReportRequest request, CancellationToken ct = default)
        {
            LastGenerate = request;
            Generated++;
            if (GenerateGate is { } gate) await gate.Task;
            return (Report, null);
        }
        public Task<WeeklyDeliveryReport?> ReportAsync(Guid projectId, Guid reportId, CancellationToken ct = default) => Task.FromResult<WeeklyDeliveryReport?>(Report);
        public Task<(DeliveryReportExport? Export, string? Error)> ExportAsync(Guid projectId, Guid reportId, DeliveryExportFormat format, bool appendix, bool unchanged, CancellationToken ct = default)
        {
            Exports++;
            return Task.FromResult<(DeliveryReportExport?, string?)>((new("M2LB-Weekly-Delivery-Report-2026-W44.md", "text/markdown", "# report"), null));
        }
        public Task<string?> DeleteReportAsync(Guid projectId, Guid reportId, CancellationToken ct = default) => Task.FromResult<string?>(null);
        /// <summary>The server's Source + Functional scope answer (null = endpoint not available).</summary>
        public Func<BirkNext.Interpretation.CanonicalScopeFilter, DeliveryWorkFilter, DeliveryScopeView?>? Scope { get; set; }
        public List<BirkNext.Interpretation.CanonicalScopeFilter> ScopeRequests { get; } = [];
        public List<DeliveryWorkFilter> WorkRequests { get; } = [];
        public Task<DeliveryScopeView?> ScopeAsync(Guid projectId, Guid? reportId, Guid? snapshotId, BirkNext.Interpretation.CanonicalScopeFilter filter, CancellationToken ct = default,
            DeliveryWorkFilter? work = null)
        {
            ScopeRequests.Add(filter);
            WorkRequests.Add(work ?? new());
            return Task.FromResult(Scope?.Invoke(filter, work ?? new()));
        }
    }

    internal static WeeklyDeliveryReport SampleReport() => new()
    {
        ReportId = ReportId, ProjectId = ProjectId, ProjectName = "M2LB", Title = "M2LB Weekly Delivery Status", WeekLabel = "2026-W44",
        PeriodStart = Monday, PeriodEnd = Friday, GeneratedAt = Friday, Coverage = DeliveryCoverage.Complete,
        Baseline = new() { Label = "Monday", EffectiveAt = Monday, SourceType = DeliverySourceType.GitArchive },
        Current = new() { Label = "Friday", EffectiveAt = Friday, SourceType = DeliverySourceType.ZipUpload },
        Metrics = [new("stories-changed", "Stories changed", 1), new("moved-forward", "Moved forward", 1), new("attention", "Needs attention", 0)],
        ExecutiveSummary = ["1 of 2 stories changed between 26 Oct 2026 and 30 Oct 2026."],
        Stories =
        [
            new() { FeatureKey = "frontend::001-child-search", Title = "Child search", Module = "Frontend", BaselineStatus = DeliveryStatus.InProgress, CurrentStatus = DeliveryStatus.InProgress,
                Movement = DeliveryMovement.Progressed, BaselineTaskCompleted = 3, BaselineTaskTotal = 8, CurrentTaskCompleted = 7, CurrentTaskTotal = 8, TaskDelta = 4, TasksCompletedThisPeriod = 4,
                Reasons = ["Progressed: task completion changed from 3/8 to 7/8"],
                Evidence = new() { SpecPath = "Frontend/specs/001-child-search/spec.md", TasksPath = "Frontend/specs/001-child-search/tasks.md", TasksCompleted = ["T004 Implement search"] } },
            new() { FeatureKey = "frontend::002-case-overview", Title = "Case overview", Module = "Frontend", BaselineStatus = DeliveryStatus.InProgress, CurrentStatus = DeliveryStatus.InProgress,
                Movement = DeliveryMovement.NoSignificantChange, BaselineTaskCompleted = 1, BaselineTaskTotal = 4, CurrentTaskCompleted = 1, CurrentTaskTotal = 4, Reasons = ["Unchanged at 1/4 tasks"] },
        ],
        NextWeekFocus = [new("2 features still in progress (closest to finishing first)", ["Child search (7/8)", "Case overview (1/4)"])],
    };

    private IRenderedComponent<DeliveryReportingPage> RenderAt(string query)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-reporting{query}");
        return Render<DeliveryReportingPage>();
    }

    [Fact]
    public void ScopeTab_RendersTheFunctionalQualityScopePanel_WithTheDeepLinkedScope()
    {
        var scopes = new Moq.Mock<IFunctionalQualityScopeApiService>();
        scopes.Setup(a => a.AvailableAsync(ProjectId, Moq.It.IsAny<CancellationToken>()))
            .ReturnsAsync(((IReadOnlyList<AvailableScope>)[new AvailableScope("profile:skolenaervaer", "Skolenærvær", "Domain flow", "2 module(s)")], (string?)null));
        scopes.Setup(a => a.ResolveAsync(ProjectId, Moq.It.IsAny<ScopeQuery>(), Moq.It.IsAny<CancellationToken>()))
            .ReturnsAsync((new ScopeResolution(new ScopeDefinition { Name = "Skolenærvær", BuiltIn = true }, null, null, FunctionalQualityClassifier.RuleSetVersion, [],
                new(0, 0, 0, 0, 0, new Dictionary<QualityCategory, int>(), new Dictionary<ScopeCoverage, int>(), 0, 0), [], [], FunctionalQualityScopeText.Precedence), (string?)null));
        scopes.Setup(a => a.SnapshotsAsync(ProjectId, Moq.It.IsAny<CancellationToken>())).ReturnsAsync([]);
        Services.AddSingleton(scopes.Object);

        var page = RenderAt($"?project={ProjectId}&tab=scope&scope=profile%3Askolenaervaer");

        page.WaitForAssertion(() => page.Find("[data-testid=fqs-scope-name]").TextContent.Should().Be("Skolenærvær"));
        page.Find("[data-testid=dlr-tab-scope]").ClassList.Should().Contain("active");
        page.Markup.Should().NotContain("<functionalqualityscopepanel", "the panel is a component, never an unknown HTML element");
    }

    [Fact]
    public void Overview_AnswersWhatChangedThisWeek_WithoutTechnicalDetails()
    {
        var page = RenderAt($"?project={ProjectId}");

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-report]"));
        page.Find("h1").TextContent.Should().Be("Delivery Reports", "the page title names the page; the saved report is named below it");
        page.Find("[data-testid=dlr-title]").TextContent.Should().StartWith("M2LB — Weekly Delivery Report");
        page.Find("[data-testid=dlr-context]").TextContent.Should().StartWith("Baseline: ").And.Contain("→ Current: ").And.EndWith("Coverage not determined");
        page.Find("[data-testid=dlr-saved-label]").TextContent.Should().StartWith("Saved report comparison");
        page.Find("[data-testid=dlr-new-config-label]").TextContent.Should().StartWith("New report configuration",
            "the generation fields are a new configuration, never the snapshots of the saved report");
        page.Find("[data-testid=dlr-meta-period]").TextContent.Should().Contain("26–30 Oct 2026");
        page.Find("[data-testid=dlr-meta-baseline]").TextContent.Should().Contain("26 Oct 2026 · Git archive");
        page.Find("[data-testid=dlr-meta-current]").TextContent.Should().Contain("30 Oct 2026 · ZIP import");
        page.Find("[data-testid=dlr-meta-coverage]").TextContent.Should().Be("Complete");
        page.Find("[data-testid=dlr-metric-stories-changed]").TextContent.Should().Contain("1").And.Contain("Stories changed");
        page.Find("[data-testid=dlr-attention]").TextContent.Should().Contain("Nothing needs attention.");
        page.Find("[data-testid=dlr-focus]").TextContent.Should().Contain("2 features still in progress");
        var overview = page.Find("[data-testid=dlr-summary]").TextContent + page.Find("[data-testid=dlr-cards]").TextContent;
        overview.Should().NotContain("specs/").And.NotContain("fingerprint").And.NotContain("parser");
        page.Find("[data-testid=dlr-export-toggle]").TextContent.Should().Contain("Export");
        page.Find("[data-testid=dlr-export-appendix]").HasAttribute("checked").Should().BeFalse("the evidence appendix is off by default");
        page.Find("[data-testid=dlr-export-unchanged]").HasAttribute("checked").Should().BeFalse("unchanged stories are off by default");
    }

    [Fact]
    public void Stories_HideUnchangedByDefault_AndShowEvidenceOnRequest()
    {
        var page = RenderAt($"?project={ProjectId}&tab=stories");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-mode-drilldown]"), TimeSpan.FromSeconds(5));
        page.Find("[data-testid=dlr-mode-drilldown]").Change(true);   // the feature drill-down is an advanced Stories layout

        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-story-row]").Should().ContainSingle());
        var row = page.Find("[data-testid=dlr-story-row]");
        row.TextContent.Should().Contain("Child search").And.Contain("Progressed").And.Contain("7 / 8 tasks");
        page.Find("[data-testid=dlr-story-count]").TextContent.Should().Contain("1 of 2 features shown");
        page.FindAll("[data-testid=dlr-story-evidence]").Should().BeEmpty("evidence is secondary: inside the feature detail");

        row.QuerySelector("[data-testid=dlr-feature-open]")!.Click();
        page.Find("[data-testid=dlr-breadcrumb]").TextContent.Should().Contain("Child search");
        page.FindAll("[data-testid=dlr-feature-tab]").Select(t => t.GetAttribute("data-tab")).Should().Equal("overview", "stories", "criteria", "tasks", "changes", "evidence");
        page.FindAll("[data-testid=dlr-feature-tab]").Single(t => t.GetAttribute("data-tab") == "evidence").Click();
        page.Find("[data-testid=dlr-story-evidence]").TextContent.Should().Contain("Frontend/specs/001-child-search/tasks.md").And.Contain("T004 Implement search");
        page.Find("[data-testid=dlr-feature-back]").Click();

        page.Find("[data-testid=dlr-story-filter]").Change("all");
        page.FindAll("[data-testid=dlr-story-row]").Should().HaveCount(2);
    }

    [Fact]
    public void Snapshots_ListOnlyReportingSnapshots_AndDeleteNeedsConfirmation()
    {
        var page = RenderAt($"?project={ProjectId}&tab=snapshots");

        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-snapshot-row]").Should().HaveCount(2));
        page.FindAll("[data-testid=dlr-snapshot-row]").Count(r => r.GetAttribute("data-latest") == "true").Should().Be(1, "one snapshot has the newest effective date");
        page.Find("[data-testid=dlr-snapshot-count]").TextContent.Should().Be("2 of 2 snapshots");
        page.Find("[data-testid=dlr-snapshot-search]").Input("no such snapshot");
        page.FindAll("[data-testid=dlr-snapshot-row]").Should().BeEmpty();
        page.Find("[data-testid=dlr-snapshots-none]");
        page.Find("[data-testid=dlr-snapshot-search]").Input("");
        page.Find("[data-testid=dlr-snapshot-table] thead").TextContent.Should().ContainAll("Snapshot", "Effective date", "Imported", "Source", "Features", "Tasks", "Role", "Coverage", "Actions");
        page.FindAll("[data-testid=dlr-snapshot-delete]")[1].Click();
        var dialog = page.Find("[data-testid=dlr-confirm]");
        dialog.GetAttribute("role").Should().Be("alertdialog");
        dialog.TextContent.Should().Contain("Only Delivery Reporting data is removed").And.Contain("keep their saved content");
        _api.Deleted.Should().BeEmpty();
        page.Find("[data-testid=dlr-confirm-yes]").Click();
        page.WaitForAssertion(() => _api.Deleted.Should().ContainSingle());
    }

    [Fact]
    public void NoReportingProject_ShowsCreateProject_NotAnImportProjectRedirect()
    {
        _api.Projects.Clear();
        Services.GetRequiredService<NavigationManager>().NavigateTo(DeliveryReportingPresentation.SnapshotsRoute);
        var page = Render<DeliveryReportingPage>();

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-no-project]"));
        page.Markup.Should().NotContain("project-import");
        page.Find("[data-testid=dlr-import-open]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void ImportDialog_IsAModalDialog_WithLabelledFileAndDateFields()
    {
        var page = RenderAt($"?project={ProjectId}&tab=snapshots");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-import-open]"));

        page.Find("[data-testid=dlr-import-open]").Click();

        var dialog = page.Find("[data-testid=dlr-import-dialog]");
        dialog.GetAttribute("role").Should().Be("dialog");
        dialog.GetAttribute("aria-modal").Should().Be("true");
        page.Find("[data-testid=dlr-import-file]").Closest("label")!.TextContent.Should().Contain("Source file (ZIP)");
        page.Find("[data-testid=dlr-import-effective]").Closest("label")!.TextContent.Should().Contain("Effective snapshot date and time");
        dialog.TextContent.Should().Contain("Need an earlier baseline?");
        page.Find("[data-testid=dlr-import-confirm]").HasAttribute("disabled").Should().BeTrue("nothing is imported before a preview");
    }

    [Fact]
    public void ImportDialog_AzureDevOpsSource_PreviewsTheResolvedCommit_WithItsStateTimeAsEffectiveDate()
    {
        _ado.Connections.Add(new(Guid.NewGuid(), "Bufdir", "bufdir", true, "Connected", Monday));
        _api.Snapshots.Add(new() { Id = Guid.NewGuid(), ProjectId = ProjectId, Label = "ADO", EffectiveAt = Monday, ImportedAt = Friday, Role = DeliverySnapshotRole.AdHoc,
            SourceType = DeliverySourceType.AzureDevOps, SourceFileName = "M2LB@abc1234.zip", AzureDevOps = new("bufdir", "M2LB", "M2LB", "main", "abc1234def", Monday) });
        var page = RenderAt($"?project={ProjectId}&tab=snapshots");
        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-snapshot-source]").Should().HaveCount(3));
        page.FindAll("[data-testid=dlr-snapshot-source]").Select(s => s.TextContent).Should().Contain(t => t.Contains("Azure DevOps") && t.Contains("M2LB / M2LB / main · abc1234"));

        page.Find("[data-testid=dlr-import-open]").Click();
        page.Find("[data-testid=dlr-source-zip]").HasAttribute("checked").Should().BeTrue("Upload ZIP stays the default");
        page.FindAll("[data-testid=dlr-ado]").Should().BeEmpty();
        page.Find("[data-testid=dlr-source-ado]").Change(true);
        page.FindAll("[data-testid=dlr-import-file]").Should().BeEmpty();
        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-ado-project] option").Should().HaveCount(3));
        page.Find("[data-testid=dlr-ado-project]").Change("M2LB");
        page.Find("[data-testid=dlr-ado-repository]").Change("M2LB");
        page.Find("[data-testid=dlr-ado-at]").Change(true);
        page.Find("[data-testid=dlr-ado-time]").Change(DeliveryReportingPresentation.LocalInput(Monday));
        page.Find("[data-testid=dlr-ado-resolve]").Click();
        page.Find("[data-testid=dlr-ado-preview]").Click();

        // 2026-12-15: the provider is a badge (ProviderBadge), not a «Azure DevOps ·» prefix.
        page.Find("[data-testid=dlr-preview-ado] .ui-provider-badge").GetAttribute("data-provider").Should().Be("Azure DevOps");
        page.Find("[data-testid=dlr-preview-ado]").TextContent.Trim().Should().EndWith("M2LB / M2LB / main");
        page.Find("[data-testid=dlr-import-effective]").GetAttribute("value").Should().Be(DeliveryReportingPresentation.LocalInput(Monday), "the requested state time, not the import time");
        page.Find("[data-testid=dlr-import-confirm]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void Presentation_DefaultFilter_IsChangedPlusAttention()
    {
        var report = SampleReport();
        DeliveryReportingPresentation.Filter(report, "default", null, null).Select(s => s.Title).Should().Equal("Child search");
        DeliveryReportingPresentation.Filter(report, "all", "case", null).Select(s => s.Title).Should().Equal("Case overview");
        DeliveryReportingPresentation.Filter(report, "progressed", null, null).Should().ContainSingle();
        DeliveryReportingPresentation.Filter(report, "new", null, null).Should().BeEmpty();
        DeliveryReportingPresentation.TabOrDefault("nonsense").Should().Be("overview");
    }

    private static DeliveryComparisonPreview Reduced() => new()
    {
        BaselineInventory = new(29, 1471, 1413), CurrentInventory = new(28, 1415, 1359), Direction = DeliveryDirectionState.InventoryReduced, RequiresConfirmation = true, CanGenerate = true,
        Warnings = ["Current snapshot contains fewer features and tasks than Baseline. This may be a legitimate scope reduction, a rollback, or a reversed pair. Verify that snapshot direction is correct."],
        MissingFeatures = ["Legacy import"], PeriodCoverage = DeliveryPeriodCoverage.SameDay, CoverageText = "Coverage: 30 Oct only (same-day comparison)",
    };

    [Fact]
    public void The_comparison_preview_shows_baseline_to_current_and_a_reduced_inventory_needs_explicit_confirmation()
    {
        _api.Comparison = Reduced();
        var page = RenderAt($"?project={ProjectId}&tab=overview");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-preview]").GetAttribute("data-direction").Should().Be("InventoryReduced"));
        var rows = page.FindAll("[data-testid=dlr-preview-table] tbody tr").Select(r => r.TextContent).ToList();
        rows[0].Should().Contain("29").And.Contain("28").And.Contain("-1");
        rows[1].Should().Contain("1471").And.Contain("1415").And.Contain("-56");
        page.Find("[data-testid=dlr-preview-warning]").TextContent.Should().Contain("Verify that snapshot direction is correct");
        page.Find("[data-testid=dlr-preview-coverage]").TextContent.Should().Be("Coverage: 30 Oct only (same-day comparison)");
        page.Find("[data-testid=dlr-generate-run]").HasAttribute("disabled").Should().BeTrue("a possible reversal is never generated without a decision");

        page.Find("[data-testid=dlr-confirm-direction-input]").Change(true);
        page.Find("[data-testid=dlr-generate-run]").TextContent.Should().Be("Generate anyway");
        page.Find("[data-testid=dlr-generate-run]").Click();
        page.WaitForAssertion(() => _api.LastGenerate!.ConfirmDirection.Should().BeTrue("the confirmation is sent and recorded in the frozen report"));
    }

    [Fact]
    public void A_scoped_report_is_generated_with_exact_scope_ids_and_its_frozen_scope_is_shown()
    {
        const string adr = "capability:decision:adr-029";
        _api.Scope = (_, _) => new DeliveryScopeView
        {
            Sources = [new("package:m2lb", "m2lb", "Imported from m2lb.zip", 2, 0), new("package:m2lb-mon", "m2lb-mon", "Imported from m2lb-mon.zip", 0, 2)],
            Scopes = [new(adr, "ADR-029: Translate English", BirkNext.Interpretation.FunctionalScopeKind.ChangeIntent, "Change intent from ADR-029", 1, 0, 0)],
        };
        _api.Report = SampleReport() with { Scope = new DeliveryReportScope { FunctionalScopeId = adr, FunctionalScopeName = "ADR-029: Translate English", CurrentFeatureKeys = ["frontend::001-child-search"], ScopeInBaseline = false } };
        var page = RenderAt($"?project={ProjectId}&tab=overview");

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-generate-scope]"));
        page.Find("[data-testid=dlr-generate-scope]").Change(adr);
        page.Find("[data-testid=dlr-generate-run]").Click();
        page.WaitForAssertion(() => _api.LastGenerate.Should().Match<GenerateWeeklyReportRequest>(g => g.FunctionalScopeId == adr && g.SourceId == null));
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-report-scope]").TextContent.Should().Contain("Functional scope: ADR-029: Translate English")
            .And.Contain("not present in the baseline"));
    }

    [Fact]
    public void Redesign_SummaryFirst_HygieneApart_ActionsInMenus_HistoryAsTable()
    {
        _api.Report = SampleReport() with
        {
            Metrics = [new("features-changed", "Features changed", 1), new("new-features", "New features", 0), new("inventory-features", "Features", 2) { Group = DeliveryMetricGroups.Inventory },
                new("inventory-stories", "User stories", 3) { Group = DeliveryMetricGroups.Inventory }, new("inventory-unchecked", "Unchecked tasks", 4) { Group = DeliveryMetricGroups.Inventory }],
            Attention =
            [
                new(DeliveryAttentionKind.BrokenTraceability, DeliveryAttentionSeverity.Review, "Child search", "US2 has no traceable tasks.", "frontend::001-child-search"),
                new(DeliveryAttentionKind.SourceEncoding, DeliveryAttentionSeverity.Review, "spec.md", "Suspected encoding damage.", "frontend::002-case-overview"),
                new(DeliveryAttentionKind.UnmappedArtifact, DeliveryAttentionSeverity.Review, "Task file outside a feature", "A tasks.md is not inside a feature folder."),
            ],
        };
        var page = RenderAt($"?project={ProjectId}&tab=overview");

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-comparison]"));
        string Kpi(string key) => page.Find($"[data-testid=dlr-comparison] [data-key={key}] .dd-kpi-value").TextContent;
        page.FindAll("[data-testid=dlr-comparison] [data-testid=dd-kpi]").Select(k => k.GetAttribute("data-key"))
            .Should().Equal("scope", "new", "removed", "changed", "declared", "verified", "checklist", "attention");
        Kpi("attention").Should().Be("1", "only the feature-attached item counts; hygiene is listed apart");
        Kpi("verified").Should().Be("Not assessed", "declared done and a checked checklist are never verified completion");
        page.Find("[data-testid=dlr-attention]").TextContent.Should().Contain("Project hygiene warnings · 2");
        page.Find("[data-testid=dlr-header-meta]").TextContent.Should().StartWith("2 features · 3 user stories");
        page.Find("[data-testid=dlr-sticky-header]").QuerySelector("[data-testid=dlr-tab-overview]").Should().NotBeNull("the tabs sit in the one sticky header");
        page.Find("[data-testid=dlr-cards]").Closest("details").Should().NotBeNull("every figure stays available under All figures");
        var attention = page.Find("[data-testid=dlr-attention]");
        attention.QuerySelector("h2")!.TextContent.Should().Be("Delivery attention");
        var hygiene = page.Find("[data-testid=dlr-hygiene]");
        hygiene.HasAttribute("open").Should().BeFalse("hygiene warnings are collapsed by default");
        hygiene.QuerySelector("summary")!.TextContent.Should().Be("Project hygiene warnings · 2");
        attention.QuerySelectorAll("[data-testid=dlr-attention-group] li").Should().ContainSingle("only the feature's delivery issue is delivery attention");

        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-reporting?project={ProjectId}&tab=snapshots");
        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-snapshot-more]").Should().NotBeEmpty());
        page.FindAll("[data-testid=dlr-snapshot-row]")[0].QuerySelector("[data-testid=dlr-snapshot-delete]")!.Closest("details").Should().NotBeNull("rare actions sit in the ⋯ menu");
        page.FindAll("[data-testid=dlr-snapshot-row]")[0].QuerySelector("[data-testid=dlr-snapshot-view]")!.Closest("details").Should().BeNull("View stays inline");

        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-reporting?project={ProjectId}&tab=history");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-history-row]").TagName.Should().Be("TR", "saved reports are one table row each"));
        page.Find("[data-testid=dlr-history-table] thead").TextContent.Should().ContainAll("Report", "Baseline → current", "Coverage", "Generated", "Key changes");
        page.Find("[data-testid=dlr-history-count]").TextContent.Should().Be("1 of 1 reports");
        page.Find("[data-testid=dlr-history-pair]").TextContent.Should().Contain("Baseline").And.Contain("Current");
        page.Find("[data-testid=dlr-history-search]").Input("no such report");
        page.FindAll("[data-testid=dlr-history-row]").Should().BeEmpty();
    }

    // ---- Snapshot identity: two "Current 2026-11-04" snapshots of the same day stay individually selectable ----

    static readonly DateTimeOffset Nov4 = new(2026, 11, 4, 0, 0, 0, TimeSpan.FromHours(1));
    static DeliverySnapshotSummary Snap(Guid id, string label, DeliverySnapshotRole role, int importedMinute, int features, int done, int total) => new()
    {
        Id = id, ProjectId = ProjectId, Label = label, EffectiveAt = Nov4, ImportedAt = Nov4.AddHours(13).AddMinutes(importedMinute), Role = role,
        SourceFileName = "M2LB.zip", FeatureCount = features, CompletedTaskCount = done, TaskCount = total, Coverage = DeliveryCoverage.Complete,
    };
    static readonly Guid Earlier = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"), Later = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"),
        Base = Guid.Parse("cccccccc-0000-0000-0000-000000000003");

    private void SameDaySnapshots()
    {
        _api.Snapshots.Clear();
        _api.Snapshots.AddRange([
            Snap(Earlier, "Current 2026-11-04", DeliverySnapshotRole.Current, 6, 29, 976, 1373),
            Snap(Later, "Current 2026-11-04", DeliverySnapshotRole.Current, 11, 38, 2038, 2142),
            Snap(Base, "Baseline 2026-11-04", DeliverySnapshotRole.Baseline, -60, 29, 1413, 1471)]);
        _api.Comparison = new DeliveryComparisonPreview { CanGenerate = true, Direction = DeliveryDirectionState.SameEffectiveDate };
    }

    [Fact]
    public void Two_same_day_current_snapshots_have_distinct_options_and_each_is_selected_and_generated_by_its_exact_id()
    {
        SameDaySnapshots();
        var page = RenderAt($"?project={ProjectId}&tab=overview");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-current]").GetAttribute("value").Should().Be(Later.ToString(),
            "by default the current pointer is the newest snapshot imported as current (not the first role match in list order)"));

        var options = page.FindAll("[data-testid=dlr-current] option").Where(o => o.GetAttribute("value") != "").ToList();
        options.Select(o => o.GetAttribute("value")).Should().Equal(Later.ToString(), Earlier.ToString(), Base.ToString());
        options.Select(o => o.TextContent).Should().OnlyHaveUniqueItems();
        options[0].TextContent.Should().Contain("imported").And.Contain("38 features").And.Contain("2038/2142 tasks").And.EndWith("Current");
        options[1].TextContent.Should().Contain("976/1373 tasks").And.Contain("earlier current import").And.NotContain("Current 2026-11-04", "the generated role-date name is never shown as the name");

        page.Find("[data-testid=dlr-current]").Change(Earlier.ToString());
        page.WaitForAssertion(() => _api.PreviewRequests[^1].Current.Should().Be(Earlier));
        page.Find("[data-testid=dlr-current]").GetAttribute("value").Should().Be(Earlier.ToString());
        page.Find("[data-testid=dlr-baseline]").Change(Base.ToString());
        page.Find("[data-testid=dlr-generate-run]").Click();
        page.WaitForAssertion(() => _api.LastGenerate.Should().Match<GenerateWeeklyReportRequest>(g => g.CurrentSnapshotId == Earlier && g.BaselineSnapshotId == Base));
    }

    [Fact]
    public void A_chosen_snapshot_that_disappears_is_reported_and_never_replaced_by_the_latest()
    {
        SameDaySnapshots();
        var page = RenderAt($"?project={ProjectId}&tab=snapshots");
        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-snapshot-compare]").Should().HaveCount(3));
        // Choose the earlier current snapshot explicitly (Compare from the snapshot list), then delete it.
        var rows = page.FindAll("[data-testid=dlr-snapshot-compare]");
        rows[1].Click();
        page.WaitForAssertion(() => _api.PreviewRequests[^1].Current.Should().Be(Earlier));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-reporting?project={ProjectId}&tab=snapshots");
        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-snapshot-delete]").Should().HaveCount(3));
        page.FindAll("[data-testid=dlr-snapshot-delete]")[1].Click();
        page.Find("[data-testid=dlr-confirm-yes]").Click();
        page.WaitForAssertion(() => _api.Deleted.Should().Contain(Earlier));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-reporting?project={ProjectId}&tab=overview");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-selection-notice]").TextContent.Should().Contain("previously selected current snapshot is unavailable"));
        page.Find("[data-testid=dlr-current]").GetAttribute("value").Should().Be("", "the latest snapshot is never substituted for a chosen one");
    }

    [Fact]
    public void Swap_exchanges_baseline_and_current_and_re_previews_never_silently()
    {
        _api.Comparison = Reduced();
        var page = RenderAt($"?project={ProjectId}&tab=overview");
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-swap]"));
        var (baseline, current) = _api.PreviewRequests[^1];
        page.Find("[data-testid=dlr-swap]").Click();
        page.WaitForAssertion(() => _api.PreviewRequests[^1].Should().Be((current, baseline)));
        page.Find("[data-testid=dlr-current]").GetAttribute("value").Should().Be(baseline.ToString());
    }

    [Fact]
    public void Stories_default_to_feature_cards_and_the_work_item_workspace_is_advanced_with_deep_linked_selection()
    {
        var page = RenderAt($"?project={ProjectId}&tab=stories");
        page.WaitForAssertion(() => page.FindAll("[data-testid=dfl-card]").Should().HaveCount(2, "features first — no task hierarchy by default"));
        page.FindAll("[data-testid=dlr-workspace]").Should().BeEmpty();
        page.Find("[data-testid=dlr-mode-workspace]").Change(true);
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-workspace]"));
        page.Find("[data-testid=dws-view-hierarchy]").HasAttribute("checked").Should().BeTrue("Hierarchy is the default view");
        var feature = _api.Report.Stories[0];
        page.Find("[data-testid=dws-module-toggle]").Click();
        page.FindAll("[data-testid=dws-item]").First(i => i.TextContent.Contains(feature.Title)).Click();
        page.WaitForAssertion(() => page.Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("&item=" + Uri.EscapeDataString(BirkNext.Web.Services.DeliveryWorkItems.FeatureId(feature.FeatureKey))));
        page.Find("[data-testid=dws-detail-title]").TextContent.Should().Be(feature.Title);
    }
    // ── Delivery Snapshots destination ───────────────────────────────────────────────────────────────────────────

    private string Location => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact]
    public void A_legacy_reports_snapshots_link_lands_on_Delivery_Snapshots_with_the_same_project_and_its_readiness()
    {
        var page = RenderAt($"?project={ProjectId}&tab=snapshots");

        page.WaitForAssertion(() => page.FindAll("[data-testid=dlr-snapshot-row]").Should().HaveCount(2));
        Location.Should().EndWith($"delivery-snapshots?project={ProjectId}");
        page.Find("[data-testid=dlr-page-title]").TextContent.Should().Be("Delivery Snapshots");
        page.FindAll(".dlr-tabs").Should().BeEmpty("Delivery Snapshots is its own destination, not a Reports tab");
        page.Find("[data-testid=dlr-import-open]").TextContent.Should().Be("Import snapshot");
        var readiness = page.Find("[data-testid=dlr-snapshot-readiness]");
        readiness.GetAttribute("data-state").Should().Be("comparable");
        readiness.TextContent.Should().Contain("2 snapshots are stored");
        page.Find("[data-testid=dlr-next-compare]").GetAttribute("href").Should().StartWith($"delivery-reporting?project={ProjectId}&tab=overview");
        page.Find("[data-testid=dlr-next-overview]").GetAttribute("href").Should().Be($"delivery-overview?project={ProjectId}");
    }

    [Fact]
    public void Delivery_Reports_has_no_snapshot_tab_or_import_and_links_to_Delivery_Snapshots()
    {
        var page = RenderAt($"?project={ProjectId}&tab=history");

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-history]"));
        page.Find("[data-testid=dlr-page-title]").TextContent.Should().Be("Delivery Reports");
        page.FindAll(".dlr-tab").Select(t => t.TextContent).Should().Equal("Summary", "Change board", "Features & stories", "Report history", "Functional Quality Scope");
        page.FindAll("[data-testid=dlr-import-open]").Should().BeEmpty("one primary import action, on Delivery Snapshots");
        page.Find("[data-testid=dlr-manage-snapshots]").GetAttribute("href").Should().Be($"delivery-snapshots?project={ProjectId}");
    }

    [Theory]
    [InlineData(0, "none", "Import first snapshot")]
    [InlineData(1, "one", "Import comparison snapshot")]
    public void Readiness_follows_the_stored_snapshots_only(int stored, string state, string label)
    {
        while (_api.Snapshots.Count > stored) _api.Snapshots.RemoveAt(0);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-snapshots?project={ProjectId}");
        var page = Render<DeliveryReportingPage>();

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-snapshot-readiness]").GetAttribute("data-state").Should().Be(state));
        page.Find("[data-testid=dlr-next-import]").TextContent.Should().Be(label);
        page.FindAll("[data-testid=dlr-next-compare]").Should().BeEmpty("comparison needs two distinct stored snapshots");
        if (stored == 1) page.Find("[data-testid=dlr-snapshot-readiness]").TextContent.Should().Contain("comparing changes needs a second, distinct snapshot");
    }

    [Fact]
    public void A_failed_confirmation_is_reported_next_to_the_action_and_long_preview_lists_are_collapsed_and_grouped()
    {
        _api.NextPreview = new DeliveryImportPreview
        {
            StagingId = Guid.NewGuid(), FileName = "M2LB-language.zip", SourceType = DeliverySourceType.ZipUpload, TaskTotal = 10, TaskCompleted = 7,
            Features = [new("001", "Feature A", "Core", true, true, 10, 7, "InProgress")],
            Warnings = [new("SourceEncoding", "a.md was not valid UTF-8", "A/a.md"), new("SourceEncoding", "b.md was not valid UTF-8", "B/b.md"), new("MissingTasks", "No tasks.md", "C")],
        };
        _api.NextCommit = new(null, null, "The preview expired. Choose the ZIP again.");
        Services.GetRequiredService<NavigationManager>().NavigateTo($"delivery-snapshots?project={ProjectId}");
        var page = Render<DeliveryReportingPage>();
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-import-open]"));
        page.Find("[data-testid=dlr-import-open]").Click();
        page.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromText("zip", "M2LB-language.zip"));

        page.WaitForAssertion(() => page.Find("[data-testid=dlr-import-preview]"));
        page.Find("[data-testid=dlr-preview-features-more]").HasAttribute("open").Should().BeFalse("long lists are collapsed by default");
        var warnings = page.Find("[data-testid=dlr-preview-warnings-more]");
        warnings.HasAttribute("open").Should().BeFalse();
        warnings.QuerySelector("summary")!.TextContent.Should().Be("Warnings (3) · SourceEncoding ×2, MissingTasks ×1");
        page.FindAll("[data-testid=dlr-preview-warning-group]").Select(g => g.TextContent).Should().Equal("SourceEncoding (2)", "MissingTasks (1)");
        warnings.TextContent.Should().Contain("A/a.md").And.Contain("B/b.md", "every original warning and its path is kept");

        page.Find("[data-testid=dlr-import-confirm]").Click();
        page.WaitForAssertion(() => page.Find("[data-testid=dlr-import-footer] [data-testid=dlr-import-error]").TextContent.Should().Be("The preview expired. Choose the ZIP again."));
        page.FindAll("[data-testid=dlr-import-dialog]").Should().ContainSingle("a failed import keeps the dialog and its context");
        page.FindAll("[data-testid=dlr-snapshot-row]").Should().HaveCount(2, "nothing was stored, so the list is unchanged");
        page.FindAll("[data-testid=dlr-notice]").Should().BeEmpty("no success message before persistence");
    }

    [Fact]
    public void Delivery_Snapshots_is_the_first_Delivery_Management_destination()
    {
        var section = NavigationCatalog.Sections.Single(s => s.Label == "Delivery Management");
        section.Items.Select(i => i.Label).Should().Equal("Delivery Snapshots", "Delivery Overview", "Delivery Reports");
        section.Items[0].Route.Should().Be(DeliveryReportingPresentation.SnapshotsRoute);
        DeliveryIntelligenceHistory.Label(DeliveryRole.ProjectLeader).Should().Be("Project Manager");
    }
}
