using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BirkNext.Api.Services.DependencyReview;

/// <summary>
/// 2026-12-08 (gap #2 «presets offline», user «go ahead»): a small, hand-written subset of Renovate's built-in presets, expanded offline so the
/// rules they add are part of the review. Written for BirkNext from the Renovate preset documentation — not Renovate's code, which is never
/// copied (AGPL). Nothing is fetched. A preset outside this table, an external preset (github>…, local>…) and the parts of a composite preset
/// listed under <see cref="Composite"/> as not expanded stay «not expanded», exactly as before.
/// Semantics kept: a preset's top-level value applies only when the repository config does not set it (later presets win over earlier
/// ones); a preset's packageRules apply before the repository's rules — appended after them here, marked, and never overriding a value a
/// repository rule set, so renovate.json's rule numbers stay the same.
/// </summary>
public static class RenovatePresets
{
    public const string Source = "BirkNext's hand-written subset of Renovate's built-in presets, from the Renovate preset documentation (checked 2026-12). Not fetched, not Renovate's code.";

    /// <summary>Marks a packageRule added by a preset (its value is the preset name).</summary>
    public const string PresetKey = "$birknextPreset";

    private static readonly string[] IgnoreModulesAndTests =
        ["**/node_modules/**", "**/bower_components/**", "**/vendor/**", "**/examples/**", "**/__tests__/**", "**/test/**", "**/tests/**", "**/__fixtures__/**"];

    /// <summary>Presets that only change how pull requests look: recognised and expanded to nothing the review evaluates.</summary>
    private static readonly HashSet<string> PresentationOnly = new(StringComparer.Ordinal)
    {
        ":semanticCommits", ":semanticCommitsDisabled", ":semanticPrefixFixDepsChoreOthers", ":semanticPrefixChore", ":semanticPrefixFix", ":prHourlyLimitNone",
        ":prHourlyLimit2", ":prHourlyLimit4", ":prConcurrentLimitNone", ":prConcurrentLimit10", ":prConcurrentLimit20", ":rebaseStalePrs", ":enableVulnerabilityAlerts",
        "mergeConfidence:all-badges", "mergeConfidence:age-confidence-badges", ":gitSignOff", ":renovatePrefix",
    };

    /// <summary>Composite presets: the presets they consist of, and the parts BirkNext does not expand.</summary>
    private static readonly Dictionary<string, (string[] Parts, string[] NotExpanded)> Composite = new(StringComparer.Ordinal)
    {
        ["config:recommended"] = ([":dependencyDashboard", ":semanticPrefixFixDepsChoreOthers", ":ignoreModulesAndTests", "mergeConfidence:all-badges"],
            ["group:monorepos", "group:recommended", "replacements:all", "workarounds:all"]),
        ["config:base"] = (["config:recommended"], []),
        ["config:best-practices"] = (["config:recommended", ":pinDevDependencies"], ["docker:pinDigests", "helpers:pinGitHubActionDigests", ":configMigration", "abandonments:recommended", "security:minimumReleaseAgeNpm"]),
    };

    private static JsonObject Rule(params (string Key, JsonNode Value)[] settings)
    {
        var rule = new JsonObject();
        foreach (var (key, value) in settings) rule[key] = value;
        return rule;
    }

    private static JsonArray Types(params string[] types) => [.. types.Select(t => (JsonNode)JsonValue.Create(t))];
    private static JsonArray Strings(params string[] values) => [.. values.Select(v => (JsonNode)JsonValue.Create(v))];

    /// <summary>The expansion of one simple preset (top-level settings and packageRules), or null when it is not in the subset.</summary>
    private static JsonObject? Simple(string preset)
    {
        var call = Regex.Match(preset, @"^(?<name>[^()]+)\((?<args>.*)\)$");
        var name = call.Success ? call.Groups["name"].Value : preset;
        var args = call.Success ? call.Groups["args"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
        JsonObject Top(string key, JsonNode value) => new() { [key] = value };
        JsonObject Rules(params JsonObject[] rules) => new() { ["packageRules"] = new JsonArray([.. rules]) };
        return name switch
        {
            ":dependencyDashboard" => Top("dependencyDashboard", true),
            ":disableDependencyDashboard" => Top("dependencyDashboard", false),
            ":dependencyDashboardApproval" => Top("dependencyDashboardApproval", true),
            ":ignoreModulesAndTests" => Top("ignorePaths", Strings(IgnoreModulesAndTests)),
            ":separateMajorReleases" => Top("separateMajorMinor", true),
            ":automergeDisabled" => Top("automerge", false),
            ":automergeAll" => Top("automerge", true),
            ":automergePatch" => Rules(Rule(("matchUpdateTypes", Types("patch")), ("automerge", true))),
            ":automergeMinor" => Rules(Rule(("matchUpdateTypes", Types("minor", "patch")), ("automerge", true))),
            ":automergeDigest" => Rules(Rule(("matchUpdateTypes", Types("digest")), ("automerge", true))),
            ":automergeMajor" => Rules(Rule(("matchUpdateTypes", Types("major", "minor", "patch")), ("automerge", true))),
            ":disableMajorUpdates" => Rules(Rule(("matchUpdateTypes", Types("major")), ("enabled", false))),
            ":disableDigestUpdates" => Rules(Rule(("matchUpdateTypes", Types("digest")), ("enabled", false))),
            ":pinDevDependencies" => Rules(Rule(("matchDepTypes", Strings("devDependencies")), ("rangeStrategy", "pin"))),
            ":label" or ":labels" when args.Length > 0 => Top("labels", Strings(args)),
            ":timezone" when args.Length == 1 => Top("timezone", args[0]),
            "schedule:daily" => Top("schedule", Strings("* 0-3 * * *")),
            "schedule:earlyMondays" or "schedule:weekly" => Top("schedule", Strings("* 0-3 * * 1")),
            "schedule:weekends" => Top("schedule", Strings("* * * * 0,6")),
            "schedule:weekdays" => Top("schedule", Strings("* * * * 1-5")),
            "schedule:nonOfficeHours" => Top("schedule", Strings("* 0-4,22-23 * * 1-5", "* * * * 0,6")),
            "schedule:monthly" => Top("schedule", Strings("* 0-3 1 * *")),
            _ when PresentationOnly.Contains(name) => [],
            _ => null,
        };
    }

    public sealed record Expansion(JsonObject Config, List<string> Expanded, List<string> NotExpanded);

    /// <summary>The configuration with the subset's presets expanded, which were expanded, and which were not (never guessed).</summary>
    public static Expansion Expand(JsonObject config)
    {
        var extends = RenovateConfig.Strings(config["extends"]);
        var expanded = new List<string>();
        var notExpanded = new List<string>();
        if (extends.Count == 0) return new(config, expanded, notExpanded);
        var top = new JsonObject();
        var presetRules = new List<JsonObject>();

        void Apply(string preset, int depth)
        {
            if (depth > 4) { notExpanded.Add(preset); return; }
            if (Composite.TryGetValue(preset, out var composite))
            {
                foreach (var part in composite.Parts) Apply(part, depth + 1);
                notExpanded.AddRange(composite.NotExpanded);
                expanded.Add(composite.NotExpanded.Length > 0 ? $"{preset} (partly)" : preset);
                return;
            }
            if (Simple(preset) is not { } fragment) { notExpanded.Add(preset); return; }
            foreach (var (key, value) in fragment)
            {
                if (key == "packageRules")
                {
                    foreach (var rule in (value as JsonArray ?? []).OfType<JsonObject>())
                    {
                        var copy = (JsonObject)rule.DeepClone();
                        copy["description"] = $"From preset {preset} (expanded by BirkNext)";
                        copy[PresetKey] = preset;
                        presetRules.Add(copy);
                    }
                }
                else top[key] = value?.DeepClone(); // a later preset wins over an earlier one
            }
            if (depth == 0) expanded.Add(preset);
        }

        foreach (var preset in extends) Apply(preset, 0);
        var result = (JsonObject)config.DeepClone();
        foreach (var (key, value) in top.ToList())
            if (result[key] is null) result[key] = value?.DeepClone(); // the repository's own value wins
        if (presetRules.Count > 0)
        {
            var rules = result["packageRules"] as JsonArray ?? [];
            foreach (var rule in presetRules) rules.Add(rule);
            result["packageRules"] = rules;
        }
        return new(result, [.. expanded.Distinct()], [.. notExpanded.Distinct()]);
    }

    /// <summary>The preset a packageRule came from, or null for the repository's own rules.</summary>
    public static string? PresetOf(JsonObject rule) => rule[PresetKey] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
