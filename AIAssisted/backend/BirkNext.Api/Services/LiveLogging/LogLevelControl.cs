using BirkNext.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace BirkNext.Api.Services.LiveLogging;

/// <summary>
/// 2026-12-11 (System Settings → Logging): the backend's log levels, changed while it runs. Serilog reads one <see cref="LoggingLevelSwitch"/>
/// for the default and one per area prefix (<see cref="LogAreas"/>); changing a switch takes effect for the next log call, no restart. An area
/// without its own level follows the default. Created before the host is built (Serilog is configured then) and registered as a singleton.
/// </summary>
public sealed class LogLevelControl
{
    private readonly object _gate = new();
    private readonly Dictionary<string, LoggingLevelSwitch> _areas;

    public LogLevelControl(string? initialDefault = null)
    {
        Default = new LoggingLevelSwitch(ToSerilog(LogLevelNames.Normalize(initialDefault) ?? LogLevelNames.Information));
        _areas = LogAreas.All.ToDictionary(a => a.Id, _ => new LoggingLevelSwitch(Default.MinimumLevel), StringComparer.OrdinalIgnoreCase);
        Current = new LoggingSettings { DefaultLevel = FromSerilog(Default.MinimumLevel) };
    }

    public LoggingLevelSwitch Default { get; }

    /// <summary>The settings in force now.</summary>
    public LoggingSettings Current { get; private set; }

    /// <summary>Hooks the switches into a Serilog configuration: the default, then one override per area prefix (Serilog picks the longest).</summary>
    public LoggerConfiguration Configure(LoggerConfiguration configuration)
    {
        configuration.MinimumLevel.ControlledBy(Default);
        foreach (var area in LogAreas.All)
            foreach (var prefix in area.Prefixes)
                configuration.MinimumLevel.Override(prefix, _areas[area.Id]);
        return configuration;
    }

    /// <summary>Puts <paramref name="settings"/> in force. Invalid settings are refused (returns the problem) and nothing changes.</summary>
    public string? Apply(LoggingSettings settings)
    {
        if (settings.Problem() is { } problem) return problem;
        lock (_gate)
        {
            Default.MinimumLevel = ToSerilog(settings.DefaultLevel);
            foreach (var area in LogAreas.All) _areas[area.Id].MinimumLevel = ToSerilog(settings.LevelOf(area.Id));
            Current = settings with { DefaultLevel = LogLevelNames.Normalize(settings.DefaultLevel)! };
        }
        return null;
    }

    /// <summary>The Serilog level an area's switch holds now (tests and diagnostics).</summary>
    public LogEventLevel LevelOf(string areaId) => _areas[areaId].MinimumLevel;

    /// <summary>«None» is one above Fatal: Serilog then writes nothing for that switch.</summary>
    public static LogEventLevel ToSerilog(string level) => LogLevelNames.Normalize(level) switch
    {
        LogLevelNames.Trace => LogEventLevel.Verbose,
        LogLevelNames.Debug => LogEventLevel.Debug,
        LogLevelNames.Warning => LogEventLevel.Warning,
        LogLevelNames.Error => LogEventLevel.Error,
        LogLevelNames.Critical => LogEventLevel.Fatal,
        LogLevelNames.None => (LogEventLevel)((int)LogEventLevel.Fatal + 1),
        _ => LogEventLevel.Information,
    };

    public static string FromSerilog(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => LogLevelNames.Trace,
        LogEventLevel.Debug => LogLevelNames.Debug,
        LogEventLevel.Information => LogLevelNames.Information,
        LogEventLevel.Warning => LogLevelNames.Warning,
        LogEventLevel.Error => LogLevelNames.Error,
        LogEventLevel.Fatal => LogLevelNames.Critical,
        _ => LogLevelNames.None,
    };
}
