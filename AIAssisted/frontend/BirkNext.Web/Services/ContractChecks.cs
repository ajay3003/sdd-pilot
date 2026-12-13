using BirkNext.ContractTesting;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-11 (user: «yes build it as AQR tab and remove it»): Contract Testing is the «Contract checks» tab of API Quality Review
/// (<c>/api-quality-review?view=contracts</c>). The old page route <c>/api-quality-review/contracts</c> redirects here. Contract Testing's own
/// sub-view parameter is <c>cview</c>, because <c>view</c> is API Quality Review's tab.
/// </summary>
public static class ContractChecks
{
    public const string ViewId = "contracts";
    public const string Base = "api-quality-review?view=" + ViewId;
    public const string OldRoute = "api-quality-review/contracts";

    public const string TabTooltip = "Checks each API against its OpenAPI or GraphQL contract: generated requests to the selected environment, plus contract "
        + "changes read from the source. Real calls and testplans are on the other tabs.";
    public const string RunningTooltip = "Calls the API: generated requests are sent to the selected Target Environment, and what was sent and received is saved in Execution Results.";
    public const string StaticTooltip = "Reads files only — no request is sent. Compares contract versions and the frontend's copy of a schema with the service's own contract.";
    public const string HiddenFilesTooltip = "Frontend client copies, schema extensions and test snapshots repeat a service's contract. They are hidden so you import "
        + "each API once, from the service that owns it.";

    /// <summary>A link into the tab with Contract Testing's own query (without a leading «?»), e.g. <c>contract=x&amp;cview=tests</c>.</summary>
    public static string Link(string? query = null) => string.IsNullOrEmpty(query) ? Base : $"{Base}&{query.TrimStart('?', '&')}";

    /// <summary>The tab address for an old <c>/api-quality-review/contracts?…</c> URL: every parameter is kept; the old <c>view</c> becomes <c>cview</c>.</summary>
    public static string Redirect(string? oldQuery)
    {
        var parts = (oldQuery ?? "").TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.StartsWith("view=", StringComparison.Ordinal) ? "c" + p : p);
        return Link(string.Join('&', parts));
    }

    /// <summary>The service's own contract (specification, generated documentation, plain source) — not a client copy, extension or test snapshot.</summary>
    public static bool IsServiceOwn(SourceContractCandidate c) => ContractSourceVariants.RoleHint(c.File) is not ("Client schema" or "Schema extension" or "Test snapshot");
}

/// <summary>
/// 2026-12-11: «From the source — no calls»: a frontend client copy of a GraphQL schema compared with the service schema it mirrors, by the
/// root operations Source Analysis read from both files (the snapshot keeps operations, not every type and field). The service file mirrored is the
/// same-protocol, service-own file of the same project that shares the most operations. Pure: no network, no store.
/// </summary>
public static class ContractDrift
{
    public sealed record Result(SourceContractCandidate Client, SourceContractCandidate Service, IReadOnlyList<string> MissingInService, IReadOnlyList<string> NotInClient)
    {
        public bool InSync => MissingInService.Count == 0 && NotInClient.Count == 0;
    }

    public static IReadOnlyList<Result> Compare(IReadOnlyCollection<SourceContractCandidate> files)
    {
        var results = new List<Result>();
        foreach (var client in files.Where(f => ContractSourceVariants.RoleHint(f.File) == "Client schema" && f.Operations.Count > 0))
        {
            var clientOps = new HashSet<string>(client.Operations, StringComparer.OrdinalIgnoreCase);
            var service = files
                .Where(s => s.ContractId != client.ContractId && s.ProjectKey == client.ProjectKey && s.Type == client.Type && ContractChecks.IsServiceOwn(s) && s.Operations.Count > 0)
                .Select(s => (File: s, Shared: s.Operations.Count(clientOps.Contains)))
                .Where(x => x.Shared > 0)
                .OrderByDescending(x => x.Shared).ThenBy(x => x.File.File, StringComparer.Ordinal)
                .Select(x => x.File).FirstOrDefault();
            if (service is null) continue;
            var serviceOps = new HashSet<string>(service.Operations, StringComparer.OrdinalIgnoreCase);
            results.Add(new(client, service,
                [.. client.Operations.Where(o => !serviceOps.Contains(o)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)],
                [.. service.Operations.Where(o => !clientOps.Contains(o)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)]));
        }
        return [.. results.OrderBy(r => r.InSync).ThenBy(r => r.Client.File, StringComparer.Ordinal)];
    }
}

/// <summary>
/// 2026-12-11 (agreed Contract checks gaps): what a run of contract tests needs and shows, in API Quality Review's terms — the sign-in each
/// API area uses (from the readiness the backend computed: «API area» and «Authentication»), when a run asks first, why Run is disabled, and the
/// results as rows (operation, Passed/Failed/Not run, why, link to Execution Results) grouped per API area. Pure.
/// </summary>
public static class ContractRunPresentation
{
    /// <summary>A run of more tests than this asks first: it sends that many requests to the Target Environment.</summary>
    public const int ConfirmAbove = 10;
    public const string NoArea = "No API area matched";

    /// <summary>2026-12-13 (status honesty): Blocked (stopped before sending) and NotJudged (no expected outcome, cancelled, skipped,
    /// interrupted or still running) are their own outcomes — never counted or coloured as Failed.</summary>
    public enum Outcome { Passed, Failed, Blocked, NotJudged, NotRun }
    public sealed record SignInGroup(string Area, string SignIn, bool Ok, int Tests);
    public sealed record Row(Guid TestId, string Test, string Operation, Outcome Outcome, string Why, string? Href);
    public sealed record Group(string Area, IReadOnlyList<Row> Rows)
    {
        public int Passed => Rows.Count(r => r.Outcome == Outcome.Passed);
        public int Failed => Rows.Count(r => r.Outcome == Outcome.Failed);
        public int NotRun => Rows.Count(r => r.Outcome == Outcome.NotRun);
        public int Blocked => Rows.Count(r => r.Outcome == Outcome.Blocked);
        public int NotJudged => Rows.Count(r => r.Outcome == Outcome.NotJudged);

        /// <summary>«Area — 2 passed, 1 failed, 1 blocked, 3 not run»: blocked and not judged are named only when there are any.</summary>
        public string Summary => $"{Area} — {Passed} passed, {Failed} failed{(Blocked > 0 ? $", {Blocked} blocked" : "")}{(NotJudged > 0 ? $", {NotJudged} not judged" : "")}, {NotRun} not run";
    }

    /// <summary>The tag text of an outcome.</summary>
    public static string OutcomeText(Outcome o) => o switch
    {
        Outcome.Passed => "Passed", Outcome.Failed => "Failed", Outcome.Blocked => "Blocked", Outcome.NotJudged => "Not judged", _ => "Not run",
    };

    /// <summary>The kit colour of an outcome: only Failed is red; Blocked is amber; Not judged and Not run are neutral.</summary>
    public static BirkNext.Ui.UiColor OutcomeColor(Outcome o) => o switch
    {
        Outcome.Passed => BirkNext.Ui.UiColor.Success, Outcome.Failed => BirkNext.Ui.UiColor.Danger, Outcome.Blocked => BirkNext.Ui.UiColor.Warning, _ => BirkNext.Ui.UiColor.Neutral,
    };

    /// <summary>The outcome a stored execution state reads as.</summary>
    public static Outcome OutcomeOf(BirkNext.ExecutionEvidence.ExecutionState state) => state switch
    {
        BirkNext.ExecutionEvidence.ExecutionState.Passed => Outcome.Passed,
        BirkNext.ExecutionEvidence.ExecutionState.Failed or BirkNext.ExecutionEvidence.ExecutionState.Error or BirkNext.ExecutionEvidence.ExecutionState.TimedOut => Outcome.Failed,
        BirkNext.ExecutionEvidence.ExecutionState.Blocked => Outcome.Blocked,
        _ => Outcome.NotJudged,
    };

    /// <summary>The API area a test's call belongs to («Barn lookup (barn)»), from its readiness; tests outside every area share one group.</summary>
    public static string Area(ContractTestView v) =>
        v.Readiness.Items.FirstOrDefault(i => i.Area == "API area") is { } item ? item.Text.Split(':')[0].Trim() : NoArea;

    /// <summary>The sign-in each API area of the chosen tests uses; not OK when any of its tests lacks one.</summary>
    public static IReadOnlyList<SignInGroup> SignIns(IEnumerable<ContractTestView> tests) =>
        [.. tests.GroupBy(Area).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var auth = g.Select(t => t.Readiness.Items.FirstOrDefault(i => i.Area == "Authentication")).Where(i => i is not null).Select(i => i!).ToList();
            var area = g.Select(t => t.Readiness.Items.FirstOrDefault(i => i.Area == "API area")).Where(i => i is not null).Select(i => i!).ToList();
            var problem = area.Concat(auth).FirstOrDefault(i => i.State is ReadinessItemState.Missing or ReadinessItemState.Blocked);
            return new SignInGroup(g.Key, problem?.Text ?? auth.FirstOrDefault()?.Text ?? "No sign-in needed.", problem is null, g.Count());
        })];

    public static bool NeedsConfirmation(int selected) => selected > ConfirmAbove;

    public static string ConfirmMessage(int selected, string environment, int areas) =>
        $"This sends {selected} requests to {environment}{(areas > 1 ? $", in {areas} API areas" : "")}. What was sent and received is saved in Execution Results.";

    /// <summary>Why «Run selected» cannot run now; null when it can.</summary>
    public static string? RunDisabledReason(bool busy, bool hasEnvironment, int selected) =>
        busy ? "Wait: an import or run is still in progress."
        : !hasEnvironment ? "Choose a Target Environment first: the tests are sent to it."
        : selected == 0 ? "Select at least one ready test to run."
        : null;

    /// <summary>One row per test: its latest result in Execution Results, or why it has not run (the first readiness problem).</summary>
    public static IReadOnlyList<Group> Results(IEnumerable<ContractTestView> tests) =>
        [.. tests.Select(t => (Area: Area(t), Row: ToRow(t))).GroupBy(x => x.Area).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Group(g.Key, [.. g.Select(x => x.Row).OrderBy(r => r.Outcome == Outcome.Failed ? 0 : r.Outcome == Outcome.Blocked ? 1 : r.Outcome == Outcome.NotRun ? 3 : 2).ThenBy(r => r.Operation, StringComparer.Ordinal)]))];

    private static Row ToRow(ContractTestView v)
    {
        if (v.Last is { } last)
        {
            var passed = last.State == BirkNext.ExecutionEvidence.ExecutionState.Passed;
            var why = (passed ? "Answered as the contract says" : last.State switch
            {
                BirkNext.ExecutionEvidence.ExecutionState.Failed => "The answer did not match the contract",
                BirkNext.ExecutionEvidence.ExecutionState.NotAssessed => "Not assessed: the test has no expected outcome",
                BirkNext.ExecutionEvidence.ExecutionState.Blocked => "Blocked before sending",
                _ => last.State.ToString(),
            }) + (last.HttpStatus is { } code ? $" (HTTP {code})" : "") + $" · {last.At.ToLocalTime():dd.MM HH:mm}";
            return new(v.Test.Id, v.Test.Name, v.Test.Operation, OutcomeOf(last.State), why, $"execution-results?run={last.RunId}&call={last.CallId}");
        }
        var problem = v.Readiness.Items.FirstOrDefault(i => i.State is ReadinessItemState.Blocked or ReadinessItemState.Missing);
        return new(v.Test.Id, v.Test.Name, v.Test.Operation, Outcome.NotRun, problem is null ? "Ready; not run yet." : $"{problem.Area}: {problem.Text}", null);
    }
}
