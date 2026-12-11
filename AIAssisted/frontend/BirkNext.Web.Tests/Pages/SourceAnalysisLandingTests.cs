using BirkNext.DatabaseArchitecture;
using BirkNext.Integrations;
using BirkNext.SourceArchitecture;
using BirkNext.Web.Models;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Source Analysis landing workspace: a purposeful empty state, the current snapshot, and a decision-first Overview whose summary rows are built
/// from each area's own (separate) model of the SAME selected snapshot. Model status labels only (Partial stays Partial, always with a reason);
/// an area that was not analyzed or is not detected shows no counts; drill-down keeps the selected snapshot. Generic fixture — no project names.
/// </summary>
public sealed class SourceAnalysisLandingTests : BunitContext
{
    private readonly Mock<IIntegrationCatalogApiService> _api = new();
    private List<IqrSourceSnapshot> _snapshots = [];
    private int _uploads;
    private SourceUploadFailure? _uploadFailure;
    private bool _uploadTimesOut;

    public SourceAnalysisLandingTests()
    {
        _api.SetupSourceSnapshots(() => _snapshots.ToList());
        _api.Setup(a => a.AnalyzeSourceSnapshotDetailedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                if (_uploadTimesOut) throw new TaskCanceledException("The upload exceeded its request timeout.");
                if (_uploadFailure is { } failure) return ((IqrSourceSnapshot?)null, failure);
                _uploads++;
                var s = Snapshot("shop-api.zip", new string('e', 64), DateTimeOffset.Parse("2026-09-30T12:00:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Complete, 1, 0));
                _snapshots.Insert(0, s);
                return (s, (SourceUploadFailure?)null);
            });
        var context = new Mock<IFrontendAnalysisContextFactory>();
        context.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext { ActiveProfile = new FrontendAnalysisProfile { Id = "dev", Name = "Dev" } });
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(context.Object);
        Services.AddSingleton(Mock.Of<ITechnologyCoverageApiService>());
        Services.AddSingleton(BirkNext.Web.Tests.Services.WorkspaceSnapshots.Projection(CurrentWorkspaceSnapshot.None()).Object);
        Services.AddSingleton(Mock.Of<IFrontendAnalysisSettingsService>());
        Services.AddScoped<ProjectApplicabilityState>();
        Services.AddScoped<SourceAnalysisSnapshotState>();
        Services.AddSingleton<IReportExportService, ReportExportService>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static ArchitectureSnapshot Arch(ArchitectureStatus status, int components, int unresolved = 0) => new()
    {
        Status = status, SourceFingerprint = "fp",
        Components = [.. Enumerable.Range(1, components).Select(i => new ArchitectureComponent { Id = $"c{i}", Name = $"Service {i}" })],
        Dependencies = [.. Enumerable.Range(1, components).Select(i => new ArchitectureDependency { Id = $"d{i}", FromComponentId = $"c{i}", ToId = i <= unresolved ? null : "c1" })],
        MessagingChannels = [new MessagingChannel { Id = "m1", Name = "orders" }],
        DataStores = [new ArchitectureDataStoreReference { Id = "s1", LogicalName = "Orders" }],
        Limitations = status == ArchitectureStatus.Unsupported ? ["No supported .NET project was found."] : [],
    };

    private static DatabaseArchitectureSnapshot Db(DatabaseAnalysisStatus status, int tables, int unresolved)
    {
        var tableModels = Enumerable.Range(1, tables).Select(i => new TableModel
        {
            Id = $"t{i}", LogicalName = $"Table{i}", Indexes = [new IndexModel { Name = $"ix{i}" }],
            Relationships = i > 1 ? [new RelationshipModel { Id = $"r{i}", FromTable = $"t{i}", ToTable = "t1" }] : [],
        }).ToList();
        return new DatabaseArchitectureSnapshot
        {
            Status = status, SourceFingerprint = "fp",
            Databases = tables == 0 ? [] : [new DatabaseModel { Id = "db1", LogicalName = "ShopDb", Schemas = [new SchemaModel { Name = "dbo", Tables = tableModels }] }],
            UnresolvedEvidence = [.. Enumerable.Range(1, unresolved).Select(i => new DatabaseEvidence(Guid.Empty, "fp", "Shop.Data", "Model.cs", "Sym", i, i, "ef", "t", "x", DatabaseEvidenceState.Unresolved))],
            Diagnostics = status == DatabaseAnalysisStatus.Unsupported ? ["No EF Core model, migration or SQL DDL was found."] : [],
        };
    }

    private static IqrSourceSnapshot Snapshot(string file, string sha, DateTimeOffset at, ArchitectureSnapshot? arch, DatabaseArchitectureSnapshot? db, SourceAnalysisStatus status = SourceAnalysisStatus.Ready,
        BirkNext.SourceObservability.SourceObservabilitySnapshot? observability = null)
    {
        var id = Guid.NewGuid();
        if (arch is not null) arch = arch with { SourceSnapshotId = id };
        if (db is not null) db.SourceSnapshotId = id;
        return new IqrSourceSnapshot { Id = id, IntegrationId = "source-analysis", Archive = new SourceArchive(file, sha, 120), AnalyzedAt = at, Status = status, Architecture = arch, DatabaseArchitecture = db,
            Observability = observability is null ? null : observability with { SourceSnapshotId = id } };
    }

    private static AngleSharp.Dom.IElement Row(IRenderedComponent<SourceAnalysis> cut, string key) => cut.Find($"[data-testid=sa-area-card][data-key={key}]");
    private static string Status(IRenderedComponent<SourceAnalysis> cut, string key) => Row(cut, key).QuerySelector("[data-testid=sa-area-state] .ssb-label")!.TextContent;
    private static string Reason(IRenderedComponent<SourceAnalysis> cut, string key) => Row(cut, key).QuerySelector("[data-testid=sa-area-note]")!.TextContent;
    /// <summary>"Components 3 · Messaging channels 1 · …" — the card's defined metrics, or null when the area has none (not assessed is not zero).</summary>
    private static string? Detail(IRenderedComponent<SourceAnalysis> cut, string key) =>
        Row(cut, key).QuerySelectorAll("[data-testid=sa-area-metric]") is { Length: > 0 } m ? string.Join(" · ", m.Select(x => $"{x.QuerySelector("dt")!.TextContent} {x.QuerySelector("dd")!.TextContent}")) : null;

    [Fact]
    public void AReviewCanAskToBeReturnedToButOnlyAnAllowListedInternalRoute()
    {
        var nav = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        // 2026-12-11: the Kode 6/7 page is gone, so it is no longer a return target; Dependency Review still is.
        nav.NavigateTo("source-analysis?returnTo=dependency-review");
        var cut = Render<SourceAnalysis>();
        cut.Find("[data-testid=sa-return-link]").GetAttribute("href").Should().Be("dependency-review");
        cut.Find("[data-testid=sa-return-link]").TextContent.Should().Be("Back to Dependency Review");
        nav.NavigateTo("source-analysis?returnTo=security-classification-review");
        Render<SourceAnalysis>().FindAll("[data-testid=sa-return-link]").Should().BeEmpty();

        nav.NavigateTo("source-analysis?returnTo=https%3A%2F%2Fevil.example.test");
        Render<SourceAnalysis>().FindAll("[data-testid=sa-return]").Should().BeEmpty("an arbitrary URL is never followed");
    }

    [Fact]
    public void EmptyState_IsPurposeful_WithNoFakeCounts()
    {
        var cut = Render<SourceAnalysis>();

        cut.Find("[data-testid=sa-safety]").TextContent.Should().Be(SourceAnalysisOverview.SafetyNote);
        SourceAnalysisOverview.SafetyNote.Should().Be("Source Analysis never connects to live Azure, databases, messaging or HTTP services.");
        cut.Find("#sa-empty-heading").TextContent.Should().Be("No source snapshot selected");
        cut.FindAll("[data-testid=sa-preview] li strong").Select(s => s.TextContent).Should().Equal("Architecture", "Data", "Quality evidence", "Snapshot changes");
        cut.Find("[data-testid=sa-empty-upload]").GetAttribute("aria-label").Should().Be("Upload source only (ZIP, maximum 50 MB)");
        cut.Find("[data-testid=sa-empty-import-project]").GetAttribute("href").Should().Be("project-import");
        cut.Find("[data-testid=sa-empty-upload]").GetAttribute("accept").Should().Be(".zip");
        // The actions are offered once, in the empty state: the snapshot bar does not repeat them.
        cut.FindAll("[data-testid=sa-upload], [data-testid=sa-import-project]").Should().BeEmpty();
        cut.FindAll("a[href='project-import']").Should().ContainSingle();
        cut.Find("[data-testid=sa-empty-actions]").TextContent.Should().Contain("Recommended").And.Contain("Advanced").And.Contain("Existing");
        cut.Find("[data-testid=sa-source-state]").TextContent.Should().Be("None");
        cut.Find("[data-testid=sa-choose-existing]").HasAttribute("disabled").Should().BeTrue("there is no stored snapshot to choose");
        cut.Find("#sa-no-snapshots").TextContent.Should().Contain("No stored snapshot yet");
        cut.FindAll("[data-testid=sa-summary-row]").Should().BeEmpty("no fake counts without a snapshot");
        cut.FindAll("[data-testid=sa-areas]").Should().BeEmpty();
    }

    [Fact]
    public void ExistingSnapshotsAreChoosable_WithNameDateAndShortFingerprint()
    {
        _snapshots = [Snapshot("shop-api.zip", "c850a1b2" + new string('0', 56), DateTimeOffset.Parse("2026-09-29T08:15:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Complete, 1, 0))];
        var cut = Render<SourceAnalysis>();

        cut.FindAll("[data-testid=source-snapshot] option").Select(o => o.TextContent).Should().Equal("Select a source snapshot", "shop-api · 2026-09-29 08:15 UTC · Ready · 120 files · c850a1b2…");
        cut.Find("[data-testid=source-snapshot]").Change("");
        cut.Find("[data-testid=sa-choose-existing]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=sa-choose-existing]").Click();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "birknextFocusElement" && (string)i.Arguments[0]! == "sa-snapshot-select");
    }

    [Fact]
    public void RevisitReusesSnapshotsAndSelection_AreaDeepLinkChangesWithoutReloadingEvidence()
    {
        var latest = Snapshot("shop-api.zip", new string('a', 64), DateTimeOffset.Parse("2026-09-30T08:00:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Complete, 1, 0));
        var older = Snapshot("shop-api.zip", new string('b', 64), DateTimeOffset.Parse("2026-09-29T08:00:00Z"), Arch(ArchitectureStatus.Complete, 1), Db(DatabaseAnalysisStatus.Complete, 1, 0));
        _snapshots = [latest, older];

        var first = Render<SourceAnalysis>();
        first.Find("[data-testid=source-snapshot]").Change(older.Id.ToString());
        first.Find("[data-testid=area-qualityevidence]").Click();
        first.Find("[data-testid=sa-quality-infrastructure]").Click();
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().Uri.Should().Contain("area=quality-evidence").And.Contain("view=infrastructure");
        first.Dispose();

        var navigation = Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navigation.NavigateTo("source-analysis");
        var revisit = Render<SourceAnalysis>();
        revisit.Find("[data-testid=source-snapshot]").GetAttribute("value").Should().Be(older.Id.ToString());
        _api.Verify(a => a.ListSourceSnapshotSummariesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        navigation.NavigateTo("source-analysis?area=Infrastructure");
        var deepLink = Render<SourceAnalysis>();
        deepLink.Find("[data-testid=area-qualityevidence]").GetAttribute("aria-current").Should().Be("page", "a legacy area link maps onto Quality Evidence");
        deepLink.Find("[data-testid=sa-quality-infrastructure]").GetAttribute("aria-current").Should().Be("true");
        _api.Verify(a => a.ListSourceSnapshotSummariesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void SelectedSnapshot_ShowsADecisionFirstSummaryFromThatSnapshot()
    {
        var current = Snapshot("shop-api.zip", "c850a1b2" + new string('0', 56), DateTimeOffset.Parse("2026-09-29T08:15:00Z"), Arch(ArchitectureStatus.Partial, 3, unresolved: 1), Db(DatabaseAnalysisStatus.Partial, 4, unresolved: 5),
            observability: Components.ObservabilityWorkspaceTests.Fixture());
        _snapshots = [current];
        var cut = Render<SourceAnalysis>();

        cut.Find("[data-testid=area-overview]").GetAttribute("aria-current").Should().Be("page", "the landing page opens on the overview");
        cut.Find("[data-testid=sa-current]").GetAttribute("data-snapshot").Should().Be(current.Id.ToString());
        (cut.Find("[data-testid=sa-current-archive]").TextContent, cut.Find("[data-testid=sa-current-analyzed]").TextContent, cut.Find("[data-testid=sa-current-files]").TextContent)
            .Should().Be(("shop-api.zip", "2026-09-29 08:15 UTC", "120"));
        cut.FindAll("[data-testid=sa-coverage-dimension]").Select(d => d.GetAttribute("data-key")).Should().Equal(["source", "parsing", "capability", "runtime"], "coverage is four dimensions, never one Partial");
        cut.Find("[data-testid=sa-coverage-dimension][data-key=runtime]").GetAttribute("data-state").Should().Be(nameof(SourceEvidenceState.NotVerifiedAtRuntime));
        cut.Find("[data-testid=sa-snapshot-details-toggle]").GetAttribute("aria-expanded").Should().Be("false", "provenance is one disclosure away");
        cut.Find("[data-testid=sa-current-fingerprint]").GetAttribute("title").Should().Be(current.Archive.Sha256);
        cut.FindAll("[data-testid=sa-snapshot-facts] dt").Select(d => d.TextContent).Should().StartWith(["Fingerprint", "Commit", "Created by"]);

        cut.FindAll("[data-testid=sa-area-card]").Select(r => r.GetAttribute("data-key")).Should().Equal(
            ["architecture", "data", "observability", "configuration", "cicd", "contracts", "dependencies", "tests", "infrastructure"], "every area has a card, Dependencies and Tests included");
        Status(cut, "architecture").Should().Be("Source model available");
        Status(cut, "data").Should().Be("Source model available", "unresolved declarations limit the model; they do not make it Partial or Failed");
        cut.Find("[data-testid=sa-overview-summary]").TextContent.Should().NotContain("Partial").And.NotContain("Failed");
        Reason(cut, "data").Should().Contain("physical database identity not verified from source");
        Row(cut, "data").QuerySelector("[data-testid=sa-area-limited]")!.TextContent.Should().Be("5 limited by source", "unresolved declarations are limitations, not review items");
        Detail(cut, "architecture").Should().StartWith("Components 3 · Messaging channels 1");
        Detail(cut, "data").Should().StartWith("Database candidates 1 · Schemas").And.Contain("Tables / entities 4");
        cut.FindAll("[data-testid=sa-attention-item][data-key=data]").Should().BeEmpty("only decisions are review items");
        cut.Find("[data-testid=sa-limitation-group][data-area=data]").TextContent.Should().Contain("Declarations not fully resolved: 5");
        cut.FindAll("[data-testid=sa-overview-actions] .btn-primary").Should().ContainSingle().Which.TextContent.Should().Be("Open architecture");
        cut.Find("[data-testid=sa-analyzer-limitations-toggle]").GetAttribute("aria-expanded").Should().Be("false", "analyzer limitations are not findings and stay collapsed");
        (cut.Find("[data-testid=sa-open-architecture]").TextContent, cut.Find("[data-testid=sa-open-data]").TextContent).Should().Be(("Open architecture (Architecture)", "Open data (Data model)"));
    }

    [Fact]
    public void UnsupportedOrMissingAreas_AreIndependent_AndShowNoCounts()
    {
        _snapshots = [Snapshot("worker.zip", new string('a', 64), DateTimeOffset.Parse("2026-09-29T08:15:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Unsupported, 0, 0))];
        var cut = Render<SourceAnalysis>();

        Status(cut, "architecture").Should().Be("Source model available");
        Detail(cut, "architecture").Should().Contain("Components 2");
        Status(cut, "data").Should().Be("Not detected in this snapshot");
        Detail(cut, "data").Should().BeNull("not detected is not zero tables");
        Reason(cut, "data").Should().Be("No supported database declaration was found in this snapshot.");

        _snapshots = [Snapshot("legacy.zip", new string('b', 64), DateTimeOffset.Parse("2026-08-01T08:15:00Z"), null, Db(DatabaseAnalysisStatus.Complete, 2, 0))];
        Services.GetRequiredService<SourceAnalysisSnapshotState>().Invalidate();
        cut = Render<SourceAnalysis>();

        Status(cut, "architecture").Should().Be("Not assessed");
        Detail(cut, "architecture").Should().BeNull();
        Reason(cut, "architecture").Should().Contain("predates architecture extraction");
        Status(cut, "data").Should().Be("Source model available");
        Detail(cut, "data").Should().Contain("Tables / entities 2");
        cut.Find("[data-testid=sa-open-architecture]").Click();
        cut.Find("[data-testid=architecture-missing]").TextContent.Should().Contain("predates architecture extraction");
    }

    [Fact]
    public void Drilldown_KeepsTheSelectedSnapshot_AndOpensTheDiagram()
    {
        var older = Snapshot("shop-api.zip", new string('1', 64), DateTimeOffset.Parse("2026-09-01T08:00:00Z"), Arch(ArchitectureStatus.Complete, 5), Db(DatabaseAnalysisStatus.Complete, 7, 0));
        var newer = Snapshot("shop-api.zip", new string('2', 64), DateTimeOffset.Parse("2026-09-29T08:00:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Complete, 3, 0));
        _snapshots = [newer, older];
        var cut = Render<SourceAnalysis>();
        cut.Find("[data-testid=source-snapshot]").Change(older.Id.ToString());

        cut.WaitForAssertion(() => Detail(cut, "architecture").Should().StartWith("Components 5", "the summary follows the selected snapshot"));
        Detail(cut, "data").Should().Contain("Tables / entities 7", "both cards read the same selected snapshot");

        cut.Find("[data-testid=sa-open-architecture]").Click();
        cut.Find("[data-testid=area-architecture]").GetAttribute("aria-current").Should().Be("page");
        cut.Find("[data-testid=architecture-workspace]").TextContent.Should().Contain(older.Architecture!.SourceFingerprint);
        cut.FindAll("[data-testid=sa-overview-summary]").Should().BeEmpty();
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "birknextFocusElement" && (string)i.Arguments[0]! == "sa-area-Architecture");

        cut.Find("[data-testid=area-overview]").Click();
        cut.Find("[data-testid=sa-open-data]").Click();
        cut.Find("[data-testid=area-data]").GetAttribute("aria-current").Should().Be("page");
        cut.Find("[data-testid=database-workspace] .sa-subnav-item[aria-current]").TextContent.Should().Be("Overview", "the Data area opens on its overview");
        cut.FindAll("[data-testid=database-workspace] .btn-primary").Single(b => b.TextContent == "Open diagram").Click();
        cut.Find("[data-testid=database-workspace] .sa-subnav-item[aria-current]").TextContent.Should().Be("Diagram");
        cut.Find("[data-testid=source-snapshot]").GetAttribute("value").Should().Be(older.Id.ToString());
    }

    [Fact]
    public void Upload_SelectsTheNewSnapshot_OnTheOverview_WithoutReanalyzingOnLoad()
    {
        var cut = Render<SourceAnalysis>();
        _api.Verify(a => a.AnalyzeSourceSnapshotDetailedAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never, "opening the page only reads stored snapshots");

        cut.FindComponents<InputFile>()[0].UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "shop-api.zip"));

        _uploads.Should().Be(1);
        cut.WaitForAssertion(() => cut.Find("[data-testid=sa-current-archive]").TextContent.Should().Be("shop-api.zip"));
        _api.Verify(a => a.ListSourceSnapshotSummariesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2), "the successful new analysis invalidates and refreshes the prior cached response");
        cut.Find("[data-testid=area-overview]").GetAttribute("aria-current").Should().Be("page");
        Status(cut, "architecture").Should().Be("Source model available");
        JSInterop.Invocations.Should().Contain(i => i.Identifier == "birknextFocusElement" && (string)i.Arguments[0]! == "sa-current-heading");
    }

    [Fact]
    public void Presentation_UsesModelLabelsOnly()
    {
        var snapshot = Snapshot("x.zip", "abc", DateTimeOffset.UnixEpoch, Arch(ArchitectureStatus.NeedsReview, 1), Db(DatabaseAnalysisStatus.NeedsReview, 1, 0), SourceAnalysisStatus.Failed);
        SourceAnalysisOverview.Architecture(snapshot).Status.Should().Be("Partial evidence", "unresolved targets without a deterministic conflict are partial evidence, not a review failure");
        SourceAnalysisOverview.Database(snapshot).Status.Should().Be("Needs review");
        SourceAnalysisOverview.ShortFingerprint("abc").Should().Be("abc");
        var limitationOnly = Snapshot("y.zip", "abc", DateTimeOffset.UnixEpoch, Arch(ArchitectureStatus.Complete, 1), Db(DatabaseAnalysisStatus.Unsupported, 0, 0));
        limitationOnly.DatabaseArchitecture!.Diagnostics = [DatabaseArchitectureSnapshot.SourceLimitation];
        SourceAnalysisOverview.Database(limitationOnly).Reason.Should().Be("No supported database declaration was found in this source snapshot.", "the source limitation is not a reason");
        SourceAnalysisOverview.SourceEvidence(SourceAnalysisStatus.Failed).Should().Be("No production project found");
        new[] { SourceAnalysisOverview.Architecture(snapshot), SourceAnalysisOverview.Database(snapshot) }.Select(c => c.Status).Should().NotContain(s => s == "Failed" || s == "Pass");
    }

    [Fact]
    public void FailedReplacementShowsSafeActionableReasonKeepsSelectionAndRetryClearsError()
    {
        var existing = Snapshot("current.zip", new string('a', 64), DateTimeOffset.Parse("2026-09-29T08:15:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Complete, 1, 0));
        _snapshots = [existing];
        var cut = Render<SourceAnalysis>();
        cut.Find("[data-testid=source-snapshot]").GetAttribute("value").Should().Be(existing.Id.ToString());

        _uploadFailure = new("ARCHIVE_PATH_TRAVERSAL", "validation", "Archive entry escapes the project root: ../private.txt.", "../private.txt");
        cut.FindComponents<InputFile>()[0].UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "unsafe.zip"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid=sa-error]").GetAttribute("role").Should().Be("alert");
            cut.Markup.Should().Contain("Source archive rejected").And.Contain("ARCHIVE_PATH_TRAVERSAL").And.Contain("../private.txt")
                .And.Contain("Rebuild the ZIP from the project folder");
            cut.Find("[data-testid=source-snapshot]").GetAttribute("value").Should().Be(existing.Id.ToString());
        });

        _uploadFailure = null;
        cut.FindComponents<InputFile>()[0].UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "retry.zip"));
        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid=sa-error]").Should().BeEmpty();
            cut.Find("[data-testid=sa-current-archive]").TextContent.Should().Be("shop-api.zip");
            cut.Find("[data-testid=source-snapshot]").GetAttribute("value").Should().NotBe(existing.Id.ToString());
        });
    }

    [Fact]
    public void LongAnalysisTimeoutIsNotReportedAsArchiveRejectionAndPreservesSelection()
    {
        var existing = Snapshot("current.zip", new string('a', 64), DateTimeOffset.Parse("2026-09-29T08:15:00Z"), Arch(ArchitectureStatus.Complete, 2), Db(DatabaseAnalysisStatus.Complete, 1, 0));
        _snapshots = [existing];
        var cut = Render<SourceAnalysis>();
        _uploadTimesOut = true;

        cut.FindComponents<InputFile>()[0].UploadFiles(InputFileContent.CreateFromBinary([1, 2, 3], "large-repo.zip"));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid=sa-error]").TextContent.Should().Contain("Source upload could not be completed").And.Contain("SOURCE_UPLOAD_TIMEOUT")
                .And.Contain("Check the snapshot list before retrying");
            cut.Markup.Should().NotContain("Source archive rejected").And.NotContain("ARCHIVE_REJECTED");
            cut.Find("[data-testid=source-snapshot]").GetAttribute("value").Should().Be(existing.Id.ToString());
        });
    }
}
