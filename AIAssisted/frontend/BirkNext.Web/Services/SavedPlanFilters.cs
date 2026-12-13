using System.Text.Json;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-10 (user: «Its becoming long … lets add filters»; «what about automatisert og manuell filters?»; «We need filter for seeded testplans
/// as well»): the filters above Testplaner in Manuell testing and Teknisk testing. Every facet comes from what the row already shows — nothing is
/// tagged by hand. Options in one filter widen (OR), filters narrow each other (AND). Kept per workspace in this browser.
/// </summary>
public static class SavedPlanFilters
{
    public const string Status = "status", Run = "run", Execution = "execution", Tool = "tool", Origin = "origin", Source = "source";

    /// <summary>The filters in the order they are shown; <see cref="Source"/> sits under «Flere filtre».</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Filters =
    [
        (Status, "Status"), (Run, "Kjøring"), (Execution, "Gjennomføring"), (Tool, "Verktøy"), (Origin, "Opprinnelse"), (Source, "Kilde"),
    ];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Value, string Label)>> Options = new Dictionary<string, IReadOnlyList<(string, string)>>
    {
        [Status] = [("in-progress", "Under arbeid"), ("waiting", "Venter på svar"), ("hindered", "Kan ikke kjøres ennå"), ("limited", "Godkjent – ikke klar"), ("ready", "Klar for kjøring"), ("empty", "Tom")],
        [Run] = [("not-run", "Ikke kjørt"), ("running", "Pågår"), ("failed", "Feilet"), ("done", "Ferdig")],
        [Execution] = [("automated", "Automatisert"), ("manual", "Manuell"), ("mixed", "Blandet")],
        [Origin] = [("own", "Egne"), ("seeded", "Fra BirkNext"), ("protected", "Fra BirkNext · felles"), ("shared", "Delt med meg")],
        [Source] = [("unchanged", "Kilde uendret"), ("new-version", "Ny kildeversjon"), ("review", "Må gjennomgås"), ("missing", "Kilde mangler")],
    };

    public enum Sort { Updated, Name, Status }

    /// <summary>What one plan is, for every filter. <see cref="Tools"/> are the plan's automation tools (empty when not automated).</summary>
    public sealed record Facets(string? Status, string? Run, string Execution, IReadOnlyList<string> Tools, string Origin, string? Source)
    {
        public bool NeedsAction => Status == "waiting" || Source == "review" || Run == "failed";
    }

    public static Facets Of(TestPlanDraftSummary p, PlanExecutionCounts? run, string? sourceState)
    {
        var status = p.Readiness?.State switch
        {
            TestPlanReadinessState.Empty => "empty",
            TestPlanReadinessState.InProgress => "in-progress",
            TestPlanReadinessState.WaitingForAnswer => "waiting",
            TestPlanReadinessState.Hindered => "hindered",
            TestPlanReadinessState.ApprovedWithLimits => "limited",
            TestPlanReadinessState.ReadyToRun => "ready",
            _ => null,
        };
        string? runState = null;
        if (run is { } r && r.Passed + r.Failed + r.Blocked + r.NotRun > 0)
        {
            var ran = r.Passed + r.Failed + r.Blocked;
            runState = r.Failed > 0 ? "failed" : ran == 0 ? "not-run" : r.NotRun > 0 ? "running" : "done";
        }
        // Automatisert: the plan runs automatically, or every active case is Automated. Blandet: some cases are Automated and some are not.
        var active = p.Readiness?.Active ?? p.Cases;
        var automatedCases = p.AutomatedCases ?? 0;
        var execution = automatedCases > 0 && automatedCases < active ? "mixed"
            : TestPlanAutomation.On(p.Automation) || (active > 0 && automatedCases == active) ? "automated"
            : "manual";
        var origin = p.SharedBy is not null ? "shared" : p.Permanent ? "protected" : p.Seeded ? "seeded" : "own";
        var source = sourceState switch
        {
            "Klar" => "unchanged",
            "Ny kildeversjon" => "new-version",
            "Må gjennomgås" => "review",
            "Kilde mangler" => "missing",
            _ => null,
        };
        return new(status, runState, execution, TestPlanAutomation.ToolsOf(p.Automation), origin, source);
    }

    /// <summary>The tester's choice: chosen options per filter, «Trenger handling», the search text and the order.</summary>
    public sealed record State
    {
        public Dictionary<string, HashSet<string>> Chosen { get; init; } = [];
        public bool NeedsAction { get; init; }
        public string Search { get; init; } = "";
        public Sort Order { get; init; } = Sort.Updated;

        public bool Any => NeedsAction || Search.Trim().Length > 0 || Chosen.Values.Any(v => v.Count > 0);
        public bool Has(string filter, string value) => Chosen.TryGetValue(filter, out var set) && set.Contains(value);

        public State Toggle(string filter, string value)
        {
            var chosen = Chosen.ToDictionary(kv => kv.Key, kv => new HashSet<string>(kv.Value));
            var set = chosen.TryGetValue(filter, out var s) ? s : chosen[filter] = [];
            if (!set.Remove(value)) set.Add(value);
            // Verktøy only means something for automated work: leaving Automatisert/Blandet clears it.
            if (filter == Execution && !set.Overlaps(["automated", "mixed"]) && chosen.ContainsKey(Tool)) chosen[Tool] = [];
            return this with { Chosen = chosen };
        }

        public State Cleared() => new() { Order = Order };
    }

    /// <summary>Whether the plan passes every filter except <paramref name="ignore"/> (used for the counts of that filter's own options).</summary>
    public static bool Matches(State state, TestPlanDraftSummary p, Facets f, string? ignore = null)
    {
        if (state.NeedsAction && ignore != "needs-action" && !f.NeedsAction) return false;
        if (state.Search.Trim() is { Length: > 0 } text && !Text(p).Contains(text, StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var (filter, chosen) in state.Chosen)
        {
            if (chosen.Count == 0 || filter == ignore) continue;
            var ok = filter switch
            {
                Status => f.Status is { } s && chosen.Contains(s),
                Run => f.Run is { } r && chosen.Contains(r),
                Execution => chosen.Contains(f.Execution),
                Tool => f.Tools.Any(chosen.Contains),
                Origin => chosen.Contains(f.Origin),
                Source => f.Source is { } src && chosen.Contains(src),
                _ => true,
            };
            if (!ok) return false;
        }
        return true;
    }

    private static string Text(TestPlanDraftSummary p) => $"{p.PlanName} {p.DeliveryLabel} {p.SeedKey} {p.ProjectName}";

    public static IReadOnlyList<TestPlanDraftSummary> Apply(State state, IEnumerable<TestPlanDraftSummary> plans, Func<TestPlanDraftSummary, Facets> facets)
    {
        var shown = plans.Where(p => Matches(state, p, facets(p)));
        return state.Order switch
        {
            Sort.Name => [.. shown.OrderBy(p => p.PlanName, StringComparer.CurrentCultureIgnoreCase)],
            Sort.Status => [.. shown.OrderBy(p => StatusRank(facets(p).Status)).ThenByDescending(p => p.UpdatedAt)],
            _ => [.. shown.OrderByDescending(p => p.UpdatedAt)],
        };
    }

    /// <summary>Work first: waiting, then in progress, hindered, ready, empty.</summary>
    /// <summary>2026-12-13 (status honesty): the Testplaner row's run chip tone, from the same counts as its text: red on a failure, orange on a
    /// block, green only when every scenario has a result, otherwise info (a partial run is still going) or muted (nothing run).</summary>
    public static string RunChipTone(int passed, int failed, int blocked, int notRun) =>
        failed > 0 ? "bad" : blocked > 0 ? "warn" : passed + failed + blocked == 0 ? "muted" : notRun > 0 ? "info" : "ok";

    private static int StatusRank(string? status) => status switch { "waiting" => 0, "in-progress" => 1, "hindered" => 2, "limited" => 3, "ready" => 4, "empty" => 5, _ => 6 };

    /// <summary>How many plans would be shown with this option on, given the other filters (an option is hidden when no plan has it).</summary>
    public static int Count(State state, IEnumerable<TestPlanDraftSummary> plans, Func<TestPlanDraftSummary, Facets> facets, string filter, string value) =>
        plans.Count(p => Matches(state, p, facets(p), filter) && Has(facets(p), filter, value));

    public static int NeedsActionCount(State state, IEnumerable<TestPlanDraftSummary> plans, Func<TestPlanDraftSummary, Facets> facets) =>
        plans.Count(p => Matches(state, p, facets(p), "needs-action") && facets(p).NeedsAction);

    private static bool Has(Facets f, string filter, string value) => filter switch
    {
        Status => f.Status == value,
        Run => f.Run == value,
        Execution => f.Execution == value,
        Tool => f.Tools.Contains(value),
        Origin => f.Origin == value,
        Source => f.Source == value,
        _ => false,
    };

    /// <summary>The tool options: the tools the plans use, by name.</summary>
    public static IReadOnlyList<string> ToolsIn(IEnumerable<Facets> facets) =>
        [.. facets.SelectMany(f => f.Tools).Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase)];

    // ── Remembered per workspace in this browser (localStorage). ──
    public static string StorageKey(bool technical) => $"birknext.testplaner.filters.{(technical ? "teknisk" : "manuell")}";

    private sealed record Stored(Dictionary<string, List<string>>? Chosen, bool NeedsAction, string? Search, string? Order);

    public static string Serialize(State s) => JsonSerializer.Serialize(new Stored(
        s.Chosen.Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value.Order(StringComparer.Ordinal).ToList()), s.NeedsAction, s.Search, s.Order.ToString()));

    public static State Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json);
            if (stored is null) return new();
            return new()
            {
                Chosen = (stored.Chosen ?? []).Where(kv => Filters.Any(f => f.Key == kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value.ToHashSet(StringComparer.Ordinal)),
                NeedsAction = stored.NeedsAction,
                Search = stored.Search ?? "",
                Order = Enum.TryParse<Sort>(stored.Order, out var o) ? o : Sort.Updated,
            };
        }
        catch (JsonException) { return new(); }   // a stored choice that cannot be read is simply no filter
    }
}
