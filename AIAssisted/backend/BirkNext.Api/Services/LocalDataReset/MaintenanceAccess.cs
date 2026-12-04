using System.Text.Json;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.LocalDataReset;

/// <summary>
/// System Settings → Maintenance as a safety catch (2026-12-04; BirkNext has no sign-in, so this prevents accidents, it is not a lock):
/// <list type="number">
/// <item>Feature Visibility «Maintenance» is OFF by default (on only in the Development environment, where developers reset their own data).</item>
/// <item>The server enforces it: the reset endpoints refuse while Maintenance is off (a hidden page is reachable by its address).</item>
/// <item>Switching it on needs the word <see cref="ConfirmationWord"/> and is recorded in the configuration change log.</item>
/// <item>It switches itself off again: after <see cref="MinutesSetting"/> minutes (default 60; 0 = no time limit) and after a reset.</item>
/// </list>
/// Outside Development, «on» means the configured switch is on AND a window opened by switching it on is still open; the window is a small
/// state file in App_Data (who opened it and when).
/// </summary>
public sealed class MaintenanceAccess
{
    public const string FeatureKey = "Maintenance";
    public const string ConfirmationWord = "MAINTENANCE";
    public const string MinutesSetting = "AdminSettings:MaintenanceOpenMinutes";
    public const int DefaultMinutes = 60;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly IConfiguration _config;
    private readonly bool _development;
    private readonly string _statePath;
    private readonly object _gate = new();
    private readonly TimeProvider _clock;

    private sealed record Window(DateTimeOffset OpenedAt, string OpenedBy, DateTimeOffset? ClosedAt, string? ClosedBecause);

    /// <summary>Whether Maintenance is usable now, until when (null = no time limit), and why not.</summary>
    public sealed record State(bool On, DateTimeOffset? OpenUntil, string Reason);

    public MaintenanceAccess(IConfiguration config, IHostEnvironment environment, string directory, TimeProvider? clock = null)
    {
        _config = config;
        _development = environment.IsDevelopment();
        Directory.CreateDirectory(directory);
        _statePath = Path.Combine(directory, "maintenance-window.json");
        _clock = clock ?? TimeProvider.System;
    }

    public static string DefaultDirectory(IHostEnvironment environment) => Path.Combine(AppDataLocation.Root(environment), "maintenance");

    /// <summary>The switch as configured (Feature Visibility), before the time window.</summary>
    public bool Configured => _config.GetSection("FeatureVisibility").GetValue(FeatureKey, _development);

    private int Minutes => Math.Max(0, _config.GetValue(MinutesSetting, DefaultMinutes));

    public State Current()
    {
        if (!Configured)
            return new(false, null, "Maintenance is turned off in System Settings → Feature Visibility. Turn it on there (type MAINTENANCE to confirm) to reset data.");
        if (_development) return new(true, null, "Development environment: Maintenance is open.");
        var window = Load();
        if (window is null)
            return new(false, null, "Maintenance is switched on in the configuration but was not opened in System Settings. Turn it off and on again in Feature Visibility (type MAINTENANCE).");
        if (window.ClosedAt is not null)
            return new(false, null, $"Maintenance switched itself off ({window.ClosedBecause}). Turn it on again in System Settings → Feature Visibility (type MAINTENANCE).");
        DateTimeOffset? until = Minutes == 0 ? null : window.OpenedAt.AddMinutes(Minutes);
        if (until is { } end && _clock.GetUtcNow() >= end)
            return new(false, null, $"Maintenance switched itself off after {Minutes} minutes. Turn it on again in System Settings → Feature Visibility (type MAINTENANCE).");
        return new(true, until, until is { } open ? $"Maintenance is on until {open.ToLocalTime():HH:mm}, or until a reset." : "Maintenance is on (no time limit is configured).");
    }

    /// <summary>Opens the window (when the switch is turned on in System Settings).</summary>
    public void Open(string? actor) => Write(new Window(_clock.GetUtcNow(), actor ?? "not attributed", null, null));

    /// <summary>Closes the window (after a reset, or when the switch is turned off).</summary>
    public void Close(string because)
    {
        lock (_gate)
        {
            if (Load() is { ClosedAt: null } open) Write(open with { ClosedAt = _clock.GetUtcNow(), ClosedBecause = because });
        }
    }

    private Window? Load()
    {
        lock (_gate)
        {
            try { return File.Exists(_statePath) ? JsonSerializer.Deserialize<Window>(File.ReadAllText(_statePath), Json) : null; }
            catch (Exception e) when (e is JsonException or IOException) { return null; }
        }
    }

    private void Write(Window window)
    {
        lock (_gate)
        {
            var temp = _statePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(window, Json));
            File.Move(temp, _statePath, true);
        }
    }
}
