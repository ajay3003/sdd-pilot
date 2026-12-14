using System.Globalization;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.MessagingReview;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using BirkNext.Resilience;
using BirkNext.SourceDomains;
using Microsoft.Extensions.Caching.Memory;

namespace BirkNext.Api.Services.Resilience;

/// <summary>
/// 2026-12-14: the Messaging layer of the Resilience overview, from Messaging Review. It builds the snapshot's messaging review with the same
/// builder (and the same cache entry) as <see cref="MessagingReviewService"/>, takes Messaging Review's resilience facts
/// (<see cref="MessagingResilienceFacts.From"/>: per endpoint and per handler without one, the handler's own policy winning) and maps each to a
/// <see cref="ResilienceFact"/>: retries and cooldowns, dead-letter, outbox, timeout and file:line. Declared in source only; nothing is called.
/// Terraform is not read here (the resilience facts come from code alone). Production is never shown: a fact whose queue or topic name, or
/// whose settings file, may belong to production is left out, and the layer's note says how many.
/// </summary>
public sealed partial class MessagingResilienceFactSource(IMemoryCache? cache = null) : IResilienceFactSource
{
    public const string NoSnapshot = "No Source Analysis snapshot is selected.";
    public const string NothingFound = "No messaging framework was found in this source.";
    public const string NoEndpoints = "Messaging Review found no endpoints or handlers in this source.";
    public const string Unbounded = "retries without a limit";
    public const string NotParsed = "as written in source, not a fixed duration";

    public ResilienceLayer Layer => ResilienceLayer.Messaging;

    /// <summary>The link to Messaging Review. The page turns it off when Messaging Review is hidden in Feature Visibility.</summary>
    public static ResilienceToolLink Tool => new("Messaging Review", "messaging-review", true);

    public ResilienceFactSet Read(IqrSourceSnapshot? snapshot)
    {
        if (snapshot is null) return new(Layer, ResilienceSourceState.NotAnalysed, NoSnapshot, [], Tool);
        return FromReview(Review(snapshot));
    }

    private MessagingReviewResult Review(IqrSourceSnapshot snapshot)
    {
        if (cache is null) return MessagingReviewBuilder.Build(snapshot);
        var key = MessagingReviewService.ReviewCacheKey(snapshot.Id, null);
        if (cache.TryGetValue(key, out MessagingReviewResult? cached) && cached is not null) return cached;
        var result = MessagingReviewBuilder.Build(snapshot);
        cache.Set(key, result, TimeSpan.FromMinutes(30));
        return result;
    }

    /// <summary>One messaging review as the Messaging layer: its state, and every resilience fact mapped, production left out.</summary>
    public static ResilienceFactSet FromReview(MessagingReviewResult review)
    {
        var reason = review.StateReason ?? review.Title;
        switch (review.State)
        {
            case MessagingReviewText.NeedsReanalysis: return new(ResilienceLayer.Messaging, ResilienceSourceState.NotAnalysed, reason, [], Tool);
            case MessagingReviewText.NoMessaging: return new(ResilienceLayer.Messaging, ResilienceSourceState.NothingFound, NothingFound, [], Tool, Limitations: review.Limitations);
            case MessagingReviewText.NotReviewed: return new(ResilienceLayer.Messaging, ResilienceSourceState.NotAvailable, reason, [], Tool, Limitations: review.Limitations);
        }
        var set = MessagingResilienceFacts.From(review);
        var listeners = review.Endpoints.Where(e => e.Direction == MessagingDirection.Listen).ToList();
        var facts = new List<ResilienceFact>();
        var hidden = 0;
        foreach (var f in set.Facts)
        {
            if (MayBeProduction(f)) { hidden++; continue; }
            var sender = review.Endpoints.FirstOrDefault(e => e.Direction == MessagingDirection.Send && e.Service == f.Service && e.Name == f.Endpoint);
            var receiver = sender is null ? null
                : listeners.FirstOrDefault(l => l.Service != f.Service && (l.EntityName ?? l.Name) == (sender.EntityName ?? sender.Name))?.Service;
            facts.Add(Map(f, receiver));
        }
        // The overview's ProductionHidden counts environment files; endpoints left out are said in the note and the limitations instead.
        var hiddenNote = hidden == 0 ? null : HiddenNote(hidden);
        List<string> limitations = [MessagingResilienceFactSet.DeclaredBasis, .. review.Limitations.Where(l => l != MessagingResilienceFactSet.DeclaredBasis)];
        if (hiddenNote is not null) limitations.Add(hiddenNote);
        return new(ResilienceLayer.Messaging, facts.Count == 0 ? ResilienceSourceState.NothingFound : ResilienceSourceState.Reviewed,
            facts.Count == 0 ? (hiddenNote is null ? NoEndpoints : $"{NoEndpoints} {hiddenNote}") : hiddenNote, facts, Tool, null, 0, limitations);
    }

    public static string HiddenNote(int count) => count == 1
        ? "1 messaging endpoint left out because it may belong to production."
        : $"{count} messaging endpoints left out because they may belong to production.";

    /// <summary>A queue or topic name, or a settings file it comes from (appsettings.Production.json, prod.tfvars), that may belong to production
    /// (the Infrastructure rule). A handler's class name is not an environment, so «handler …» facts are judged by their settings files only.</summary>
    public static bool MayBeProduction(MessagingResilienceFact f) =>
        (f.Kind != "Handler" && InfrastructureProduction.Marked(f.Endpoint)) || f.Evidence.Any(e => SettingsFile(e.File) && InfrastructureProduction.Marked(System.IO.Path.GetFileName(e.File)));

    private static bool SettingsFile(string file) =>
        file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".tfvars", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);

    /// <summary>One Messaging Review fact as a Messaging-layer <see cref="ResilienceFact"/> (the same in every environment: «*»).</summary>
    /// <param name="receiver">The service that listens on what this endpoint sends to, when another service of the source does.</param>
    public static ResilienceFact Map(MessagingResilienceFact f, string? receiver = null)
    {
        var gaps = new List<ResilienceGap>();
        var notes = new List<string>();

        int? retries = null;
        if (f.Unbounded) gaps.Add(new(ResilienceAspect.Retries, Unbounded));
        else if (f.MaxAttempts is { } max) retries = Math.Max(0, max - 1);
        else gaps.Add(new(ResilienceAspect.Retries, f.Configured ? $"{MessagingReviewText.DefaultPolicy} (the rule does not limit the tries)" : $"Wolverine's {MessagingReviewText.DefaultPolicy}"));

        ResilienceBackoff? backoff = null;
        if (f.Cooldowns.Count > 0)
        {
            var delays = f.Cooldowns.Select(Duration).ToList();
            if (delays.All(d => d is not null)) backoff = new(ResilienceBackoffKind.Explicit, null, Delays: [.. delays.Select(d => d!.Value)]);
            else gaps.Add(new(ResilienceAspect.Backoff, $"cooldowns {string.Join(", ", f.Cooldowns)}: {NotParsed}"));
        }

        string? deadLetter = null, fallback = null;
        switch (f.DeadLetter)
        {
            case MessagingReviewText.DeadLetterQueue: deadLetter = "the dead-letter queue"; break;
            case "Discarded": fallback = "the message is discarded after the last try"; break;
            case "Requeued": fallback = "the message is put back on the queue"; break;
            default: gaps.Add(new(ResilienceAspect.Fallback, f.DeadLetter is { Length: > 0 } d ? d : MessagingReviewText.DefaultPolicy)); break;
        }

        if (f.Outbox is { Length: > 0 } outbox && outbox != "Not applicable") notes.Add($"Outbox: {outbox}");

        TimeSpan? attempt = null, total = null;
        if (f.Timeout is { Length: > 0 } timeout)
        {
            // A sender's timeout is the message's expiration (DeliverWithin, TimeToLive); a listener's or handler's bounds one try of the handler.
            var send = f.Direction == nameof(MessagingDirection.Send);
            if (Duration(timeout) is { } t) { if (send) total = t; else attempt = t; }
            else gaps.Add(new(send ? ResilienceAspect.TotalTimeout : ResilienceAspect.AttemptTimeout, $"{timeout}: {NotParsed}"));
            notes.Add(send ? $"The message expires after {timeout}." : $"Each handler try stops after {timeout}.");
        }

        return new ResilienceFact
        {
            Layer = ResilienceLayer.Messaging,
            Service = f.Service,
            Dependency = f.Endpoint,
            DependencyService = receiver,
            Mechanism = Mechanism(f),
            Environment = "*",
            AttemptTimeout = attempt,
            TotalTimeout = total,
            Retries = retries,
            Backoff = backoff,
            DeadLetter = deadLetter,
            Fallback = fallback,
            Gaps = gaps,
            Notes = notes,
            Evidence = [.. f.Evidence.Where(e => e.File.Length > 0).Select(e => new ResilienceEvidence(e.File, e.Line, e.Note ?? MessagingResilienceFact.SourceTool))],
        };
    }

    private static string Mechanism(MessagingResilienceFact f)
    {
        var kind = f.Kind switch { "LocalQueue" => "local queue", "Handler" => "handler", _ => f.Kind.ToLowerInvariant() };
        return f.Direction switch
        {
            nameof(MessagingDirection.Send) => $"{f.Framework} sender to {kind} «{f.Endpoint}»",
            nameof(MessagingDirection.Listen) => $"{f.Framework} listener on {kind} «{f.Endpoint}»",
            _ => $"{f.Framework} {f.Endpoint}",
        };
    }

    /// <summary>«100ms», «1s», «5m», «1h» as Messaging Review writes them; anything else is not a fixed duration (null).</summary>
    public static TimeSpan? Duration(string? text)
    {
        if (text is null || DurationPattern().Match(text.Trim()) is not { Success: true } m) return null;
        var value = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        return m.Groups[2].Value switch
        {
            "ms" => TimeSpan.FromMilliseconds(value),
            "s" => TimeSpan.FromSeconds(value),
            "m" => TimeSpan.FromMinutes(value),
            _ => TimeSpan.FromHours(value),
        };
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)(ms|s|m|h)$")]
    private static partial Regex DurationPattern();
}
