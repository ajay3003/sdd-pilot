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

    private async Task<IqrSourceSnapshot?> SnapshotAsync(Guid? snapshotId, CancellationToken ct)
    {
        var list = await sources.ListAsync("", ct);
        return snapshotId is { } id ? list.FirstOrDefault(s => s.Id == id) ?? await sources.ResolveAsync("", id, ct) : Default(list);
    }

    public async Task<InfraReviewResult> ReviewAsync(InfraReviewRequest request, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new() { State = InfraReviewStates.NoSource, StateReason = ReviewSourceEvidenceProvider.Disabled };
        var snapshot = await SnapshotAsync(request.SnapshotId, ct);
        if (snapshot is null)
            return new()
            {
                State = InfraReviewStates.NoSource,
                StateReason = request.SnapshotId is null ? "No source is imported yet. Import the project with its Terraform in Prosjektkilder." : "The chosen snapshot is not available; nothing is substituted.",
            };
        return Review(snapshot, request.Targets);
    }

    /// <summary>The review of one snapshot (pure): production removed from the whole evidence first, then the rules.</summary>
    public static InfraReviewResult Review(IqrSourceSnapshot snapshot, IReadOnlyList<InfraTargetInput>? targets)
    {
        var domains = InfrastructureProduction.Hide(snapshot.EvidenceDomains);
        var result = InfrastructureReviewRules.Build(domains?.Infrastructure, domains?.Configuration, targets);
        return result with { SnapshotId = snapshot.Id, ArchiveName = snapshot.Archive.FileName, AnalyzedAt = snapshot.AnalyzedAt };
    }

    public async Task<InfrastructureEvidence?> EvidenceAsync(Guid? snapshotId, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return null;
        var snapshot = await SnapshotAsync(snapshotId, ct);
        return snapshot is not null && HasTerraform(snapshot) ? InfrastructureProduction.Hide(snapshot.EvidenceDomains!.Infrastructure) : null;
    }
}
