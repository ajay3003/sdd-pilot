using System.Globalization;
using System.Text.Json;
using BirkNext.PerformanceTests;
using BirkNext.TestPlanning;
using Microsoft.JSInterop;

namespace BirkNext.Web.Services;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// 2026-12-11 (user: «Cant see Run button on automated»): Performance Test Review → Automated testplans runs a case through the load test linked
// to it. The link (testplan + case → load test) is kept in this browser per Target Environment; «Prepare run» makes the load test from the case
// and links it when it is first saved. A finished run is recorded on the case the way API Quality Review does: Passed / Failed against the
// load test's thresholds (p95 …), Blocked when the run could not be assessed. Nothing runs without the tester's confirmation.
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>The case ↔ load test links of one Target Environment (localStorage; no secret, only ids).</summary>
public sealed class PerformanceCaseLinks
{
    private const string StoragePrefix = "birknext.performance.case-links.";
    private readonly Dictionary<string, string> _links = new(StringComparer.Ordinal);

    public static string Key(Guid planId, string caseId) => $"{planId:N}|{caseId}";

    public IReadOnlyDictionary<string, string> All => _links;

    public string? DefinitionFor(Guid planId, string caseId) => _links.GetValueOrDefault(Key(planId, caseId));

    public async Task LoadAsync(IJSRuntime js, string environmentId)
    {
        _links.Clear();
        try
        {
            if (await js.InvokeAsync<string?>("localStorage.getItem", StoragePrefix + environmentId) is not { Length: > 0 } text) return;
            foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? []) _links[k] = v;
        }
        catch (Exception ex) when (ex is JSException or JsonException or InvalidOperationException or TaskCanceledException) { }
    }

    public async Task SetAsync(IJSRuntime js, string environmentId, string key, string? definitionId)
    {
        if (definitionId is null) _links.Remove(key); else _links[key] = definitionId;
        try { await js.InvokeVoidAsync("localStorage.setItem", StoragePrefix + environmentId, JsonSerializer.Serialize(_links)); }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or TaskCanceledException) { }
    }

    /// <summary>Links whose load test no longer exists are dropped (a deleted load test is never run).</summary>
    public void KeepOnly(IEnumerable<string> definitionIds)
    {
        var known = definitionIds.ToHashSet(StringComparer.Ordinal);
        foreach (var key in _links.Where(l => !known.Contains(l.Value)).Select(l => l.Key).ToList()) _links.Remove(key);
    }
}

/// <summary>A case the tester asked to run, with its linked load test.</summary>
public sealed record PerformanceCaseRunItem(Guid PlanId, string PlanName, string CaseId, string CaseTitle, string DefinitionId, string DefinitionName, int Steps);

public static class PerformanceCaseRuns
{
    public const string RunTip = "Runs the linked load test against the Target Environment after you confirm, and records Passed or Failed on the case.";
    public const string PrepareTip = "Makes a load test from the case's load and response-time target and opens it; add its requests and save — nothing runs.";
    public const string RunAllTip = "Runs every case whose load test is ready, one after the other, after one confirmation.";
    public const string NoStepsTip = "The linked load test has no requests yet: open it and add them before it can run.";

    /// <summary>The result recorded on the case for a finished run.</summary>
    public static ScenarioExecutionStatus Status(PerformanceTestRun run) => run.State switch
    {
        PerformanceRunState.Completed when !run.MetricsPartial => run.Verdict switch
        {
            PerformanceQualityVerdict.Pass or PerformanceQualityVerdict.Warning => ScenarioExecutionStatus.Passed,
            PerformanceQualityVerdict.Fail => ScenarioExecutionStatus.Failed,
            _ => ScenarioExecutionStatus.Blocked,
        },
        _ => ScenarioExecutionStatus.Blocked,
    };

    /// <summary>What the case's result says: each threshold measured against its target (e.g. «p95 412 ms (target &lt; 800 ms) passed»).</summary>
    public static string Comment(PerformanceTestRun run, string definitionName)
    {
        var head = $"Performance Test Review · «{definitionName}» v{run.DefinitionVersion}";
        if (Status(run) == ScenarioExecutionStatus.Blocked)
            return $"{head}: not assessed — {PerformanceTestPresentation.Label(run.State)}{(run.StateReason is { Length: > 0 } r ? $" ({r})" : "")}.";
        var checks = run.ThresholdResults.Select(t => $"{Metric(t.Metric)} {(t.Measured is { } m ? m.ToString("0.#", CultureInfo.InvariantCulture) : "—")} (target {Op(t.Operator)} {t.Expected.ToString("0.#", CultureInfo.InvariantCulture)}) {t.Outcome.ToString().ToLowerInvariant()}");
        return $"{head}: {run.Verdict}" + (run.ThresholdResults.Count > 0 ? " — " + string.Join("; ", checks) : "") + ".";
    }

    /// <summary>2026-12-11 (user: «Prepare run picks up matching saved real calls»): the saved real calls whose name, API area, path or GraphQL
    /// operation share a word with the case (title and its load text; camelCase split, «søk» = search), best first; only calls that can be a step
    /// of a load test. E.g. «YT-13 PersonService search» → the saved GraphQL call searchBarn.</summary>
    public static IReadOnlyList<BirkNext.LocalHttpsProxy.SavedCall> MatchSavedCalls(string caseTitle, string? caseText, IEnumerable<BirkNext.LocalHttpsProxy.SavedCall> saved, int max = 3)
    {
        var wanted = Words(caseTitle + " " + caseText);
        if (wanted.Count == 0) return [];
        return [.. saved
            .Where(c => SavedCallSteps.RefusedReason(c) is null)
            .Select(c => (Call: c, Score: Words(string.Join(" ", c.Name, c.Call.Path, c.Call.GraphQlOperationName, c.SubGroup, BirkNext.LocalHttpsProxy.RealCallGrouping.ApiArea(c.Call.Path))).Count(wanted.Contains)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Call.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max).Select(x => x.Call)];
    }

    private static readonly HashSet<string> Stop = new(StringComparer.Ordinal)
    {
        "api", "the", "and", "for", "with", "under", "load", "last", "test", "tests", "case", "per", "time", "hour", "time", "svarer", "raskt", "skal", "eller",
        "graphql", "rest", "service", "query", "http", "https", "get", "post", "v1", "v2", "p95", "p99", "ms", "sekund", "sekunder", "requests", "request",
    };

    private static readonly Dictionary<string, string> Synonyms = new(StringComparer.Ordinal) { ["søk"] = "search", ["sok"] = "search", ["søke"] = "search", ["searches"] = "search", ["persons"] = "person", ["personer"] = "person" };

    private static HashSet<string> Words(string? text)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return words;
        var split = System.Text.RegularExpressions.Regex.Replace(text, "([a-zæøå])([A-ZÆØÅ])", "$1 $2");
        foreach (var raw in System.Text.RegularExpressions.Regex.Split(split.ToLowerInvariant(), @"[^\p{L}\p{N}]+"))
        {
            var w = Synonyms.GetValueOrDefault(raw, raw);
            if (w.Length >= 3 && !Stop.Contains(w) && !w.All(char.IsDigit)) words.Add(w);
        }
        return words;
    }

    private static string Metric(PerformanceMetric m) => m switch
    {
        PerformanceMetric.LatencyP50Ms => "p50 ms", PerformanceMetric.LatencyP90Ms => "p90 ms", PerformanceMetric.LatencyP95Ms => "p95 ms", PerformanceMetric.LatencyP99Ms => "p99 ms",
        _ => m.ToString(),
    };

    private static string Op(ThresholdOperator o) => o switch
    {
        ThresholdOperator.LessThan => "<", ThresholdOperator.LessThanOrEqual => "≤", ThresholdOperator.GreaterThan => ">", ThresholdOperator.GreaterThanOrEqual => "≥", _ => o.ToString(),
    };
}
