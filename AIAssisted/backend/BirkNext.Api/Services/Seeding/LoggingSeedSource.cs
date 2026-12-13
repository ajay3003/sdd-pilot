using BirkNext.Api.Services.LiveLogging;
using BirkNext.Logging;
using BirkNext.Seeding;

namespace BirkNext.Api.Services.Seeding;

/// <summary>
/// 2026-12-11 (user: «Use logging setup in System Settings - maybe seed ??»; «in seeding it should be 2 days retention»): BirkNext's log
/// settings, seeded once when BirkNext starts — Information by default, Debug for the unattended login (so its blocker can be followed now),
/// Warning for ASP.NET Core / framework, stored log entries kept 2 days. Seeded is
/// editable; «Restore missing» adds back a seeded area level that was removed, «Reset to default» puts the seeded values back. Every change is put
/// in force at once through <see cref="LogLevelControl"/>.
/// </summary>
public sealed class LoggingSeedSource(LoggingSettingsStore store, LogLevelControl control, TimeProvider? clock = null) : ISeedSource
{
    public const string SourceId = SeedSources.Logging;
    public const string Key = "log-levels";
    public string Id => SourceId;

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>The seeded area levels (the default is <see cref="LogLevelNames.Information"/>).</summary>
    public static IReadOnlyDictionary<string, string> SeededAreas { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [LogAreas.UnattendedLogin] = LogLevelNames.Debug,
        [LogAreas.Framework] = LogLevelNames.Warning,
    };

    public static LoggingSettings Seed(DateTimeOffset now) => new()
    {
        DefaultLevel = LogLevelNames.Information,
        AreaLevels = new(SeededAreas, StringComparer.OrdinalIgnoreCase),
        RetentionDays = LoggingRetention.SeededDays,
        SeededAt = now,
        UpdatedAt = now,
    };

    /// <summary>Applies the seed once (never over saved settings) and puts the saved settings in force. Returns the items added.</summary>
    public int Ensure()
    {
        var added = 0;
        if (!store.SeedApplied())
        {
            if (store.Load() is null)
            {
                store.Save(Seed(Now));
                added = 1 + SeededAreas.Count;
            }
            store.MarkSeedApplied(Now);
        }
        if (store.Load() is { } saved) control.Apply(saved);
        return added;
    }

    public Task<int> EnsureAsync(SeedScope scope, CancellationToken ct) => Task.FromResult(Ensure());

    public Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct)
    {
        Ensure();
        var saved = store.Load();
        int missing, edited;
        if (saved is null) (missing, edited) = (2 + SeededAreas.Count, 0);
        else
        {
            missing = SeededAreas.Keys.Count(k => !saved.AreaLevels.ContainsKey(k));
            edited = (saved.DefaultLevel == LogLevelNames.Information ? 0 : 1) + (saved.RetentionDays == LoggingRetention.SeededDays ? 0 : 1)
                + SeededAreas.Count(kv => saved.AreaLevels.TryGetValue(kv.Key, out var level) && !level.Equals(kv.Value, StringComparison.OrdinalIgnoreCase));
        }
        return Task.FromResult<IReadOnlyList<SeedSet>>([new SeedSet(Id, Key, "Log levels", "System Settings", "Seeded when BirkNext starts", SeedScopeKind.Global,
            "/admin/system-settings?section=logging" /* 2026-12-13: the Logging section has no tabs any more */, "Levels you set for areas BirkNext does not seed are kept.")
        {
            Items = 2 + SeededAreas.Count,
            Missing = missing,
            Edited = edited,
        }]);
    }

    public Task<SeedActionResult?> RunAsync(string key, SeedAction action, SeedScope scope, string actor, CancellationToken ct)
    {
        if (key != Key) return Task.FromResult<SeedActionResult?>(null);
        var now = Now;
        var saved = store.Load();
        LoggingSettings next;
        int count;
        string message;
        if (action == SeedAction.RestoreMissing)
        {
            if (saved is null) { next = Seed(now); count = 2 + SeededAreas.Count; }
            else
            {
                var levels = new Dictionary<string, string>(saved.AreaLevels, StringComparer.OrdinalIgnoreCase);
                count = 0;
                foreach (var (area, level) in SeededAreas)
                    if (levels.TryAdd(area, level)) count++;
                next = saved with { AreaLevels = levels, UpdatedAt = now };
            }
            message = count == 0 ? "Nothing was missing." : $"Added back {count} seeded level{(count == 1 ? "" : "s")}.";
        }
        else
        {
            var levels = new Dictionary<string, string>(saved?.AreaLevels ?? [], StringComparer.OrdinalIgnoreCase);
            foreach (var (area, level) in SeededAreas) levels[area] = level;
            next = (saved ?? Seed(now)) with
            {
                DefaultLevel = LogLevelNames.Information, AreaLevels = levels, RetentionDays = LoggingRetention.SeededDays, SeededAt = saved?.SeededAt ?? now, UpdatedAt = now,
            };
            count = 2 + SeededAreas.Count;
            message = $"BirkNext's values again: Information by default, Debug for Unattended login, Warning for ASP.NET Core / framework, logs kept {LoggingRetention.SeededDays} days.";
        }
        store.Save(next);
        store.MarkSeedApplied(now);
        control.Apply(next);
        return Task.FromResult<SeedActionResult?>(new(Id, key, action, count, message));
    }
}
