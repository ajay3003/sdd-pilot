using BirkNext.Dependencies;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Dependency Review page: per-repository Renovate coverage (M2LB configured, M2LB.Common missing), findings with Needs review first, the
/// synthetic simulation matrix labelled "Synthetic candidate" (never latest/available/published), distinct outcomes, the single-package
/// simulator against the stored run, history and export.
/// </summary>
public sealed partial class DependencyReviewPageTests : BunitContext
{
    private sealed class FakeApi : IDependencyReviewApiService
    {
        public DependencyReviewResult? Result { get; set; }
        public List<DependencyReviewRunSummary> History { get; } = [];
        public SourceDependencyReviewRequest? LastSourceRequest { get; private set; }
        public ReviewSourceOptions Options { get; set; } = new() { Snapshots = [SourceScopeFixture.App, SourceScopeFixture.Common] };
        public List<RelatedSourceCandidate> Candidates { get; set; } = [SourceScopeFixture.CommonCandidate];
        public PolicySimulationRequest? LastSimulation { get; private set; }
        /// <summary>2026-12-08 Rule check: the server report (null = the page keeps its own local report).</summary>
        public Func<RepositoryDependencyReview, RuleCheckReport>? RuleCheck { get; set; }
        public string? LastRuleCheckPackage { get; private set; }
        public RuleCheckAttachRequest? LastAttach { get; private set; }
        public RenovateLogAttachRequest? LastLogAttach { get; private set; }

        public Task<(RuleCheckReport? Report, string? Error)> AttachRenovateLogAsync(Guid runId, RenovateLogAttachRequest request, CancellationToken ct = default)
        {
            LastLogAttach = request;
            var repo = Result!.Repositories.First(r => r.Repository == request.Repository);
            var report = RuleCheck!(repo);
            return Task.FromResult<(RuleCheckReport?, string?)>((report with { Cases = [.. report.Cases.Select(c => c.CaseId == request.CaseId ? c with { LogEvidenceAt = DateTimeOffset.UtcNow } : c)] }, null));
        }

        public Task<(RuleCheckReport? Report, string? Error)> AttachRuleCheckAsync(Guid runId, RuleCheckAttachRequest request, CancellationToken ct = default)
        {
            LastAttach = request;
            var repo = Result!.Repositories.First(r => r.Repository == request.Repository);
            var report = RuleCheck!(repo);
            return Task.FromResult<(RuleCheckReport?, string?)>((report with { Cases = [.. report.Cases.Select(c => c with { EvidenceAt = DateTimeOffset.UtcNow, EvidenceCurrent = true })] }, null));
        }

        public Task<RuleCheckReport?> RuleCheckAsync(Guid runId, string repository, string? projectKey, CancellationToken ct = default) =>
            Task.FromResult(RuleCheck is { } build && Result?.Repositories.FirstOrDefault(r => r.Repository == repository) is { } repo ? build(repo) : null);

        public Task<List<PolicySimulation>?> RuleCheckPackageAsync(Guid runId, string repository, string package, string? file, CancellationToken ct = default)
        {
            LastRuleCheckPackage = package;
            return Task.FromResult<List<PolicySimulation>?>([Sim(package, "Major", "14.0.0", DependencyUpdateType.Major, PolicyResult.RequiresApproval, "Matched #3. dependencyDashboardApproval requires approval.")]);
        }
        public string? SimulationError { get; set; }

        public Task<ReviewSourceOptions> SourceScopeAsync(string environmentId, ReviewSourceScopeRequest? scope, CancellationToken ct = default) =>
            Task.FromResult(SourceScopeFixture.Resolve(Options, scope, Candidates));
        public Task<(DependencyReviewResult? Result, string? Error)> RunSourceAsync(SourceDependencyReviewRequest request, CancellationToken ct = default)
        {
            LastSourceRequest = request;
            History.Insert(0, new DependencyReviewRunSummary(Result!.RunId, Result.CompletedAt, Result.Label, Result.Repositories.Count, 3));
            return Task.FromResult<(DependencyReviewResult?, string?)>((Result, null));
        }

        public Task<IReadOnlyList<DependencyReviewRunSummary>> HistoryAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DependencyReviewRunSummary>>(History);
        public Task<DependencyReviewResult?> GetAsync(Guid runId, CancellationToken ct = default) => Task.FromResult(Result?.RunId == runId ? Result : null);

        public Task<(PolicySimulation? Simulation, string? Error)> SimulateAsync(PolicySimulationRequest request, CancellationToken ct = default)
        {
            LastSimulation = request;
            if (SimulationError is not null) return Task.FromResult<(PolicySimulation?, string?)>((null, SimulationError));
            return Task.FromResult<(PolicySimulation?, string?)>((Sim(request.PackageName, "Custom", request.CandidateVersion, DependencyUpdateType.Major, PolicyResult.Blocked, "Matched #2. Renovate update disabled by policy.") with { Repository = request.Repository, CurrentValue = request.CurrentVersion }, null));
        }

        // Dependency health is covered by DependencyHealthPageTests; the source review page works with no stored inventory.
        public Task<IReadOnlyList<InventorySummary>> InventoriesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<InventorySummary>>([]);
        public Task<InventoryImportResult> ImportInventoryAsync(string fileName, Stream content, SbomRole role, string? environment, string? name, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<InventoryImportResult> CaptureDeployedAsync(DeployedCaptureRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(DependencyHealthRun? Run, string? Error)> RunHealthAsync(DependencyHealthRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DependencyHealthRunSummary>> HealthHistoryAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DependencyHealthRunSummary>>([]);
        public Task<DependencyHealthRun?> GetHealthAsync(Guid runId, CancellationToken ct = default) => Task.FromResult<DependencyHealthRun?>(null);
        public Task<(DependencyHealthRun? Run, string? Error)> RefreshHealthAsync(Guid runId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static PolicySimulation Sim(string package, string scenario, string? candidate, DependencyUpdateType type, PolicyResult result, string why, bool? automerge = true) => new()
    {
        Repository = "M2LB", PackageName = package, Manager = "nuget", OwnerFile = "Aspire/Aspire.csproj", CurrentValue = "13.4.6", CandidateVersion = candidate, Scenario = scenario,
        UpdateType = type, Result = result, Explanation = why, Effective = new EffectivePolicy { Automerge = automerge, Sources = new() { ["automerge"] = "repository config" } },
        MatchedRules = [new RuleMatch { RuleIndex = 2, Description = "Aspire - NuGet packages (MAJOR)", MatchedOn = ["matchFileNames [Aspire/**] matches Aspire/Aspire.csproj"] }],
        Limitations = ["Preset config:recommended is not expanded; its rules are not part of this result."],
    };

    private static DependencyReviewResult Fixture() => new()
    {
        RunId = Guid.NewGuid(), CompletedAt = DateTimeOffset.UtcNow, Label = "M2LB + M2LB.Common", EvaluationMechanism = "BirkNext internal evaluator for an explicit subset of Renovate configuration semantics.",
        UnsupportedSemantics = ["Built-in and external presets (e.g. config:recommended) are not expanded."],
        Categories =
        [
            new("Configuration", ReviewCategoryState.Ready, "Parsed."), new("Coverage", ReviewCategoryState.Partial, "Missing for M2LB.Common."),
            new("Policy", ReviewCategoryState.NeedsReview, "2 rule/policy observation(s) need review."), new("Simulation", ReviewCategoryState.Partial, "5 synthetic scenario(s)."),
            new("Security-update policy", ReviewCategoryState.NotConfigured, "M2LB: Not configured."), new("Runtime automation", ReviewCategoryState.NotAssessed, "Renovate runs are not read."),
        ],
        Repositories =
        [
            new RepositoryDependencyReview
            {
                Repository = "M2LB", ArchiveSha256 = "aaaaaaaaaaaaaaaaaaaa", ConfigHash = "bbbbbbbbbbbbbbbb", Coverage = RenovateCoverage.Configured, CoverageDetail = "Configured in renovate.json.",
                ConfigFiles = [new RenovateConfigFile { Repository = "M2LB", Path = "renovate.json", Used = true, SyntaxValid = true, Note = "Renovate reads this file." }],
                Extends = ["config:recommended"], UnresolvedPresets = ["config:recommended"], ConfigSyntaxValid = true, NormalizedConfig = "{}",
                RepositorySettings = new() { ["automerge"] = "true", ["hostRules"] = "{\"hostType\":\"nuget\",\"matchHost\":\"pkgs.dev.azure.com\"}" },
                Managers =
                [
                    new ManagerCoverage { Manager = "nuget", Files = 53, Dependencies = 352, State = ManagerState.Enabled, Detail = "352 of 352 dependencies processed." },
                    new ManagerCoverage { Manager = "azure-pipelines", Files = 30, Dependencies = 1, State = ManagerState.DisabledByDefault, Detail = "Disabled by default." },
                ],
                Dependencies = [new DeclaredDependency { Repository = "M2LB", Manager = "nuget", PackageName = "Aspire.Hosting", CurrentValue = "13.4.6", OwnerFile = "Aspire/Aspire.csproj", Line = 12 }],
                Rules = [new RenovateRule { Index = 38, Description = "CdcReplay - NuGet packages (MAJOR)", Matchers = new() { ["matchFileNames"] = ["CdcReplay/**"] }, Location = new SourceProvenance("renovate.json", 411) }],
                Findings =
                [
                    new DependencyFinding { RuleId = "preset-unresolved", Severity = DependencyFindingSeverity.Info, Repository = "M2LB", Title = "Presets not expanded", Detail = "Partial." },
                    new DependencyFinding { RuleId = "rule-scope-inconsistent", Severity = DependencyFindingSeverity.NeedsReview, Repository = "M2LB", RuleIndex = 38, Title = "Renovate rule name/scope appears inconsistent with package matcher",
                        Detail = "Rule #38 targets CdcReplay, but its text refers to Aspire.", Evidence = ["renovate.json:411"] },
                ],
                Simulations =
                [
                    Sim("Aspire.Hosting", "Patch", "13.4.7", DependencyUpdateType.Patch, PolicyResult.Allowed, "Matched #1. Allowed by policy."),
                    Sim("Aspire.Hosting", "Major", "14.0.0", DependencyUpdateType.Major, PolicyResult.Allowed, "Matched #2. Allowed by policy; automerge enabled."),
                    Sim("Polly", "Major", "9.0.0", DependencyUpdateType.Major, PolicyResult.Blocked, "Renovate update disabled by policy."),
                    Sim("Serilog", "Minor", "3.2.0", DependencyUpdateType.Minor, PolicyResult.DeferredBySchedule, "Allowed by policy, but only within schedule."),
                    Sim("Compose", "Patch", null, DependencyUpdateType.NotAssessable, PolicyResult.Ignored, "Ignored by Renovate: Configured ignorePaths. This is not \"up to date\"."),
                ],
                SecurityUpdatePolicy = new("Security-update policy", ReviewCategoryState.NotConfigured, "No vulnerability source is connected, so no vulnerability claim is made."),
                RuntimeAutomation = new("Runtime automation", ReviewCategoryState.NotAssessed, "Pipeline renovate-pipeline.yml: Renovate image renovate/renovate:44. Whether Renovate runs successfully is not assessed."),
                DriftSincePrevious = "Changed since the previous review: added CdcReplay - NuGet packages (MAJOR).",
            },
            new RepositoryDependencyReview
            {
                Repository = "M2LB.Common", Coverage = RenovateCoverage.Missing, CoverageDetail = "No Renovate configuration file in the repository.",
                Managers = [new ManagerCoverage { Manager = "nuget", Files = 11, Dependencies = 26, State = ManagerState.NoConfig }],
                Findings = [new DependencyFinding { RuleId = "renovate-missing", Severity = DependencyFindingSeverity.Warning, Repository = "M2LB.Common", Title = "Renovate is not configured for this dependency-bearing repository", Detail = "Not a runtime failure." }],
            },
        ],
    };

    private readonly FakeApi _api = new() { Result = Fixture() };

    /// <summary>The fixture as a Source Analysis scoped run: M2LB primary, M2LB.Common explicitly related.</summary>
    private static DependencyReviewResult Scoped() => Fixture() with
    {
        SourceScope = new BirkNext.SourceEvidence.ReviewSourceScope
        {
            Primary = new BirkNext.SourceEvidence.SourceScopeEntry { SnapshotId = SourceScopeFixture.App.SnapshotId, Repository = "M2LB", ArchiveName = "M2LB.zip" },
            Related = [new BirkNext.SourceEvidence.SourceScopeEntry { SnapshotId = SourceScopeFixture.Common.SnapshotId, Repository = "M2LB.Common", ArchiveName = "M2LB.Common.zip" }],
        },
    };

    public DependencyReviewPageTests()
    {
        Services.AddSingleton<IDependencyReviewApiService>(_api);
        Services.AddSingleton<IReportExportService, ReportExportService>();
        var targets = new Moq.Mock<IFrontendAnalysisSettingsService>();
        targets.SetupGet(t => t.IsLoaded).Returns(true);
        targets.SetupGet(t => t.Settings).Returns(new BirkNext.Web.Models.FrontendAnalysisSettings { Profiles =
        [
            new BirkNext.Web.Models.FrontendAnalysisProfile { Id = "dev", Name = "Dev", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Development, TargetUrl = "https://m2lbdev.example.test/" },
            new BirkNext.Web.Models.FrontendAnalysisProfile { Id = "blank", Name = "No URL", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.QA },
        ] });
        Services.AddSingleton(targets.Object);
        SourceScopeFixture.Register(this);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<DependencyReview> RunReview(bool withConfig = false)
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-primary']").Change(SourceScopeFixture.App.SnapshotId.ToString());
        // 2026-12-13: M2LB references M2LB.Common, so the first setup includes it by default (no click).
        cut.Find("[data-testid='dr-related-chip']").TextContent.Should().Contain("M2LB.Common");
        if (withConfig)
        {
            cut.FindComponents<InputFile>().Single(f => f.Instance.AdditionalAttributes?.TryGetValue("accept", out var a) == true && a?.ToString() == ".json,.json5,.renovaterc").UploadFiles(InputFileContent.CreateFromText("{}", "renovate.json"));
        }
        cut.Find("[data-testid='dr-next-action']").GetAttribute("data-action").Should().Be(nameof(DependencyReviewNextAction.RunSourceReview));
        cut.Find("[data-testid='dr-next-action']").Click();
        cut.WaitForElement("[data-testid='dr-summary']");
        return cut;
    }

    // ── 2026-12-08 (user: «go ahead» — open directly on the active project's latest snapshot) ─────────────────────────────────────────────

    private void SelectProject(Guid snapshotId)
    {
        var lifecycle = new BirkNext.Web.Models.SddLifecycleState { CurrentProjectImportId = "imp-1" };
        lifecycle.ProjectImports.Add(new BirkNext.Web.Models.SddProjectImportRecord { ImportId = "imp-1", ProjectName = "M2LB", SourceSnapshotId = snapshotId });
        var ws = new Moq.Mock<IWorkspaceSessionService>();
        ws.SetupGet(w => w.SddLifecycle).Returns(lifecycle);
        Services.AddSingleton(ws.Object);
    }

    [Fact]
    public void With_a_project_selected_the_page_opens_on_its_source_and_reviews_it_with_one_click()
    {
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dr-landing']").GetAttribute("data-snapshot").Should().Be(SourceScopeFixture.App.SnapshotId.ToString());
        cut.Find("[data-testid='dr-landing-not-reviewed']");
        cut.FindAll("[data-testid='dr-steps']").Should().BeEmpty("the chooser, steps and readiness are behind «Other evidence»");
        cut.FindAll("[data-testid='dr-modes']").Should().BeEmpty();
        _api.History.Should().BeEmpty("nothing runs by itself");

        // 2026-12-13 (user approved «include by default»): M2LB references M2LB.Common, so it is in the review from the start, saying why.
        cut.FindAll("[data-testid='dr-landing-include']").Should().BeEmpty("a referenced component is included by default, not offered");
        cut.Find("[data-testid='dr-landing-included']").TextContent.Should().Contain("M2LB.Common").And.Contain("component");
        cut.Find("[data-testid='dr-landing-default-note']").TextContent.Should().Contain("added because M2LB references it");
        // 2026-12-09: «In this review» says the project and what was added; an added source is marked until the review reads it, and can be removed.
        cut.Find("[data-testid='dr-landing-primary']").TextContent.Should().Contain("project");
        cut.Find("[data-testid='dr-landing-included']").GetAttribute("data-pending").Should().Be("true");
        cut.Find("[data-testid='dr-landing-remove']").Click();
        cut.FindAll("[data-testid='dr-landing-included']").Should().BeEmpty();
        cut.Find("[data-testid='dr-landing-include']").GetAttribute("data-repository").Should().Be("M2LB.Common", "removed, it can be added back with one click");
        cut.Find("[data-testid='dr-landing-include']").Click();
        cut.FindAll("[data-testid='dr-landing-default-note']").Should().BeEmpty("added back by a click, not by default");
        cut.Find("[data-testid='dr-landing-run']").Click();
        cut.WaitForElement("[data-testid='dr-summary']");
        _api.LastSourceRequest!.PrimarySnapshotId.Should().Be(SourceScopeFixture.App.SnapshotId);
        _api.LastSourceRequest.RelatedSnapshotIds.Should().Equal(SourceScopeFixture.Common.SnapshotId);

        cut.Find("[data-testid='dr-landing-other']").Click();
        cut.Find("[data-testid='dr-modes']");
        cut.Find("[data-testid='dr-landing-back']").Click();
        cut.Find("[data-testid='dr-landing']");
    }

    [Fact]
    public void With_a_stored_review_of_the_projects_snapshot_the_page_opens_on_it_and_review_again_keeps_its_related_sources()
    {
        _api.Result = Scoped();
        _api.History.Add(new DependencyReviewRunSummary(_api.Result.RunId, _api.Result.CompletedAt, _api.Result.Label, 2, 3, SourceScopeFixture.App.SnapshotId));
        SelectProject(SourceScopeFixture.App.SnapshotId);
        var cut = Render<DependencyReview>();

        cut.WaitForElement("[data-testid='dr-summary']");
        cut.Find("[data-testid='dr-landing-reviewed']");
        cut.Find("[data-testid='dr-landing-run']").TextContent.Should().Be("Review again");
        cut.Find("[data-testid='dr-landing-run']").Click();
        cut.WaitForAssertion(() => _api.LastSourceRequest.Should().NotBeNull());
        _api.LastSourceRequest!.RelatedSnapshotIds.Should().Equal(SourceScopeFixture.Common.SnapshotId);
    }

    [Fact]
    public void Without_a_project_the_page_is_the_evidence_chooser_as_before()
    {
        var cut = Render<DependencyReview>();
        cut.FindAll("[data-testid='dr-landing']").Should().BeEmpty();
        cut.Find("[data-ui-review-page]");
        cut.Find("[data-testid='dr-modes']");
    }

    /// <summary>Opens one section of the stored source review. Since 2026-12-15 (ReviewPage) the summary, the findings and the history are always on
    /// the page; the other sections are the review's extra tabs (dr-extra-…).</summary>
    /// <summary>The rule of each finding card (the template's card id is «rule|title»).</summary>
    private static List<string> FindingRules(IRenderedComponent<DependencyReview> cut) =>
        cut.FindAll("[data-testid='dr-finding']").Select(c => c.GetAttribute("data-finding")!.Split('|')[0]).ToList();

    /// <summary>The summary's findings, from its severity metrics (the same list as the cards).</summary>
    private static int SummaryTotal(IRenderedComponent<DependencyReview> cut) =>
        cut.FindAll("[data-testid='dr-metric']").Sum(m => int.Parse(m.QuerySelector(".ui-metric-value")!.TextContent));

    private static void Open(IRenderedComponent<DependencyReview> cut, string section)
    {
        if (section is "summary" or "findings" or "history") return;
        cut.Find($"[data-testid='dr-extra-{section}']").Click();
    }

    [Fact]
    public void ResultSectionsFollowTheDecisionOrder_AndSummaryComesFirst()
    {
        var cut = RunReview();

        // 2026-12-15 (ReviewPage): the summary, the findings and the earlier runs are the template's, in that order; the rest are extra tabs.
        cut.FindAll("[data-testid='dr-summary'], [data-testid='dr-findings'], [data-testid='dr-extras'], [data-testid='dr-history']").Select(e => e.GetAttribute("data-testid"))
            .Should().Equal("dr-summary", "dr-findings", "dr-extras", "dr-history");
        cut.FindAll("[data-testid='dr-extras'] [role=tab]").Select(s => s.GetAttribute("data-key"))
            .Should().Equal("automation", "rules", "mapping", "simulation", "usage", "versions", "supply-chain", "policy", "scope", "technical");
        cut.Find("[data-testid='dr-extras'] [role=tab][aria-selected='true']").GetAttribute("data-key").Should().Be("rules", "the extras open on how updates flow");
        cut.Find("[data-testid='dr-result-identity']").TextContent.Should().Contain("Source snapshot");
        Open(cut, "policy");
        cut.Find("[data-testid='dr-outside']").TextContent.Should().Contain("Registry/advisory status").And.Contain("Not assessed in source review")
            .And.Contain("Runtime Renovate execution").And.Contain("Deployed comparison");
        cut.FindAll("[data-testid='dr-matrix']").Should().BeEmpty("simulation scenarios are their own section, not part of the summary");
    }

    /// <summary>2026-12-09 (user: «dependency mapping 0 — is it correct?», «613 vs 93»): one source has nothing to map, so no «0»; the tile says
    /// what its number counts.</summary>
    [Fact]
    public void One_source_shows_no_mapping_count_and_the_tile_says_declarations_and_packages()
    {
        var two = Fixture();
        _api.Result = two with { Repositories = [two.Repositories[0]], CrossSource = [] };
        var cut = RunReview();
        cut.Find("[data-testid='dr-extra-mapping']").QuerySelector(".ui-badge").Should().BeNull();
        cut.Find("[data-testid='dr-extra-versions']").QuerySelector(".ui-badge").Should().BeNull();
        cut.Find("[data-testid='dr-coverage-value']").TextContent.Should().Be("1 / 1", "the summary counts the repositories reviewed");
    }

    [Fact]
    public void HowUpdatesFlow_DrawsTheRenovateRulesAsAPictureInWords_WithTheTableFolded()
    {
        // 2026-12-08 (user: «visualize all information in a non-tech readable form … like a picture flow … dynamic»).
        var cut = RunReview();
        cut.Find("[data-testid='dr-extra-rules']").QuerySelector(".ui-badge").Should().NotBeNull("the tab counts the rule steps");
        cut.Find("[data-testid='dr-extra-rules']").GetAttribute("aria-selected").Should().Be("true", "the extras open on how updates flow");
        var area = cut.Find("[data-testid='dr-flow-area']");
        area.GetAttribute("data-scope").Should().Be("CdcReplay/**");
        area.TextContent.Should().Contain("CdcReplay").And.Contain("All kinds of dependencies");
        cut.FindAll("[data-testid='dr-flow-step']").Select(s => s.TextContent).Should().Contain(t => t.Contains("New patch + minor + major version"))
            .And.Contain(t => t.Contains("Merged automatically"), "the repository automerges and the rule does not change it");
        cut.Find("[data-testid='dr-rule-map-table']").HasAttribute("open").Should().BeFalse("the table is for those who want the rule numbers");
    }

    [Fact]
    public void ReadyStateIsCompact_WithOnePrimaryRunAction()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-primary']").Change(SourceScopeFixture.App.SnapshotId.ToString());
        cut.FindAll("[data-testid='dr-related-chip']").Should().ContainSingle("M2LB.Common, which M2LB references, is included by default");

        cut.Find("[data-testid='dr-readiness-card']").GetAttribute("data-state").Should().BeOneOf(new[] { "Ready", "ReadyWithLimits" });
        cut.Find("[data-testid='dr-ready-summary']").TextContent.Should().Contain("M2LB + 1 related source")
            .And.Contain("Registry, advisory and license checks require inventory evidence");
        cut.FindAll("[data-testid='dr-next']").Should().BeEmpty("the ready state is a compact summary, not a blocker panel");
        cut.Find("[data-testid='dr-readiness-checks']").HasAttribute("open").Should().BeFalse("readiness details are collapsed when ready");
        cut.FindAll(".ui-btn-primary").Should().ContainSingle("one primary run action, not a second run panel")
            .Which.TextContent.Should().Be("Run source dependency analysis");
    }

    [Fact]
    public void TechnicalSectionsStartCollapsed_AndTheUsageSectionIsPrimary()
    {
        _api.Result = Scoped();
        var cut = RunReview();

        Open(cut, "simulation");
        cut.Find("[data-testid='dr-single-disclosure-body']").HasAttribute("hidden").Should().BeTrue("custom simulation is advanced");
        Open(cut, "policy");
        foreach (var id in new[] { "dr-config", "dr-rules" })
            cut.Find($"[data-testid='{id}-body']").HasAttribute("hidden").Should().BeTrue($"{id} is collapsed by default");
        Open(cut, "scope");
        cut.Find("[data-testid='dr-scope-details-body']").HasAttribute("hidden").Should().BeTrue();
        Open(cut, "technical");
        cut.Find("[data-testid='dr-deps-body']").HasAttribute("hidden").Should().BeTrue();
        Open(cut, "usage");
        cut.Find("[data-testid='dr-usage']").Closest("[hidden]").Should().BeNull("dependency usage is a primary section");
    }

    [Fact]
    public void SourceScopeSaysUsageOutsideItIsUnknown_AndNothingIsCalledUnused()
    {
        _api.Result = Scoped();
        var cut = RunReview();

        Open(cut, "scope");
        cut.Find("[data-testid='dr-outside-scope']").TextContent.Should().Be("Unknown");
        cut.Find("[data-testid='dr-scope-immutable']").TextContent.Should().Contain("Newer snapshots never change this stored result");
        Open(cut, "usage");
        cut.Find("[data-testid='dr-usage']").TextContent.Should().Contain(DependencyUsagePresentation.OutsideScope).And.Contain("Transitive package usage: not assessed")
            .And.Contain("A central version declaration alone is not usage");
        cut.Markup.Should().NotContain("Unused");
        Open(cut, "policy");
        cut.Find("[data-testid='dr-policy']").TextContent.Should().Contain("does not mean known vulnerabilities exist").And.Contain("runtime execution is not verified");
        Open(cut, "simulation");
        cut.Find("[data-testid='dr-policy-simulation']").TextContent.Should().Contain("not a registry result").And.Contain("They do not query registries");
    }

    [Fact]
    public void RunIsNotOfferedUntilASourceSnapshotIsChosen()
    {
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dr-next-action']").GetAttribute("data-action").Should().NotBe(nameof(DependencyReviewNextAction.RunSourceReview));
        cut.Find("[data-testid='dr-readiness-card']").GetAttribute("data-state").Should().Be("NotReady");
        cut.Find("[data-testid='dr-primary']").Change(SourceScopeFixture.App.SnapshotId.ToString());
        cut.Find("[data-testid='dr-next-action']").GetAttribute("data-action").Should().Be(nameof(DependencyReviewNextAction.RunSourceReview));
        cut.Find("[data-testid='dr-next-action']").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid='dr-primary-summary']").TextContent.Should().Contain("M2LB").And.Contain("c850a1b2…");
        cut.FindAll("[data-testid='dr-summary']").Should().BeEmpty();
    }

    [Fact]
    public void RepositoriesAreEvaluatedSeparatelyWithCoverage()
    {
        var cut = RunReview();

        (_api.LastSourceRequest!.PrimarySnapshotId, _api.LastSourceRequest.RelatedSnapshotIds.Single()).Should().Be((SourceScopeFixture.App.SnapshotId, SourceScopeFixture.Common.SnapshotId));
        Open(cut, "policy");
        var tabs = cut.FindAll("[data-testid='dr-repo-tab']");
        tabs.Select(t => t.GetAttribute("data-repository")).Should().Equal("M2LB", "M2LB.Common");
        tabs[1].TextContent.Should().Contain("Missing");
        tabs[1].Click();
        cut.Find("[data-testid='dr-repo-coverage']").TextContent.Should().Be("Missing");
        cut.Find("[data-testid='dr-config'] button").Click();
        cut.Find("[data-testid='dr-no-config']").TextContent.Should().Contain("No Renovate configuration");
        Open(cut, "simulation");
        cut.FindAll("[data-testid='dr-matrix']").Should().BeEmpty();
        cut.Find("[data-testid='dr-sim-none']").TextContent.Should().Contain("No scenarios");
    }

    /// <summary>G-RV2 (2026-12-15, ReviewPage): no findings while the offline review could not evaluate something is «Ready with limits», never
    /// green; the summary is built from the same (empty) findings list and the coverage.</summary>
    [Fact]
    public void G_RV2_no_findings_while_something_was_not_checked_is_ready_with_limits()
    {
        var review = Fixture();
        _api.Result = review with { Repositories = [.. review.Repositories.Select(r => r with { Findings = [.. r.Findings.Where(f => f.Severity == DependencyFindingSeverity.Info)] })] };
        var cut = RunReview();

        cut.FindAll("[data-testid='dr-finding']").Should().BeEmpty();
        cut.Find("[data-testid='dr-no-findings']").TextContent.Should().Be("No policy findings need review.");
        cut.Find("[data-testid='dr-coverage']").GetAttribute("data-partial").Should().Be("true", "presets not expanded were not checked");
        cut.Find("[data-testid='dr-summary']").GetAttribute("data-state").Should().Be("ReadyWithLimits", "no findings with partial coverage is never green");
    }

    [Fact]
    public void SuppliedConfigIsSentForTheChosenRepository()
    {
        RunReview(withConfig: true);

        _api.LastSourceRequest!.ConfigOverrides.Single().Should().Match<SourceConfigOverride>(o => o.Repository == "M2LB" && o.FileName == "renovate.json");
    }

    [Fact]
    public void FindingsSeparateNeedsReviewFromCoverageLimitations()
    {
        var cut = RunReview();

        // 2026-12-15 (ReviewPage): findings are kit cards by severity; what the review could not evaluate is «Not checked» under the summary.
        FindingRules(cut).Should().Equal("rule-scope-inconsistent", "renovate-missing");
        var card = cut.FindAll("[data-testid='dr-finding']")[0];
        card.QuerySelector("[data-testid='dr-finding-severity']")!.TextContent.Should().Be("Medium", "«Needs review» is a medium finding");
        card.QuerySelector("[data-testid='dr-finding-fix']")!.TextContent.Should().NotBeNullOrWhiteSpace();
        card.QuerySelector("[data-testid='dr-finding-evidence']")!.TextContent.Should().Contain("CdcReplay").And.Contain("Aspire");
        cut.Find("[data-testid='dr-not-checked']").TextContent.Should().Contain("Presets not expanded");
        cut.Find("[data-testid='dr-findings']").TextContent.Should().NotContain("Presets not expanded", "a limitation is never a finding");
        cut.Find("[data-testid='dr-summary']").GetAttribute("data-state").Should().Be("ReadyWithLimits", "findings to review and a partial check are never green");
        Open(cut, "technical");
        cut.Find("[data-testid='dr-drift']").TextContent.Should().Contain("added CdcReplay");
    }

    [Fact]
    public void SimulationUsesScenarioVersionWording_GroupedByPackage()
    {
        var cut = RunReview();

        Open(cut, "simulation");
        cut.FindAll("[data-testid='dr-sim-group']").Select(g => g.GetAttribute("data-package")).Should().Equal("Aspire.Hosting", "Compose", "Polly", "Serilog");
        cut.Find("[data-testid='dr-sim-group'][data-package='Aspire.Hosting']").QuerySelectorAll("[data-testid='dr-sim']").Should().HaveCount(2);
        cut.Find("[data-testid='dr-matrix']").QuerySelectorAll("th").Select(h => h.TextContent).Should().Contain(DependencySourceResultPresentation.ScenarioVersion);
        cut.Find("[data-testid='dr-sim-summary']").TextContent.Should().Contain("Scenarios generated5").And.Contain("Not assessable1");
        cut.Find("[data-testid='dr-policy-simulation']").TextContent.Should().NotContainAny("Latest", "latest version", "Available version", "Published");
    }

    [Fact]
    public void OutcomesStayDistinct()
    {
        var cut = RunReview();

        Open(cut, "simulation");
        var results = cut.FindAll("[data-testid='dr-sim']").Select(r => r.TextContent).ToList();
        results.Should().Contain(r => r.Contains("Deferred by schedule"));
        results.Should().Contain(r => r.Contains("Ignored by Renovate") && !r.Contains("Up to date"));
        results.Should().Contain(r => r.Contains("Blocked"));
        results.Should().Contain(r => r.Contains("14.0.0") && r.Contains("Allowed · Automerge"));
    }

    [Fact]
    public void ResultFilterNarrowsTheScenarios()
    {
        var cut = RunReview();

        Open(cut, "simulation");
        cut.FindAll("[data-testid='dr-filter']").Single(b => b.GetAttribute("data-result") == "Blocked").Click();

        cut.FindAll("[data-testid='dr-sim']").Should().ContainSingle().Which.GetAttribute("data-result").Should().Be("Blocked");
        cut.Find("[data-testid='dr-filter-all']").Click();
        cut.FindAll("[data-testid='dr-sim']").Should().HaveCount(5);
        cut.Find("[data-testid='dr-filter-type']").Change(nameof(DependencyUpdateType.Major));
        cut.FindAll("[data-testid='dr-sim']").Should().HaveCount(2);
    }

    [Fact]
    public void WhyTheseResultsExplainsMatchedRulesAndLimitations_OncePerPackage()
    {
        var cut = RunReview();

        Open(cut, "simulation");
        var aspire = cut.Find("[data-testid='dr-sim-group'][data-package='Aspire.Hosting']");
        aspire.QuerySelectorAll("button").Where(b => b.TextContent.Contains("Why these results")).Should().ContainSingle("one explanation per package, not per scenario");
        aspire.QuerySelectorAll("button").Single(b => b.TextContent.Contains("Why these results")).Click();

        var explanation = cut.Find("[data-testid='dr-explanation']");
        explanation.TextContent.Should().Contain("Rule #2").And.Contain("matchFileNames [Aspire/**]").And.Contain("automerge from repository config");
        cut.Find("[data-testid='dr-limitations']").TextContent.Should().Contain("config:recommended");
    }

    [Fact]
    public void SinglePackageSimulationRunsAgainstTheStoredRun()
    {
        var cut = RunReview();

        Open(cut, "simulation");
        cut.Find("[data-testid='dr-single-package']").Change("0");
        cut.Find("[data-testid='dr-single-current']").GetAttribute("value").Should().Be("13.4.6");
        cut.Find("[data-testid='dr-single-candidate']").GetAttribute("value").Should().Be("14.0.0");
        cut.Find("[data-testid='dr-single-run']").Click();

        _api.LastSimulation!.RunId.Should().Be(_api.Result!.RunId);
        _api.LastSimulation.File.Should().Be("Aspire/Aspire.csproj");
        cut.Find("[data-testid='dr-single-outcome']").TextContent.Should().Be("Blocked");
        cut.Find("[data-testid='dr-single-result']").TextContent.Should().Contain(DependencySourceResultPresentation.ScenarioVersion).And.Contain("synthetic test value");
    }

    [Fact]
    public void SinglePackageSimulationErrorIsShown()
    {
        _api.SimulationError = "Package, current version and synthetic candidate are required.";
        var cut = RunReview();

        Open(cut, "simulation");
        cut.Find("[data-testid='dr-single-run']").Click();

        cut.Find("[data-testid='dr-single-error']").TextContent.Should().Contain("required");
    }

    [Fact]
    public void SecurityAndRuntimeAreNotClaimed()
    {
        var cut = RunReview();

        Open(cut, "policy");
        cut.Find("[data-testid='dr-security']").TextContent.Should().Contain("Not configured").And.Contain("no vulnerability claim");
        cut.Find("[data-testid='dr-runtime']").TextContent.Should().Contain("Not assessed");
        cut.Find("[data-testid='dr-policy-summary']").TextContent.Should().Contain("1 not expanded").And.Contain("Partial");
        Open(cut, "scope");
        cut.Find("[data-testid='dr-category'][data-category='Runtime automation']").TextContent.Should().Contain("Not assessed");
    }

    [Fact]
    public void HistoryOpensAStoredRunUnderItsEvidenceMode()
    {
        _api.History.Add(new DependencyReviewRunSummary(_api.Result!.RunId, _api.Result.CompletedAt, "stored", 2, 3));
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dr-history-run']").Change(_api.Result.RunId.ToString());

        cut.Find("[data-testid='dr-coverage-value']").TextContent.Should().Be("2 / 2", "2 repositories reviewed");
        cut.Find("[data-testid='dr-modes'] [data-key][aria-checked='true']").GetAttribute("data-key").Should().Be(nameof(DependencyReviewMode.Source));
        cut.Find("[data-testid='dr-status']").TextContent.Should().Contain("stored source review").And.Contain("evidence: Source snapshot");
    }

    [Fact]
    public void ExportDownloadsHtml()
    {
        var cut = RunReview();

        cut.Find("[data-testid='dr-export']").Click();

        JSInterop.Invocations.Should().Contain(i => i.Identifier == "downloadHtmlFile");
        var html = new ReportExportService().ExportDependencyReview(_api.Result!);
        html.Should().Contain(DependencyLabels.SyntheticCandidate).And.Contain("M2LB.Common").And.Contain("CdcReplay").And.Contain("nothing here is a vulnerability status");
    }

    [Fact]
    public void PresentationToneAndLabels()
    {
        DependencyReviewPresentation.Tone(PolicyResult.DeferredBySchedule).Should().NotBe(DependencyReviewPresentation.Tone(PolicyResult.Blocked));
        DependencyLabels.Result(PolicyResult.Ignored).Should().Be("Ignored by Renovate");
        DependencyReviewPresentation.Outcome(Sim("x", "Major", "2.0.0", DependencyUpdateType.Major, PolicyResult.Allowed, "", automerge: null)).Should().Be("Allowed · Automerge not set");
    }

    [Fact]
    public void RuleCheck_SummaryFirst_LinksRenCases_ChecksAPickedPackage()
    {
        var plan = Guid.NewGuid();
        _api.RuleCheck = repo => RenovateRuleCheck.Build(repo, null) with
        {
            TestplansRead = true,
            Cases = [new RuleCheckCase(plan, "M2LB.Common Renovate", "REN-06", "Major-PR venter på godkjenning", RuleCheckTopic.MajorUpdates, "No major update is merged automatically — a person decides.", RuleCheckTone.Ok, null, null)],
        };
        var cut = RunReview();

        Open(cut, "simulation");
        cut.Find("[data-testid='dr-extra-simulation']").TextContent.Should().StartWith("Rule check");
        cut.Find("[data-testid='rc-hero']").TextContent.Should().Contain("What would Renovate do?").And.Contain("nothing is built");
        cut.Find("[data-testid='rc-tally']").TextContent.Should().Contain("updates checked");
        cut.FindAll("[data-testid='rc-finding']").Should().NotBeEmpty();
        cut.Find("[data-testid='dr-sim-all-body']").HasAttribute("hidden").Should().BeTrue("the full scenario list is behind «All scenarios»");
        cut.WaitForAssertion(() => cut.Find("[data-testid='rc-case']").GetAttribute("data-case").Should().Be("REN-06"));
        cut.Find("[data-testid='rc-case-open']").GetAttribute("href").Should().Be($"manual-testing/plan?draft={plan}&case=REN-06");
        cut.Find("[data-testid='rc-coverage-row']").GetAttribute("data-manager").Should().Be("nuget");
        var meter = cut.Find("[data-testid='rc-coverage-row'] .rc-meter");
        (meter.GetAttribute("role"), meter.GetAttribute("data-tone")).Should().Be(("progressbar", "None"), "a checkable share is the neutral kit ProgressBar, not a pass green");
        meter.GetAttribute("aria-valuetext").Should().EndWith("checkable");

        cut.Find("[data-testid='rc-package-select']").Change("0");
        cut.Find("[data-testid='rc-package-run']").Click();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid='rc-package-scenario']").Should().ContainSingle().Which.TextContent.Should().Contain("Waits for approval"));
        _api.LastRuleCheckPackage.Should().Be("Aspire.Hosting");
    }

    [Fact]
    public void RuleCheck_WithoutAProject_SaysWhereTheCasesComeFrom()
    {
        var cut = RunReview();

        Open(cut, "simulation");
        cut.Find("[data-testid='rc-cases-no-project']").TextContent.Should().Contain("Choose a project");
    }

    [Fact]
    public void RuleCheck_AttachAsEvidence_ShowsAttachedAndStale()
    {
        var plan = Guid.NewGuid();
        _api.RuleCheck = repo => RenovateRuleCheck.Build(repo, null) with
        {
            TestplansRead = true,
            Cases =
            [
                new RuleCheckCase(plan, "Renovate", "REN-01", "Renovate kjører ukentlig", RuleCheckTopic.Schedule, "At any time.", RuleCheckTone.Info, null, null),
                new RuleCheckCase(plan, "Renovate", "REN-06", "Major venter", RuleCheckTopic.MajorUpdates, "A person decides.", RuleCheckTone.Ok, null, null)
                    { EvidenceAt = DateTimeOffset.UtcNow.AddDays(-3), EvidenceCurrent = false },
            ],
        };
        var cut = RunReview();
        Open(cut, "simulation");

        cut.WaitForAssertion(() => cut.Find("[data-case='REN-06'] [data-testid='rc-evidence-state']").GetAttribute("data-current").Should().Be("false"));
        cut.Find("[data-case='REN-06'] [data-testid='rc-attach']").TextContent.Should().Be("Attach again");
        cut.Find("[data-case='REN-01'] [data-testid='rc-attach']").Click();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid='rc-evidence-state']").Should().HaveCount(2).And.OnlyContain(e => e.GetAttribute("data-current") == "true"));
        cut.FindAll("[data-testid='rc-attach']").Should().BeEmpty("an answer attached from these rules needs nothing more");
        _api.LastAttach!.CaseId.Should().Be("REN-01");
        _api.LastAttach.PlanId.Should().Be(plan);
    }
    [Fact]
    public void RuleCheck_RenovateLog_ShowsFactsPerCaseAndAttachesThem()
    {
        var plan = Guid.NewGuid();
        _api.RuleCheck = repo => RenovateRuleCheck.Build(repo, null) with
        {
            TestplansRead = true,
            Cases = [new RuleCheckCase(plan, "Renovate", "REN-01", "Renovate kjører ukentlig", RuleCheckTopic.Schedule, "At any time.", RuleCheckTone.Info, null, null)],
        };
        var cut = RunReview();
        Open(cut, "simulation");
        cut.WaitForAssertion(() => cut.Find("[data-testid='rc-log']"));
        var input = cut.FindComponents<InputFile>().First(i => i.Markup.Contains("rc-log-file"));

        input.UploadFiles(InputFileContent.CreateFromText("Starting: Build\nFinishing: Build\n", "build.log"));
        cut.WaitForAssertion(() => cut.Find("[data-testid='rc-log-error']").TextContent.Should().Contain("not a Renovate log"));

        const string log = " INFO: Repository started (repository=bufdir/M2LB.Common)\n INFO: Repository finished (repository=bufdir/M2LB.Common)\n";
        input.UploadFiles(InputFileContent.CreateFromText(log, "renovate-output.log"));
        cut.WaitForAssertion(() => cut.Find("[data-testid='rc-log-summary']").TextContent.Should().Contain("renovate-output.log").And.Contain("run finished"));
        cut.Find("[data-case='REN-01'] [data-testid='rc-log-fact']").TextContent.Should().Contain("without errors");
        cut.Find("[data-case='REN-01'] [data-testid='rc-attach-log']").Click();

        cut.WaitForAssertion(() => cut.Find("[data-case='REN-01'] [data-testid='rc-log-evidence-state']").TextContent.Should().Contain("Log facts attached"));
        _api.LastLogAttach!.Should().Match<RenovateLogAttachRequest>(r => r.CaseId == "REN-01" && r.PlanId == plan && r.FileName == "renovate-output.log" && r.Log == log);
    }
}
