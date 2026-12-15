using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Integrations;
using BirkNext.Resilience;

namespace BirkNext.Api.Services.Resilience;

public interface IResilienceReviewService
{
    Task<ResilienceReviewSources> SourcesAsync(string environmentId, CancellationToken ct = default);
    /// <summary>The layers of exactly <paramref name="snapshotId"/> (never substituted), or of the newest snapshot with HTTP resilience when null.</summary>
    Task<ResilienceReviewResult?> ReviewAsync(string environmentId, Guid? snapshotId, CancellationToken ct = default);
}

/// <summary>
/// 2026-12-14 (Resilience overview): reads a Source Analysis snapshot through every <see cref="IResilienceFactSource"/> (HTTP from the snapshot;
/// Messaging from Messaging Review; Gateway from Gateway Review; Infrastructure from Infrastructure Review, known gaps 2026-12-14). Read-only; nothing is called. Production never leaves: the HTTP source filters it
/// again, and every fact of every layer is checked once more here.
/// </summary>
public sealed class ResilienceReviewService(IReviewSourceEvidenceProvider sources, IEnumerable<IResilienceFactSource> layers) : IResilienceReviewService
{
    public async Task<ResilienceReviewSources> SourcesAsync(string environmentId, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new(false, [], null);
        var list = (await sources.ListAsync(environmentId, ct))
            .Select(s => new ResilienceSnapshotOption(s.Id, s.Archive.FileName, s.AnalyzedAt, s.Repository?.DisplayName, s.HttpResilienceEvidence is not null)).ToList();
        return new(true, list, list.Where(s => s.HttpRead).OrderByDescending(s => s.AnalyzedAt).Select(s => (Guid?)s.Id).FirstOrDefault()
            ?? list.OrderByDescending(s => s.AnalyzedAt).Select(s => (Guid?)s.Id).FirstOrDefault());
    }

    public async Task<ResilienceReviewResult?> ReviewAsync(string environmentId, Guid? snapshotId, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return null;
        IqrSourceSnapshot? snapshot = snapshotId is { } id
            ? await sources.ResolveAsync(environmentId, id, ct)
            : (await sources.ListAsync(environmentId, ct)).Where(s => s.HttpResilienceEvidence is not null).OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();
        if (snapshotId is not null && snapshot is null) return null;
        // Known gaps 2026-12-14: Terraform is usually its own import. The Infrastructure layer reads the chosen snapshot when it holds Terraform,
        // else the snapshot Infrastructure Review opens on (the newest with Terraform).
        var infrastructure = snapshot is not null && InfrastructureReview.InfrastructureReviewService.HasTerraform(snapshot) ? snapshot
            : (await sources.ListAsync("", ct)).Where(InfrastructureReview.InfrastructureReviewService.HasTerraform).MaxBy(s => s.AnalyzedAt);
        return Read(snapshot, layers, infrastructure);
    }

    /// <summary>Every layer of one snapshot, production removed from every fact. <paramref name="infrastructure"/>: the snapshot the Infrastructure
    /// layer reads (the same one when null).</summary>
    public static ResilienceReviewResult Read(IqrSourceSnapshot? snapshot, IEnumerable<IResilienceFactSource> layers, IqrSourceSnapshot? infrastructure = null)
    {
        var sets = layers.OrderBy(l => l.Layer).Select(l => l.Read(l.Layer == ResilienceLayer.Infrastructure ? infrastructure ?? snapshot : snapshot)).Select(set => set with
        {
            Facts = [.. set.Facts.Where(ResilienceProduction.Shown).Select(ResilienceProduction.WithoutProductionAddress)],
            Environments = set.Environments is null ? null : ResilienceProduction.Visible(set.Environments),
        }).ToList();
        return new(snapshot?.Id, snapshot?.Archive.FileName, snapshot?.AnalyzedAt, snapshot?.HttpResilienceEvidence?.Services ?? [], sets)
        {
            HealthDependencyEvidence = snapshot?.HealthDependencyEvidence ?? []
        };
    }
}
