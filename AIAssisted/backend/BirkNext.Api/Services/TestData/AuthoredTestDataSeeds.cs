using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.TestData;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.TestData;

/// <summary>One built-in seed file (<c>Seeds/*.json</c>, embedded): a key, a label and the authored resources it adds.</summary>
public sealed record AuthoredTestDataSeed(string Key, string Label, List<TestDataResourceDraft> Resources);

/// <summary>
/// 2026-12-06 (user: «Anything needed for settings should be auto-seeded»; «Make sure that we can change all seeded things»; «I think we dont have
/// K6/7 child testdata»): built-in Test Data added as ordinary authored resources. Each alias is added once — at start-up, when it was never added
/// before — and is then the tester's own: edited with Edit data (a new version), deleted like any added data, never overwritten. A deleted seed is
/// not added again automatically; Test Data → Restore built-in defaults adds the missing ones back. A seed added in a later BirkNext version is
/// added on the next start. The values are synthetic and pass the same rules as data a tester adds (no national identity numbers, no credentials).
/// </summary>
public sealed class AuthoredTestDataSeeds
{
    public const string SeedNote = "Seeded by BirkNext (editable)";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly AuthoredTestDataStore _store;
    private readonly string _statePath;
    private readonly IReadOnlyList<AuthoredTestDataSeed> _seeds;
    private readonly ILogger? _logger;
    private readonly object _gate = new();

    public AuthoredTestDataSeeds(AuthoredTestDataStore store, IHostEnvironment environment, ILogger<AuthoredTestDataSeeds>? logger = null)
        : this(store, Path.Combine(AppDataLocation.Root(environment), "test-data"), Load(), logger) { }

    public AuthoredTestDataSeeds(AuthoredTestDataStore store, string directory, IReadOnlyList<AuthoredTestDataSeed> seeds, ILogger? logger = null)
    {
        _store = store;
        Directory.CreateDirectory(directory);
        _statePath = Path.Combine(directory, "seeded-defaults.json");
        _seeds = seeds;
        _logger = logger;
    }

    public IReadOnlyList<AuthoredTestDataSeed> Seeds => _seeds;

    /// <summary>The embedded seed files, validated with the same rules as Add data: a seed that would be refused stops start-up in tests, not at a tester.</summary>
    public static IReadOnlyList<AuthoredTestDataSeed> Load()
    {
        var assembly = typeof(AuthoredTestDataSeeds).Assembly;
        var list = new List<AuthoredTestDataSeed>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("BirkNext.TestDataSeeds.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var seed = JsonSerializer.Deserialize<AuthoredTestDataSeed>(stream, Json) ?? throw new InvalidDataException($"Empty Test Data seed {name}.");
            list.Add(seed);
        }
        return list;
    }

    /// <summary>The problems a seed resource has under the Add data rules (empty = it can be added).</summary>
    public static IReadOnlyList<string> Problems(TestDataResourceDraft draft) =>
        [.. TestDataResourceRules.Validate(draft).Checks.Where(c => c.State == TestDataCheckState.Failed).Select(c => $"{draft.Alias}: {c.Message}")];

    /// <summary>Adds every seed alias that was never added before. Returns the aliases added now.</summary>
    public IReadOnlyList<string> EnsureSeeded()
    {
        lock (_gate)
        {
            var added = ReadState();
            var now = new List<string>();
            foreach (var draft in _seeds.SelectMany(s => s.Resources))
            {
                if (added.Contains(draft.Alias)) continue;
                if (_store.Find(draft.Alias) is null && !TryCreate(draft)) continue;
                added.Add(draft.Alias);
                now.Add(draft.Alias);
            }
            if (now.Count > 0) WriteState(added);
            return now;
        }
    }

    /// <summary>Seed aliases that were added once and are no longer there (deleted by a tester or a reset).</summary>
    public IReadOnlyList<string> Missing()
    {
        lock (_gate)
        {
            var added = ReadState();
            return [.. _seeds.SelectMany(s => s.Resources).Select(r => r.Alias).Where(a => added.Contains(a) && _store.Find(a) is null)];
        }
    }

    /// <summary>
    /// The seed sets as Test Data shows them: one per seed file, each item present or missing and edited or not. "Edited" means the tester saved a
    /// version after the seeded one (or the current version is no longer the seed's), so Restore leaves it alone.
    /// </summary>
    public IReadOnlyList<TestDataBuiltInSet> Sets()
    {
        lock (_gate)
        {
            return [.. _seeds.Select(seed => new TestDataBuiltInSet(seed.Key, seed.Label, AuthoredTestDataProvider.ProviderId,
                [.. seed.Resources.Select(draft => _store.Find(draft.Alias) is { } resource
                    ? new TestDataBuiltInItem(draft.Alias, resource.Current.Label ?? draft.Label, true, resource.Current.Version > 1 || resource.Current.ChangeNote != SeedNote)
                    : new TestDataBuiltInItem(draft.Alias, draft.Label, false, false))]))];
        }
    }

    /// <summary>Restore built-in defaults: the missing seed resources exist again with their product values. An existing (edited) one is kept.
    /// <paramref name="key"/> restores one seed set only; null restores every set.</summary>
    public IReadOnlyList<string> Restore(string? key = null)
    {
        lock (_gate)
        {
            var restored = new List<string>();
            foreach (var draft in _seeds.Where(s => key is null || string.Equals(s.Key, key, StringComparison.Ordinal)).SelectMany(s => s.Resources))
                if (_store.Find(draft.Alias) is null && TryCreate(draft)) restored.Add(draft.Alias);
            var added = ReadState();
            foreach (var alias in restored) added.Add(alias);
            WriteState(added);
            return restored;
        }
    }

    private bool TryCreate(TestDataResourceDraft draft)
    {
        if (Problems(draft) is { Count: > 0 } problems) { _logger?.LogWarning("Test Data seed {Alias} was not added: {Problems}", draft.Alias, string.Join("; ", problems)); return false; }
        var (outcome, _) = _store.Create(draft with { ExpectedVersion = null, ChangeNote = SeedNote });
        return outcome == AuthoredTestDataStore.Outcome.Saved;
    }

    private HashSet<string> ReadState()
    {
        try { return File.Exists(_statePath) ? JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(_statePath), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }

    private void WriteState(HashSet<string> added)
    {
        try { File.WriteAllText(_statePath, JsonSerializer.Serialize(added.Order(StringComparer.Ordinal), Json)); }
        catch (IOException ex) { _logger?.LogWarning(ex, "Test Data seed state could not be written."); }
    }
}
