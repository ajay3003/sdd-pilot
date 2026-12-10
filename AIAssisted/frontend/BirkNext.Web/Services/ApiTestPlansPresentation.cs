using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-06: API Quality Review → «Testplaner». Which testplans start selected, which captured call each API case starts from, how cases are
/// grouped (one group per REST route or GraphQL operation; a case in several selected testplans is shown once) and the words for a run. Pure.
/// </summary>
public static class ApiTestPlansPresentation
{
    public const string ViewId = "testplaner";
    public static string StorageKey(string? projectKey) => $"birknext.aqr.testplans.{projectKey ?? "all"}";

    /// <summary>The link that opens the view with one testplan selected (by seed key or id).</summary>
    public static string Href(string planKeyOrId) => $"/api-quality-review?view={ViewId}&plan={Uri.EscapeDataString(planKeyOrId)}#{ViewId}";

    /// <summary>2026-12-09: «Kjør automatisk i API Quality Review» from a testplan — the plan preselected and every runnable case run once on arrival.</summary>
    public static string RunHref(string planKeyOrId) => $"/api-quality-review?view={ViewId}&plan={Uri.EscapeDataString(planKeyOrId)}&autorun=1#{ViewId}";

    /// <summary>The cases an automatic run sends: runnable rows of the selected plans.</summary>
    public static bool AutoRunRequested(string uri) =>
        Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri(uri).Query).TryGetValue("autorun", out var run) && run.ToString() == "1"; // not «run»: that is the page's stored-run id

    /// <summary>
    /// The testplans that start selected: the one(s) the link names (seed key or id); else the tester's saved choice (still existing plans only);
    /// else every listed testplan — every listed plan has API Quality Review cases, so all are relevant by default.
    /// </summary>
    public static IReadOnlySet<Guid> InitialSelection(IReadOnlyList<ApiTestPlanView> plans, string? linked, IReadOnlyCollection<string>? saved)
    {
        if (linked is { Length: > 0 })
        {
            var named = plans.Where(p => string.Equals(p.SeedKey, linked, StringComparison.OrdinalIgnoreCase) || p.PlanId.ToString() == linked).Select(p => p.PlanId).ToHashSet();
            if (named.Count > 0) return named;
        }
        if (saved is { Count: > 0 })
        {
            var kept = plans.Where(p => saved.Contains(p.PlanId.ToString())).Select(p => p.PlanId).ToHashSet();
            if (kept.Count > 0) return kept;
        }
        return plans.Select(p => p.PlanId).ToHashSet();
    }

    public sealed record CaseRow(ApiTestCaseView Case, IReadOnlyList<string> PlanNames, Guid PlanId, string PlanName, ObservedCall? Call);

    public sealed record Group(string Key, string Title, ApiCallKind? Kind, IReadOnlyList<CaseRow> Rows);

    /// <summary>The newest captured call of the application (never one BirkNext resent) that is the case's call; null when none is captured yet.</summary>
    public static ObservedCall? NewestCall(ApiTestCaseView c, IReadOnlyList<ObservedCall> calls)
    {
        if (!c.Readable) return null;
        var spec = ApiCaseSpec.Parse(c.Operation, c.Changes, c.Expect);
        return spec is null ? null : calls.Where(call => !call.Resent && spec.Matches(call.Method, call.Path, call.GraphQlOperationName, call.GraphQlQuery))
            .OrderByDescending(call => call.ObservedAt).FirstOrDefault();
    }

    /// <summary>The selected plans' API cases grouped by call. Cases without a readable call come last («Uten API-kall»). A case that appears in two
    /// selected plans (same stable id and call) is shown once with both plan names.</summary>
    public static IReadOnlyList<Group> Groups(IReadOnlyList<ApiTestPlanView> plans, IReadOnlySet<Guid> selected, IReadOnlyList<ObservedCall> calls)
    {
        var rows = new List<CaseRow>();
        foreach (var plan in plans.Where(p => selected.Contains(p.PlanId)))
            foreach (var c in plan.Cases)
            {
                var same = rows.FindIndex(r => r.Case.StableId.Length > 0 && r.Case.StableId == c.StableId && r.Case.Display == c.Display);
                if (same >= 0) { rows[same] = rows[same] with { PlanNames = [.. rows[same].PlanNames, plan.PlanName] }; continue; }
                rows.Add(new(c, [plan.PlanName], plan.PlanId, plan.PlanName, NewestCall(c, calls)));
            }
        return [.. rows.GroupBy(r => r.Case.Readable ? r.Case.Display! : "")
            .OrderBy(g => g.Key.Length == 0).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new Group(g.Key, g.Key.Length == 0 ? "Without an API call (judged in Seen in real use only)" : g.Key, g.First().Case.Kind, [.. g]))];
    }

    /// <summary>«7 of 10 have a real call».</summary>
    public static string Captured(ApiTestPlanView plan, IReadOnlyList<ObservedCall> calls)
    {
        var withCall = plan.Cases.Count(c => NewestCall(c, calls) is not null);
        return $"{plan.Cases.Count} API case{(plan.Cases.Count == 1 ? "" : "s")} · {withCall} with a real call";
    }

    /// <summary>Why «Run» is not offered for a row, or null when it is.</summary>
    public static string? CannotRun(CaseRow row, bool sessionActive, bool environmentKnown = false)
    {
        if (!row.Case.Readable) return "This case names no REST route or GraphQL operation (set «REST-rute eller GraphQL-operasjon» in the testplan).";
        if (!row.Case.ReadOnly) return $"A {row.Case.Method} call is never resent by BirkNext. Do the step in the application; the call is judged in Seen in real use.";
        if (FromCase(row, environmentKnown)) return null;
        if (!sessionActive) return row.Case.Kind == ApiCallKind.GraphQl
            ? "Start the Local HTTPS proxy in Endpoint Discovery and use the application through it — or fill in «GraphQL-spørring» in the case so it runs on its own."
            : "Start the Local HTTPS proxy in Endpoint Discovery and sign in to the application through it.";
        if (row.Call is null) return "Not captured yet: do the step in the application through the proxy, then refresh — or fill in «GraphQL-spørring» in the case so it runs on its own.";
        return null;
    }

    /// <summary>2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»): a case that carries its whole
    /// request is sent from the case itself — no proxy and no captured call — whenever the environment is known.</summary>
    public static bool FromCase(CaseRow row, bool environmentKnown) => environmentKnown && row.Case.SelfContained;

    public static string OutcomeLabel(ApiCaseOutcome outcome) => outcome switch
    {
        ApiCaseOutcome.Passed => "Passed",
        ApiCaseOutcome.Failed => "Failed",
        ApiCaseOutcome.NotAssessed => "Not assessed",
        _ => "Not run",
    };

    public static string OutcomeTone(ApiCaseOutcome outcome) => outcome switch
    {
        ApiCaseOutcome.Passed => "ok",
        ApiCaseOutcome.Failed => "bad",
        _ => "warn",
    };

    /// <summary>One Test Data value a case uses: «kode67-barn / kode6 / birkId» and its value now, or why it is missing.</summary>
    public sealed record TestDataUse(string Reference, string? Value, string? Problem);

    /// <summary>
    /// 2026-12-10 (user: «I dont want any hardcoded testdata»; «Check AQR UI»): the Test Data values a case reads in its changes, expected answer
    /// and GraphQL variables, resolved as the run resolves them (an empty M2LB barnRegistreringId is calculated from the row's BirkId).
    /// </summary>
    public static IReadOnlyList<TestDataUse> TestDataUses(string? changes, string? expect, string? variables, Func<string, BirkNext.TestData.TestDataResourceContent?> find) =>
        [.. new[] { changes, expect, variables }
            .SelectMany(t => System.Text.RegularExpressions.Regex.Matches(t ?? "", @"\{testdata:[^{}]+\}", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Select(m => m.Value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(reference =>
            {
                var (value, problem) = ApiCaseRunner.ResolveTestData(reference, find);
                return new TestDataUse(reference[10..^1].Replace("/", " / "), problem is null ? value : null, problem);
            })];
}
