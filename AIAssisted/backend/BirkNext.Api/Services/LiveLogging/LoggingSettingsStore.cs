using System.Text.Json;
using BirkNext.Logging;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.LiveLogging;

/// <summary>
/// 2026-12-11: the saved log levels of System Settings → Logging, in <c>App_Data/logging/logging-settings.json</c> (git-ignored; no secret), and
/// whether BirkNext's seed was ever applied (<c>logging-settings.seed</c>), so a deleted or changed setting is never seeded over.
/// </summary>
public sealed class LoggingSettingsStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object _gate = new();
    private readonly string _settingsPath;
    private readonly string _seedPath;

    public LoggingSettingsStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _settingsPath = System.IO.Path.Combine(directory, "logging-settings.json");
        _seedPath = System.IO.Path.Combine(directory, "logging-settings.seed");
    }

    public static string DefaultDirectory(IHostEnvironment environment) => System.IO.Path.Combine(AppDataLocation.Root(environment), "logging");

    public LoggingSettings? Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_settingsPath)) return null;
            try
            {
                var loaded = JsonSerializer.Deserialize<LoggingSettings>(File.ReadAllText(_settingsPath), Json);
                return loaded is null ? null : loaded with { AreaLevels = new(loaded.AreaLevels, StringComparer.OrdinalIgnoreCase) };
            }
            catch (Exception ex) when (ex is JsonException or IOException) { return null; }
        }
    }

    public void Save(LoggingSettings settings)
    {
        lock (_gate)
        {
            var temp = _settingsPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Json));
            File.Move(temp, _settingsPath, overwrite: true);
        }
    }

    public bool SeedApplied() { lock (_gate) return File.Exists(_seedPath); }

    public void MarkSeedApplied(DateTimeOffset at) { lock (_gate) File.WriteAllText(_seedPath, at.ToString("O")); }
}
