using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.TestData;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.TestData;

/// <summary>
/// One built-in seed file (<c>Seeds/*.json</c>, embedded): a key, a label and the authored resources it adds. 2026-12-09 (one seeding rule):
/// <paramref name="ApplicationKey"/> and <paramref name="SourceMarkers"/> say which application's import the seed belongs to, matched like the
/// testplan definitions; a seed is also added when a matched testplan names one of its aliases. A seed without an application is added at start-up.
/// </summary>
public sealed record AuthoredTestDataSeed(string Key, string Label, List<TestDataResourceDraft> Resources, string? ApplicationKey = null, List<string>? SourceMarkers = null)
{
    public bool ForAnApplication => !string.IsNullOrWhiteSpace(ApplicationKey);

    /// <summary>Whether an import with this application key and these source paths is the seed's application (same rule as the testplans).</summary>
    public bool Matches(string? application, IEnumerable<string> paths)
    {
        if (!ForAnApplication) return true;
        if (string.Equals(application, ApplicationKey, StringComparison.OrdinalIgnoreCase)) return true;
        if (SourceMarkers is not { Count: > 0 } markers) return false;
        var folders = paths.SelectMany(p => p.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return markers.All(folders.Contains);
    }

    /// <summary>True when <paramref name="text"/> (a testplan definition) names one of the seed's aliases.</summary>
    public bool NamedIn(string text) => Resources.Any(r => text.Contains(r.Alias, StringComparison.OrdinalIgnoreCase));

    /// <summary>«Seeded when an application is imported» / «Seeded when BirkNext starts», for Test Data and the guide.</summary>
    public string Trigger => ForAnApplication ? $"Seeded when {ApplicationKey!.ToUpperInvariant()} is imported" : "Seeded when BirkNext starts";
}

/// <summary>
/// 2026-12-09 (user: «I see mixture of testdata seed not depend and dependent on import»): one rule with the testplans. A seed of an application
/// is added when that application's import is recognised (<see cref="EnsureFor"/>, called where the testplans are seeded); only a seed without an
/// application is added at start-up. A reset forgets what was added (<see cref="ForgetAll"/>), so the seeds come back like a fresh installation;
/// a tester's delete stays deleted until Restore built-in defaults (or «Hent på nytt fra BirkNext» on the testplan that uses it).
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

    /// <summary>Start-up: adds every alias of the seeds without an application that was never added before. Returns the aliases added now.</summary>
    public IReadOnlyList<string> EnsureSeeded() => Ensure(_seeds.Where(s => !s.ForAnApplication));

    /// <summary>
    /// The project's import is recognised: adds the never-added aliases of every seed of that application, and of every seed a matched testplan
    /// names (<paramref name="planTexts"/>: the matched definitions as JSON). Returns the aliases added now.
    /// </summary>
    public IReadOnlyList<string> EnsureFor(string? application, IReadOnlyCollection<string> paths, IReadOnlyCollection<string> planTexts) =>
        Ensure(_seeds.Where(s => s.ForAnApplication && (s.Matches(application, paths) || planTexts.Any(s.NamedIn))));

    /// <summary>«Hent på nytt fra BirkNext» on a testplan: the missing aliases of the seeds it names exist again (edited ones are kept).</summary>
    public IReadOnlyList<string> RestoreNamedIn(string planText) =>
        [.. _seeds.Where(s => s.NamedIn(planText)).SelectMany(s => Restore(s.Key))];

    /// <summary>A reset removed the added data: forget that the seeds were added, so they are added again like a fresh installation.</summary>
    public void ForgetAll()
    {
        lock (_gate)
        {
            try { if (File.Exists(_statePath)) File.Delete(_statePath); }
            catch (IOException ex) { _logger?.LogWarning(ex, "Test Data seed state could not be cleared."); }
        }
    }

    private IReadOnlyList<string> Ensure(IEnumerable<AuthoredTestDataSeed> seeds)
    {
        lock (_gate)
        {
            var added = ReadState();
            var now = new List<string>();
            foreach (var draft in seeds.SelectMany(s => s.Resources))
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
                    ? new TestDataBuiltInItem(draft.Alias, resource.Current.Label ?? draft.Label, true, resource.Current.ChangeNote is not (SeedNote or ResetNote))
                    : new TestDataBuiltInItem(draft.Alias, draft.Label, false, false))], seed.Trigger))];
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

    public const string ResetNote = "Reset to BirkNext's default";

    /// <summary>
    /// 2026-12-09 (user: «We should be able to set to default for all seeding»): «Reset to default» for one set — a missing item is added, an
    /// existing one (also an edited one) gets the seed's values as a NEW version, so the tester's versions stay in its history. Returns the aliases.
    /// </summary>
    public IReadOnlyList<string> ResetToDefault(string key)
    {
        lock (_gate)
        {
            var reset = new List<string>();
            var added = ReadState();
            foreach (var draft in _seeds.Where(s => string.Equals(s.Key, key, StringComparison.Ordinal)).SelectMany(s => s.Resources))
            {
                if (Problems(draft).Count > 0) continue;
                if (_store.Find(draft.Alias) is not { } current) { if (TryCreate(draft)) reset.Add(draft.Alias); }
                else if (_store.AddVersion(draft.Alias, OnlySeeded(draft, current.Current.Content) with { ExpectedVersion = current.Current.Version, ChangeNote = ResetNote }).Outcome == AuthoredTestDataStore.Outcome.Saved)
                    reset.Add(draft.Alias);
                added.Add(draft.Alias);
            }
            WriteState(added);
            return reset;
        }
    }

    /// <summary>
    /// 2026-12-09 (user: «roll back only seeded data, not manually added data»): a reset gives the seed's rows their seeded values again and keeps
    /// the rows a tester added to the dataset (ids the seed does not have), after the seeded ones.
    /// </summary>
    internal static TestDataResourceDraft OnlySeeded(TestDataResourceDraft seed, TestDataResourceContent current)
    {
        if (seed.Content.Kind != TestDataResourceKind.Dataset || current.Kind != TestDataResourceKind.Dataset) return seed;
        var seeded = seed.Content.Rows.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return seed with { Content = seed.Content with { Rows = [.. seed.Content.Rows, .. current.Rows.Where(r => !seeded.Contains(r.Id))] } };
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
