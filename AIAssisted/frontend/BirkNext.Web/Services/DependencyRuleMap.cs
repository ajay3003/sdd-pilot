using BirkNext.Dependencies;

namespace BirkNext.Web.Services;

/// <summary>
/// Dependency Review «Rule map» (2026-12-08, user: «Make UI for dependency review stylish and user friendly»): the repository's Renovate
/// packageRules read as one grid — a row per part of the repository and ecosystem the rules name (for example «SkoleService/** · NuGet»), a
/// column per update type (patch, minor, major, digest) — and in each cell what Renovate does there: its group, labels, schedule, automerge and
/// approval, with the rules that set it. Rules apply in order and a later matching rule overrides an earlier one, exactly as the policy evaluator
/// merges them. Read from the configuration file only (nothing is fetched); a rule for named packages is told on its own («never updated», «handled separately»).
/// </summary>
public static class DependencyRuleMap
{
    public const string WholeRepository = "Whole repository";
    public const string AllEcosystems = "All ecosystems";

    public sealed record Cell(string? Group, IReadOnlyList<string> Labels, bool? Automerge, string? Schedule, bool Disabled, bool Approval, bool Notes,
        IReadOnlyList<int> Rules, bool SomePackages, string? Overridden)
    {
        public bool Empty => Rules.Count == 0;
    }

    public sealed record Row(string Scope, string Ecosystem, IReadOnlyDictionary<DependencyUpdateType, Cell> Cells);

    public sealed record Map(string Repository, IReadOnlyList<DependencyUpdateType> Types, IReadOnlyList<Row> Rows, int Rules, int Scopes,
        IReadOnlyList<string> Warnings, IReadOnlyList<PackageRule> Exceptions);

    /// <summary>A rule for named packages only (Parquet.Net …): told on its own — «never updated» or «handled separately» — never mixed into the
    /// picture of a whole part of the repository.</summary>
    public sealed record PackageRule(IReadOnlyList<string> Packages, bool NeverUpdated, string? Where, string What, int Rule);

    private static readonly DependencyUpdateType[] AllTypes = [DependencyUpdateType.Patch, DependencyUpdateType.Minor, DependencyUpdateType.Major, DependencyUpdateType.Digest];

    /// <summary>The ecosystem a manager, datasource or category belongs to, in words a tester knows.</summary>
    public static string Ecosystem(string value) => value.Trim().ToLowerInvariant() switch
    {
        "nuget" or "dotnet" or "dotnet-version" or "cake" => "NuGet",
        "docker" or "dockerfile" or "docker-compose" or "kubernetes" or "helm-values" or "devcontainer" => "Docker",
        "npm" or "js" or "node" => "npm",
        "github-actions" or "github-tags" => "GitHub Actions",
        "azure-pipelines" or "azure-pipelines-tasks" or "ci" => "Azure Pipelines",
        "helm" or "helmv3" => "Helm",
        "terraform" or "terraform-provider" or "terraform-module" => "Terraform",
        "pip_requirements" or "pip-compile" or "pypi" or "python" or "poetry" => "Python",
        "maven" or "gradle" or "java" => "Java",
        var other => other,
    };

    public static string TypeLabel(DependencyUpdateType type) => type switch
    {
        DependencyUpdateType.Patch => "Patch",
        DependencyUpdateType.Minor => "Minor",
        DependencyUpdateType.Major => "Major",
        DependencyUpdateType.Digest => "Digest",
        _ => type.ToString(),
    };

    private static List<string> Values(RenovateRule rule, params string[] keys) =>
        [.. keys.SelectMany(k => rule.Matchers.TryGetValue(k, out var v) ? v : []).Where(v => !string.IsNullOrWhiteSpace(v))];

    private static IReadOnlyList<string> Scopes(RenovateRule rule) => Values(rule, "matchFileNames", "matchPaths").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    private static IReadOnlyList<string> Ecosystems(RenovateRule rule) =>
        Values(rule, "matchManagers", "matchDatasources", "matchCategories").Select(Ecosystem).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    private static IReadOnlyList<string> UpdateTypes(RenovateRule rule) => Values(rule, "matchUpdateTypes").Select(v => v.ToLowerInvariant()).ToList();
    private static bool NamesPackages(RenovateRule rule) =>
        rule.Matchers.Keys.Any(k => k is "matchPackageNames" or "matchDepNames" or "matchPackagePatterns" or "matchPackagePrefixes" or "matchDepTypes"
            or "excludePackageNames" or "excludePackagePatterns" or "excludePackagePrefixes");

    private static bool Covers(IReadOnlyList<string> values, string value, string all) => values.Count == 0 || value == all || values.Contains(value, StringComparer.OrdinalIgnoreCase);

    private static bool AppliesTo(DependencyUpdateType type, IReadOnlyList<string> types) =>
        types.Count == 0 || types.Contains(type.ToString().ToLowerInvariant());

    private static List<string> Split(string? text) => [.. (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    private static bool? Bool(string? text) => bool.TryParse(text, out var b) ? b : null;

    // ── «How updates flow» (2026-12-08, user: «visualize all information in a non-tech readable form … like a picture flow … dynamic»): the same
    //    grid told as a picture per part of the repository — lanes of update kinds that Renovate treats the same way, each a row of steps. Built
    //    from the stored review, so a new import of the source redraws it. ──

    /// <summary>One step of a lane: an icon, a short headline and an optional explanation.</summary>
    public sealed record FlowStep(string Kind, string Icon, string Title, string? Detail = null);

    /// <summary>Update kinds Renovate handles the same way, and what happens to them. The first step names the kinds.</summary>
    public sealed record FlowLane(IReadOnlyList<DependencyUpdateType> Types, string Title, bool Risky, bool Stopped, IReadOnlyList<FlowStep> Steps, string? Warning);

    /// <summary>One kind of dependency (NuGet, Docker …) in one part of the repository.</summary>
    public sealed record FlowEcosystem(string Ecosystem, string Words, IReadOnlyList<FlowLane> Lanes);

    /// <summary>One part of the repository («SkoleService») with when Renovate looks (said once when all its lanes agree) and its ecosystems.</summary>
    public sealed record FlowArea(string Name, string Scope, string? Schedule, IReadOnlyList<FlowEcosystem> Ecosystems);

    /// <summary>«SkoleService/**» → «SkoleService»; the whole repository → «The rest of the repository» when other parts have their own rules.</summary>
    public static string AreaName(string scope, bool hasScopedParts) => scope == WholeRepository
        ? (hasScopedParts ? "The rest of the repository" : "The whole repository")
        : scope.Replace("/**", "").Replace("/*", "").Replace("**/", "").TrimEnd('/') is { Length: > 0 } n ? n : scope;

    public static string EcosystemWords(string ecosystem) => ecosystem switch
    {
        "NuGet" => ".NET packages (NuGet)",
        "Docker" => "Container images (Docker)",
        "npm" => "JavaScript packages (npm)",
        AllEcosystems => "All kinds of dependencies",
        var other => other,
    };

    /// <summary>What an update kind means, in words.</summary>
    public static string TypeWords(DependencyUpdateType type) => type switch
    {
        DependencyUpdateType.Patch => "small fixes",
        DependencyUpdateType.Minor => "new features",
        DependencyUpdateType.Major => "big changes that can break things",
        DependencyUpdateType.Digest => "rebuilt images",
        _ => type.ToString().ToLowerInvariant(),
    };

    private static string LaneTitle(IReadOnlyList<DependencyUpdateType> types) => string.Join(" + ", types.Select(TypeLabel));

    /// <summary>A digest is a container-image idea: a .NET or JavaScript package has none, so it gets no lane there.</summary>
    private static bool HasDigests(string ecosystem) => ecosystem is "Docker" or AllEcosystems;

    public static IReadOnlyList<FlowArea> Flow(Map map)
    {
        var scoped = map.Rows.Any(r => r.Scope != WholeRepository);
        return [.. map.Rows
            .GroupBy(r => r.Scope)
            .OrderBy(g => g.Key == WholeRepository).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var rows = g.OrderBy(r => r.Ecosystem, StringComparer.OrdinalIgnoreCase).ToList();
                var schedules = rows.SelectMany(r => map.Types.Where(t => t != DependencyUpdateType.Digest || HasDigests(r.Ecosystem)).Select(t => r.Cells[t].Schedule)).Distinct().ToList();
                var common = schedules.Count == 1 ? schedules[0] : null;
                return new FlowArea(AreaName(g.Key, scoped), g.Key, common,
                    [.. rows.Select(r => new FlowEcosystem(r.Ecosystem, EcosystemWords(r.Ecosystem), Lanes(r, map.Types.Where(t => t != DependencyUpdateType.Digest || HasDigests(r.Ecosystem)).ToList(), schedules.Count > 1)))]);
            })];
    }

    private static IReadOnlyList<FlowLane> Lanes(Row row, IReadOnlyList<DependencyUpdateType> types, bool schedulePerLane)
    {
        // Update kinds with the same outcome share one lane (patch + minor in one group is one lane, not two).
        string Signature(Cell c) => c.Empty ? "default" : string.Join("|", c.Group, string.Join(",", c.Labels), c.Automerge, c.Schedule, c.Disabled, c.Approval, c.Notes, c.SomePackages, c.Overridden);
        var lanes = new List<FlowLane>();
        foreach (var group in types.GroupBy(t => Signature(row.Cells[t])))
        {
            var kinds = group.ToList();
            var c = row.Cells[kinds[0]];
            var risky = kinds.Contains(DependencyUpdateType.Major);
            var steps = new List<FlowStep>
            {
                new("kind", risky ? "⚠️" : "🆕", $"New {LaneTitle(kinds).ToLowerInvariant()} version", string.Join(", ", kinds.Select(TypeWords))
                    + (schedulePerLane && c.Schedule is { } when ? $" · Renovate looks {when}" : "")),
            };
            if (c.Empty)
                steps.Add(new("default", "⚙️", "No own rule here", "The repository's general Renovate settings decide."));
            else if (c.Disabled)
                steps.Add(new("stopped", "⛔", "Not updated", "A rule turns Renovate off here: no pull request is made."));
            else
            {
                if (c.Approval) steps.Add(new("approval", "✋", "Waits for approval", "Someone must approve it in the Dependency Dashboard first."));
                steps.Add(c.Group is { } g
                    ? new("group", "📦", "Collected in one pull request", $"«{g}»")
                    : new("group", "📄", "One pull request per package"));
                if (c.Labels.Count > 0 || c.Notes)
                    steps.Add(new("labels", "🏷️", c.Labels.Count > 0 ? $"Marked {string.Join(", ", c.Labels.Select(l => $"«{l}»"))}" : "Marked for the reviewer",
                        c.Notes ? "The pull request text carries a note for the reviewer." : null));
                steps.Add(c.Automerge == true
                    ? new("merge", "🤖", "Merged automatically", "When the required checks pass.")
                    : new("merge", "👤", "A person reviews and merges it"));
            }
            var warning = c.Overridden ?? (c.SomePackages ? "Some of these rules name single packages: other packages here may be handled differently." : null);
            lanes.Add(new FlowLane(kinds, LaneTitle(kinds), risky, c.Disabled, steps, warning));
        }
        return lanes;
    }

    /// <summary>The grid for one reviewed repository; null when it has no packageRules.</summary>
    public static Map? For(RepositoryDependencyReview repo)
    {
        var all = repo.Rules.OrderBy(r => r.Index).ToList();
        if (all.Count == 0) return null;
        // Rules for named packages are exceptions, not the picture of a part of the repository.
        var rules = all.Where(r => !NamesPackages(r)).ToList();
        var exceptions = all.Where(NamesPackages).Select(r =>
        {
            var packages = Values(r, "matchPackageNames", "matchDepNames", "matchPackagePatterns", "matchPackagePrefixes", "matchDepTypes");
            var never = Bool(r.Settings.GetValueOrDefault("enabled")) is false;
            var where = Scopes(r) is { Count: > 0 } sc ? string.Join(", ", sc.Select(x => AreaName(x, true))) : null;
            var group = r.GroupName ?? r.Settings.GetValueOrDefault("groupName");
            var what = never ? "Never updated by Renovate"
                : group is { Length: > 0 } ? $"Collected in its own pull request «{group}»"
                : Bool(r.Settings.GetValueOrDefault("automerge")) is { } am ? (am ? "Merged automatically" : "Merged by a person")
                : r.Description ?? "Handled by its own rule";
            return new PackageRule(packages.Count > 0 ? packages : ["(some packages)"], never, where, what, r.Index);
        }).ToList();

        // Rows: every (scope, ecosystem) a rule names, plus the rest of the repository for each ecosystem.
        var scopes = rules.SelectMany(Scopes).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
        var ecosystems = rules.SelectMany(Ecosystems).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();
        if (ecosystems.Count == 0) ecosystems.Add(AllEcosystems);
        var rowKeys = new List<(string Scope, string Ecosystem)>();
        foreach (var scope in scopes.Append(WholeRepository))
            foreach (var eco in ecosystems)
            {
                // A row only where some rule reaches it specifically (a scoped row the rules never give an ecosystem appears once per ecosystem).
                var named = rules.Any(r => (Scopes(r).Contains(scope, StringComparer.OrdinalIgnoreCase) || (scope == WholeRepository && Scopes(r).Count == 0))
                    && (Ecosystems(r).Count == 0 || Ecosystems(r).Contains(eco, StringComparer.OrdinalIgnoreCase) || eco == AllEcosystems));
                if (named) rowKeys.Add((scope, eco));
            }

        var types = AllTypes.Where(t => t != DependencyUpdateType.Digest
            || rules.Any(r => UpdateTypes(r).Contains("digest") || UpdateTypes(r).Contains("pin") || UpdateTypes(r).Contains("pindigest"))
            || ecosystems.Contains("Docker")).ToList();

        var baseLabels = Split(repo.RepositorySettings.GetValueOrDefault("labels"));
        var baseSchedule = repo.RepositorySettings.GetValueOrDefault("schedule");
        var baseAutomerge = Bool(repo.RepositorySettings.GetValueOrDefault("automerge"));
        var warnings = new List<string>();

        var rows = new List<Row>();
        foreach (var (scope, eco) in rowKeys)
        {
            var cells = new Dictionary<DependencyUpdateType, Cell>();
            foreach (var type in types)
            {
                string? group = null, schedule = baseSchedule, overridden = null;
                var labels = new List<string>(baseLabels);
                bool? automerge = baseAutomerge;
                bool disabled = false, approval = false, notes = false, some = false;
                int? scopedGroupRule = null;
                var applied = new List<int>();
                foreach (var rule in rules)
                {
                    var ruleScopes = Scopes(rule);
                    var scopeOk = ruleScopes.Count == 0 || ruleScopes.Contains(scope, StringComparer.OrdinalIgnoreCase);
                    if (!scopeOk || !Covers(Ecosystems(rule), eco, AllEcosystems) || !AppliesTo(type, UpdateTypes(rule))) continue;
                    applied.Add(rule.Index);
                    var s = rule.Settings;
                    var ruleGroup = rule.GroupName ?? s.GetValueOrDefault("groupName");
                    if (!string.IsNullOrWhiteSpace(ruleGroup))
                    {
                        if (scopedGroupRule is { } earlier && ruleScopes.Count == 0 && scope != WholeRepository && group != ruleGroup)
                            overridden = $"Rule #{rule.Index} (whole repository) replaces the group «{group}» that rule #{earlier} gives {scope}.";
                        group = ruleGroup;
                        if (ruleScopes.Count > 0) scopedGroupRule = rule.Index;
                    }
                    if (s.TryGetValue("labels", out var l)) labels = Split(l);
                    if (s.TryGetValue("addLabels", out var al)) labels.AddRange(Split(al).Where(x => !labels.Contains(x)));
                    if (Bool(s.GetValueOrDefault("automerge")) is { } am) automerge = am;
                    if (s.TryGetValue("schedule", out var sc)) schedule = sc;
                    if (Bool(s.GetValueOrDefault("enabled")) is false) disabled = true;
                    else if (Bool(s.GetValueOrDefault("enabled")) is true) disabled = false;
                    if (Bool(s.GetValueOrDefault("dependencyDashboardApproval")) is { } ap) approval = ap;
                    if (s.ContainsKey("prBodyNotes")) notes = true;
                }
                if (overridden is not null) warnings.Add(overridden);
                cells[type] = new Cell(group, labels, automerge, string.IsNullOrWhiteSpace(schedule) ? null : schedule, disabled, approval, notes, applied, some, overridden);
            }
            rows.Add(new Row(scope, eco, cells));
        }

        // Rows no rule changes anything in are noise.
        rows = [.. rows.Where(r => r.Cells.Values.Any(c => !c.Empty))];
        return new Map(repo.Repository, types, rows, all.Count, scopes.Count, [.. warnings.Distinct()], exceptions);
    }
}
