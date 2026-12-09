using System.Text.Json;
using BirkNext.TestPlanning;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// Seeded classification rules kept in BirkNext's own repository (<c>ClassificationSeeds/*.json</c>, embedded), like the protected plans: a seed
/// applies to an import whose application key is <see cref="ApplicationKey"/>, or whose source projects and specification documents lie in every
/// folder of <see cref="SourceMarkers"/> (whatever the archive is called). The M2LB seed was written from an analysis of M2LB.zip (2026-12-03).
/// </summary>
public sealed record ClassificationSeedDefinition
{
    public string Key { get; init; } = "";
    public string ApplicationKey { get; init; } = "";
    public string ApplicationName { get; init; } = "";
    public List<string> SourceMarkers { get; init; } = [];
    public string? Description { get; init; }
    /// <summary>The application's modules when the seed was written (what «new module» and «deleted module» are measured against until saved).</summary>
    public List<string> KnownModules { get; init; } = [];
    public List<ScenarioClassificationRule> Rules { get; init; } = [];

    public bool Matches(string? application, IEnumerable<string> paths)
    {
        if (string.Equals(application, ApplicationKey, StringComparison.OrdinalIgnoreCase)) return true;
        if (SourceMarkers.Count == 0) return false;
        var folders = paths.SelectMany(p => p.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).SkipLast(1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return SourceMarkers.All(folders.Contains);
    }
}

public static class ClassificationSeeds
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static readonly Lazy<IReadOnlyList<ClassificationSeedDefinition>> Loaded = new(Load);

    public static IReadOnlyList<ClassificationSeedDefinition> All => Loaded.Value;

    /// <summary>
    /// The seed for a project: every seed one of its imports or components matches (an M2LB project with the Tiltak 2 and Terraform components gets
    /// all three), merged into one — rules side by side (each seed's rule ids are its own), known modules together. Null when none matches.
    /// </summary>
    public static ClassificationSeedDefinition? For(IEnumerable<string?> applications, IEnumerable<string> paths)
    {
        var list = paths.ToList();
        var keys = applications.Where(a => !string.IsNullOrWhiteSpace(a)).ToList();
        var matching = All.Where(s => keys.Any(a => s.Matches(a, [])) || s.Matches(null, list)).ToList();
        return Combine(matching);
    }

    public static ClassificationSeedDefinition? For(string? application, IEnumerable<string> paths) => For([application], paths);

    public static ClassificationSeedDefinition? Combine(IReadOnlyList<ClassificationSeedDefinition> seeds) => seeds.Count switch
    {
        0 => null,
        1 => seeds[0],
        _ => new ClassificationSeedDefinition
        {
            Key = string.Join("+", seeds.Select(s => s.Key)), ApplicationKey = seeds[0].ApplicationKey, ApplicationName = string.Join(" + ", seeds.Select(s => s.ApplicationName)),
            Description = string.Join(" ", seeds.Select(s => $"{s.ApplicationName}: {s.Description}")),
            KnownModules = [.. seeds.SelectMany(s => s.KnownModules).Distinct(StringComparer.OrdinalIgnoreCase)],
            Rules = [.. seeds.SelectMany(s => s.Rules).DistinctBy(r => r.Id, StringComparer.Ordinal)],
        },
    };

    private static IReadOnlyList<ClassificationSeedDefinition> Load()
    {
        var assembly = typeof(ClassificationSeeds).Assembly;
        var list = new List<ClassificationSeedDefinition>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.Contains(".ClassificationSeeds.", StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var seed = JsonSerializer.Deserialize<ClassificationSeedDefinition>(stream, Json) ?? throw new InvalidDataException($"Empty classification seed {name}.");
            seed = seed with { Rules = [.. seed.Rules.Select(r => r with { Origin = ClassificationRuleOrigin.Seeded, Enabled = true })] };
            if (ScenarioClassificationValidation.Problem(new ScenarioClassificationSettings { Rules = seed.Rules }) is { } problem)
                throw new InvalidDataException($"Classification seed {name}: {problem}");
            list.Add(seed);
        }
        return list;
    }
}

/// <summary>
/// System Settings → Test Planning → Scenario classification (2026-12-04): one JSON file per project in App_Data/manual-testing/classification.
/// What is not saved comes from the seed: a project starts with the rules on and its application's seeded rules. A saved file keeps a person's
/// changes; a seeded rule a person changed keeps the change, one they removed stays removed, and a seeded rule added in a later release appears.
/// Saving never touches plans, cases or source data.
/// </summary>
/// <param name="defaultEnabled">Whether a project without saved settings starts with the rules on (<c>ManualTesting:Classification:DefaultEnabled</c>,
/// default true). The isolated browser host sets it false, so its journeys verify «rules off = the behaviour before 2026-12-04».</param>
public sealed class ScenarioClassificationStore(string directory, bool defaultEnabled = true)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private readonly object _gate = new();
    public const int MaxHistory = 50;

    public static string DefaultDirectory(IHostEnvironment environment) => Path.Combine(ManualTestingDashboardSettingsStore.DefaultDirectory(environment), "classification");

    private string FileOf(string projectKey)
    {
        var safe = new string(projectKey.Trim().ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '_').ToArray()).Trim('.');
        if (safe.Length == 0) throw new ArgumentException("Prosjektet mangler.");
        return Path.Combine(directory, safe + ".json");
    }

    public ScenarioClassificationSettings? ReadSaved(string projectKey)
    {
        lock (_gate)
        {
            try
            {
                var file = FileOf(projectKey);
                return File.Exists(file) ? JsonSerializer.Deserialize<ScenarioClassificationSettings>(File.ReadAllText(file), Json) : null;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>The project's settings: the saved ones merged with the seed, or the seed alone (rules on).</summary>
    public ScenarioClassificationSettings Effective(string projectKey, ClassificationSeedDefinition? seed) => Merge(ReadSaved(projectKey), projectKey, seed, defaultEnabled);

    public static ScenarioClassificationSettings Merge(ScenarioClassificationSettings? saved, string projectKey, ClassificationSeedDefinition? seed, bool defaultEnabled = true)
    {
        var s = (saved ?? new ScenarioClassificationSettings { Enabled = defaultEnabled }) with { ProjectKey = projectKey };
        if (seed is null) return s with { Seed = null, SeedDescription = null, SeedRules = [] };
        var rules = s.Rules.ToList();
        foreach (var r in seed.Rules)
            if (!rules.Any(x => x.Id == r.Id) && !s.RemovedSeedRules.Contains(r.Id, StringComparer.Ordinal)) rules.Add(r);
        return s with { Rules = rules, Seed = seed.Key, SeedDescription = seed.Description, SeedRules = [.. seed.Rules], KnownModules = s.KnownModules.Count > 0 ? s.KnownModules : [.. seed.KnownModules] };
    }

    /// <summary>Saves the settings a person edited (validated; invalid settings are refused and nothing is written), with a change-log entry.
    /// <paramref name="resetToSeed"/>: back to the seed (rules on, seeded rules only, default words and types); the change log is kept.</summary>
    public ScenarioClassificationSettings Save(string projectKey, ScenarioClassificationSettings requested, bool resetToSeed, ClassificationSeedDefinition? seed, string actor, DateTimeOffset now)
    {
        if (!resetToSeed && ScenarioClassificationValidation.Problem(requested) is { } problem) throw new ArgumentException(problem);
        lock (_gate)
        {
            var before = Merge(ReadSaved(projectKey), projectKey, seed, defaultEnabled);
            // 2026-12-09 (user: «roll back only seeded data, not manually added data»): Restore default rules gives BirkNext's rules back as shipped
            // and keeps the person's own rules (Origin User); the rest of the settings return to their defaults.
            var next = resetToSeed ? new ScenarioClassificationSettings { Enabled = defaultEnabled, Rules = [.. before.Rules.Where(r => r.Origin == ClassificationRuleOrigin.User)] } : requested with
            {
                // Seeded rules the person removed are remembered, so the seed does not bring them back.
                RemovedSeedRules = [.. (seed?.Rules ?? []).Select(r => r.Id).Where(id => !requested.Rules.Any(x => x.Id == id))],
                Rules = [.. requested.Rules.Select(r => r with
                {
                    Pattern = r.Pattern.Trim(), Story = string.IsNullOrWhiteSpace(r.Story) ? null : r.Story.Trim(), Note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim(),
                    Origin = seed?.Rules.Any(x => x.Id == r.Id) == true ? ClassificationRuleOrigin.Seeded : ClassificationRuleOrigin.User,
                })],
            };
            var summary = resetToSeed ? "Tilbake til standardreglene (egne regler beholdt)" : Describe(before, Merge(next, projectKey, seed));
            next = next with
            {
                ProjectKey = projectKey, UpdatedAt = now, UpdatedBy = actor, Seed = null, SeedDescription = null, SeedRules = [],
                History = [.. before.History.TakeLast(MaxHistory - 1), new ClassificationChange(now, actor, summary)],
            };
            Directory.CreateDirectory(directory);
            var file = FileOf(projectKey);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next, Json));
            File.Move(temp, file, overwrite: true);
            return Merge(next, projectKey, seed);
        }
    }

    private static string RulesText(int n) => n == 1 ? "1 regel" : $"{n} regler";

    /// <summary>What a save changed, in one line (the change log).</summary>
    public static string Describe(ScenarioClassificationSettings before, ScenarioClassificationSettings after)
    {
        var parts = new List<string>();
        if (before.Enabled != after.Enabled) parts.Add(after.Enabled ? "regler slått på" : "regler slått av");
        var added = after.Rules.Count(r => !before.Rules.Any(b => b.Id == r.Id));
        var removed = before.Rules.Count(b => !after.Rules.Any(r => r.Id == b.Id));
        var changed = after.Rules.Count(r => before.Rules.FirstOrDefault(b => b.Id == r.Id) is { } b && b != r);
        if (added > 0) parts.Add($"{RulesText(added)} lagt til");
        if (removed > 0) parts.Add($"{RulesText(removed)} fjernet");
        if (changed > 0) parts.Add($"{RulesText(changed)} endret");
        if (!before.TechnicalWords.SequenceEqual(after.TechnicalWords) || !before.ObservableWords.SequenceEqual(after.ObservableWords) || !before.IgnoredWords.SequenceEqual(after.IgnoredWords)) parts.Add("ord endret");
        if (before.UnclearText != after.UnclearText) parts.Add($"uklar tekst: {ScenarioClassification.Label(after.UnclearText).ToLowerInvariant()}");
        if (before.SourceTypes.Count != after.SourceTypes.Count || before.SourceTypes.Any(kv => !after.SourceTypes.TryGetValue(kv.Key, out var v) || v != kv.Value)) parts.Add("kildetyper endret");
        if (before.ReadDeclarations != after.ReadDeclarations) parts.Add(after.ReadDeclarations ? "leser Testnivå i spesifikasjonen" : "leser ikke Testnivå i spesifikasjonen");
        if (before.ShowReasons != after.ShowReasons) parts.Add(after.ShowReasons ? "viser begrunnelse" : "skjuler begrunnelse");
        return parts.Count == 0 ? "Lagret uten endringer" : string.Join(" · ", parts);
    }
}
