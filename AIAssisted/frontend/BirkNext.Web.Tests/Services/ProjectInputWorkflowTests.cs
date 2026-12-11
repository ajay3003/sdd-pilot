using BirkNext.Applicability;
using BirkNext.Technology;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;
using DetectionConfidence = BirkNext.Applicability.DetectionConfidence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Recommended Workflow over the three project inputs — documents, source, target — with the real applicability evaluator.
/// Any input, or any combination, can progress; none is required for every project, and input completeness is never a score.
/// </summary>
public sealed class ProjectInputWorkflowTests
{
    private static readonly WorkspaceArtifactType[] AllRoles = [.. CurrentWorkspaceSnapshot.WorkflowRoles];

    // ── Fixture ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    private CurrentWorkspaceSnapshot _workspace = CurrentWorkspaceSnapshot.None();
    private FrontendAnalysisProfile? _environment;
    private ProjectTechnologyCoverage? _coverage;
    private List<WorkflowStepViewModel> _steps = [];
    private readonly Mock<IRecommendedWorkflowApiService> _workflowApi = new();

    private void Documents(params WorkspaceArtifactType[] roles) => _workspace = WorkspaceSnapshots.Loaded("Person Module", "person-module", "Person Module", roles);

    private void Environment(string? url) => _environment = new FrontendAnalysisProfile { Id = "env-dev", Name = "DEV", TargetUrl = url ?? "" };

    private void Source(bool outdatedCiCd = false, bool predatesInventory = false, params (string Technology, Capability? Capability)[] detected)
    {
        _environment ??= new FrontendAnalysisProfile { Id = "env-dev", Name = "DEV", TargetUrl = "" };
        _coverage = new ProjectTechnologyCoverage
        {
            EnvironmentId = "env-dev", SourceSnapshotId = Guid.NewGuid(), SourceArchive = "M2LB_2_.zip", AnalyzedAt = DateTimeOffset.UtcNow,
            CiCdEvidenceOutdated = outdatedCiCd,
            Source = predatesInventory ? null : new SourceTechnologyCoverage
            {
                Technologies = detected.Select(d => new DetectedTechnology(d.Technology, d.Technology, TechnologySupportRegistry.Find(d.Technology)?.Area ?? TechnologyArea.Language, DetectionConfidence.Confirmed, 3, [])).ToList(),
                Capabilities = detected.Where(d => d.Capability is not null)
                    .Select(d => new CapabilityEvidence(d.Capability!.Value, DetectionConfidence.Confirmed, "test", d.Technology)).ToList(),
            },
        };
    }

    private void NoSourceYet() => _coverage = new ProjectTechnologyCoverage { EnvironmentId = _environment!.Id };

    private readonly Mock<IFrontendAnalysisSettingsService> _settings = new();
    private readonly Mock<ICurrentWorkspaceProjection> _projection = new() { CallBase = true };

    private Task<WorkflowReadiness> ReadinessAsync(FeatureVisibilityService? features = null, QualityReviewSessionService? quality = null) => Create(features, quality).Service.GetReadinessAsync();

    /// <summary>The production chain: workspace projection + applicability (Target Environments, source coverage) + readiness.</summary>
    private (WorkflowReadinessService Service, ProjectApplicabilityState Applicability) Create(FeatureVisibilityService? features = null, QualityReviewSessionService? quality = null)
    {
        _projection.Setup(p => p.GetAsync()).ReturnsAsync(() => _workspace);
        var projection = _projection;
        var contexts = new Mock<IFrontendAnalysisContextFactory>();
        contexts.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(() => _environment is null
            ? new FrontendAnalysisContext { ActiveTargetError = "No active Target Environment" }
            : new FrontendAnalysisContext { ActiveProfile = _environment, TargetUrl = _environment.TargetUrl });
        var api = new Mock<ITechnologyCoverageApiService>();
        api.Setup(a => a.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _coverage);
        var applicability = new ProjectApplicabilityState(api.Object, contexts.Object, projection.Object, _settings.Object);
        _workflowApi.Setup(w => w.BuildWorkflowStepsAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<IReadOnlyList<ArtifactRevisionRef>>()))
            .ReturnsAsync(() => _steps);
        return (new WorkflowReadinessService(projection.Object, applicability, _workflowApi.Object, NullLogger<WorkflowReadinessService>.Instance, features: features, qualitySession: quality), applicability);
    }

    /// <summary>A Target Environment saved, created, switched or reset: the settings service announces it.</summary>
    private void TargetEnvironmentsSaved() => _settings.Raise(s => s.Changed += null);

    private static WorkflowStepViewModel Step(string key, WorkflowStepStatus status, bool current = false) => new()
    {
        Number = 1, Key = key, Title = key, Description = key, Route = key, ActionLabel = key, Color = "#2563eb",
        Status = status, CanOpen = status != WorkflowStepStatus.Locked, IsCurrent = current,
        RequiresApproval = true, RequiresManualReview = true,
        ApprovalState = status == WorkflowStepStatus.Approved ? ApprovalState.Approved : ApprovalState.Pending,
        ReviewState = status == WorkflowStepStatus.Approved ? ReviewState.Reviewed : ReviewState.NotStarted,
        Prerequisites = PrerequisiteState.Available,
    };

    private void DocumentStepsOpen() => _steps = [Step("SpecificationExplorer", WorkflowStepStatus.Available, current: true)];
    private void DocumentStepsApproved() => _steps = [Step("SpecificationExplorer", WorkflowStepStatus.Approved)];

    private static (string, Capability?) Nuget => ("dependency.nuget", Capability.PackageInventory);
    private static (string, Capability?) AzurePipelines => ("pipeline.azuredevops", Capability.Pipeline);

    private void VerifyNoDocumentSteps() =>
        _workflowApi.Verify(w => w.BuildWorkflowStepsAsync(It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<IReadOnlyList<ArtifactRevisionRef>>()), Times.Never);

    // ── Scenarios ────────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task EmptyStart_OffersImportEvidenceOrRuntimeSetup_NeitherForced()
    {
        var r = await ReadinessAsync();

        r.IsOnboarding.Should().BeTrue();
        r.Inputs.All.Should().OnlyContain(i => i.Status == ProjectInputStatus.Absent);
        r.EvidenceProfile.Should().Be(WorkflowEvidenceProfile.NoEvidence);
        r.RecommendsChoosingPath.Should().BeTrue();
        r.NextRecommendedAction!.Title.Should().Be("Start with one of these");
        r.Paths.Select(p => (p.Kind, p.PrimaryLabel, p.PrimaryRoute)).Should().Equal(
            (WorkflowPathKind.ImportEvidence, "Import evidence", "project-import"),
            (WorkflowPathKind.Runtime, "Choose Target Environment", NavigationCatalog.TargetEnvironmentsRoute));
        r.AlternativeActions.Select(a => a.Route).Should().Equal("specification-explorer", "source-analysis", NavigationCatalog.TargetEnvironmentsRoute);
        r.Inputs.Documents.Requirement.Should().Be("Recommended start");
        r.Inputs.Source.Requirement.Should().StartWith("Optional");
        r.Inputs.Target.Requirement.Should().Be("Optional until a runtime review is needed");
        r.ReleaseReadinessPercent.Should().BeNull("nothing is assessed: no 0%");
        VerifyNoDocumentSteps();
    }

    [Fact]
    public async Task SampleOnly_DocumentsAvailable_ProgressWithoutSourceOrTarget()
    {
        Documents(AllRoles);
        DocumentStepsOpen();

        var r = await ReadinessAsync();

        r.IsOnboarding.Should().BeFalse();
        r.Inputs.Documents.Status.Should().Be(ProjectInputStatus.Ready);
        r.Inputs.Documents.Facts.Should().Equal("Constitution", "Specification", "Plan", "Task", "Data Model");
        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Absent);
        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Absent);
        r.NextRecommendedAction!.Key.Should().Be("SpecificationExplorer");
        r.NextRecommendedAction.Title.Should().NotBe("Load project artifacts");
        r.ArtifactLoad.Should().Be(ArtifactLoadState.Done);
        r.AlternativeActions.Should().BeEmpty("source and target are optional, not blockers");
    }

    [Fact]
    public async Task A_review_that_already_ran_this_session_is_not_recommended_again()
    {
        Documents(AllRoles);
        DocumentStepsApproved();
        var quality = new QualityReviewSessionService();
        quality.SaveResult(new QualityReviewReport { OverallScore = 90, PackResults = [], RunAt = DateTimeOffset.UtcNow }, ["qa-auditor"], "p", new Dictionary<WorkspaceArtifactKind, string>());

        var r = await ReadinessAsync(quality: quality);

        r.NextRecommendedAction?.Key.Should().NotBe(WorkflowReadinessService.OpenReviewKeyPrefix + "quality-review", "a finished review is never the next step again");
        r.ApplicableReviews.Select(x => x.ReviewId).Should().Contain("quality-review", "it stays applicable and listed");
    }

    [Fact]
    public async Task DocumentOnlyProject_AfterDocumentSteps_RecommendsQualityReview_NeverSourceOrTarget()
    {
        Documents(AllRoles);
        DocumentStepsApproved();

        var r = await ReadinessAsync();

        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.OpenReviewKeyPrefix + "quality-review");
        r.ApplicableReviews.Select(x => x.ReviewId).Should().Contain("quality-review");
        r.ApplicableReviews.Should().NotContain(x => x.Lane == "Source & Architecture", "no source: source reviews do not apply yet");
        r.NextRecommendedAction.Route.Should().NotBe("source-analysis").And.NotBe(NavigationCatalog.TargetEnvironmentsRoute);
    }

    [Fact]
    public async Task SourceOnly_RecommendsASourceReview_AndSampleProjectsIsOnlyAnOption()
    {
        Source(detected: [Nuget, AzurePipelines]);

        var r = await ReadinessAsync();

        r.IsOnboarding.Should().BeFalse();
        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Ready);
        r.Inputs.Source.Facts.Should().Contain("M2LB_2_.zip");
        r.Inputs.Documents.Status.Should().Be(ProjectInputStatus.Absent);
        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Partial, "an environment without an application URL holds the source");
        // No documents to review: the user chooses a path. Source is ready now; documents need an import; runtime needs setup.
        r.NextRecommendedAction!.Key.Should().Be(WorkflowPaths.ChoosePathKey);
        r.PathOf(WorkflowPathKind.Source)!.State.Should().Be(WorkflowPathState.Ready);
        r.PathOf(WorkflowPathKind.Source)!.Links.Select(l => l.Route).Should().Contain(["dependency-review"]);
        r.PathOf(WorkflowPathKind.Documents)!.State.Should().Be(WorkflowPathState.Unavailable);
        r.PathOf(WorkflowPathKind.Documents)!.PrimaryLabel.Should().Be("Import project documents");
        r.PathOf(WorkflowPathKind.Runtime)!.State.Should().Be(WorkflowPathState.NeedsSetup);
        r.ApplicableReviews.Select(x => (x.ReviewId, x.Lane)).Should().Contain([("dependency-review", "Verktøy"), ("pipeline-review", "Verktøy")], "2026-12-11: Pipeline Review and Dependency Review are tools (Verktøy)");
        r.AlternativeActions.Should().BeEmpty();
        VerifyNoDocumentSteps();
    }

    [Fact]
    public async Task TargetOnly_RuntimeReviewsBecomeAvailable_WithoutDocumentsOrSource()
    {
        Environment("https://m2lbdev.bufetat.no");
        NoSourceYet();

        var r = await ReadinessAsync();

        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Ready);
        r.Inputs.Target.Facts.Should().Equal("DEV", "m2lbdev.bufetat.no");
        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Absent);
        r.Inputs.Documents.Status.Should().Be(ProjectInputStatus.Absent);
        r.NextRecommendedAction!.Key.Should().StartWith(WorkflowReadinessService.OpenReviewKeyPrefix);
        r.ApplicableReviews.Should().NotBeEmpty().And.OnlyContain(x => x.Lane == "Quality & Testing" || x.Lane == "Verktøy", "2026-12-11: Performance Test Review is under Verktøy");
        r.ApplicableReviews.Select(x => x.ReviewId).Should().Contain("api-quality-review");
        VerifyNoDocumentSteps();
    }

    [Fact]
    public async Task DocumentsAndSource_SourceBindingFirst_DocumentsStayAvailable_TargetOptional()
    {
        Documents(AllRoles);
        DocumentStepsOpen();
        Source(detected: [Nuget]);

        var r = await ReadinessAsync();

        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.EstablishSourceBindingKey, "source is analyzed but the pack is unbound");
        r.ApplicableReviews.Select(x => x.ReviewId).Should().Contain(["quality-review", "dependency-review"]);
        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Partial);
    }

    [Fact]
    public async Task DocumentsAndTarget_DocumentAndRuntimeReviews_WithoutSource()
    {
        Documents(AllRoles);
        DocumentStepsApproved();
        Environment("https://m2lbdev.bufetat.no");
        NoSourceYet();

        var r = await ReadinessAsync();

        r.ApplicableReviews.Select(x => x.Lane).Distinct().Should().BeEquivalentTo(["Specifications & Planning", "Quality & Testing", "Verktøy"]);
        r.ApplicableReviews.Select(x => x.ReviewId).Should().Contain(["quality-review", "api-quality-review"]);
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.OpenReviewKeyPrefix + "quality-review", "Document Review appears before runtime reviews in the sidebar");
    }

    // ── Evidence-aware navigator ─────────────────────────────────────────────────────────────────────────────────────────

    private static WorkflowStepViewModel Review(string key, string type, WorkflowStepStatus status, params string[] roles)
    {
        var step = Step(key, status);
        step.StepType = type;
        step.RequiresApproval = false;
        step.ArtifactRoles = [.. roles];
        step.RequiredArtifacts = [.. roles];
        step.ArtifactReferences = status == WorkflowStepStatus.NotApplicable ? null : string.Join(", ", roles.Select(r => r + ".md"));
        step.Route = key switch { "ArtifactTraceability" => "artifact-traceability", "ImplementationReview" => "task-alignment", _ => step.Route };
        return step;
    }

    private void PersonModuleCoreSteps() => _steps =
    [
        Review("ConstitutionExplorer", "Explorer", WorkflowStepStatus.Available, "Constitution"),
        Review("SpecificationExplorer", "Explorer", WorkflowStepStatus.Available, "Specification"),
        Review("PlanExplorer", "Explorer", WorkflowStepStatus.Available, "Plan"),
        Review("TaskExplorer", "Explorer", WorkflowStepStatus.Available, "Tasks"),
        Review("DataModelExplorer", "Explorer", WorkflowStepStatus.Available, "DataModel"),
        Review("ArtifactTraceability", "Analysis", WorkflowStepStatus.Available, "Specification"),
        Review("ImplementationReview", "Analysis", WorkflowStepStatus.Available, "Specification", "Tasks"),
    ];

    [Fact]
    public async Task ScreenshotScenario_RecommendsSourceBinding_DocumentsAndTraceabilityAvailable_RuntimeOnlyNeedsSetup()
    {
        Documents(AllRoles);
        PersonModuleCoreSteps();
        Source(detected: [Nuget]);   // analyzed; no Target Environment URL

        var r = await ReadinessAsync();

        r.Recommendation!.ReasonCode.Should().Be("SOURCE_BINDING_MISSING");
        r.Recommendation.Unlocks.Should().Contain("Implementation Evidence Review");
        foreach (var explorer in new[] { "ConstitutionExplorer", "SpecificationExplorer", "PlanExplorer", "TaskExplorer", "DataModelExplorer", "ArtifactTraceability" })
            r.Capabilities.Single(c => c.Id == explorer).StatusLabel.Should().Be("Available", explorer);
        var alignment = r.Capabilities.Single(c => c.Id == "ImplementationReview");
        alignment.Readiness.Should().Be(ReviewReadiness.Ready, "a missing Requirements Traceability decision never blocks Task Alignment");
        alignment.Note.Should().Be("Recommended after Requirements Traceability, but can be run independently.");
        r.Capabilities.Single(c => c.Id == "implementation-evidence").StatusLabel.Should().Be("Needs setup: Source binding");
        r.Capabilities.Where(c => c.Section != ReviewSection.Runtime).Should().NotContain(c => c.MissingPrerequisites.Contains(ReviewNavigator.TargetEnvironment),
            "no document or source review needs a Target Environment");
        r.CoreManualReviews.Should().HaveCount(7);
        r.CoreManualReviews.Should().OnlyContain(c => c.Decision == ReviewDecisionState.NotReviewed);
    }

    [Fact]
    public async Task DocumentOnly_PartialPack_WorkflowStaysValid()
    {
        Documents(WorkspaceArtifactType.Specification, WorkspaceArtifactType.Tasks);
        _steps =
        [
            Review("ConstitutionExplorer", "Explorer", WorkflowStepStatus.NotApplicable, "Constitution"),
            Review("SpecificationExplorer", "Explorer", WorkflowStepStatus.Available, "Specification"),
            Review("PlanExplorer", "Explorer", WorkflowStepStatus.NotApplicable, "Plan"),
            Review("TaskExplorer", "Explorer", WorkflowStepStatus.Available, "Tasks"),
            Review("ImplementationReview", "Analysis", WorkflowStepStatus.Available, "Specification", "Tasks"),
        ];

        var r = await ReadinessAsync();

        r.Capabilities.Single(c => c.Id == "ConstitutionExplorer").Applicability.Should().Be(ReviewApplicabilityState.NotApplicable);
        r.Capabilities.Single(c => c.Id == "PlanExplorer").StatusLabel.Should().Be("Not applicable");
        r.Capabilities.Single(c => c.Id == "ImplementationReview").Readiness.Should().Be(ReviewReadiness.Ready, "no Plan is needed for Task Alignment");
        r.Capabilities.Single(c => c.Id == "implementation-evidence").Readiness.Should().Be(ReviewReadiness.WaitingForEvidence, "no source: neutral, not a failure");
        r.NextRecommendedAction!.Key.Should().Be("SpecificationExplorer");
    }

    [Fact]
    public async Task EvidenceChanged_IsNotReviewed_AndIsRecommendedAgain()
    {
        Documents(AllRoles);
        var spec = Review("SpecificationExplorer", "Explorer", WorkflowStepStatus.Stale, "Specification");
        spec.PreviousDecision = "Reviewed";
        _steps = [spec];

        var r = await ReadinessAsync();

        var capability = r.Capabilities.Single(c => c.Id == "SpecificationExplorer");
        capability.Decision.Should().Be(ReviewDecisionState.EvidenceChanged);
        capability.StatusLabel.Should().Be("Evidence changed — review again");
        r.Recommendation!.ReasonCode.Should().Be("EVIDENCE_CHANGED");
    }

    [Fact]
    public async Task HiddenFeatures_AreNeverRecommendedOrCounted()
    {
        Documents(AllRoles);
        PersonModuleCoreSteps();
        foreach (var step in _steps) step.Route = step.Key switch
        {
            "ConstitutionExplorer" => "constitution-explorer", "SpecificationExplorer" => "specification-explorer", "PlanExplorer" => "plan-explorer",
            "TaskExplorer" => "task-explorer", "DataModelExplorer" => "data-model-explorer", _ => step.Route,
        };
        var features = new FeatureVisibilityService();
        features.ApplyLocalFlags(new FeatureVisibilityDto { ConstitutionExplorer = false });

        var r = await ReadinessAsync(features);

        r.Steps.Should().NotContain(s => s.Key == "ConstitutionExplorer");
        r.Capabilities.Should().NotContain(c => c.Id == "ConstitutionExplorer");
        r.CoreManualReviews.Should().HaveCount(6);
        r.NextRecommendedAction!.Key.Should().NotBe("ConstitutionExplorer");
    }

    [Fact]
    public async Task ChangeTraceability_DisabledByDefault_IsNeitherOfferedNorQueriedNorAGap()
    {
        Documents(AllRoles);
        DocumentStepsApproved();
        Source(detected: [Nuget]);

        var disabled = await ReadinessAsync(new FeatureVisibilityService());
        disabled.ChangeProvenance.Should().Be(ChangeProvenanceState.Disabled);
        disabled.EvidenceBranches.Select(b => b.Key).Should().NotContain("change", "a disabled optional feature is not shown, not a warning and not a gap");
        disabled.ApplicableReviews.Should().NotContain(r => r.ReviewId == "change-traceability");
        disabled.RequiredReviewCount.Should().Be((await ReadinessAsync()).RequiredReviewCount, "Change Traceability never changes workflow completion");

        var enabled = new FeatureVisibilityService();
        enabled.ApplyLocalFlags(new FeatureVisibilityDto { ImplementationTraceability = true });
        var shown = await ReadinessAsync(enabled);
        shown.EvidenceBranches.Should().Contain(b => b.Key == "change" && !b.Ready, "enabled without Azure DevOps it is optional, never a blocker");
        shown.NextRecommendedAction?.Route.Should().NotBe(WorkflowReadinessService.ChangeTraceabilityRoute);
    }

    [Fact]
    public async Task DocumentReviewCategory_IsNotAWorkflowPrerequisite()
    {
        // Moving rows into Document Review must not make them workflow reviews: the sidebar category is navigation only.
        Documents(AllRoles);
        DocumentStepsApproved();
        Environment("https://m2lbdev.bufetat.no");
        Source(detected: [Nuget, AzurePipelines]);

        var r = await ReadinessAsync();

        r.ApplicableReviews.Select(x => x.ReviewId).Should().NotContain(
            ["generated-documentation-health", "documentation-drift", "change-traceability", "task-alignment"],
            "no generated docs in the session and no Azure DevOps: these optional reviews never appear by category");
        r.ApplicableReviews.Should().Contain(x => x.ReviewId == "quality-review" && x.Lane == "Specifications & Planning");
        r.ApplicableReviews.Should().Contain(x => x.ReviewId == "dependency-review" && x.Lane == "Verktøy", "source prerequisites unchanged; 2026-12-11 the tool sits under Verktøy");
        NavigationCatalog.Sections.SelectMany(s => s.Items)
            .Where(i => i.Route is "task-alignment" or "documentation-drift" or NavigationCatalog.GeneratedDocumentationHealthRoute)
            .Should().HaveCount(3).And.OnlyContain(i => i.ReviewId == null, "no applicability-driven workflow step is derived from these rows");
    }

    [Fact]
    public async Task SourceAndTarget_SourceAndRuntimeReviews_WithoutDocuments()
    {
        Environment("https://m2lbdev.bufetat.no");
        Source(detected: [Nuget, AzurePipelines]);

        var r = await ReadinessAsync();

        r.ApplicableReviews.Select(x => x.Lane).Distinct().Should().BeEquivalentTo(["Quality & Testing", "Verktøy"], "2026-12-11: the tools (Dependency Review included) are under Verktøy");
        r.ApplicableReviews.Should().NotContain(x => x.ReviewId == "quality-review", "no documents: no requirements to review");
        r.NextRecommendedAction!.Key.Should().Be(WorkflowPaths.ChoosePathKey, "source and runtime are both open paths; neither is forced");
        r.PathOf(WorkflowPathKind.Source)!.State.Should().Be(WorkflowPathState.Ready);
    }

    [Fact]
    public async Task AllThree_NextActionComesFromOpenReviewWork_NotFromInputSetup()
    {
        Documents(AllRoles);
        DocumentStepsOpen();
        Environment("https://m2lbdev.bufetat.no");
        Source(detected: [Nuget]);

        var r = await ReadinessAsync();
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.EstablishSourceBindingKey,
            "evidence owner present but unusable (source analyzed, pack unbound) outranks the next unreviewed document");

        DocumentStepsApproved();
        r = await ReadinessAsync();
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.EstablishSourceBindingKey);
        r.SourceBinding.Should().Be(SourceBindingState.NotEstablished);
        r.Inputs.All.Should().OnlyContain(i => i.Status == ProjectInputStatus.Ready);
    }

    [Fact]
    public async Task MultipleSpecifications_DocumentsNeedASelection_NotFiveCanonicalFiles()
    {
        var workspace = WorkspaceSnapshots.Loaded("Docs", "docs", "Docs", WorkspaceArtifactType.Specification);
        _workspace = workspace with { Roles = workspace.Roles.Select(r => r.Role == WorkspaceArtifactType.Specification ? WorkspaceSnapshots.Available(r.Role, 3) : r).ToList() };

        var r = await ReadinessAsync();

        r.Inputs.Documents.Status.Should().Be(ProjectInputStatus.NeedsAttention);
        r.Inputs.Documents.StatusLabel.Should().Be("Needs selection");
        r.Inputs.Documents.Facts.Should().Equal("Specification (3)");
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.ChooseArtifactsKey);
    }

    [Fact]
    public async Task ManualImportWithoutSampleProject_DocumentsAreAvailable_InTheManualWorkspace()
    {
        _workspace = WorkspaceSnapshots.Loaded("Unsaved workspace", null, null, WorkspaceArtifactType.Specification);
        DocumentStepsOpen();

        var r = await ReadinessAsync();

        r.Inputs.Documents.Status.Should().Be(ProjectInputStatus.Ready);
        r.Inputs.Documents.Detail.Should().Contain("manual workspace");
        r.Inputs.Documents.StatusLabel.Should().NotContain("Sample");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OutdatedSource_IsNeedsRefresh_NotAbsent_AndIsRecommended(bool outdatedCiCd, bool predatesInventory)
    {
        Documents(AllRoles);
        DocumentStepsOpen();
        Source(outdatedCiCd, predatesInventory, Nuget);

        var r = await ReadinessAsync();

        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.NeedsAttention);
        r.Inputs.Source.StatusLabel.Should().Be("Needs refresh");
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.RefreshSourceKey);
        r.NextRecommendedAction.Route.Should().Be("source-analysis");
    }

    [Theory]
    [InlineData(null, "No application URL")]
    [InlineData("https://example-qa.local", "Placeholder URL")]
    public async Task PartialTarget_IsDistinctFromAbsent_AndIsFinishedBeforeRuntimeReviews(string? url, string label)
    {
        Environment(url);
        NoSourceYet();

        var r = await ReadinessAsync();

        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Partial);
        r.Inputs.Target.StatusLabel.Should().Be(label);
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.CompleteTargetKey);
        r.NextRecommendedAction.Route.Should().Be(NavigationCatalog.TargetEnvironmentsRoute);
    }

    [Fact]
    public async Task PartialTarget_DoesNotBlockADocumentOnlyPath()
    {
        Documents(AllRoles);
        DocumentStepsApproved();
        Environment("https://example-qa.local");
        NoSourceYet();

        var r = await ReadinessAsync();

        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.OpenReviewKeyPrefix + "quality-review",
            "the target is only finished first when the next review needs it");
    }

    [Fact]
    public async Task UnsupportedSourceTechnology_SourceIsStillProvided()
    {
        Source(detected: [("lang.java", Capability.SourceCode)]);

        var r = await ReadinessAsync();

        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Ready, "an unsupported technology is a tool limitation, not a missing source");
        r.IsOnboarding.Should().BeFalse();
    }

    [Fact]
    public async Task ConfiguredTarget_DoesNotForceReviewsThatDoNotApply()
    {
        Environment("https://m2lbdev.bufetat.no");
        Source(detected: [Nuget]);

        var r = await ReadinessAsync();

        r.ApplicableReviews.Should().NotContain(x => x.ReviewId == "integration-quality-review", "no integrations are configured");
        r.ApplicableReviews.Should().NotContain(x => x.ReviewId == "security-classification-review", "the extension is not enabled");
    }

    [Fact]
    public void InputCompleteness_IsNeverAScore()
    {
        typeof(ProjectInputs).GetProperties().Select(p => p.PropertyType).Should().NotContain([typeof(int), typeof(double), typeof(int?), typeof(double?)]);
    }

    [Fact]
    public async Task ApplicabilityChange_ThatRereadsReadiness_DoesNotLoop()
    {
        var projection = WorkspaceSnapshots.Projection(_workspace);
        var contexts = new Mock<IFrontendAnalysisContextFactory>();
        contexts.Setup(c => c.GetActiveContextAsync()).ReturnsAsync(new FrontendAnalysisContext { ActiveTargetError = "No active Target Environment" });
        var applicability = new ProjectApplicabilityState(Mock.Of<ITechnologyCoverageApiService>(), contexts.Object, projection.Object, _settings.Object);
        var service = new WorkflowReadinessService(projection.Object, applicability, _workflowApi.Object, NullLogger<WorkflowReadinessService>.Instance);
        var rereads = 0;
        // A page re-reads readiness on every change; the refresh it triggers completes synchronously here.
        service.ReadinessChanged += () => { if (++rereads < 50) service.GetReadinessAsync().GetAwaiter().GetResult(); };

        await service.GetReadinessAsync();

        rereads.Should().Be(1, "the first load publishes once; re-reading during that publish does not refresh again");
    }

    // ── Reactivity: the open workflow follows source, target and workspace changes without navigation ──────────────────

    [Fact]
    public async Task SourceAnalyzed_WhileWorkflowIsOpen_SourceCardAndRecommendationUpdateImmediately()
    {
        Environment(null);
        NoSourceYet();
        var (service, applicability) = Create();
        (await service.GetReadinessAsync()).Inputs.Source.Status.Should().Be(ProjectInputStatus.Absent);
        var changed = 0;
        service.ReadinessChanged += () => changed++;

        Source(detected: [Nuget]);
        await applicability.RefreshAsync(); // what Source Analysis does after a snapshot is analyzed or reselected

        changed.Should().Be(1, "the open page is told to re-read once");
        var r = await service.GetReadinessAsync();
        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Ready);
        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Partial, "the source lives in an environment without an application URL");
        r.NextRecommendedAction!.Key.Should().Be(WorkflowPaths.ChoosePathKey);
        r.PathOf(WorkflowPathKind.Source)!.State.Should().Be(WorkflowPathState.Ready);
    }

    [Fact]
    public async Task SourceBecomesOutdated_WhileWorkflowIsOpen_ShowsNeedsRefreshImmediately()
    {
        Source(detected: [Nuget]);
        var (service, applicability) = Create();
        (await service.GetReadinessAsync()).Inputs.Source.Status.Should().Be(ProjectInputStatus.Ready);

        Source(outdatedCiCd: true, detected: [Nuget]);
        await applicability.RefreshAsync();

        var r = await service.GetReadinessAsync();
        r.Inputs.Source.StatusLabel.Should().Be("Needs refresh");
        r.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.RefreshSourceKey);
    }

    [Fact]
    public async Task TargetSaved_WhileWorkflowIsOpen_TargetCardAndRecommendationUpdateImmediately()
    {
        Environment("https://example-qa.local");
        NoSourceYet();
        var (service, _) = Create();
        var before = await service.GetReadinessAsync();
        before.Inputs.Target.StatusLabel.Should().Be("Placeholder URL");
        before.NextRecommendedAction!.Key.Should().Be(WorkflowReadinessService.CompleteTargetKey);
        var changed = 0;
        service.ReadinessChanged += () => changed++;

        _environment!.TargetUrl = "https://m2lbdev.bufetat.no";
        TargetEnvironmentsSaved();

        changed.Should().Be(1);
        var r = await service.GetReadinessAsync();
        r.Inputs.Target.Status.Should().Be(ProjectInputStatus.Ready);
        r.Inputs.Target.Facts.Should().Contain("m2lbdev.bufetat.no");
        r.NextRecommendedAction!.Key.Should().StartWith(WorkflowReadinessService.OpenReviewKeyPrefix);
    }

    [Fact]
    public async Task ActiveEnvironmentSwitched_SourceAndTargetFollowTheNewEnvironment()
    {
        Environment("https://m2lbdev.bufetat.no");
        Source(detected: [Nuget]);
        var (service, _) = Create();
        (await service.GetReadinessAsync()).Inputs.Source.Facts.Should().Contain("M2LB_2_.zip");

        _environment = new FrontendAnalysisProfile { Id = "env-qa", Name = "QA", TargetUrl = "https://m2lbqa.bufetat.no" };
        _coverage = new ProjectTechnologyCoverage { EnvironmentId = "env-qa" };
        TargetEnvironmentsSaved();

        var r = await service.GetReadinessAsync();
        r.Inputs.Target.Facts.Should().Equal("QA", "m2lbqa.bufetat.no");
        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Absent, "the QA environment has no snapshot: nothing of DEV's source remains");
        r.Inputs.Source.Facts.Should().NotContain("M2LB_2_.zip");
    }

    [Fact]
    public async Task Reset_WhileWorkflowIsOpen_ReturnsToTheEmptyThreeInputState()
    {
        Documents(AllRoles);
        Environment("https://m2lbdev.bufetat.no");
        Source(detected: [Nuget]);
        var (service, _) = Create();
        (await service.GetReadinessAsync()).Inputs.All.Should().OnlyContain(i => i.IsProvided);

        // Reset Local Data: the workspace is cleared and the Target Environments go back to the seed (no active one).
        _workspace = CurrentWorkspaceSnapshot.None();
        _projection.Raise(p => p.Changed += null);
        _environment = null;
        _coverage = null;
        TargetEnvironmentsSaved();

        var r = await service.GetReadinessAsync();
        r.Inputs.All.Should().OnlyContain(i => i.Status == ProjectInputStatus.Absent);
        r.NextRecommendedAction!.Title.Should().Be("Start with one of these");
    }

    [Fact]
    public async Task RapidChanges_SettleOnTheLastState_WithoutRecursion()
    {
        Environment(null);
        NoSourceYet();
        var (service, _) = Create();
        await service.GetReadinessAsync();
        var changed = 0;
        // Like the page: every change re-reads readiness.
        service.ReadinessChanged += () => { changed++; service.GetReadinessAsync().GetAwaiter().GetResult(); };

        foreach (var url in new[] { "https://a.example.org", "", "https://example-dev.local", "https://final.example.org" })
        {
            _environment!.TargetUrl = url;
            TargetEnvironmentsSaved();
        }
        Source(detected: [Nuget]);
        TargetEnvironmentsSaved();

        changed.Should().Be(5, "one re-read per change, no re-entrant refresh loop");
        var r = await service.GetReadinessAsync();
        r.Inputs.Target.Facts.Should().Contain("final.example.org");
        r.Inputs.Source.Status.Should().Be(ProjectInputStatus.Ready);
    }

    [Fact]
    public async Task Disposed_ServicesStopListening()
    {
        Environment("https://m2lbdev.bufetat.no");
        NoSourceYet();
        var (service, applicability) = Create();
        await service.GetReadinessAsync();
        var changed = 0;
        service.ReadinessChanged += () => changed++;

        applicability.Dispose();
        service.Dispose();
        TargetEnvironmentsSaved();
        _projection.Raise(p => p.Changed += null);

        changed.Should().Be(0);
    }

    [Fact]
    public async Task UnavailableFeature_IsNeverRecommended_EvenWhenItsReviewIsApplicable()
    {
        Source(detected: [Nuget, AzurePipelines, ("cloud.azure", Capability.CloudHosted)]);

        var r = await ReadinessAsync();

        r.ApplicableReviews.Should().NotContain(x => x.ReviewId == "azure-environment", "Azure Environment Analysis is unavailable as a product capability");
        r.NextRecommendedAction!.Key.Should().NotContain("azure");
        r.ApplicableReviews.Select(x => x.ReviewId).Should().Contain("dependency-review", "unrelated readiness is not blocked");
    }
}
