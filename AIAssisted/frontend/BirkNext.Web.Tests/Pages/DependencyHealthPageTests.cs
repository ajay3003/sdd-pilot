using BirkNext.Dependencies;
using BirkNext.Web.Pages;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Dependency Review evidence-source cards and the source-free dependency health review: stored inventory selection without any archive,
/// SBOM upload with validation, deployed evidence capture, summary/table/filters/detail, refresh as a new run, history opened as recorded,
/// export, and the wording rules (latest published stable, no matched advisories observed, security evidence unavailable, not configured).
/// </summary>
public sealed class DependencyHealthPageTests : BunitContext
{
    private sealed class FakeApi : IDependencyReviewApiService
    {
        public List<InventorySummary> Inventories { get; } = [];
        public List<DependencyHealthRunSummary> HealthRuns { get; } = [];
        public Dictionary<Guid, DependencyHealthRun> Stored { get; } = [];
        public DependencyHealthRequest? LastRequest { get; private set; }
        public Guid? LastRefresh { get; private set; }
        public (string FileName, SbomRole Role, string? Environment)? LastImport { get; private set; }
        public InventoryImportResult? ImportResult { get; set; }
        public InventoryImportResult? CaptureResult { get; set; }
        public DeployedCaptureRequest? LastCapture { get; private set; }
        public Func<DependencyHealthRequest, DependencyHealthRun>? Build { get; set; }
        public int SourceUploads { get; private set; }
        public SourceDependencyReviewRequest? LastSourceRequest { get; private set; }
        public ReviewSourceOptions Options { get; set; } = new() { Snapshots = [SourceScopeFixture.App, SourceScopeFixture.Common] };
        public List<RelatedSourceCandidate> Candidates { get; set; } = [SourceScopeFixture.CommonCandidate];

        public Task<ReviewSourceOptions> SourceScopeAsync(string environmentId, ReviewSourceScopeRequest? scope, CancellationToken ct = default) =>
            Task.FromResult(SourceScopeFixture.Resolve(Options, scope, Candidates));
        /// <summary>Counts source dependency analysis runs (the only source-review command; nothing is uploaded).</summary>
        public Task<(DependencyReviewResult? Result, string? Error)> RunSourceAsync(SourceDependencyReviewRequest request, CancellationToken ct = default)
        { SourceUploads++; LastSourceRequest = request; return Task.FromResult<(DependencyReviewResult?, string?)>((null, "not used")); }
        public Task<IReadOnlyList<DependencyReviewRunSummary>> HistoryAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DependencyReviewRunSummary>>([]);
        public Task<DependencyReviewResult?> GetAsync(Guid runId, CancellationToken ct = default) => Task.FromResult<DependencyReviewResult?>(null);
        public Task<(PolicySimulation? Simulation, string? Error)> SimulateAsync(PolicySimulationRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        /// <summary>When set, reading the stored inventories fails like an unreachable/erroring backend.</summary>
        public bool InventoriesFail { get; set; }
        public Task<IReadOnlyList<InventorySummary>> InventoriesAsync(CancellationToken ct = default) =>
            InventoriesFail ? throw new HttpRequestException("500") : Task.FromResult<IReadOnlyList<InventorySummary>>(Inventories.ToList());

        public Task<InventoryImportResult> ImportInventoryAsync(string fileName, Stream content, SbomRole role, string? environment, string? name, CancellationToken ct = default)
        {
            LastImport = (fileName, role, environment);
            if (ImportResult?.Inventory is { } inventory) Inventories.Insert(0, inventory);
            return Task.FromResult(ImportResult!);
        }

        public Task<InventoryImportResult> CaptureDeployedAsync(DeployedCaptureRequest request, CancellationToken ct = default)
        {
            LastCapture = request;
            if (CaptureResult?.Inventory is { } inventory) Inventories.Insert(0, inventory);
            return Task.FromResult(CaptureResult!);
        }

        public Task<(DependencyHealthRun? Run, string? Error)> RunHealthAsync(DependencyHealthRequest request, CancellationToken ct = default)
        {
            LastRequest = request;
            var run = (Build ?? (r => Run(r)))(request);
            Stored[run.RunId] = run;
            HealthRuns.Insert(0, new DependencyHealthRunSummary(run.RunId, run.CompletedAt, run.Label, run.Inventory.Name, run.Summary.Dependencies, 1, run.RefreshOf));
            return Task.FromResult<(DependencyHealthRun?, string?)>((run, null));
        }

        public Task<IReadOnlyList<DependencyHealthRunSummary>> HealthHistoryAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DependencyHealthRunSummary>>(HealthRuns.ToList());
        public Task<DependencyHealthRun?> GetHealthAsync(Guid runId, CancellationToken ct = default) => Task.FromResult(Stored.GetValueOrDefault(runId));

        public Task<(DependencyHealthRun? Run, string? Error)> RefreshHealthAsync(Guid runId, CancellationToken ct = default)
        {
            LastRefresh = runId;
            var run = Run(Stored[runId].Request, latest: "1.3.0") with { RefreshOf = runId };
            Stored[run.RunId] = run;
            HealthRuns.Insert(0, new DependencyHealthRunSummary(run.RunId, run.CompletedAt, run.Label, run.Inventory.Name, 2, 1, runId));
            return Task.FromResult<(DependencyHealthRun?, string?)>((run, null));
        }
    }

    private static readonly InventorySummary Build = new()
    {
        Id = Guid.NewGuid(), Name = "Build 2026.09.28", SourceType = InventorySourceType.Sbom, SourceName = "m2lb.cdx.json", Stage = InventoryStage.Packaged,
        CapturedAt = DateTimeOffset.Parse("2026-09-28T15:10:00Z"), RecordedAt = DateTimeOffset.Parse("2026-09-28T15:12:00Z"), Dependencies = 2, Freshness = InventoryFreshness.Current, FreshnessDetail = "Captured 1 day(s) ago.",
    };

    private static readonly InventorySummary OldSource = Build with
    {
        Id = Guid.NewGuid(), Name = "M2LB · source review 2026-06-01", SourceType = InventorySourceType.SourceReview, Stage = InventoryStage.Declared, Repository = "M2LB", SourceRunId = Guid.NewGuid(),
        CapturedAt = DateTimeOffset.Parse("2026-06-01T00:00:00Z"), Freshness = InventoryFreshness.Stale, FreshnessDetail = "Captured 120 day(s) ago (stale after 30 days, DependencyReview:InventoryStaleAfterDays).",
    };

    private static DependencyHealthItem Item(string name, string version, VersionStatus status, AdvisoryState security, string? latest, LicenseState license = LicenseState.Detected) => new()
    {
        Key = $"nuget:{name.ToLowerInvariant()}@{version}", Locations = [$"component {name}"],
        Dependency = new InventoryDependency { PackageName = name, Version = version, PackageManager = "nuget", Stage = InventoryStage.Packaged, Relationship = DependencyRelationship.Direct, Location = $"component {name}",
            Purl = $"pkg:nuget/{name}@{version}", Hashes = [new DependencyHash("SHA-256", new string('a', 64))], Licenses = license == LicenseState.Detected ? ["MIT"] : [], LicenseFieldPresent = true },
        Registry = new RegistryObservation { Registry = "nuget.org", State = RegistryState.Observed, LatestStable = latest, ObservedPublished = DateTimeOffset.Parse("2025-01-10T00:00:00Z"), RetrievedAt = DateTimeOffset.Parse("2026-09-29T09:45:00Z"), Detail = "Observed version is listed." },
        VersionStatus = status, VersionDetail = $"{DependencyHealthLabels.LatestStable} is {latest}. Being behind is not a defect by itself.", ObservedAgeDays = 627,
        Security = security switch
        {
            AdvisoryState.Affected => new SecurityEvidence { State = security, Source = "OSV (osv.dev)", RetrievedAt = DateTimeOffset.Parse("2026-09-29T09:46:00Z"), FixedIn = "2.0.0",
                Detail = "1.0.0 is inside the affected range of GHSA-major-fix-0001. Exploitability is not assessed. Fixed in 2.0.0 per the advisory source — not a tested or recommended upgrade.",
                Advisories = [new AdvisoryObservation { Id = "GHSA-major-fix-0001", Aliases = ["CVE-2026-1000"], AffectedRanges = ["introduced 0, fixed 2.0.0"], FixedVersions = ["2.0.0"], AffectsObservedVersion = true, SourceSeverity = "HIGH", Source = "OSV (osv.dev)", Url = "https://osv.dev/vulnerability/GHSA-major-fix-0001" }] },
            AdvisoryState.AdvisorySourceUnavailable => new SecurityEvidence { State = security, Source = "OSV (osv.dev)", Detail = "Security evidence unavailable: OSV is unavailable (HTTP 503). This is not \"0 vulnerabilities\"." },
            _ => new SecurityEvidence { State = security, Source = "OSV (osv.dev)", Detail = "No matched advisories observed in OSV (osv.dev) for the package. This is not a statement that the dependency is safe." },
        },
        License = new LicenseEvidence { State = license, Licenses = license == LicenseState.Detected ? ["MIT"] : [], Sources = ["SBOM"], Policy = LicensePolicyState.NotConfigured, Detail = "License policy: not configured — no approval or compliance claim." },
        Remediation = security == AdvisoryState.Affected ? new RemediationPolicyCheck { State = RemediationPolicyState.BlockedByPolicy, FixedVersion = "2.0.0", Explanation = "Security remediation requires a version currently blocked by Renovate policy. The configuration is not changed.", PolicySource = "Renovate policy snapshot of M2LB" } : null,
        Stages =
        [
            new(InventoryStage.Declared, "Not assessed", null, null), new(InventoryStage.Resolved, "Not assessed", null, null), new(InventoryStage.Packaged, "Observed", version, "Build 2026.09.28"),
            new(InventoryStage.Deployed, "Not assessed", null, null), new(InventoryStage.RuntimeObserved, "Not assessed", null, "No evidence source proves runtime loading."),
        ],
    };

    private static DependencyHealthRun Run(DependencyHealthRequest request, string latest = "1.2.0") => new()
    {
        RunId = Guid.NewGuid(), CompletedAt = DateTimeOffset.Parse("2026-09-29T09:47:00Z"), Label = "Build 2026.09.28", Request = request,
        Inventory = new DependencyInventorySnapshot { Id = request.InventoryId, Name = "Build 2026.09.28", SourceType = InventorySourceType.Sbom, Stage = InventoryStage.Packaged, CapturedAt = DateTimeOffset.Parse("2026-09-28T15:10:00Z"), Provenance = "CycloneDX JSON 1.5 m2lb.cdx.json" },
        Freshness = InventoryFreshness.Current, FreshnessDetail = "Captured 1 day(s) ago.",
        Items = [Item("Foo", "1.0.0", VersionStatus.MajorBehind, AdvisoryState.Affected, "2.0.0"), Item("Bar", "2.1.0", VersionStatus.MinorBehind, AdvisoryState.NoMatchedAdvisoryObserved, latest),
                 Item("Baz", "3.0.0", VersionStatus.Current, AdvisoryState.AdvisorySourceUnavailable, "3.0.0", LicenseState.NotDeclared)],
        Summary = new DependencyHealthSummary { Dependencies = 3, RegistryObserved = 3, Current = 1, MinorBehind = 1, MajorBehind = 1, AffectedDependencies = 1, AdvisorySourceUnavailable = 1, NoMatchedAdvisory = 1, LicenseDetected = 2, LicenseUnknown = 1 },
        Categories =
        [
            new("Inventory", ReviewCategoryState.Ready, "SBOM · Packaged · 3 dependencies"), new("Version health", ReviewCategoryState.Ready, "0 patch behind · 1 minor behind · 1 major behind"),
            new("Security advisories", ReviewCategoryState.NeedsReview, "1 affected · 1 advisory source unavailable"), new("Deprecated / unlisted", ReviewCategoryState.Ready, "0 deprecated"),
            new("License metadata", ReviewCategoryState.Partial, "2 detected · 1 unknown · policy not configured"), new("Renovate policy", ReviewCategoryState.NotAssessed, "Not assessed — no source/config selected."),
            new("Automation", ReviewCategoryState.NotConfigured, "Not configured."), new("Deployment comparison", ReviewCategoryState.NotAssessed, "Not assessed — no deployed evidence selected."),
        ],
        Sources =
        [
            new EvidenceSourceStatus { Category = CheckCategory.Registry, Name = "nuget.org", State = "Used", RetrievedAt = DateTimeOffset.Parse("2026-09-29T09:45:00Z"), Detail = "GET-only metadata lookups." },
            new EvidenceSourceStatus { Category = CheckCategory.Security, Name = "OSV (osv.dev)", State = "Partial", Detail = "1 unavailable (reported as \"Security evidence unavailable\", never as 0)." },
        ],
        Automation = new AutomationEvidence { State = AutomationState.NotConfigured, Provider = "Azure DevOps", Detail = "No repository provider is configured." },
        Observations =
        [
            new HealthObservation { Id = "advisory:GHSA-major-fix-0001", Category = CheckCategory.Security, Kind = ObservationKind.Finding, Severity = DependencyFindingSeverity.NeedsReview, SourceSeverity = "HIGH", PackageName = "Foo", Title = "Foo 1.0.0 is affected by GHSA-major-fix-0001", Detail = "Exploitability is not assessed." },
            new HealthObservation { Id = "advisory-unavailable", Category = CheckCategory.Security, Kind = ObservationKind.Limitation, Title = "Security evidence unavailable for 1 dependency", Detail = "The advisory source did not answer for them; this is not \"0 vulnerabilities\"." },
        ],
        Limitations = ["Latest published stable is what the registry lists — not a recommended version. Outdated is not vulnerable.", "No matched advisory is not a safety claim; vulnerable is not proven exploitable."],
    };

    private readonly FakeApi _api = new();

    public DependencyHealthPageTests()
    {
        _api.Inventories.AddRange([Build, OldSource]);
        Services.AddSingleton<IDependencyReviewApiService>(_api);
        SourceScopeFixture.Register(this);
        Services.AddSingleton<IReportExportService, ReportExportService>();
        var targets = new Moq.Mock<IFrontendAnalysisSettingsService>();
        targets.SetupGet(t => t.IsLoaded).Returns(true);
        targets.SetupGet(t => t.Settings).Returns(new BirkNext.Web.Models.FrontendAnalysisSettings { Profiles =
        [
            new BirkNext.Web.Models.FrontendAnalysisProfile { Id = "dev", Name = "Dev", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.Development, TargetUrl = "https://m2lbdev.example.test/" },
            new BirkNext.Web.Models.FrontendAnalysisProfile { Id = "blank", Name = "No URL", EnvironmentType = BirkNext.Web.Models.FrontendEnvironmentType.QA },
        ] });
        Services.AddSingleton(targets.Object);
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private IRenderedComponent<DependencyReview> RunStored()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());
        cut.Find("[data-testid='dr-next-action']").Click();
        cut.WaitForElement("[data-testid='dh-result']");
        return cut;
    }

    /// <summary>Opens one section of the current health result (Summary, Findings, Dependencies, Evidence, Automation, History …).</summary>
    private static void Section(IRenderedComponent<DependencyReview> cut, string section) =>
        cut.FindAll("[data-testid='dh-section']").Single(s => s.GetAttribute("data-section") == section).Click();

    [Fact]
    public void EvidenceSourceCardsSaySourceReviewIsOneOfFour()
    {
        var cut = Render<DependencyReview>();

        cut.FindAll("[data-testid='dr-modes'] > section").Select(s => s.GetAttribute("data-testid")).Should().Equal("dr-setup", "dh-inventory-card", "dh-sbom-card", "dh-deployed-card");
        cut.Find("[data-testid='dr-setup']").TextContent.Should().Contain("Source snapshot").And.Contain("nothing is uploaded here").And.NotContain("repository archives");
        cut.Find("[data-testid='dh-inventory-card']").TextContent.Should().Contain("without uploading source");
        cut.FindAll("[data-testid='dr-mode-purpose']").Select(p => p.TextContent).Should().Equal("Source & policy review", "Dependency health review", "Manifest health review", "Deployment comparison");
        cut.Find("[data-testid='dr-mode'][data-mode='Inventory']").Click();
        cut.Find("[data-testid='dr-mode-scope']").TextContent.Should().Contain("Cannot assess from this evidence alone").And.Contain("source usage mapping");
        cut.FindAll(".ui-btn-primary").Should().ContainSingle("one primary action per stage");
        cut.FindComponents<InputFile>().Select(f => f.Instance.AdditionalAttributes!["aria-label"]).Should().Equal(new object[] { "Choose a Renovate config file", "Choose an SBOM or packages.lock.json" }, "Dependency Review no longer takes source archives");
        cut.FindAll("input[type=file]").Should().NotContain(i => (i.GetAttribute("accept") ?? "").Contains(".zip"), "source ZIP upload belongs to Source Analysis");
    }

    [Fact]
    public void StoredInventoryIsReviewedWithoutUploadingSource()
    {
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dh-inventory']").Change(OldSource.Id.ToString());
        cut.Find("[data-testid='dh-inventory-freshness']").TextContent.Should().Contain("Stale").And.Contain("120 day(s)");
        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());
        cut.Find("[data-testid='dr-next-action']").Click();

        _api.SourceUploads.Should().Be(0);
        _api.LastRequest!.InventoryId.Should().Be(Build.Id);
        _api.LastRequest.PolicyRunId.Should().BeNull();
        cut.Find("[data-testid='dh-tile-policy']").TextContent.Should().Contain("Not assessed");
        cut.Find("[data-testid='dh-tile-automation']").TextContent.Should().Contain("Not configured");
        cut.Find("[data-testid='dh-tile-deployment']").TextContent.Should().Contain("Not assessed");
        cut.Find("[data-testid='dh-tile-security']").TextContent.Should().Contain("1 matched").And.Contain("advisory source unavailable for 1").And.Contain("1 dependency had no matched advisory evidence");
        cut.Find("[data-testid='dh-tile-security']").TextContent.Should().NotContain("0 affected");
        cut.Find("[data-testid='dh-tile-version']").TextContent.Should().Contain("2 (0 patch · 1 minor · 1 major)");
        cut.Find("[data-testid='dh-identity']").TextContent.Should().Contain("Evidence: Existing inventory");
        _api.LastRequest.EvidenceMode.Should().Be(DependencyEvidenceModes.Inventory, "the result stores the evidence mode that produced it");
        cut.Find("[data-testid='dh-status']").TextContent.Should().Contain("stored");
    }

    [Fact]
    public void RenovatePolicyAndComparisonsAreSentOnlyWhenChosen()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());
        cut.Find("[data-testid='dh-options-toggle']").Click();
        cut.Find("[data-testid='dh-policy']").Change(OldSource.Id.ToString());
        cut.Find("[data-testid='dh-baseline']").Change(OldSource.Id.ToString());

        cut.Find("[data-testid='dr-next-action']").Click();

        _api.LastRequest!.PolicyRunId.Should().Be(OldSource.SourceRunId);
        _api.LastRequest.PolicyRepository.Should().Be("M2LB");
        _api.LastRequest.BaselineInventoryId.Should().Be(OldSource.Id);
        _api.LastRequest.ComparisonInventoryId.Should().BeNull();
        _api.LastRequest.DeployedInventoryId.Should().BeNull();
    }

    [Fact]
    public void WordingNeverClaimsSafeRecommendedOrZero()
    {
        var cut = RunStored();

        Section(cut, "dependencies");
        var result = cut.Find("[data-testid='dh-result']");
        result.QuerySelectorAll("th").Select(h => h.TextContent).Should().Contain(DependencyHealthLabels.LatestStable);
        cut.Find("[data-testid='dh-filter'][data-filter='All']").Click();
        var security = cut.FindAll("[data-testid='dh-row-security']").Select(s => s.TextContent).ToList();
        security.Should().Contain("No matched advisories observed").And.Contain("Security evidence unavailable").And.Contain("Affected (1)");
        cut.Find("[data-testid='dh-result']").TextContent.Should().NotContain("Recommended").And.NotContain("Safe ").And.NotContain("0 vulnerabilities found");
    }

    [Fact]
    public void IssuesFilterIsDefaultAndFiltersNarrowTheTable()
    {
        var cut = RunStored();
        Section(cut, "dependencies");

        cut.Find("[data-testid='dh-filter'][data-filter='Issues']").GetAttribute("aria-pressed").Should().Be("true");
        cut.FindAll("[data-testid='dh-row']").Select(r => r.GetAttribute("data-package")).Should().Equal("Foo");
        cut.Find("[data-testid='dh-filter'][data-filter='Security']").Click();
        cut.FindAll("[data-testid='dh-row']").Select(r => r.GetAttribute("data-package")).Should().BeEquivalentTo("Foo", "Baz");
        cut.Find("[data-testid='dh-filter'][data-filter='LicenseUnknown']").Click();
        cut.FindAll("[data-testid='dh-row']").Should().ContainSingle().Which.GetAttribute("data-package").Should().Be("Baz");
        cut.Find("[data-testid='dh-filter'][data-filter='All']").Click();
        cut.Find("[data-testid='dh-search']").Input("ba");
        cut.FindAll("[data-testid='dh-row']").Select(r => r.GetAttribute("data-package")).Should().BeEquivalentTo("Bar", "Baz");
        cut.Find("[data-testid='dh-row-count']").GetAttribute("role").Should().Be("status");
    }

    [Fact]
    public void DetailPanelShowsProvenanceStagesAdvisoryAndPolicyCrossCheck()
    {
        var cut = RunStored();
        Section(cut, "dependencies");

        var toggle = cut.Find("[data-testid='dh-row'][data-package='Foo'] [data-testid='dh-row-toggle']");
        toggle.GetAttribute("aria-expanded").Should().Be("false");
        toggle.Click();

        cut.Find("[data-testid='dh-row'][data-package='Foo'] [data-testid='dh-row-toggle']").GetAttribute("aria-expanded").Should().Be("true");
        var detail = cut.Find("[data-testid='dh-detail']");
        detail.TextContent.Should().Contain("component Foo").And.Contain("pkg:nuget/Foo@1.0.0").And.Contain("no age threshold applied");
        cut.Find("[data-testid='dh-stages'] [data-stage='RuntimeObserved']").TextContent.Should().Contain("Runtime loaded").And.Contain("Not assessed");
        cut.Find("[data-testid='dh-stages'] [data-stage='Packaged']").TextContent.Should().Contain("1.0.0");
        cut.Find("[data-testid='dh-detail-fixed']").TextContent.Should().Contain("2.0.0").And.Contain("not a tested or recommended upgrade");
        cut.Find("[data-testid='dh-detail-remediation']").TextContent.Should().Contain("blocked by Renovate policy").And.Contain("not changed");
        cut.Find("[data-testid='dh-detail-license']").TextContent.Should().Contain("Policy not configured");
        cut.Find("[data-testid='dh-advisories']").TextContent.Should().Contain("CVE-2026-1000").And.Contain("HIGH");
        cut.Find("[data-testid='dh-detail-close']").Click();
        cut.FindAll("[data-testid='dh-detail']").Should().BeEmpty();
    }

    [Fact]
    public void SbomUploadValidatesThenReviewsTheNewInventory()
    {
        var sbom = Build with { Id = Guid.NewGuid(), Name = "QA deployed SBOM", Stage = InventoryStage.Deployed, Environment = "qa" };
        _api.ImportResult = new InventoryImportResult(new SbomValidation { Format = SbomFormat.CycloneDxJson, SpecVersion = "1.5", Valid = true, Components = 2, Direct = 1, Transitive = 1, Ecosystems = new() { ["nuget"] = 2 }, HasDependencyGraph = true, WithHashes = 2 }, sbom, null);
        var cut = Render<DependencyReview>();

        cut.FindComponents<InputFile>()[1].UploadFiles(InputFileContent.CreateFromText("{}", "qa.cdx.json"));
        cut.Find("[data-testid='dh-sbom-role']").Change(SbomRole.DeployedArtifact.ToString());
        cut.Find("[data-testid='dh-sbom-env']").Change("qa");
        Next(cut).Should().Be("Validate SBOM");
        cut.Find("[data-testid='dr-next-action']").Click();

        _api.LastImport.Should().Be(("qa.cdx.json", SbomRole.DeployedArtifact, "qa"));
        _api.LastRequest.Should().BeNull("validating creates the inventory; the health review is the next, explicit step");
        cut.Find("[data-testid='dh-sbom-validation']").GetAttribute("data-valid").Should().Be("true");
        cut.Find("[data-testid='dh-sbom-derived']").TextContent.Should().Contain("Inventory created from SBOM").And.Contain("2 dependencies detected");
        cut.Find("[data-testid='dh-sbom-coverage']").TextContent.Should().Contain("2 components").And.Contain("1 transitive").And.Contain("Completeness is not claimed");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Ready to run");
        cut.Find("[data-testid='dr-ready-summary']").TextContent.Should().Contain("Derived from SBOM").And.Contain("CycloneDX JSON").And.Contain("Passed");

        Next(cut).Should().Be("Run SBOM dependency health review");
        cut.Find("[data-testid='dr-next-action']").Click();
        cut.WaitForElement("[data-testid='dh-result']");
        _api.LastRequest!.InventoryId.Should().Be(sbom.Id);
        _api.LastRequest.EvidenceMode.Should().Be(DependencyEvidenceModes.Sbom);
        cut.Find("[data-testid='dh-identity']").TextContent.Should().Contain("Evidence: SBOM").And.Contain("SBOM · manifest dependencies");
        cut.FindAll("[data-testid='dh-section']").Select(s => s.GetAttribute("data-section")).Should().Equal("summary", "findings", "dependencies", "evidence", "history");
    }

    [Fact]
    public void InvalidSbomShowsValidationErrorsAndRunsNothing()
    {
        _api.ImportResult = new InventoryImportResult(new SbomValidation { Format = SbomFormat.CycloneDxJson, Valid = false, Errors = ["/components/0: Required properties [\"type\"] are not present"] }, null,
            "The document is not a valid CycloneDX JSON; no inventory was created.");
        var cut = Render<DependencyReview>();

        cut.FindComponents<InputFile>()[1].UploadFiles(InputFileContent.CreateFromText("{}", "bad.json"));
        cut.Find("[data-testid='dr-next-action']").Click();

        cut.Find("[data-testid='dh-error']").GetAttribute("role").Should().Be("alert");
        cut.Find("[data-testid='dh-error']").TextContent.Should().Contain("no inventory was created");
        cut.Find("[data-testid='dh-sbom-validation']").TextContent.Should().Contain("SBOM validation failed").And.Contain("1 validation error").And.Contain("no inventory created");
        cut.Find("[data-testid='dh-sbom-messages-disclosure-toggle']").Click();
        cut.Find("[data-testid='dh-sbom-messages']").TextContent.Should().Contain("Required properties");
        _api.LastRequest.Should().BeNull();
        cut.FindAll("[data-testid='dh-result']").Should().BeEmpty();
    }

    [Fact]
    public void DeployedCaptureIsSelectedForTheNextReview()
    {
        var deployed = Build with { Id = Guid.NewGuid(), Name = "qa.example.test (qa) · deployed assemblies", SourceType = InventorySourceType.Deployment, Stage = InventoryStage.Deployed, Dependencies = 40 };
        _api.CaptureResult = new InventoryImportResult(null, deployed, null);
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Deployed']").Click();

        Next(cut).Should().Be("Choose inventory", "the known inventory comes first");
        cut.Find("[data-testid='dh-deployed-known']").Change(Build.Id.ToString());
        cut.Find("[data-testid='dh-deployed-url']").Input("https://qa.example.test");
        Next(cut).Should().Be("Capture deployment evidence");
        cut.Find("[data-testid='dr-next-action']").Click();
        cut.Find("[data-testid='dh-status']").TextContent.Should().Contain("40 deployed artifacts").And.Contain("Versions are not proven");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Ready to run");
        Next(cut).Should().Be("Run deployment comparison");
        cut.Find("[data-testid='dr-next-action']").Click();

        _api.LastCapture!.TargetUrl.Should().Be("https://qa.example.test");
        _api.LastRequest!.DeployedInventoryId.Should().Be(deployed.Id);
        _api.LastRequest.EvidenceMode.Should().Be(DependencyEvidenceModes.Deployed);
        cut.FindAll("[data-testid='dh-section']").Select(s => s.GetAttribute("data-section")).Should().Equal("summary", "differences", "dependencies", "evidence", "target", "history");
    }

    [Fact]
    public void RefreshCreatesANewRunAndHistoryOpensTheOldOneAsRecorded()
    {
        var cut = RunStored();
        var first = _api.HealthRuns.Single().RunId;

        cut.Find("[data-testid='dh-refresh']").Click();

        _api.LastRefresh.Should().Be(first);
        cut.Find("[data-testid='dh-status']").TextContent.Should().Contain("new run").And.Contain("earlier run is unchanged");
        cut.Find("[data-testid='dh-run-meta']").TextContent.Should().Contain("refresh of an earlier run");
        Section(cut, "history");
        cut.Find("[data-testid='dh-history']").Change(first.ToString());
        cut.Find("[data-testid='dh-result']").GetAttribute("data-run").Should().Be(first.ToString());
        cut.Find("[data-testid='dh-status']").TextContent.Should().Contain("exactly as recorded").And.Contain("evidence: Existing inventory");
        Section(cut, "dependencies");
        cut.Find("[data-testid='dh-filter'][data-filter='All']").Click();
        cut.Find("[data-testid='dh-row'][data-package='Bar']").TextContent.Should().Contain("1.2.0");
    }

    [Fact]
    public void AutomationRuntimeIsSeparateFromStaticConfiguration()
    {
        _api.Build = r => Run(r) with
        {
            Automation = new AutomationEvidence
            {
                State = AutomationState.Observed, Provider = "Azure DevOps", Detail = "1 open Renovate PR(s). A successful run does not mean dependencies are current.", DependencyDashboard = "Not read",
                StaticConfiguration = "Renovate configuration (static, from source review 2026-09-28 10:00 UTC): Ready — Configured in renovate.json.",
                LastSuccessfulRun = new AutomationRun("20260921.1", null, DateTimeOffset.Parse("2026-09-21T02:09:00Z"), "succeeded", null),
                OpenPullRequests = [new DependencyPullRequest { Id = "17", Title = "Update dependency Serilog to v3.1.2", PackageName = "Serilog", FromVersion = "3.1.1", ToVersion = "3.1.2", UpdateType = DependencyUpdateType.Patch, AgeDays = 12, Status = "active" }],
            },
        };
        var cut = RunStored();
        Section(cut, "automation");

        cut.Find("[data-testid='dh-automation-state']").TextContent.Should().Be("Observed");
        cut.Find("[data-testid='dh-automation-static']").TextContent.Should().Contain("static");
        var pr = cut.Find("[data-testid='dh-pr']").TextContent;
        pr.Should().Contain("3.1.1 → 3.1.2").And.Contain("Patch").And.Contain("12 days").And.Contain("Observed · active").And.Contain("Not provided");
        pr.Should().NotContain("stale", "no stale threshold is configured");
        cut.Find("[data-testid='dh-automation']").TextContent.Should().Contain("not an upgrade that is ready or safe");
    }

    [Fact]
    public void ExportCarriesEverySectionFromTheSnapshot()
    {
        var cut = RunStored();

        cut.Find("[data-testid='dh-export']").Click();

        JSInterop.Invocations.Should().Contain(i => i.Identifier == "downloadHtmlFile");
        var html = new ReportExportService().ExportDependencyHealth(_api.Stored.Values.Single());
        foreach (var section in new[] { "Review sources", "Inventory summary", "Dependency health", "Registry metadata", "Security advisories", "License metadata", "Supply-chain metadata", "Renovate policy", "Automation runtime", "Deployment evidence", "Drift / baseline", "Limitations", "Findings" })
            html.Should().Contain($"<h2>{section}</h2>");
        html.Should().Contain("No matched advisories observed").And.Contain("Security evidence unavailable").And.Contain("not a safety claim").And.Contain(DependencyHealthLabels.LatestStable);
    }

    [Fact]
    public void PresentationLabelsKeepSemanticsDistinct()
    {
        DependencyHealthPresentation.CategoryLabel(ReviewCategoryState.Ready).Should().Be("Assessed");
        DependencyHealthPresentation.Tone(ReviewCategoryState.Ready).Should().NotBe("ok", "assessed is not a green pass");
        DependencyHealthLabels.Registry(RegistryState.RegistryUnavailable).Should().NotBe(DependencyHealthLabels.Registry(RegistryState.PackageNotFound));
        DependencyHealthLabels.Stage(InventoryStage.Declared).Should().NotBe(DependencyHealthLabels.Stage(InventoryStage.Deployed));
        DependencyHealthLabels.LicensePolicy(LicensePolicyState.NotConfigured).Should().Be("Policy not configured");
        DependencyHealthPresentation.IsIssue(Item("Bar", "2.1.0", VersionStatus.MajorBehind, AdvisoryState.NoMatchedAdvisoryObserved, "3.0.0")).Should().BeFalse("being behind alone is not an issue");
    }

    // ── Pre-run workflow: mode cards, readiness, focused panels ─────────────────────────────────────────────────────

    private static readonly string[] ResultStates = ["Pass", "Fail", "Issue detected", "Affected", "finding"];

    [Fact]
    public void InitialStateShowsFourModeCardsReadinessAndNoExpandedForm()
    {
        var cut = Render<DependencyReview>();

        cut.FindAll("[data-testid='dr-mode']").Select(m => m.GetAttribute("data-mode")).Should().Equal("Source", "Inventory", "Sbom", "Deployed");
        cut.FindAll("[data-testid='dr-mode']").Should().OnlyContain(m => m.GetAttribute("aria-pressed") == "false" && m.TagName == "BUTTON");
        cut.FindAll("[data-testid='dr-sources'] > section").Should().OnlyContain(s => s.HasAttribute("hidden"));
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready");
        cut.Find("[data-testid='dr-next-text']").TextContent.Should().Be("Choose a review source");
        var rows = cut.FindAll("[data-testid='dr-ready-row']").ToDictionary(r => r.GetAttribute("data-row")!, r => r.QuerySelector("[data-testid='dr-ready-state']")!.TextContent);
        rows.Should().Contain(new Dictionary<string, string>
        {
            ["source"] = "Not selected", ["inventory"] = "Not selected", ["registry"] = "Waiting for inventory", ["security"] = "Waiting for inventory",
            ["license"] = "Waiting for inventory", ["policy"] = "Not assessed", ["deployment"] = "Not assessed",
        });
        cut.Find("[data-testid='dr-readiness']").TextContent.Should().NotContainAny(ResultStates);
    }

    [Fact]
    public void ChoosingAModeShowsOnlyThatPanelAndKeepsTheOthersCompact()
    {
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dr-mode'][data-mode='Source']").Click();

        cut.Find("[data-testid='dr-mode'][data-mode='Source']").GetAttribute("aria-pressed").Should().Be("true");
        cut.Find("[data-testid='dr-setup']").HasAttribute("hidden").Should().BeFalse();
        new[] { "dh-inventory-card", "dh-sbom-card", "dh-deployed-card" }.Should().OnlyContain(id => cut.Find($"[data-testid='{id}']").HasAttribute("hidden"));
        cut.Find("[data-testid='dr-override-toggle']").TextContent.Should().Contain("Optional Renovate config override").And.Contain("advanced");
        cut.Find("[data-testid='dr-override-toggle']").GetAttribute("aria-expanded").Should().Be("false");
        Next(cut).Should().Be("Choose source snapshot");
        cut.Find("[data-testid='dr-ready-row'][data-row='source']").TextContent.Should().Contain("Source snapshot");
        cut.Find("[data-testid='dr-ready-row'][data-row='renovate']").TextContent.Should().Contain("Waiting for source snapshot");

        cut.Find("[data-testid='dr-primary']").Change(SourceScopeFixture.App.SnapshotId.ToString());

        cut.Find("[data-testid='dr-ready-row'][data-row='renovate']").TextContent.Should().Contain("Ready to analyze");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Ready to run");
        Next(cut).Should().Be("Run source dependency analysis");
        cut.FindAll("[data-testid='dr-next']").Should().BeEmpty("no blocker panel once ready");
    }

    [Fact]
    public void InventoryComparisonOptionsAppearOnlyAfterAnInventoryIsChosen()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Inventory']").Click();

        cut.FindAll("[data-testid='dh-options']").Should().BeEmpty();
        cut.Find("[data-testid='dr-next-reason']").TextContent.Should().Be("Registry, security advisory and license checks need a stored inventory.");

        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());

        cut.Find("[data-testid='dh-inventory-summary']").TextContent.Should().Contain("Build 2026.09.28").And.Contain("SBOM").And.Contain("2").And.Contain("Current");
        cut.Find("[data-testid='dh-options-toggle']").GetAttribute("aria-expanded").Should().Be("false");
        cut.Find("[data-testid='dh-options-toggle']").TextContent.Should().Contain("none");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Ready to run");
        Next(cut).Should().Be("Run dependency health review");
        cut.Find("[data-testid='dr-ready-summary']").TextContent.Should().Contain("Build 2026.09.28").And.Contain("Current");
        foreach (var row in new[] { "inventory", "registry", "security", "license" })
            cut.Find($"[data-testid='dr-ready-row'][data-row='{row}'] [data-testid='dr-ready-state']").TextContent.Should().Be("Ready");
        cut.Find("[data-testid='dr-readiness']").TextContent.Should().NotContainAny(ResultStates);
        cut.FindAll("[data-testid='dh-result']").Should().BeEmpty("nothing has run yet");
    }

    [Fact]
    public void SecurityFixPolicyIsAStatusNotAnInput()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());

        var status = cut.Find("[data-testid='dh-policy-status']");
        status.QuerySelector("select, input").Should().BeNull();
        status.TextContent.Should().Contain("Security-fix policy").And.Contain("Not assessed").And.Contain("No source/Renovate review selected");

        cut.Find("[data-testid='dh-policy']").Change(OldSource.Id.ToString());
        cut.Find("[data-testid='dh-policy-status']").TextContent.Should().Contain("Available").And.Contain(OldSource.Name);
        cut.Find("[data-testid='dr-ready-row'][data-row='policy']").TextContent.Should().Contain("Available");

        cut.Find("[data-testid='dh-inventory']").Change(OldSource.Id.ToString());
        cut.Find("[data-testid='dh-policy-status']").TextContent.Should().Contain("Available").And.Contain("source review this inventory comes from");
    }

    [Fact]
    public void SbomMetadataAppearsAfterAFileIsChosenAndInvalidKeepsReadinessNotReady()
    {
        _api.ImportResult = new InventoryImportResult(new SbomValidation { Format = SbomFormat.CycloneDxJson, Valid = false, Errors = ["/: not a CycloneDX document"] }, null, "The document is not a valid CycloneDX JSON; no inventory was created.");
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Sbom']").Click();

        cut.FindAll("[data-testid='dh-sbom-metadata']").Should().BeEmpty();
        cut.Find("[data-testid='dh-sbom-card']").TextContent.Should().Contain("CycloneDX JSON/XML").And.Contain("SPDX JSON").And.Contain("packages.lock.json");

        cut.FindComponents<InputFile>()[1].UploadFiles(InputFileContent.CreateFromText("{}", "bad.cdx.json"));

        cut.Find("[data-testid='dh-sbom-metadata']").TextContent.Should().Contain("The SBOM describes (provenance)");
        cut.FindAll("[data-testid='dh-sbom-role'] option").Select(o => o.GetAttribute("value")).Should().Equal("BuildArtifact", "DeployedArtifact");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready", "a chosen SBOM is validated before it can run");
        Next(cut).Should().Be("Validate SBOM");
        cut.Find("[data-testid='dr-next-action']").Click();

        cut.Find("[data-testid='dh-sbom-validation']").TextContent.Should().Contain("SBOM validation failed");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready");
        Next(cut).Should().Be("Upload a valid SBOM");
        cut.Find("[data-testid='dr-ready-row'][data-row='inventory']").TextContent.Should().Contain("no inventory was created");
        _api.LastRequest.Should().BeNull();
    }

    [Fact]
    public void DeployedEvidenceUsesTheTargetEnvironmentAndDerivesUrlAndEnvironment()
    {
        var deployed = Build with { Id = Guid.NewGuid(), Name = "m2lbdev.example.test (Development) · deployed assemblies", SourceType = InventorySourceType.Deployment, Stage = InventoryStage.Deployed };
        _api.CaptureResult = new InventoryImportResult(null, deployed, null);
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Deployed']").Click();

        cut.Find("[data-testid='dh-deployed-known']").Change(Build.Id.ToString());
        cut.Find("[data-testid='dr-next-action']").GetAttribute("data-action").Should().Be(nameof(DependencyReviewNextAction.ChooseTarget), "no capture is offered without a target");
        cut.Find("[data-testid='dr-next-reason']").TextContent.Should().Contain("needs deployment evidence from a Target Environment");
        cut.FindAll("[data-testid='dh-deployed-target'] option").Select(o => o.TextContent).Should().Equal("Select target", "Dev — https://m2lbdev.example.test/");
        cut.Find("[data-testid='dh-deployed-manual-toggle']").GetAttribute("aria-expanded").Should().Be("false", "the manual URL is an advanced fallback");

        cut.Find("[data-testid='dh-deployed-target']").Change("dev");

        cut.Find("[data-testid='dh-target-url']").TextContent.Should().Be("https://m2lbdev.example.test/");
        cut.Find("[data-testid='dh-target-environment']").TextContent.Should().Be("Development");
        cut.Find("[data-testid='dh-capture-method']").TextContent.Should().Contain("Does not prove:").And.Contain("NuGet package versions");
        cut.Find("[data-testid='dr-ready-row'][data-row='deployment']").TextContent.Should().Contain("Waiting for deployed evidence capture");
        cut.Find("[data-testid='dr-next-action']").Click();

        _api.LastCapture.Should().BeEquivalentTo(new DeployedCaptureRequest { TargetUrl = "https://m2lbdev.example.test/", Environment = "Development", ProfileId = "dev" },
            "the Target Environment owns URL and environment; its id only selects Browser Companion evidence BirkNext already holds");
        cut.Find("[data-testid='dr-ready-row'][data-row='deployment']").TextContent.Should().Contain("Ready").And.Contain(deployed.Name);
    }

    [Fact]
    public void HistoryIsCompactAndOpensTheStoredRunAsRecorded()
    {
        RunStored();
        var first = _api.HealthRuns.Single().RunId;
        var calls = _api.Stored.Count;
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dr-previous-summary']").TextContent.Should().Contain("0 source reviews · 1 dependency health review");
        cut.Find("[data-testid='dr-history-disclosure-toggle']").GetAttribute("aria-expanded").Should().Be("false");
        cut.Find("[data-testid='dr-history-disclosure-toggle']").Click();
        cut.FindAll("[data-testid='dh-history'] option").Skip(1).Single().TextContent.Should().StartWith("Dependency health review · Existing inventory");
        cut.Find("[data-testid='dh-history']").Change(first.ToString());

        cut.Find("[data-testid='dh-result']").GetAttribute("data-run").Should().Be(first.ToString());
        _api.Stored.Count.Should().Be(calls, "opening a stored review runs nothing");
    }

    [Fact]
    public void ReadinessNeverShowsResultStates()
    {
        var inputs = new[]
        {
            new ReadinessInput(), new ReadinessInput { Mode = DependencyReviewMode.Source, SourceSnapshotsAvailable = true, PrimarySource = "M2LB · c850a1b2…", PrimaryHasEvidence = true }, new ReadinessInput { Inventory = Build, Deployed = OldSource },
            new ReadinessInput { PendingSbom = "x.json", SbomInvalid = true }, new ReadinessInput { Mode = DependencyReviewMode.Deployed, DeploymentTarget = "Dev" },
        };
        foreach (var view in inputs.Select(DependencyReviewReadiness.Evaluate))
            view.Rows.Select(r => r.State).Append(view.Headline).Should().NotContain(s => ResultStates.Any(r => s.Contains(r, StringComparison.OrdinalIgnoreCase)));
    }

    // ── Workflow: Choose source → Check readiness → Run review; one next step derived from the selections ─────────────────────────

    private static readonly string[] ResultWords = ["Passed", "Failed", "Secure", "healthy", "Pass", "Fail"];

    private static Dictionary<string, string> States(IRenderedComponent<DependencyReview> cut) =>
        cut.FindAll("[data-testid='dr-ready-row']").ToDictionary(r => r.GetAttribute("data-row")!, r => r.QuerySelector("[data-testid='dr-ready-state']")!.TextContent);

    /// <summary>The one primary action's label: the blocker's action when not ready, the run command when ready.</summary>
    private static string Next(IRenderedComponent<DependencyReview> cut) => cut.Find("[data-testid='dr-next-action']").TextContent;

    [Fact]
    public void EmptyState_IsNeutral_WithChooseAReviewSourceAsTheNextStep()
    {
        var cut = Render<DependencyReview>();

        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready");
        cut.Find("[data-testid='dr-readiness-state']").ClassList.Should().Contain("dr-badge-muted").And.NotContain("dr-badge-attention", "no source chosen is not a failure");
        Next(cut).Should().Be("Choose a review source");
        cut.Find("[data-testid='dr-next']").GetAttribute("data-action").Should().Be("ChooseReviewSource");
        cut.Find("[data-testid='dr-readiness-help']").TextContent.Should().Contain("It is not a dependency-health result");
        cut.FindAll("[data-testid='dr-step']").Select(s => (s.GetAttribute("data-step"), s.GetAttribute("data-state"))).Should().Equal(("1", "current"), ("2", "pending"), ("3", "pending"));
        cut.Find("[data-testid='dr-step'][data-step='1']").GetAttribute("aria-current").Should().Be("step");
        cut.Find("[data-testid='dr-readiness']").TextContent.Should().NotContainAny(ResultWords);
        cut.Find("[data-testid='dr-run-none']").TextContent.Should().Contain("Choose dependency evidence");

        cut.Find("[data-testid='dr-next-action']").Click();
        cut.FindAll("[data-testid='dr-mode']").Should().OnlyContain(m => m.GetAttribute("aria-pressed") == "false", "the action points at the cards; it chooses nothing itself");
        (_api.SourceUploads, _api.LastRequest).Should().Be((0, (DependencyHealthRequest?)null));
    }

    [Fact]
    public void ReadinessIsGroupedIntoInputsAnalysisAndComparison_WithWhatEachCheckDependsOn()
    {
        var cut = Render<DependencyReview>();

        cut.FindAll("[data-testid='dr-ready-group']").Select(g => g.GetAttribute("data-group")).Should().Equal("Inputs", "Analysis", "Comparison");
        string[] Rows(string group) => cut.FindAll($"[data-testid='dr-ready-group'][data-group='{group}'] [data-testid='dr-ready-row']").Select(r => r.GetAttribute("data-row")!).ToArray();
        Rows("Inputs").Should().Equal("source", "primary", "related", "inventory", "target");
        Rows("Analysis").Should().Equal("declared", "renovate", "registry", "security", "license", "policy");
        Rows("Comparison").Should().Equal("deployment");
        string Depends(string row) => cut.Find($"[data-testid='dr-ready-row'][data-row='{row}'] [data-testid='dr-ready-depends']").TextContent;
        (Depends("renovate"), Depends("registry"), Depends("security"), Depends("license"), Depends("policy"), Depends("deployment"))
            .Should().Be(("Source scope", "Inventory", "Inventory", "Inventory", "Inventory + source review", "Inventory + deployed evidence"));
        Depends("declared").Should().Be("Source scope");
        States(cut)["target"].Should().Be("Not required");
        cut.FindAll("[data-testid='dr-ready-row']").Should().OnlyContain(r => r.QuerySelectorAll(".dr-badge").Length == 1, "one state indicator per row");
        cut.Find("[data-testid='dr-ready-row'][data-row='policy']").TextContent.Should().NotContain("Needs an inventory", "the dependency column already says it");
    }

    [Fact]
    public void SelectedModeIsShownInTextAndAria_NotColourOnly()
    {
        var cut = Render<DependencyReview>();
        cut.FindAll("[data-testid='dr-mode-selected']").Should().BeEmpty();
        cut.FindAll("[data-testid='dr-mode-best']").Select(b => b.TextContent).Should().Equal(
            "Best for: repository/source review", "Best for: registry/security/license review", "Best for: generated dependency manifests", "Best for: inventory vs environment comparison");

        cut.Find("[data-testid='dr-mode'][data-mode='Sbom']").Click();

        var selected = cut.Find("[data-testid='dr-mode'][data-mode='Sbom']");
        selected.GetAttribute("aria-pressed").Should().Be("true");
        selected.QuerySelector("[data-testid='dr-mode-selected']")!.TextContent.Trim().Should().Be("Selected");
        selected.QuerySelector("[data-testid='dr-mode-selected'] svg[data-icon=Checkmark]").Should().NotBeNull();
        cut.FindAll("[data-testid='dr-mode-selected']").Should().ContainSingle();
        cut.Find("[data-testid='dr-next-mode']").TextContent.Should().Be("Review SBOM");
        cut.Find("[data-testid='dr-step'][data-step='1']").GetAttribute("data-state").Should().Be("done");
    }

    [Fact]
    public void SourceMode_NextStepIsChooseSnapshot_ThenRunSourceAnalysis_RegistryStillWaitsForAnInventory()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Source']").Click();

        Next(cut).Should().Be("Choose source snapshot");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready");
        States(cut).Should().Contain(new Dictionary<string, string> { ["primary"] = "Not selected", ["declared"] = "Waiting for source snapshot", ["renovate"] = "Waiting for source snapshot", ["registry"] = "Waiting for inventory", ["security"] = "Waiting for inventory", ["license"] = "Waiting for inventory", ["policy"] = "Not assessed" });
        cut.Find("[data-testid='dr-next-action']").Click();
        _api.SourceUploads.Should().Be(0, "choosing a snapshot runs nothing");
        cut.Find("[data-testid='dr-setup']").HasAttribute("hidden").Should().BeFalse();

        cut.Find("[data-testid='dr-primary']").Change(SourceScopeFixture.App.SnapshotId.ToString());

        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Ready to run");
        Next(cut).Should().Be("Run source dependency analysis");
        cut.Find("[data-testid='dr-ready-summary']").TextContent.Should().Contain("Registry, advisory and license checks require inventory evidence");
        States(cut).Should().Contain(new Dictionary<string, string> { ["primary"] = "Selected", ["declared"] = "Ready to analyze", ["renovate"] = "Ready to analyze", ["registry"] = "Waiting for inventory", ["policy"] = "Not assessed" }, "a selected snapshot ≠ reviewed; registry still needs an inventory");
        cut.Find("[data-testid='dr-next-action']").Click();
        _api.SourceUploads.Should().Be(1, "the next step calls the panel's own run command");
        _api.LastSourceRequest!.PrimarySnapshotId.Should().Be(SourceScopeFixture.App.SnapshotId);
        // 2026-12-13 (user approved «include by default»): M2LB references M2LB.Common, so the first setup includes it; nothing else is added.
        _api.LastSourceRequest.RelatedSnapshotIds.Should().Equal(new[] { SourceScopeFixture.Common.SnapshotId }, "only the component the project references is included by default");
    }

    [Fact]
    public void InventoryMode_NextStepIsChooseInventory_ThenTheSameHealthReviewCommand()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Inventory']").Click();

        Next(cut).Should().Be("Choose inventory");
        States(cut).Should().Contain(new Dictionary<string, string> { ["registry"] = "Waiting for inventory", ["security"] = "Waiting for inventory", ["license"] = "Waiting for inventory", ["inventory"] = "Not selected" });
        cut.Find("[data-testid='dr-next-action']").Click();
        _api.LastRequest.Should().BeNull();
        cut.Find("[data-testid='dr-next-action']").GetAttribute("data-action").Should().Be(nameof(DependencyReviewNextAction.ChooseInventory), "Run is never offered without its input");

        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());

        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Ready to run");
        Next(cut).Should().Be("Run dependency health review");
        cut.Find("[data-testid='dr-readiness']").TextContent.Should().NotContainAny(ResultWords);
        cut.Find("[data-testid='dr-next-action']").Click();
        cut.WaitForElement("[data-testid='dh-result']");
        _api.LastRequest!.InventoryId.Should().Be(Build.Id);
        cut.Find("[data-testid='dr-step'][data-step='3']").GetAttribute("data-state").Should().Be("done");
    }

    [Fact]
    public void SbomMode_NextStepIsUploadSbom_WithNoFalseSourceReview()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Sbom']").Click();

        Next(cut).Should().Be("Upload SBOM");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready");
        States(cut)["renovate"].Should().Be("Not selected");
        States(cut)["inventory"].Should().Be("Not selected");
        cut.Find("[data-testid='dr-next-action']").Click();
        _api.LastImport.Should().BeNull("uploading is the user's choice of file; nothing is imported");
    }

    [Fact]
    public void DeployedMode_NextStepIsChooseTarget_ComparisonNotAssessedNotFailed()
    {
        var deployed = Build with { Id = Guid.NewGuid(), Name = "m2lbdev.example.test (Development) · deployed assemblies", SourceType = InventorySourceType.Deployment, Stage = InventoryStage.Deployed };
        _api.CaptureResult = new InventoryImportResult(null, deployed, null);
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Deployed']").Click();

        Next(cut).Should().Be("Choose inventory");
        cut.Find("[data-testid='dh-deployed-facts']").TextContent.Should().Contain("Known inventoryNot selected").And.Contain("Deployment evidenceNot captured").And.Contain("ComparisonNot ready");
        States(cut)["deployment"].Should().Be("Not assessed");
        cut.Find("[data-testid='dr-ready-row'][data-row='deployment'] .dr-badge").ClassList.Should().Contain("dr-badge-muted");

        cut.Find("[data-testid='dh-deployed-target']").Change("dev");
        Next(cut).Should().Be("Choose inventory", "deployment evidence alone is not a comparison");
        States(cut)["target"].Should().Be("Selected");
        cut.Find("[data-testid='dh-deployed-known']").Change(Build.Id.ToString());
        Next(cut).Should().Be("Capture deployment evidence");
        cut.Find("[data-testid='dr-readiness-state']").TextContent.Should().Be("Not ready", "a target is not deployment evidence yet");

        cut.Find("[data-testid='dr-next-action']").Click();
        _api.LastCapture!.TargetUrl.Should().Be("https://m2lbdev.example.test/");
        Next(cut).Should().Be("Run deployment comparison");
        _api.LastRequest.Should().BeNull("capturing evidence runs no comparison");
    }

    [Fact]
    public void ModeSwitchingKeepsEverySelection()
    {
        var cut = Render<DependencyReview>();
        cut.Find("[data-testid='dr-mode'][data-mode='Source']").Click();
        cut.Find("[data-testid='dr-primary']").Change(SourceScopeFixture.App.SnapshotId.ToString());
        cut.FindAll("[data-testid='dr-related-chip']").Should().ContainSingle("M2LB.Common is included by default: M2LB references it");
        cut.Find("[data-testid='dr-mode'][data-mode='Inventory']").Click();
        cut.Find("[data-testid='dh-inventory']").Change(Build.Id.ToString());
        cut.Find("[data-testid='dr-mode'][data-mode='Sbom']").Click();

        Next(cut).Should().Be("Upload SBOM", "the next step follows the selected source");
        States(cut).Should().Contain(new Dictionary<string, string> { ["renovate"] = "Ready to analyze", ["related"] = "1 included", ["inventory"] = "Not selected" },
            "switching keeps the source scope; in SBOM mode the inventory is only the one derived from an SBOM");
        cut.FindAll("[data-testid='dh-result']").Should().BeEmpty();

        cut.Find("[data-testid='dr-mode'][data-mode='Source']").Click();
        cut.Find("[data-testid='dr-primary-summary']").TextContent.Should().Contain("M2LB");
        cut.FindAll("[data-testid='dr-related-chip']").Should().ContainSingle();
        Next(cut).Should().Be("Run source dependency analysis");
        cut.Find("[data-testid='dr-mode'][data-mode='Inventory']").Click();
        cut.Find("[data-testid='dh-inventory-summary']").TextContent.Should().Contain(Build.Name);
        States(cut)["inventory"].Should().Be("Ready", "switching back keeps the chosen inventory");
    }

    [Fact]
    public void NextStepNeverStatesAResult()
    {
        var inputs = new[]
        {
            new ReadinessInput(), new ReadinessInput { Mode = DependencyReviewMode.Source }, new ReadinessInput { Mode = DependencyReviewMode.Source, SourceSnapshotsAvailable = true, PrimarySource = "M2LB · c850a1b2…", PrimaryHasEvidence = true },
            new ReadinessInput { Mode = DependencyReviewMode.Inventory }, new ReadinessInput { Mode = DependencyReviewMode.Inventory, Inventory = Build },
            new ReadinessInput { Mode = DependencyReviewMode.Sbom }, new ReadinessInput { Mode = DependencyReviewMode.Sbom, PendingSbom = "x.json", SbomInvalid = true },
            new ReadinessInput { Mode = DependencyReviewMode.Sbom, PendingSbom = "x.json" }, new ReadinessInput { Mode = DependencyReviewMode.Sbom, PendingSbom = "x.json", SbomReviewed = true, Inventory = Build },
            new ReadinessInput { Mode = DependencyReviewMode.Deployed }, new ReadinessInput { Mode = DependencyReviewMode.Deployed, Inventory = Build },
            new ReadinessInput { Mode = DependencyReviewMode.Deployed, Inventory = Build, DeploymentTarget = "Dev", CanCaptureDeployed = true },
            new ReadinessInput { Mode = DependencyReviewMode.Deployed, Deployed = OldSource }, new ReadinessInput { Mode = DependencyReviewMode.Deployed, Deployed = OldSource, Inventory = Build },
        };
        var steps = inputs.Select(DependencyReviewReadiness.NextStep).ToList();
        steps.Select(s => s.Action.ToString()).Should().Equal("ChooseReviewSource", "OpenSourceAnalysis", "RunSourceReview", "ChooseInventory", "RunHealthReview",
            "UploadSbom", "UploadSbom", "ReviewSbom", "RunHealthReview", "ChooseInventory", "ChooseTarget", "CaptureDeployed", "ChooseInventory", "RunHealthReview");
        steps.Select(s => s.Ready).Should().Equal(false, false, true, false, true, false, false, false, true, false, false, false, false, true);
        steps[^1].Label.Should().Be("Run deployment comparison");
        foreach (var step in steps)
            new[] { step.Label, step.Reason, step.Status }.Should().NotContain(t => ResultWords.Any(w => t.Contains(w, StringComparison.OrdinalIgnoreCase)));
        steps.Where(s => !s.Ready).Select(s => s.Tone).Should().OnlyContain(t => t == "muted" || t == "attention");
        steps[6].Tone.Should().Be("attention", "only an invalid SBOM is a problem — still not a failed review");
    }

    [Fact]
    public void A_failed_inventory_request_is_never_shown_as_no_stored_inventory()
    {
        _api.Inventories.Clear();
        _api.InventoriesFail = true;
        var cut = Render<DependencyReview>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=dh-inventory] option").TextContent.Should().Be("Stored inventories could not be loaded"));
        cut.Find("[data-testid=dh-status]").TextContent.Should().NotBeNullOrWhiteSpace("the reason is shown");
    }

    [Fact]
    public void An_empty_inventory_list_says_what_creates_one()
    {
        _api.Inventories.Clear();
        var cut = Render<DependencyReview>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=dh-inventory] option").TextContent.Should().StartWith("No stored inventory yet").And.Contain("completed source review"));
    }
}
