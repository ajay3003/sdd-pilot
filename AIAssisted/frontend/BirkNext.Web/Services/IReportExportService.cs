using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

public interface IReportExportService
{
    string ExportQualityReview(QualityReviewReport report, string? projectName);
    string ExportFrontendQualityReview(FrontendQualityReviewReport report, string? projectName);
    string ExportApiReview(BirkNext.ApiReview.ApiReviewReport report, string? projectName);
    /// <summary>API Quality Review export including the latest safe-fuzzing run of the same Target Environment.</summary>
    string ExportApiReview(BirkNext.ApiReview.ApiReviewReport report, string? projectName, BirkNext.ApiReview.ApiFuzzingReport? fuzzing) => ExportApiReview(report, projectName);
    /// <summary>API Quality Review export with the "Seen in real use" verdicts on calls captured while a tester used the app.</summary>
    string ExportApiReview(BirkNext.ApiReview.ApiReviewReport report, string? projectName, BirkNext.ApiReview.ApiFuzzingReport? fuzzing, SeenInRealUse.Report? seen) =>
        ExportApiReview(report, projectName, fuzzing);
    /// <summary>"Seen in real use" on its own, without a review run.</summary>
    string ExportSeenInRealUse(SeenInRealUse.Report report, string? projectName) => throw new NotSupportedException();
    string ExportApiFuzzing(BirkNext.ApiReview.ApiFuzzingReport run, string? projectName) => throw new NotSupportedException();
    string ExportApiAuthorization(BirkNext.RuntimeSecurity.AuthorizationRunReport run, string? projectName) => throw new NotSupportedException();
    string ExportIntegrationReview(BirkNext.Integrations.IntegrationReviewResult result, string? projectName);
    string ExportActiveEventRun(BirkNext.Integrations.ActiveEventRunResult run, string? projectName) => throw new NotSupportedException();
    string ExportIntegrationJourneys(BirkNext.Integrations.IntegrationJourneyPackView pack, BirkNext.Integrations.ArchitectureRuleReport? rules,
        IReadOnlyList<BirkNext.Integrations.IntegrationJourneyRunSummary> history, string? projectName) => throw new NotSupportedException();
    string ExportMessageVerification(BirkNext.Integrations.IntegrationJourneyRun run, string? projectName) => throw new NotSupportedException();
    string ExportSourceArchitecture(BirkNext.SourceArchitecture.ArchitectureSnapshot snapshot) => throw new NotSupportedException();
    string ExportDependencyReview(BirkNext.Dependencies.DependencyReviewResult result);
    string ExportDependencyHealth(BirkNext.Dependencies.DependencyHealthRun run);
    string ExportScimCheck(BirkNext.Integrations.ScimEvidenceCheck check);
    string ExportClassificationReview(BirkNext.Integrations.ClassificationReviewResult result);
    string ExportPipelineReview(BirkNext.PipelineReview.PipelineReviewResult result) => throw new NotSupportedException();
    string ExportPerformanceReview(WasmPerformanceReviewReport report, string? projectName);
    string ExportArtifactTraceability(ArtifactTraceabilityReport report, string? projectName, TraceabilityExportProvenance? provenance = null);
    string ExportImplementationReview(AlignmentReport report, string? projectName, TaskAlignmentSnapshot? snapshot = null, TaskAlignmentCurrentness currentness = TaskAlignmentCurrentness.Current);
    string ExportDataModel(DataModelDocument document, string? projectName, string? layerLabel = null);
    string ExportDashboardSummary(
        string? projectName,
        ArtifactTraceabilityReport? traceability,
        ConstitutionComplianceReport? compliance,
        QaAuditReport? audit,
        DeliveryReadinessReport? delivery,
        QAReadinessReport? readiness,
        WasmPerformanceReviewReport? performance,
        BirkNext.Integrations.IntegrationReviewResult? integrationQuality);
}
