using System.Text.Json.Serialization;
using BirkNext.Integrations;

namespace BirkNext.Resilience;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-14 (Resilience overview, «what happens when service X is slow or down?»): one input record for three layers.
//   Http      — HttpClient resilience between services (Microsoft.Extensions.Http.Resilience, Polly v7/v8, HttpClient.Timeout). BirkNext
//               reads it itself, during Source Analysis (HttpResilienceSourceAnalyzer), and stores it on the snapshot.
//   Gateway   — the reverse proxy's route timeouts, retries and health checks: Gateway Review's facts.
//   Messaging — per-endpoint retry, dead-letter and outbox: Messaging Review's facts (shared/MessagingResilienceFacts.cs).
//   Infrastructure — (known gaps 2026-12-14) what Terraform states: health probes per app (path, interval) and platform request timeouts
//               (Front Door, Application Gateway, API Management), from Infrastructure Review (InfrastructureResilienceFactSource). «Not stated
//               in Terraform» is a gap (a limit), never a pass. Nobody waits on a probe, so the layer is never part of a chain's worst case.
// Each layer reaches the overview through one small adapter, IResilienceFactSource. Messaging comes from Messaging Review
// (MessagingResilienceFactSource in the backend), Gateway from Gateway Review (GatewayResilienceFactSource, 2026-12-14); the stub below is
// what a BirkNext without Gateway Review would say, and what the overview falls back to when no gateway set is given. Every
// fact keeps file:line; values nobody configured are null («not configured here»), values BirkNext cannot see are a gap with the reason
// (standard handler defaults, configuration it cannot resolve). Production is never part of a fact set.
// Pure contracts: no I/O.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResilienceLayer { Gateway, Http, Messaging, Infrastructure }

/// <summary>One kind of setting a fact may carry (and a gap may name).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResilienceAspect { AttemptTimeout, TotalTimeout, Retries, Backoff, CircuitBreaker, Hedging, Fallback, HealthProbe }

/// <summary>How a layer's facts were obtained. Only <see cref="Reviewed"/> and <see cref="NothingFound"/> mean the layer was read.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResilienceSourceState { Reviewed, NothingFound, NotAnalysed, NotAvailable }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResilienceBackoffKind { Constant, Linear, Exponential, Explicit }

/// <summary>A fact's place in the source: a repository-relative file and a 1-based line (0 = the whole file).</summary>
public sealed record ResilienceEvidence(string File, int Line, string Fact)
{
    public string Text => Line > 0 ? $"{File}:{Line}" : File;
}

/// <summary>The wait between retries. <see cref="Delays"/> is set for an explicit list (Polly v7 sleep durations); otherwise
/// <see cref="Delay"/> is the base delay of the <see cref="Kind"/>. A null <see cref="Delay"/> is not known (a gap says why).</summary>
public sealed record ResilienceBackoff(ResilienceBackoffKind? Kind, TimeSpan? Delay, TimeSpan? MaxDelay = null, bool? Jitter = null, IReadOnlyList<TimeSpan>? Delays = null);

/// <summary>A circuit breaker: ratio based (Polly v8, the standard handler) or after N failures in a row (Polly v7).</summary>
public sealed record ResilienceCircuitBreaker(double? FailureRatio = null, int? MinimumThroughput = null, TimeSpan? SamplingDuration = null, TimeSpan? BreakDuration = null,
    int? ConsecutiveFailures = null);

/// <summary>Hedging: extra parallel attempts when the first is slow.</summary>
public sealed record ResilienceHedging(int? MaxHedgedAttempts, TimeSpan? Delay);

/// <summary>A value BirkNext cannot show, and why («standard handler default, not shown», «from configuration Resilience:MaxRetries, not set»).</summary>
public sealed record ResilienceGap(ResilienceAspect Aspect, string Reason);

/// <summary>
/// What one caller does when one dependency is slow or down, in one environment, as one layer configures it. Null = not configured here;
/// a <see cref="Gaps"/> entry = there is a value BirkNext cannot see. Retries do not count the first try.
/// </summary>
public sealed record ResilienceFact
{
    public ResilienceLayer Layer { get; init; }
    /// <summary>The caller («TjenesteService», «Proxy»).</summary>
    public string Service { get; init; } = "";
    /// <summary>What it calls, as shown («PersonService», or the client's name when it maps to no service of the source).</summary>
    public string Dependency { get; init; } = "";
    /// <summary>The service of the source the dependency maps to (by base address configuration key or host), or null.</summary>
    public string? DependencyService { get; init; }
    /// <summary>How it calls («HttpClient «PersonApi»», «route person-route», «endpoint person-events»).</summary>
    public string Mechanism { get; init; } = "";
    /// <summary>The environment the values belong to («QA», «Default» = the base configuration); «*» = the same in every environment.</summary>
    public string Environment { get; init; } = "Default";
    /// <summary>The configuration key that holds the base address («PersonApi:BaseUrl»), when known.</summary>
    public string? AddressKey { get; init; }
    /// <summary>The base address in this environment (never a production one).</summary>
    public string? Address { get; init; }
    public TimeSpan? AttemptTimeout { get; init; }
    public TimeSpan? TotalTimeout { get; init; }
    /// <summary>HttpClient.Timeout: it covers the whole call, retries included.</summary>
    public TimeSpan? ClientTimeout { get; init; }
    public int? Retries { get; init; }
    public ResilienceBackoff? Backoff { get; init; }
    public ResilienceCircuitBreaker? CircuitBreaker { get; init; }
    public ResilienceHedging? Hedging { get; init; }
    /// <summary>A fallback (what the caller does instead), in words.</summary>
    public string? Fallback { get; init; }
    /// <summary>Where a message goes when it keeps failing (messaging), in words.</summary>
    public string? DeadLetter { get; init; }
    /// <summary>The HTTP status the caller's own caller gets when this layer times out (the gateway's 504), when known.</summary>
    public int? TimeoutStatus { get; init; }
    /// <summary>AddStandardResilienceHandler: values not set in the source are the handler's defaults (gaps).</summary>
    public bool StandardHandler { get; init; }
    public IReadOnlyList<ResilienceGap> Gaps { get; init; } = [];
    /// <summary>HTTP methods seen on this client («POST»), when detectable.</summary>
    public IReadOnlyList<string> Methods { get; init; } = [];
    /// <summary>The calls carry an Idempotency-Key header, so a repeated write can be recognised.</summary>
    public bool IdempotencyKey { get; init; }
    /// <summary>Plain notes about the setting («a separate retry for 429 only: 10×»).</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    public IReadOnlyList<ResilienceEvidence> Evidence { get; init; } = [];

    public bool Has(ResilienceAspect aspect) => Gaps.Any(g => g.Aspect == aspect);
    public string? GapReason(ResilienceAspect aspect) => Gaps.FirstOrDefault(g => g.Aspect == aspect)?.Reason;
    public bool AppliesTo(string environment) => Environment == "*" || string.Equals(Environment, environment, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A review page a layer comes from (Gateway Review, Messaging Review), with why a link is not available.</summary>
public sealed record ResilienceToolLink(string Name, string Route, bool Available, string? UnavailableReason = null);

/// <summary>One layer's facts for one snapshot.</summary>
public sealed record ResilienceFactSet(ResilienceLayer Layer, ResilienceSourceState State, string? Note, IReadOnlyList<ResilienceFact> Facts,
    ResilienceToolLink? Tool = null, IReadOnlyList<string>? Environments = null, int ProductionHidden = 0, IReadOnlyList<string>? Limitations = null)
{
    public bool Read => State is ResilienceSourceState.Reviewed or ResilienceSourceState.NothingFound;
}

/// <summary>
/// The HTTP layer as Source Analysis stores it on a snapshot: one fact per HttpClient registration and visible environment, the services the
/// source holds, and what was hidden (production) or not read. Null on snapshots analysed before 2026-12-14.
/// </summary>
public sealed record HttpResilienceEvidence
{
    public const int CurrentVersion = 1;
    public int Version { get; init; } = CurrentVersion;
    public IReadOnlyList<string> Services { get; init; } = [];
    /// <summary>The visible environments, QA first; «Default» (the base configuration) last.</summary>
    public IReadOnlyList<string> Environments { get; init; } = [];
    public IReadOnlyList<ResilienceFact> Facts { get; init; } = [];
    /// <summary>How many environment files were left out because they may belong to production.</summary>
    public int ProductionHidden { get; init; }
    public IReadOnlyList<string> Limitations { get; init; } = [];
}

/// <summary>A Source Analysis snapshot the page can choose. <paramref name="HttpRead"/> false = analysed before HTTP resilience was read.</summary>
public sealed record ResilienceSnapshotOption(Guid Id, string ArchiveName, DateTimeOffset AnalyzedAt, string? Repository, bool HttpRead);

public sealed record ResilienceReviewSources(bool SourceAnalysisEnabled, IReadOnlyList<ResilienceSnapshotOption> Snapshots, Guid? DefaultSnapshotId);

/// <summary>GET api/resilience-review: the three layers' facts of one snapshot (the page builds the overview per environment itself).</summary>
public sealed record ResilienceReviewResult(Guid? SnapshotId, string? ArchiveName, DateTimeOffset? AnalyzedAt, IReadOnlyList<string> Services, IReadOnlyList<ResilienceFactSet> Layers)
{
    public IReadOnlyList<HealthDependencyEvidence> HealthDependencyEvidence { get; init; } = [];
}

/// <summary>A readiness endpoint compared with the external dependencies used by its host project.</summary>
public sealed record HealthDependencyEvidence(string Endpoint, IReadOnlyList<string> DependenciesNotChecked, string File, int Line, string? DeliberateLimit = null);

/// <summary>The adapter every layer comes through. Keep implementations small: read the snapshot, return the layer's facts.</summary>
public interface IResilienceFactSource
{
    ResilienceLayer Layer { get; }
    ResilienceFactSet Read(IqrSourceSnapshot? snapshot);
}

/// <summary>The HTTP layer: the facts Source Analysis stored on the snapshot, production removed again (idempotent).</summary>
public sealed class HttpResilienceFactSource : IResilienceFactSource
{
    public const string NoSnapshot = "No Source Analysis snapshot is selected.";
    public const string NotAnalysed = "This snapshot was analysed before BirkNext read HTTP resilience. Analyse the source again in Source Analysis.";
    public const string NothingFound = "No HttpClient registrations were found in this source.";

    public ResilienceLayer Layer => ResilienceLayer.Http;

    public ResilienceFactSet Read(IqrSourceSnapshot? snapshot)
    {
        if (snapshot is null) return new(Layer, ResilienceSourceState.NotAnalysed, NoSnapshot, []);
        if (snapshot.HttpResilienceEvidence is not { } evidence) return new(Layer, ResilienceSourceState.NotAnalysed, NotAnalysed, []);
        var visible = ResilienceProduction.Visible(evidence.Environments);
        var facts = evidence.Facts.Where(f => ResilienceProduction.Shown(f)).Select(ResilienceProduction.WithoutProductionAddress).ToList();
        var hidden = evidence.ProductionHidden + (evidence.Environments.Count - visible.Count);
        return new(Layer, facts.Count == 0 ? ResilienceSourceState.NothingFound : ResilienceSourceState.Reviewed, facts.Count == 0 ? NothingFound : null, facts,
            null, visible, hidden, evidence.Limitations);
    }
}

/// <summary>The gateway layer without Gateway Review: nothing, and why (the overview's fallback note; tests use it for «not reviewed»).</summary>
public sealed class GatewayResilienceFactSourceStub : IResilienceFactSource
{
    public const string Note = "Not reviewed yet: Gateway Review not available.";
    public ResilienceLayer Layer => ResilienceLayer.Gateway;
    public ResilienceFactSet Read(IqrSourceSnapshot? snapshot) =>
        new(Layer, ResilienceSourceState.NotAvailable, Note, [], new("Gateway Review", "gateway-review", false, "Gateway Review is not available in this BirkNext version yet."));
}

/// <summary>Production is never shown (the user's standing rule): the same marker rule as Infrastructure.</summary>
public static class ResilienceProduction
{
    public static bool Hidden(string? environment) => environment is not null && environment != "*" && BirkNext.SourceDomains.InfrastructureProduction.Marked(environment);
    public static IReadOnlyList<string> Visible(IEnumerable<string> environments) => [.. environments.Where(e => !Hidden(e))];
    public static bool Shown(ResilienceFact fact) => !Hidden(fact.Environment);
    /// <summary>An address that may belong to production is not shown (the fact stays: its settings are not production's).</summary>
    public static ResilienceFact WithoutProductionAddress(ResilienceFact fact) =>
        fact.Address is { } a && BirkNext.SourceDomains.InfrastructureProduction.Marked(a) ? fact with { Address = null } : fact;
}
