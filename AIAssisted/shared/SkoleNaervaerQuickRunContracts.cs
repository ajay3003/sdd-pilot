using System.Text.Json.Serialization;

namespace BirkNext.Integrations;

// 2026-12-06 (user: «I need proof of skolenærvær … that it works with one click»; «run skolenærvær tests … multiple times. Make cleanup feature»):
// the Skolenærvær one-click contracts, shared by the API and the web client.

/// <summary>What the Skolenærvær default setup did for one environment: the values and records it added now, and why nothing was added.</summary>
public sealed record SkoleNaervaerDefaultSetupResult(string EnvironmentId, IReadOnlyList<string> Applied, IReadOnlyList<string> AlreadyApplied, string? Refused);

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LocalPeriodLockOutcome { Locked, AlreadyLocked, NotFound, Refused, Failed }

public sealed record LocalPeriodLockRequest(string EnvironmentId, string? EnvironmentType, string SkoleServiceUrl, string Period, string? DevelopmentUserId = null);

public sealed record LocalPeriodLockRun(Guid Id, string EnvironmentId, string Period, LocalPeriodLockOutcome Outcome, int? Status, string Message, DateTimeOffset At, string? EffectiveLockAt = null);

/// <summary>One scenario of a one-click dry run: validated with the generated payload, nothing sent. <c>Ready</c> = every blocking check passed.</summary>
public sealed record SkoleNaervaerDryRunScenario(string JourneyId, string JourneyName, string ScenarioId, string ScenarioName, bool Ready, bool PayloadGenerated,
    IReadOnlyList<string> Blockers, string? RealSendNote = null);

/// <summary>A stored one-click dry run («Tørrkjøring – ingen innsending til TT02»): every runnable scenario validated once.</summary>
public sealed record SkoleNaervaerDryRun(Guid Id, string EnvironmentId, DateTimeOffset At, IReadOnlyList<SkoleNaervaerDryRunScenario> Scenarios)
{
    public int ReadyCount => Scenarios.Count(s => s.Ready);
    public int BlockedCount => Scenarios.Count - ReadyCount;
}

/// <summary>What «Rydd opp etter kjøring» removed: BirkNext's own records only. A locked period stays locked (irreversible in SkoleService).</summary>
public sealed record SkoleNaervaerCleanupResult(string EnvironmentId, int DryRunsRemoved, int PeriodLocksRemoved, string Note);

/// <summary>The result of one «Kjør alle tester» click: the stored batch, or why nothing ran.</summary>
public sealed record SkoleNaervaerDryRunResult(SkoleNaervaerDryRun? Run, string? Refused);
