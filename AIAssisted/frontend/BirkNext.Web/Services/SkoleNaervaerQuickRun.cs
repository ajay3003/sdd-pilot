using BirkNext.Integrations;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-06: Norwegian wording and rules for «Kjør alle Skolenærvær-tester» (stored dry run), «Lås testperiode lokalt» (local M2LB only) and the
/// default setup note on the Skolenærvær page.
/// </summary>
public static class SkoleNaervaerQuickRun
{
    /// <summary>M2LB SkoleService's local http address (SkoleService launchSettings: http://localhost:5019).</summary>
    public const string DefaultSkoleServiceUrl = "http://localhost:5019";

    /// <summary>The period lock is offered only for a Local Target Environment (the backend also requires a loopback address).</summary>
    public static bool IsLocal(FrontendEnvironmentType type) => type == FrontendEnvironmentType.Local;

    /// <summary>Last month (yyyy-mm): the newest period that has normally ended.</summary>
    public static string DefaultPeriod(DateTimeOffset now) => now.AddMonths(-1).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

    public static string Summary(SkoleNaervaerDryRun run) => run.Scenarios.Count == 0
        ? "Ingen scenarioer kan kjøres i dette målmiljøet."
        : run.BlockedCount == 0
            ? $"Alle {run.Scenarios.Count} scenarioer er klare (tørrkjøring)."
            : $"{run.ReadyCount} av {run.Scenarios.Count} scenarioer er klare – {run.BlockedCount} mangler noe (se under).";

    public static bool LockOk(LocalPeriodLockOutcome outcome) => outcome is LocalPeriodLockOutcome.Locked or LocalPeriodLockOutcome.AlreadyLocked;

    public static string LockLabel(LocalPeriodLockOutcome outcome) => outcome switch
    {
        LocalPeriodLockOutcome.Locked => "Låst",
        LocalPeriodLockOutcome.AlreadyLocked => "Allerede låst",
        LocalPeriodLockOutcome.NotFound => "Ingen åpen periode",
        LocalPeriodLockOutcome.Refused => "Ikke tillatt",
        _ => "Feilet",
    };

    public static string DefaultSetupLabel(string key) => key switch
    {
        "altinn-environment" => "Altinn-miljø (TT02)",
        "altinn-app-route" => "Altinn-app",
        "altinn-base-url" => "Altinn-adresse",
        "altinn-event-webhook" => "Meldingsutveksler-webhook",
        "integration:skolenaervaer-report-intake" => "integrasjonen Rapportmottak",
        _ => key,
    };
}
