using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using Microsoft.Extensions.Caching.Memory;

namespace BirkNext.Api.Services.MessagingReview;

public interface IMessagingReviewService
{
    Task<MessagingReviewSources> SourcesAsync(CancellationToken ct = default);
    /// <summary>The review of exactly <paramref name="snapshotId"/> (never substituted), or of the newest snapshot with messaging when null.</summary>
    Task<MessagingReviewResult?> ReviewAsync(Guid? snapshotId, Guid? infrastructureSnapshotId = null, CancellationToken ct = default);
    /// <summary>What changed since the previous import of the same source (same repository or archive name), or null when there is none.</summary>
    Task<MessagingReviewComparison?> ChangesAsync(Guid snapshotId, CancellationToken ct = default);
    Task<MessagingReviewComparison?> CompareAsync(Guid previousSnapshotId, Guid currentSnapshotId, CancellationToken ct = default);
    /// <summary>Runs the stand-in checks for a reviewed snapshot (local and in-process only) and keeps the run as the snapshot's latest.</summary>
    Task<MessagingCheckRun?> RunChecksAsync(Guid snapshotId, CancellationToken ct = default);
    /// <summary>The latest stand-in run of the snapshot (null = not run since the backend started).</summary>
    MessagingCheckRun? LatestRun(Guid snapshotId);
    /// <summary>The latest stand-in run of any snapshot (for the Story closure check).</summary>
    MessagingCheckRun? LatestRun();
    Task<MessagingResilienceFactSet> ResilienceFactsAsync(Guid? snapshotId, CancellationToken ct = default);
    Task<MessagingClosureAdvice> ClosureAdviceAsync(IEnumerable<string>? changedFiles, IEnumerable<string>? changedPackages, CancellationToken ct = default);
}

/// <summary>
/// Messaging Review over Source Analysis snapshots (the shared source-evidence provider — no upload, no parsing here). Reviews are derived and
/// deterministic, so they are cached by snapshot id + infrastructure snapshot + rules version, never by «latest». Stand-in runs are in-process
/// only: nothing here opens a network connection.
/// </summary>
public sealed class MessagingReviewService(IReviewSourceEvidenceProvider sources, IMemoryCache cache, TimeProvider? clock = null) : IMessagingReviewService
{
    private static readonly object LatestKey = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<MessagingReviewSources> SourcesAsync(CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new(false, [], null, null);
        var list = await sources.ListAsync("", ct);
        var items = list.Select(Source).ToList();
        var withMessaging = list.Where(HasMessaging).OrderByDescending(s => s.AnalyzedAt).Select(s => (Guid?)s.Id).FirstOrDefault();
        var withBus = list.Where(HasServiceBus).OrderByDescending(s => s.AnalyzedAt).Select(s => (Guid?)s.Id).FirstOrDefault();
        return new(true, items, withMessaging ?? items.Where(s => !s.HasMessagingEvidence).Select(s => (Guid?)s.Id).FirstOrDefault(), withBus);
    }

    private static bool HasMessaging(IqrSourceSnapshot s) => s.MessagingEvidence is { Frameworks.Count: > 0 };

    private static bool HasServiceBus(IqrSourceSnapshot s) => s.EvidenceDomains?.Infrastructure.Resources.Any(r => r.ResourceType.StartsWith("azurerm_servicebus_", StringComparison.Ordinal)) == true;

    private static MessagingReviewSource Source(IqrSourceSnapshot s) => new(s.Id, s.Archive.FileName, s.Archive.Sha256, s.AnalyzedAt, s.Repository?.DisplayName,
        s.MessagingEvidence is not null, s.MessagingEvidence?.Services.Sum(x => x.Handlers.Count) ?? 0,
        s.EvidenceDomains?.Infrastructure.Resources.Count(r => r.ResourceType.StartsWith("azurerm_servicebus_", StringComparison.Ordinal) && r.ResourceType != "azurerm_servicebus_namespace") ?? 0,
        s.MessagingEvidence is { } m ? MessagingReviewText.Title(m.Frameworks, m.Broker) : null);

    private async Task<IqrSourceSnapshot?> Resolve(Guid? snapshotId, CancellationToken ct)
    {
        if (!sources.SourceAnalysisEnabled) return null;
        if (snapshotId is { } id) return await sources.ResolveAsync("", id, ct);
        var list = await sources.ListAsync("", ct);
        return list.Where(HasMessaging).OrderByDescending(s => s.AnalyzedAt).FirstOrDefault() ?? list.OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();
    }

    public async Task<MessagingReviewResult?> ReviewAsync(Guid? snapshotId, Guid? infrastructureSnapshotId = null, CancellationToken ct = default)
    {
        if (await Resolve(snapshotId, ct) is not { } snapshot) return null;
        IqrSourceSnapshot? infrastructure = null;
        if (!HasServiceBus(snapshot))
        {
            infrastructure = infrastructureSnapshotId is { } infraId ? await sources.ResolveAsync("", infraId, ct)
                : (await sources.ListAsync("", ct)).Where(HasServiceBus).OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();
        }
        var key = ReviewCacheKey(snapshot.Id, infrastructure?.Id);
        if (cache.TryGetValue(key, out MessagingReviewResult? cached) && cached is not null) return cached;
        var result = MessagingReviewBuilder.Build(snapshot, infrastructure);
        cache.Set(key, result, TimeSpan.FromMinutes(30));
        return result;
    }

    /// <summary>The cache entry of one review (shared with the Resilience overview's Messaging layer: the same inputs give the same review).</summary>
    public static string ReviewCacheKey(Guid snapshotId, Guid? infrastructureSnapshotId) =>
        $"messaging-review:{snapshotId}:{infrastructureSnapshotId}:{MessagingReviewText.RulesVersion}";

    public async Task<MessagingReviewComparison?> ChangesAsync(Guid snapshotId, CancellationToken ct = default)
    {
        if (await Resolve(snapshotId, ct) is not { } current) return null;
        var previous = (await sources.ListAsync("", ct))
            .Where(s => s.Id != current.Id && s.AnalyzedAt < current.AnalyzedAt && s.MessagingEvidence is not null
                && (current.Repository?.DisplayName is { } repo ? s.Repository?.DisplayName == repo : s.Archive.FileName == current.Archive.FileName))
            .OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();
        return previous is null ? null : await CompareAsync(previous.Id, current.Id, ct);
    }

    public async Task<MessagingReviewComparison?> CompareAsync(Guid previousSnapshotId, Guid currentSnapshotId, CancellationToken ct = default)
    {
        var previous = await ReviewAsync(previousSnapshotId, null, ct);
        var current = await ReviewAsync(currentSnapshotId, null, ct);
        return previous is null || current is null ? null : MessagingReviewBuilder.Compare(previous, current);
    }

    public async Task<MessagingCheckRun?> RunChecksAsync(Guid snapshotId, CancellationToken ct = default)
    {
        if (await ReviewAsync(snapshotId, null, ct) is not { } review) return null;
        var run = MessagingStandInHarness.Run(review, _clock.GetUtcNow());
        cache.Set(RunKey(snapshotId), run, TimeSpan.FromDays(7));
        cache.Set(LatestKey, run, TimeSpan.FromDays(7));
        return run;
    }

    private static string RunKey(Guid snapshotId) => $"messaging-review-run:{snapshotId}:h{MessagingReviewText.HarnessVersion}";

    public MessagingCheckRun? LatestRun(Guid snapshotId) => cache.TryGetValue(RunKey(snapshotId), out MessagingCheckRun? run) ? run : null;

    public MessagingCheckRun? LatestRun() => cache.TryGetValue(LatestKey, out MessagingCheckRun? run) ? run : null;

    public async Task<MessagingResilienceFactSet> ResilienceFactsAsync(Guid? snapshotId, CancellationToken ct = default) =>
        MessagingResilienceFacts.From(await ReviewAsync(snapshotId, null, ct));

    public async Task<MessagingClosureAdvice> ClosureAdviceAsync(IEnumerable<string>? changedFiles, IEnumerable<string>? changedPackages, CancellationToken ct = default)
    {
        var review = await ReviewAsync(null, null, ct);
        var reviewed = review is { State: MessagingReviewText.Reviewed } ? review : null;
        var latest = reviewed is null ? LatestRun() : LatestRun(reviewed.SourceSnapshotId) ?? LatestRun();
        return MessagingClosureHook.Evaluate(changedFiles, changedPackages, reviewed, latest);
    }
}
