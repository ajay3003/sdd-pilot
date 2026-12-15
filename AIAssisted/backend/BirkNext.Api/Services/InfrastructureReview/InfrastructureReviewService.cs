using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.InfrastructureReview;

/// <summary>
/// 2026-12-14: Infrastructure Review (Verktøy). Reads the stored Source Analysis snapshot's Infrastructure and Configuration evidence — Terraform
/// is parsed only by Source Analysis — and lets <see cref="InfrastructureReviewRules"/> check it against the Target Environments the page sends.
/// No network: nothing is contacted. Production is removed before the rules run (and again by the rules, idempotent).
/// </summary>
public interface IInfrastructureReviewService
{
    Task<InfraReviewSources> SourcesAsync(CancellationToken ct = default);
    Task<InfraReviewResult> ReviewAsync(InfraReviewRequest request, CancellationToken ct = default);
    /// <summary>The Infrastructure evidence (production removed) of a snapshot, or of the newest one with Terraform; null when there is none.</summary>
    Task<InfrastructureEvidence?> EvidenceAsync(Guid? snapshotId, CancellationToken ct = default);
}

public sealed class InfrastructureReviewService(IReviewSourceEvidenceProvider sources) : IInfrastructureReviewService
{
    public static bool HasTerraform(IqrSourceSnapshot s) => s.EvidenceDomains?.Infrastructure is { } i && (i.Resources.Count > 0 || i.Variables.Count > 0);

    /// <summary>The newest snapshot with Terraform, else the newest one.</summary>
    public static IqrSourceSnapshot? Default(IReadOnlyList<IqrSourceSnapshot> list) =>
        list.Where(HasTerraform).MaxBy(s => s.AnalyzedAt) ?? list.MaxBy(s => s.AnalyzedAt);

    public async Task<InfraReviewSources> SourcesAsync(CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new(false, [], null);
        var list = await sources.ListAsync("", ct);
        return new(true, [.. list.Select(s => new InfraReviewSource(s.Id, s.Archive.FileName, s.AnalyzedAt, s.Repository?.DisplayName, HasTerraform(s)))], Default(list)?.Id);
    }

    private async Task<IqrSourceSnapshot?> SnapshotAsync(Guid? snapshotId, CancellationToken ct) => await SnapshotAsync(await sources.ListAsync("", ct), snapshotId, ct);

    private async Task<IqrSourceSnapshot?> SnapshotAsync(IReadOnlyList<IqrSourceSnapshot> list, Guid? snapshotId, CancellationToken ct) =>
        snapshotId is { } id ? list.FirstOrDefault(s => s.Id == id) ?? await sources.ResolveAsync("", id, ct) : Default(list);

    public async Task<InfraReviewResult> ReviewAsync(InfraReviewRequest request, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new() { State = InfraReviewStates.NoSource, StateReason = ReviewSourceEvidenceProvider.Disabled };
        var list = await sources.ListAsync("", ct);
        var snapshot = await SnapshotAsync(list, request.SnapshotId, ct);
        if (snapshot is null)
            return new()
            {
                State = InfraReviewStates.NoSource,
                StateReason = request.SnapshotId is null ? "No source is imported yet. Import the project with its Terraform in Prosjektkilder." : "The chosen snapshot is not available; nothing is substituted.",
            };
        return Review(snapshot, request.Targets, AlertSources(list));
    }

    /// <summary>
    /// 2026-12-15 (I-ALERT): the alert definitions of the analysed app repositories — the newest snapshot of each repository (alerts usually live in
    /// the app repository, the alert rules in a separate infrastructure repository). A snapshot analysed before alert files were read has null facts.
    /// </summary>
    public static IReadOnlyList<AlertDefinitionSource> AlertSources(IReadOnlyList<IqrSourceSnapshot> snapshots) =>
    [
        .. snapshots.Where(s => s.EvidenceDomains is not null)
            .GroupBy(s => s.Repository?.Key ?? s.Archive.FileName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(s => s.AnalyzedAt)!)
            .Select(s => new AlertDefinitionSource(s.Archive.FileName, s.EvidenceDomains!.AlertDefinitions)),
    ];

    /// <summary>The review of one snapshot (pure): production removed from the whole evidence first, then the rules.</summary>
    public static InfraReviewResult Review(IqrSourceSnapshot snapshot, IReadOnlyList<InfraTargetInput>? targets, IReadOnlyList<AlertDefinitionSource>? alerts = null)
    {
        var domains = InfrastructureProduction.Hide(snapshot.EvidenceDomains);
        var result = InfrastructureReviewRules.Build(domains?.Infrastructure, domains?.Configuration, targets, alerts);
        return result with { SnapshotId = snapshot.Id, ArchiveName = snapshot.Archive.FileName, AnalyzedAt = snapshot.AnalyzedAt };
    }

    public async Task<InfrastructureEvidence?> EvidenceAsync(Guid? snapshotId, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return null;
        var snapshot = await SnapshotAsync(snapshotId, ct);
        return snapshot is not null && HasTerraform(snapshot) ? InfrastructureProduction.Hide(snapshot.EvidenceDomains!.Infrastructure) : null;
    }
}
