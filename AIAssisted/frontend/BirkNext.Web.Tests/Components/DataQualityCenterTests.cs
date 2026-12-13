using BirkNext.DataQuality;
using BirkNext.TestPlanning;
using BirkNext.Web.Components.DataQuality;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// System Settings → Data Quality (2026-11-27): nothing runs on open; access is respected; a run shows progress, can be cancelled, and ends with
/// PASS/FAIL/WARNING/INCONCLUSIVE/NOT VERIFIED per check with the exact records; the browser stage computes the production dashboard values and
/// catches a count that is wrong in both API and display; reports download; identities are filterable.
/// </summary>
public sealed class DataQualityCenterTests : BunitContext
{
    private const string Project = "import:import-dq0000000000001";
    private const string Sha = "94416e7ddc535550aabbccddeeff00112233445566778899aabbccddeeff0011";
    private static readonly DateTimeOffset Captured = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
    private readonly Mock<IDataQualityApiService> _api = new();
    private readonly Mock<ITestPlanSuggestionsApiService> _plans = new();

    public DataQualityCenterTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_api.Object);
        Services.AddSingleton(_plans.Object);
        _api.Setup(x => x.ProjectsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(([new DataQualityProjectOption(Project, "M2LB",
            [new DataQualityBaseline { Revision = 2, Label = "Revision 2 · 2026-11-27 10:00 · archive 94416e7ddc53", CapturedAt = Captured, ArchiveSha256 = Sha }])], (string?)null, false));
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary>(), (string?)null));
    }

    private static ManualTestingOverview Overview() => new()
    {
        ProjectKey = Project, ScenariosAvailable = true,
        Specifications = [new OverviewSpecification("Library/specs/001-loans/spec.md", "Library", "001-loans",
            [new("s1", "k", "US1", "S", 1, "P1", "A"), new("s2", "k", "US1", "S", 2, "P1", "B"), new("r1", null, null, null, null, null, "FR-002: x", RequirementOnly: true)])],
        Cases = [new OverviewCase { PlanId = Guid.NewGuid(), CaseId = "c1", SpecificationPath = "Library/specs/001-loans/spec.md", ScenarioIdentity = "s1", Review = TestCaseReviewState.Accepted }],
    };

    private static DataQualityRun Completed() => new()
    {
        RunId = "dq-1", ProjectKey = Project, State = DataQualityRunState.Completed, StartedAt = DateTimeOffset.UtcNow.AddSeconds(-3), FinishedAt = DateTimeOffset.UtcNow,
        Categories = [DataQualityCategory.Dashboard, DataQualityCategory.RequirementIdentity],
        Report = new DataQualityReport
        {
            RunId = "dq-1", ProjectKey = Project, Baseline = new DataQualityBaseline { Label = "Revision 2" }, FinishedAt = DateTimeOffset.UtcNow,
            Checks =
            [
                new DataQualityCheck { Id = "dashboard.acceptance", Category = DataQualityCategory.Dashboard, Stage = DataQualityStage.StoredToApi, Metric = "Akseptansescenarioer", Expected = "3", Actual = "2",
                    Difference = "-1", Status = DataQualityStatus.Fail, Cause = DataQualityCause.IncorrectAggregation, Explanation = "1 avvik.", Contract = "kontrakt",
                    Records = [new DataQualityRecord("Missing in API", "Library/specs/001-loans/spec.md#US1#3", "Library/specs/001-loans/spec.md", "C")] },
                new DataQualityCheck { Id = "source.archive", Category = DataQualityCategory.SourceImport, Stage = DataQualityStage.SourceToStored, Metric = "Opprinnelig arkiv",
                    Status = DataQualityStatus.NotVerified, Cause = DataQualityCause.SourceUnavailable, Explanation = "SOURCE UNAVAILABLE" },
                new DataQualityCheck { Id = "dashboard.cases", Category = DataQualityCategory.Dashboard, Stage = DataQualityStage.StoredToApi, Metric = "Testtilfeller", Expected = "1", Actual = "1", Status = DataQualityStatus.Pass },
            ],
            Kpis =
            [
                new("metric.testCases", "Testtilfeller", "Prosjekt", 1, "kontrakt", []),
                new("metric.scenarios", "Scenarioforslag", "Prosjekt", 4, "kontrakt", []),
                new("e2e.candidates", "E2E-kandidater", "Prosjekt", 3, "kontrakt", []),
            ],
            Identities =
            [
                new IdentityDryRunRow { V1 = "tss-a", V2 = "tsr2-a", RequirementId = "FR-009", SpecificationPath = "M/specs/001-a/spec.md", DocumentsWithSameV1 = 2, Resolution = IdentityResolution.Ambiguous },
                new IdentityDryRunRow { V1 = "tss-a", V2 = "tsr2-b", RequirementId = "FR-009", SpecificationPath = "M/specs/002-b/spec.md", DocumentsWithSameV1 = 2, Resolution = IdentityResolution.Unique },
                new IdentityDryRunRow { V1 = "tss-c", V2 = "tsr2-c", RequirementId = "FR-010", SpecificationPath = "M/specs/001-a/spec.md", DocumentsWithSameV1 = 1, Resolution = IdentityResolution.NotAffected },
            ],
        },
    };

    private IRenderedComponent<DataQualityCenter> Open() => Render<DataQualityCenter>(p => p.Add(x => x.PollInterval, TimeSpan.Zero));

    [Fact]
    public void DQ01_opening_the_section_runs_nothing_and_offers_the_three_categories_and_the_baseline()
    {
        var cut = Open();
        cut.FindAll("[data-testid=dq-category]").Select(c => c.GetAttribute("data-category")).Should().Equal("Dashboard", "RequirementIdentity", "SourceImport");
        cut.Find("[data-testid=dq-baseline]").TextContent.Should().Contain("Revision 2");
        cut.Find("[data-testid=dq-start]").TextContent.Trim().Should().Be("Start check");
        _api.Verify(x => x.StartAsync(It.IsAny<DataQualityRunRequest>(), It.IsAny<CancellationToken>()), Times.Never, "an audit is only ever user-initiated");
    }

    [Fact]
    public void DQ02_without_permission_the_section_says_so_and_offers_no_run_controls()
    {
        _api.Setup(x => x.ProjectsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(((List<DataQualityProjectOption>?)null, "nei", true));
        var cut = Open();
        cut.Find("[data-testid=dq-forbidden]").TextContent.Should().Contain("You do not have access");
        cut.FindAll("[data-testid=dq-start]").Should().BeEmpty();
    }

    [Fact]
    public void DQ03_a_run_polls_to_completion_and_shows_every_status_with_counts_and_exact_records()
    {
        var running = Completed() with { State = DataQualityRunState.Running, Report = null, FinishedAt = null, Progress = new DataQualityProgress { Phase = "Dashbord", ChecksCompleted = 2 } };
        _api.Setup(x => x.StartAsync(It.IsAny<DataQualityRunRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((running, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((Completed(), (string?)null));
        _plans.Setup(x => x.OverviewAsync(Project, It.IsAny<CancellationToken>())).ReturnsAsync((Overview(), (string?)null));
        var cut = Open();
        cut.Find("[data-testid=dq-start]").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=dq-summary]"));
        _api.Verify(x => x.StartAsync(It.Is<DataQualityRunRequest>(r => r.ProjectKey == Project && r.Categories.Count == 3), It.IsAny<CancellationToken>()));
        cut.FindAll("[data-testid=dq-count]").Select(c => c.GetAttribute("data-status")).Should().Equal("Pass", "Fail", "Warning", "Inconclusive", "NotVerified");
        cut.Find("[data-testid=dq-count][data-status=Fail] strong").TextContent.Should().Be("1");
        var fail = cut.Find("[data-testid=dq-check][data-id='dashboard.acceptance']");
        fail.TextContent.Should().Contain("Failed").And.Contain("3").And.Contain("2").And.Contain("-1");
        cut.Find("[data-testid=dq-check][data-id='source.archive']").TextContent.Should().Contain("Not verified", "a check that could not run is never PASS");
        fail.QuerySelector("[data-testid=dq-check-toggle]")!.Click();
        cut.Find("[data-testid=dq-check-detail]").TextContent.Should().Contain("incorrect aggregation").And.Contain("kontrakt");
        cut.Find("[data-testid=dq-record]").TextContent.Should().Contain("Missing in API").And.Contain("Library/specs/001-loans/spec.md#US1#3");
    }

    [Fact]
    public void DQ04_the_browser_stage_uses_the_production_dashboard_code_and_catches_a_count_wrong_in_API_and_display()
    {
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary> { new("dq-1", Project, DataQualityRunState.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, 0, 0, 1, "Revision 2") }, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((Completed(), (string?)null));
        _plans.Setup(x => x.OverviewAsync(Project, It.IsAny<CancellationToken>())).ReturnsAsync((Overview(), (string?)null));
        List<DataQualityUiValue>? sent = null;
        _api.Setup(x => x.UiValuesAsync("dq-1", It.IsAny<List<DataQualityUiValue>>(), It.IsAny<CancellationToken>()))
            .Callback<string, List<DataQualityUiValue>, CancellationToken>((_, v, _) => sent = v).ReturnsAsync(((DataQualityRun?)null, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=dq-recent-run] button").Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dq-ui-row]").Should().HaveCount(3));
        cut.Find("[data-testid=dq-ui-row][data-id='metric.testCases']").GetAttribute("data-status").Should().Be("Pass");
        cut.Find("[data-testid=dq-ui-row][data-id='metric.scenarios']").GetAttribute("data-status").Should().Be("Fail",
            "the dashboard shows 3 rows from the API, the reference expects 4 from the stored records");
        cut.Find("[data-testid=dq-ui-row][data-id='e2e.candidates']").GetAttribute("data-status").Should().Be("NotVerified", "the dashboard does not compute E2E candidates");
        sent.Should().NotBeNull();
        sent!.Single(v => v.Id == "metric.scenarios").Actual.Should().Be(3);
    }

    [Fact]
    public void DQ05_a_running_audit_can_be_cancelled_and_shows_its_phase_counts_and_elapsed_time()
    {
        var running = Completed() with { State = DataQualityRunState.Running, Report = null, FinishedAt = null, Progress = new DataQualityProgress { Phase = "Kravidentiteter", ChecksCompleted = 4, ChecksFailed = 1 } };
        _api.Setup(x => x.StartAsync(It.IsAny<DataQualityRunRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync((running, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((running, (string?)null));
        _api.Setup(x => x.CancelAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((running with { State = DataQualityRunState.Cancelled, Error = "Cancelled by the user." }, (string?)null));
        var cut = Render<DataQualityCenter>(p => p.Add(x => x.PollInterval, TimeSpan.FromMinutes(5)));
        cut.Find("[data-testid=dq-start]").Click();

        cut.Find("[data-testid=dq-progress]").TextContent.Should().Contain("Running").And.Contain("Kravidentiteter").And.Contain("4 checks completed").And.Contain("1 failed").And.Contain(" s");
        cut.Find("[data-testid=dq-start]").HasAttribute("disabled").Should().BeTrue("one run at a time");
        cut.Find("[data-testid=dq-cancel]").Click();
        cut.Find("[data-testid=dq-progress]").GetAttribute("data-state").Should().Be("Cancelled");
        cut.FindAll("[data-testid=dq-summary]").Should().BeEmpty("a cancelled run has no results that could pass");
    }

    [Fact]
    public void DQ06_identities_list_only_affected_requirements_and_filter_by_resolution()
    {
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary> { new("dq-1", Project, DataQualityRunState.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, 0, 0, 1, "") }, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((Completed(), (string?)null));
        var cut = Open();
        cut.Find("[data-testid=dq-recent-run] button").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dq-identity]").Should().HaveCount(2, "a requirement whose v1 identity is unique is not affected"));
        cut.Find("[data-testid=dq-identity-count]").TextContent.Should().Contain("2 affected").And.Contain("1 not affected");
        cut.Find("[data-testid=dq-filter-resolution]").Change(nameof(IdentityResolution.Ambiguous));
        cut.FindAll("[data-testid=dq-identity]").Should().ContainSingle().Which.TextContent.Should().Contain("Ambiguous").And.Contain("tsr2-a");
    }

    [Fact]
    public void DQ07_status_filter_and_search_narrow_the_checks_and_reports_download_as_files()
    {
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary> { new("dq-1", Project, DataQualityRunState.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, 0, 0, 1, "") }, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((Completed(), (string?)null));
        _api.Setup(x => x.ReportAsync("dq-1", "md", It.IsAny<CancellationToken>())).ReturnsAsync(("# BirkNext Data Quality", (string?)null));
        var cut = Open();
        cut.Find("[data-testid=dq-recent-run] button").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dq-check]").Should().HaveCount(3));
        cut.Find("[data-testid=dq-filter-status]").Change(nameof(DataQualityStatus.Fail));
        cut.FindAll("[data-testid=dq-check]").Should().ContainSingle().Which.GetAttribute("data-id").Should().Be("dashboard.acceptance");
        cut.Find("[data-testid=dq-filter-status]").Change("");
        cut.Find("[data-testid=dq-search]").Input("arkiv");
        cut.FindAll("[data-testid=dq-check]").Should().ContainSingle().Which.GetAttribute("data-id").Should().Be("source.archive");
        cut.Find("[data-testid=dq-download-md]").Click();
        JSInterop.VerifyInvoke("downloadTextFile").Arguments.Should().Equal("birknext-data-quality-dq-1.md", "# BirkNext Data Quality", "text/markdown;charset=utf-8");
    }

    /// <summary>2026-12-06 (System Settings leftovers): Data Quality is a System Settings section, so its texts are English (only the testing
    /// workspaces, Skolenærvær and Kode 6/7 are Norwegian). Project data (names, baselines) is shown as it is.</summary>
    [Fact]
    public void DQ10_the_section_is_in_English_like_the_rest_of_System_Settings()
    {
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary> { new("dq-1", Project, DataQualityRunState.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, 0, 0, 1, "") }, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((Completed(), (string?)null));
        var cut = Open();
        cut.Find("[data-testid=dq-purpose]").TextContent.Should().Be("Check that an imported project's numbers and texts are read correctly — nothing is changed.");
        cut.Find(".ui-select-label").TextContent.Should().Be("Project");
        cut.Find("[data-testid=dq-workload]").TextContent.Should().StartWith("3 checks on M2LB");
        cut.Find("[data-testid=dq-recent] h3").TextContent.Should().Be("Recent checks");
        cut.Find("[data-testid=dq-recent-run] button").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=dq-identities]"));
        cut.Find("[data-testid=dq-results] thead").TextContent.Should().Contain("Check").And.Contain("Expected").And.Contain("Found").And.Contain("Difference");
        cut.Find("[data-testid=dq-identities] summary").TextContent.Should().Be("Requirement identities (dry run — nothing is changed)");
        cut.Find("[data-testid=dq-download-md]").TextContent.Trim().Should().Be("Download Markdown");

        var source = File.ReadAllText(Path.Combine(FrontendRoot(), "BirkNext.Web", "Components", "DataQuality", "DataQualityCenter.razor"));
        foreach (var norwegian in new[] { "Kontroll", "Prosjekt<", "Last ned", "Avbryt", "Vis flere", "Siste kontroller", "Kildegrunnlag", "berørt", "feilet" })
            source.Should().NotContain(norwegian);
    }

    // ---- 2026-12-13 overhaul (user: «this feature also needs overhauling + UI fixes»; the picker showed «import:import-94416e7ddc535550») ----

    [Fact]
    public void DQ11_projects_are_shown_by_name_never_by_their_internal_key_in_the_picker_and_the_recent_list()
    {
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary> { new("dq-1", Project, DataQualityRunState.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, 0, 0, 1, "") }, (string?)null));
        var cut = Open();
        var option = cut.Find($"[data-testid=dq-project] option[value='{Project}']");
        option.TextContent.Should().StartWith("M2LB").And.Contain("imported").And.NotContain("import:");
        cut.Find("[data-testid=dq-project]").GetAttribute("value").Should().Be(Project, "the only project is chosen");
        cut.Find("[data-testid=dq-recent-project]").TextContent.Should().Be("M2LB");
        cut.Find("[data-testid=dq]").TextContent.Should().NotContain("import:import-", "the internal key is never shown");
    }

    [Fact]
    public void DQ12_the_workspace_names_the_import_and_its_open_project_is_chosen_first()
    {
        const string other = "import:import-other0000000001";
        _api.Setup(x => x.ProjectsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(([
            new DataQualityProjectOption(other, other, [new DataQualityBaseline { Revision = 1, CapturedAt = Captured }]),
            new DataQualityProjectOption(Project, Project, [new DataQualityBaseline { Revision = 2, CapturedAt = Captured }]),
        ], (string?)null, false));
        var lifecycle = new SddLifecycleState
        {
            CurrentProjectImportId = "import-dq0000000000001",
            ProjectImports = [new SddProjectImportRecord { ImportId = "import-dq0000000000001", ProjectName = "Library", ArchiveFileName = "Library-main.zip", ImportedAt = Captured }],
        };
        var workspace = new Mock<IWorkspaceArtifactRepository>();
        workspace.SetupGet(x => x.SddLifecycle).Returns(lifecycle);
        Services.AddSingleton(workspace.Object);

        var cut = Open();
        cut.Find("[data-testid=dq-project]").GetAttribute("value").Should().Be(Project, "the open project is chosen first");
        cut.Find($"[data-testid=dq-project] option[value='{Project}']").TextContent.Should().Be($"Library · Library-main.zip · imported {Captured.ToLocalTime():dd.MM.yyyy HH:mm} · open now");
        cut.Find($"[data-testid=dq-project] option[value='{other}']").TextContent.Should().StartWith("Imported project (name not known)", "an unknown import gets a plain stand-in, not its key");
    }

    [Fact]
    public void DQ13_the_catalog_is_a_plain_revision_and_date_with_the_fingerprint_only_small_and_in_the_tooltip()
    {
        var cut = Open();
        var row = cut.Find("[data-testid=dq-baseline]");
        row.QuerySelector(".ui-fact-row-label")!.TextContent.Should().Be("Specification catalog");
        row.QuerySelector(".ui-fact-row-value")!.TextContent.Should().Be($"Revision 2 · imported {Captured.ToLocalTime():dd.MM.yyyy HH:mm}");
        var hash = row.QuerySelector(".ui-fact-row-secondary")!;
        hash.TextContent.Should().Be(Sha[..12]);
        hash.GetAttribute("title").Should().Contain(Sha);
        row.TextContent.Should().NotContain("archive").And.NotContain("the same baseline");
    }

    [Fact]
    public void DQ14_checks_are_option_cards_with_select_all_and_none_and_Start_says_why_it_is_disabled()
    {
        var cut = Open();
        cut.FindAll("[data-testid=dq-category]").Should().AllSatisfy(c => c.HasAttribute("checked").Should().BeTrue());
        cut.Find("[data-testid=dq-category][data-category=SourceImport]").Closest(".ui-option-card")!.QuerySelector("[data-testid=dq-heavier]").Should().NotBeNull("the heavier check says so");
        cut.Find("[data-testid=dq-select-all]").HasAttribute("disabled").Should().BeTrue("everything is already chosen");
        cut.Find("[data-testid=dq-start]").HasAttribute("disabled").Should().BeFalse();

        cut.Find("[data-testid=dq-select-none]").Click();
        cut.FindAll("[data-testid=dq-category]").Should().AllSatisfy(c => c.HasAttribute("checked").Should().BeFalse());
        cut.Find("[data-testid=dq-start]").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=dq-start-why]").TextContent.Should().Be("Choose at least one check.");

        cut.Find("[data-testid=dq-category][data-category=Dashboard]").Change(true);
        cut.Find("[data-testid=dq-start]").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid=dq-workload]").TextContent.Should().Be("1 check on M2LB · reads the project's stored records once · nothing is changed");
        _api.Setup(x => x.StartAsync(It.IsAny<DataQualityRunRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(((DataQualityRun?)null, "x"));
        cut.Find("[data-testid=dq-start]").Click();
        _api.Verify(x => x.StartAsync(It.Is<DataQualityRunRequest>(r => r.Categories.SequenceEqual(new[] { DataQualityCategory.Dashboard })), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void DQ15_with_several_projects_and_none_open_the_person_chooses_and_without_projects_the_page_says_to_import_one()
    {
        _api.Setup(x => x.ProjectsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(([
            new DataQualityProjectOption(Project, "M2LB", []), new DataQualityProjectOption("import:import-b", "Library", []),
        ], (string?)null, false));
        var cut = Open();
        cut.Find("[data-testid=dq-start-why]").TextContent.Should().Be("Choose a project.");
        cut.Find("[data-testid=dq-baseline] .ui-fact-row-value").TextContent.Should().Be("Choose a project first.");
        cut.Find("[data-testid=dq-project]").Change(Project);
        cut.Find("[data-testid=dq-baseline] .ui-fact-row-value").TextContent.Should().Be("No specification catalog — scenarios cannot be checked.");
        cut.FindAll("[data-testid=dq-start-why]").Should().BeEmpty();

        _api.Setup(x => x.ProjectsAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityProjectOption>(), (string?)null, false));
        var empty = Open();
        empty.Find("[data-testid=dq-no-projects]").TextContent.Should().Contain("No imported project yet");
        empty.Find("[data-testid=dq-start-why]").TextContent.Should().Be("Import a project first.");
        empty.FindAll("[data-testid=dq-project]").Should().BeEmpty();
    }

    [Fact]
    public void DQ16_a_result_is_a_card_with_the_outcome_a_next_step_and_groups_that_open_only_where_something_differs()
    {
        var withNext = Completed() with { Report = Completed().Report! with { FollowUps = ["Differences between stored data and the API: report the bug with this report (JSON) attached."] } };
        _api.Setup(x => x.RecentAsync(It.IsAny<CancellationToken>())).ReturnsAsync((new List<DataQualityRunSummary> { new("dq-1", Project, DataQualityRunState.Completed, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, 1, 0, 0, 1, "") }, (string?)null));
        _api.Setup(x => x.GetAsync("dq-1", It.IsAny<CancellationToken>())).ReturnsAsync((withNext, (string?)null));
        var cut = Open();
        cut.Find("[data-testid=dq-recent-run] td:nth-child(3)").TextContent.Should().Be("Failed");
        cut.Find("[data-testid=dq-recent-run] button").Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=dq-result]"));
        cut.Find("[data-testid=dq-result] .ui-card-title").TextContent.Should().Contain("Result · M2LB");
        cut.Find("[data-testid=dq-outcome]").TextContent.Should().Contain("Failed");
        cut.Find("[data-testid=dq-next]").TextContent.Should().Contain("What to do next").And.Contain("report the bug");
        cut.Find("[data-testid=dq-result-baseline]").TextContent.Should().Contain("Revision 2");
        cut.Find("[data-testid=dq-group][data-category=Dashboard]").HasAttribute("open").Should().BeTrue("the dashboard group has a failed check");
        cut.Find("[data-testid=dq-group][data-category=SourceImport]").HasAttribute("open").Should().BeFalse("nothing there failed");
    }

    [Fact]
    public void DQ17_a_failed_project_read_offers_Retry()
    {
        _api.SetupSequence(x => x.ProjectsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(((List<DataQualityProjectOption>?)null, "The server did not answer (500).", false))
            .ReturnsAsync(([new DataQualityProjectOption(Project, "M2LB", [])], (string?)null, false));
        var cut = Open();
        cut.Find("[data-testid=dq-load-error]").TextContent.Should().Contain("The server did not answer (500).");
        cut.Find("[data-testid=dq-start-why]").TextContent.Should().Contain("retry");
        cut.Find("[data-testid=dq-retry]").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=dq-load-error]").Should().BeEmpty());
        cut.Find("[data-testid=dq-project]").GetAttribute("value").Should().Be(Project);
    }

    private static string FrontendRoot() => BirkNext.Web.Tests.Pages.SystemSettingsQualityGuardTests.FrontendRoot();

    [Fact]
    public void DQ08_the_browser_stage_maps_each_expected_figure_to_the_production_dashboard_value()
    {
        var o = Overview();
        DataQualityUiStage.Actual(o, "metric.scenarios").Should().Be(3);
        DataQualityUiStage.Actual(o, "metric.testCases").Should().Be(1);
        DataQualityUiStage.Actual(o, "metric.approved").Should().Be(1);
        DataQualityUiStage.Actual(o, "metric.covered").Should().Be(1);
        DataQualityUiStage.Actual(o, "module.scenarios.Library").Should().Be(2, "decision 3: requirements are not scenarios in the module table");
        DataQualityUiStage.Actual(o, "module.requirements.Library").Should().Be(1);
        DataQualityUiStage.Actual(o, "gaps.P1").Should().Be(1);
        DataQualityUiStage.Actual(o, "e2e.candidates").Should().BeNull();
    }

    /// <summary>2026-12-06 (user: «… gives correct count»): the browser stage counts what Testoversikt SHOWS — technical work removed (ForManual):
    /// a case typed Teknisk, a scenario decided Teknisk and its untyped case. Technical Testing's tagged cases are their own figure.</summary>
    [Fact]
    public void DQ09_the_browser_stage_counts_the_manual_population_as_Testoversikt_shows_it()
    {
        var plan = Guid.NewGuid();
        var o = Overview() with
        {
            Cases =
            [
                new OverviewCase { PlanId = plan, CaseId = "c1", SpecificationPath = "Library/specs/001-loans/spec.md", ScenarioIdentity = "s1", Review = TestCaseReviewState.Accepted },
                new OverviewCase { PlanId = plan, CaseId = "c2", SpecificationPath = "Library/specs/001-loans/spec.md", ScenarioIdentity = "s1", TestKind = ScenarioTestKind.Technical },
                new OverviewCase { PlanId = Guid.NewGuid(), CaseId = "c3", SpecificationPath = "Library/specs/001-loans/spec.md", ScenarioIdentity = "s2", InheritedTestKind = ScenarioTestKind.Technical },
            ],
            MethodDecisions = [new OverviewMethodDecision("Library/specs/001-loans/spec.md", "s2", "s2", ScenarioTestKind.Technical, "lead", DateTimeOffset.UtcNow)],
        };
        o = o with { Plans = [.. o.Cases.Select(c => c.PlanId).Distinct().Select(id => new OverviewPlan(id, "p", 0, 0, 0, 0, [], DateTimeOffset.UtcNow))] };
        DataQualityUiStage.Actual(o, "metric.scenarios").Should().Be(2, "s2 is decided Teknisk");
        DataQualityUiStage.Actual(o, "metric.testCases").Should().Be(1, "c2 is typed Teknisk; c3 is under the technical scenario");
        DataQualityUiStage.Actual(o, "plans").Should().Be(1, "of two plans, only the one with a case on the board");
        DataQualityUiStage.Actual(o, "technical.cases").Should().Be(2, "c2 typed Teknisk and c3 inheriting its scenario's decision (as the server sets it)");
    }
}
