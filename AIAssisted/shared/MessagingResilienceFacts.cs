namespace BirkNext.MessagingReview;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-14: SHARED CONTRACT — the resilience facts Messaging Review gives the «Resilience overview»: per service and messaging endpoint (or
// handler), the declared retry count, cooldowns, dead-letter, outbox and timeout, each with file:line. Declared in source; never observed. The
// Resilience overview has its own ResilienceContracts.cs and adapts from this record (kept in its own file so the two jobs never write the same
// file). Pure: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>One messaging endpoint's or handler's declared resilience.</summary>
/// <param name="Service">The service (application) the endpoint belongs to.</param>
/// <param name="Endpoint">The queue, topic/subscription or local queue; for a handler without its own endpoint, «handler Class.Method».</param>
/// <param name="Kind">«Queue», «Topic», «Subscription», «LocalQueue» or «Handler».</param>
/// <param name="Direction">«Send», «Listen» or «Handle».</param>
/// <param name="Framework">«Wolverine» (the only reviewed framework today).</param>
/// <param name="MaxAttempts">Every try including the first; null = not configured here (the framework's default applies).</param>
/// <param name="Unbounded">Retries without a limit.</param>
/// <param name="Cooldowns">The delays between tries, as written («100ms», «2s»).</param>
/// <param name="DeadLetter">«Dead-letter queue», «Discarded», «Requeued» or «default policy, not configured here».</param>
/// <param name="Outbox">«Transactional outbox», «Durable outbox», «No outbox» or «Not applicable» (a listener).</param>
/// <param name="Timeout">Execution timeout or message expiration as written; null when none is declared.</param>
/// <param name="Configured">True when source declares a policy for it (handler, endpoint or service).</param>
/// <param name="Evidence">file:line of every declaration the fact comes from.</param>
public sealed record MessagingResilienceFact(
    string Service,
    string Endpoint,
    string Kind,
    string Direction,
    string Framework,
    int? MaxAttempts,
    bool Unbounded,
    IReadOnlyList<string> Cooldowns,
    string DeadLetter,
    string Outbox,
    string? Timeout,
    bool Configured,
    IReadOnlyList<MessagingEvidenceRef> Evidence)
{
    /// <summary>Where the fact comes from (for the overview's «Source» column).</summary>
    public const string SourceTool = "Messaging Review";
}

/// <summary>The resilience facts of one reviewed snapshot (null-safe: an unreviewed snapshot gives none).</summary>
public sealed record MessagingResilienceFactSet(Guid? SourceSnapshotId, string? ArchiveName, DateTimeOffset? SourceAnalyzedAt, IReadOnlyList<MessagingResilienceFact> Facts, string Basis)
{
    public const string DeclaredBasis = "Declared in source (Messaging Review); never observed at run time.";
}

public static class MessagingResilienceFacts
{
    /// <summary>Per endpoint (listeners and senders) and per handler that has no listener of its own: the effective declared policy.</summary>
    public static MessagingResilienceFactSet From(MessagingReviewResult? review)
    {
        if (review is null || review.State != MessagingReviewText.Reviewed) return new(review?.SourceSnapshotId, review?.ArchiveName, review?.SourceAnalyzedAt, [], MessagingResilienceFactSet.DeclaredBasis);
        var facts = new List<MessagingResilienceFact>();
        foreach (var e in review.Endpoints)
        {
            var handlers = review.Handlers.Where(h => h.Service == e.Service && h.Endpoint == e.Id).ToList();
            // The handler's own rules win (as in Wolverine), then the endpoint's or service's, then any configured handler policy.
            var policy = handlers.Select(h => h.Policy).FirstOrDefault(p => p.Configured && p.Basis == "handler")
                ?? (e.Policy is { Configured: true } ? e.Policy : null)
                ?? handlers.Select(h => h.Policy).FirstOrDefault(p => p.Configured)
                ?? e.Policy ?? handlers.Select(h => h.Policy).FirstOrDefault() ?? new EffectiveMessagingPolicy();
            var outbox = e.Direction == MessagingDirection.Listen ? "Not applicable"
                : e.DurableOutbox ? "Durable outbox"
                : review.Durability.TryGetValue(e.Service, out var d) && d.Outbox ? (d.DurableOutboxAll ? "Durable outbox" : "Transactional outbox") : "No outbox";
            var timeout = e.Expiration ?? handlers.Select(h => h.Timeout).FirstOrDefault(t => t is not null);
            facts.Add(new(e.Service, e.Name, e.Type.ToString(), e.Direction.ToString(), "Wolverine", policy.MaxAttempts, policy.Unbounded, policy.Cooldowns, policy.AfterFailures,
                outbox, timeout, policy.Configured, [e.Evidence, .. policy.Rules.Select(r => r.Evidence)]));
        }
        foreach (var h in review.Handlers.Where(h => h.Endpoint is null))
            facts.Add(new(h.Service, $"handler {h.Name}", "Handler", "Handle", "Wolverine", h.Policy.MaxAttempts, h.Policy.Unbounded, h.Policy.Cooldowns, h.Policy.AfterFailures,
                h.Outbox, h.Timeout, h.Policy.Configured, [h.Evidence, .. h.Policy.Rules.Select(r => r.Evidence)]));
        return new(review.SourceSnapshotId, review.ArchiveName, review.SourceAnalyzedAt, facts, MessagingResilienceFactSet.DeclaredBasis);
    }
}
