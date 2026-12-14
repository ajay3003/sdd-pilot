using System.Text.Json;
using BirkNext.ExecutionEvidence;

namespace BirkNext.Api.Services.ExecutionEvidence;

/// <summary>One application's API areas as BirkNext ships them (an embedded ApiAreas/*.json, read from the application's source).</summary>
public sealed record ApiAreaSeed
{
    public string Key { get; init; } = "";
    public string ApplicationKey { get; init; } = "";
    public string ApplicationName { get; init; } = "";
    public List<string> SourceMarkers { get; init; } = [];
    public string? Source { get; init; }
    public List<ApiAreaDefinition> Areas { get; init; } = [];

    /// <summary>Whether an import with this application key and these source paths is this seed's application (the testplan seeds' rule:
    /// the key alone, or every marker folder at any depth).</summary>
    public bool Matches(string? application, IEnumerable<string> paths)
    {
        if (string.Equals(application, ApplicationKey, StringComparison.OrdinalIgnoreCase)) return true;
        if (SourceMarkers.Count == 0) return false;
        var folders = paths.SelectMany(p => p.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return SourceMarkers.All(folders.Contains);
    }

    /// <summary>The seed's areas, each marked with the seed key.</summary>
    public IReadOnlyList<ApiAreaDefinition> Seeded() => [.. Areas.Select(a => a with { SeedKey = Key, Edited = false })];
}

/// <summary>2026-12-11: every application's API areas BirkNext ships.</summary>
public static class ApiAreaCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static IReadOnlyList<ApiAreaSeed> All { get; } = Load();

    public static ApiAreaSeed? Find(string key) => All.FirstOrDefault(s => s.Key == key);

    private static List<ApiAreaSeed> Load()
    {
        var assembly = typeof(ApiAreaCatalog).Assembly;
        var seeds = new List<ApiAreaSeed>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("BirkNext.ApiAreas.", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var seed = JsonSerializer.Deserialize<ApiAreaSeed>(stream, Json) ?? throw new InvalidDataException($"API areas {name}: empty.");
            if (seed.Areas.Any(a => ApiServiceCredentialStore.NormalizeArea(a.Area).Area != a.Area))
                throw new InvalidDataException($"API areas {name}: every area is a plain path such as /api/skole/v1/utdanning.");
            if (seed.Areas.GroupBy(a => a.Area, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new InvalidDataException($"API areas {name}: an area is listed twice.");
            if (seed.Areas.Any(a => !a.Supported && string.IsNullOrWhiteSpace(a.NotSupportedReason)))
                throw new InvalidDataException($"API areas {name}: an area that is not supported says why.");
            seeds.Add(seed);
        }
        return seeds;
    }
}

/// <summary>
/// 2026-12-11 (user: «We need all areas...connected kind...also add areas that are not supported, user should get message not supported»): the API
/// areas of each Target Environment, in a JSON file next to the API credentials (never a secret). Seeded from <see cref="ApiAreaCatalog"/> once per
/// environment when the open project's import is recognised; then the tester's: a removed area stays removed until «Restore missing».
/// </summary>
public sealed class ApiAreaStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private readonly string _path;
    private readonly object _gate = new();

    private sealed record EnvironmentAreas
    {
        public List<ApiAreaDefinition> Areas { get; init; } = [];
        public List<string> AppliedSeeds { get; init; } = [];
    }

    public ApiAreaStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = System.IO.Path.Combine(directory, "api-areas.json");
    }

    /// <summary>The environment's areas, most specific first within each service.</summary>
    public IReadOnlyList<ApiAreaDefinition> Areas(string environmentId)
    {
        lock (_gate) return Load().TryGetValue(environmentId, out var e) ? [.. e.Areas] : [];
    }

    public bool Applied(string environmentId, string seedKey)
    {
        lock (_gate) return Load().TryGetValue(environmentId, out var e) && e.AppliedSeeds.Contains(seedKey);
    }

    /// <summary>The area <paramref name="url"/>'s path is in (most specific); null = none known.</summary>
    public ApiAreaDefinition? For(string environmentId, string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? ApiAreaRules.Match(Areas(environmentId), uri.AbsolutePath) : null;

    /// <summary>Applies the seed once per environment; returns the areas added (0 when it was applied before, even if areas were removed).</summary>
    public int Ensure(string environmentId, ApiAreaSeed seed)
    {
        lock (_gate)
        {
            var all = Load();
            var e = all.GetValueOrDefault(environmentId) ?? new EnvironmentAreas();
            if (e.AppliedSeeds.Contains(seed.Key)) return 0;
            var added = AddMissing(e, seed);
            e.AppliedSeeds.Add(seed.Key);
            all[environmentId] = e;
            Save(all);
            return added;
        }
    }

    /// <summary>Adds back the seed's areas that were removed; never changes an area that is there.</summary>
    public int RestoreMissing(string environmentId, ApiAreaSeed seed)
    {
        lock (_gate)
        {
            var all = Load();
            var e = all.GetValueOrDefault(environmentId) ?? new EnvironmentAreas();
            var added = AddMissing(e, seed);
            if (!e.AppliedSeeds.Contains(seed.Key)) e.AppliedSeeds.Add(seed.Key);
            all[environmentId] = e;
            Save(all);
            return added;
        }
    }

    /// <summary>BirkNext's values again for every area of the seed (added back when removed); areas a person added are kept.</summary>
    public int ResetToDefault(string environmentId, ApiAreaSeed seed)
    {
        lock (_gate)
        {
            var all = Load();
            var e = all.GetValueOrDefault(environmentId) ?? new EnvironmentAreas();
            var seeded = seed.Seeded();
            e.Areas.RemoveAll(a => seeded.Any(s => string.Equals(s.Area, a.Area, StringComparison.OrdinalIgnoreCase)));
            e.Areas.AddRange(seeded);
            if (!e.AppliedSeeds.Contains(seed.Key)) e.AppliedSeeds.Add(seed.Key);
            all[environmentId] = e;
            Save(all);
            return seeded.Count;
        }
    }

    /// <summary>(items, missing, edited) of the seed in one environment.</summary>
    public (int Items, int Missing, int Edited) SeedState(string environmentId, ApiAreaSeed seed)
    {
        var areas = Areas(environmentId);
        var missing = seed.Areas.Count(s => !areas.Any(a => string.Equals(a.Area, s.Area, StringComparison.OrdinalIgnoreCase)));
        var edited = areas.Count(a => a.SeedKey == seed.Key && a.Edited);
        return (seed.Areas.Count, missing, edited);
    }

    /// <summary>Adds or changes one area (a person's own, or a seeded one, which is then marked edited).</summary>
    public (ApiAreaDefinition? Area, string? Error) Save(string environmentId, ApiAreaDefinition area)
    {
        if (string.IsNullOrWhiteSpace(environmentId)) return (null, "Select a Target Environment.");
        var (path, problem) = ApiServiceCredentialStore.NormalizeArea(area.Area);
        if (problem is not null || path is null) return (null, problem ?? "API area: enter a path such as /api/skole/v1/utdanning.");
        if (string.IsNullOrWhiteSpace(area.Name) || area.Name.Length > 120) return (null, "Give the API area a short name.");
        if (!area.Supported && string.IsNullOrWhiteSpace(area.NotSupportedReason)) return (null, "Say why the API area is not supported; testers see it on every run.");
        lock (_gate)
        {
            var all = Load();
            var e = all.GetValueOrDefault(environmentId) ?? new EnvironmentAreas();
            var existing = e.Areas.FirstOrDefault(a => string.Equals(a.Area, path, StringComparison.OrdinalIgnoreCase));
            var saved = area with { Area = path, SeedKey = existing?.SeedKey, Edited = existing?.SeedKey is not null };
            if (existing is not null) e.Areas.Remove(existing);
            e.Areas.Add(saved);
            all[environmentId] = e;
            Save(all);
            return (saved, null);
        }
    }

    public bool Remove(string environmentId, string area)
    {
        var path = ApiServiceCredentialStore.NormalizeArea(area).Area;
        if (path is null) return false;
        lock (_gate)
        {
            var all = Load();
            if (!all.TryGetValue(environmentId, out var e) || e.Areas.RemoveAll(a => string.Equals(a.Area, path, StringComparison.OrdinalIgnoreCase)) == 0) return false;
            Save(all);
            return true;
        }
    }

    /// <summary>Every area of the environment with its state: the API credential of exactly that area, or a person's sign-in, or not supported.</summary>
    public IReadOnlyList<ApiAreaStatus> Status(string environmentId, ApiServiceCredentialStore? credentials) =>
        [.. Areas(environmentId).OrderBy(a => a.Supported ? 0 : 1).ThenBy(a => a.Service, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Area, StringComparer.OrdinalIgnoreCase)
            .Select(a => StatusOf(a, credentials?.Get(environmentId, a.Area)))];

    public static ApiAreaStatus StatusOf(ApiAreaDefinition a, ApiServiceCredentialView? credential)
    {
        if (!a.Supported) return new(a, ApiAreaState.NotSupported, ApiAreaRules.NotSupportedMessage(a), credential);
        return a.SignIn switch
        {
            ApiAreaSignIn.Person => new(a, ApiAreaState.UsesYourSignIn, "Uses your sign-in (the Attended or Unattended switch above).", credential),
            ApiAreaSignIn.None => new(a, ApiAreaState.NoSignIn, "No sign-in needed.", credential),
            _ when credential is not null => new(a, ApiAreaState.Ready, $"Ready: BirkNext calls it as the application ({ApiAreaRules.KindText(a.SignIn).ToLowerInvariant()}).", credential),
            _ => new(a, ApiAreaState.NeedsCredential, ApiAreaRules.NeedsCredentialMessage(a), null),
        };
    }

    private static int AddMissing(EnvironmentAreas e, ApiAreaSeed seed)
    {
        var added = 0;
        foreach (var s in seed.Seeded().Where(s => !e.Areas.Any(a => string.Equals(a.Area, s.Area, StringComparison.OrdinalIgnoreCase))))
        {
            e.Areas.Add(s);
            added++;
        }
        return added;
    }

    private Dictionary<string, EnvironmentAreas> Load()
    {
        if (!File.Exists(_path)) return new(StringComparer.Ordinal);
        try { return new(JsonSerializer.Deserialize<Dictionary<string, EnvironmentAreas>>(File.ReadAllText(_path), Json) ?? [], StringComparer.Ordinal); }
        catch (JsonException) { return new(StringComparer.Ordinal); }
    }

    private void Save(Dictionary<string, EnvironmentAreas> all)
    {
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(all, Json));
        File.Move(temp, _path, overwrite: true);
    }
}
