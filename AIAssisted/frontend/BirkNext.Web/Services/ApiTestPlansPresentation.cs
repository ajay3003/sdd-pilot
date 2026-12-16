using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-06: API Quality Review → «Testplaner». Which testplans start selected, which captured call each API case starts from, how cases are
/// grouped (one group per REST route or GraphQL operation; a case in several selected testplans is shown once) and the words for a run. Pure.
/// </summary>
public static class ApiTestPlansPresentation
{
    public const string ViewId = "testplaner";
    public const string RunAsViewId = "runas";
    public static string StorageKey(string? projectKey) => $"birknext.aqr.testplans.{projectKey ?? "all"}";

    /// <summary>2026-12-11: the seeded Kode 6/7 API testplan — the former «M01 – Gradert tilgang (Kode 6/7)» page (/security-classification-review)
    /// redirects to it here.</summary>
    public const string Kode67PlanKey = "m2lb-kode67-api-ende-til-ende";
    public static string Kode67Href => Href(Kode67PlanKey);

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
    /// <summary>2026-12-10 (user: «Testplans checked by API review»): Automated testplans keeps only the cases that send a request of their own (or
    /// from a captured call); a case proved only by Run API Quality Review checks is listed in that tab instead. Plans left without cases drop out.
    /// Archived plans stay (shown disabled), sorted last.</summary>
    public static List<ApiTestPlanView> ForAutomatedList(IEnumerable<ApiTestPlanView> plans) =>
        [.. plans.Select(p => p with { Cases = [.. p.Cases.Where(ApiReviewCaseChecks.InAutomatedList)] }).Where(p => p.Cases.Count > 0)
            .OrderBy(p => p.Archived)];

    public const string ArchivedTip = "Archived in Testplaner. Restore it there to run it.";

    /// <summary>2026-12-12 (D4, TesterJourneysRealM2lbTests): a link (?plan=) to a testplan that is deleted or archived. The page then shows the
    /// earlier choice, says why, and never runs automatically: a stale «Kjør i API Quality Review» link must not run every other testplan.
    /// Null when the link names an active plan or names none.</summary>
    public static string? LinkedPlanProblem(IReadOnlyList<ApiTestPlanView> allPlans, string? linked)
    {
        if (linked is not { Length: > 0 }) return null;
        bool Named(ApiTestPlanView p) => string.Equals(p.SeedKey, linked, StringComparison.OrdinalIgnoreCase) || p.PlanId.ToString() == linked;
        if (allPlans.Any(p => !p.Archived && Named(p))) return null;
        return allPlans.Any(p => p.Archived && Named(p))
            ? "The testplan in the link is archived in Testplaner. Restore it there to run it. Nothing was run automatically."
            : "The testplan in the link no longer exists (it was deleted in Testplaner). Showing your earlier choice instead. Nothing was run automatically.";
    }

    public static IReadOnlySet<Guid> InitialSelection(IReadOnlyList<ApiTestPlanView> allPlans, string? linked, IReadOnlyCollection<string>? saved)
    {
        // 2026-12-10: an archived plan is never selected (it is listed disabled until it is restored in Testplaner).
        var plans = allPlans.Where(p => !p.Archived).ToList();
        if (linked is { Length: > 0 })
        {
            var named = plans.Where(p => string.Equals(p.SeedKey, linked, StringComparison.OrdinalIgnoreCase) || p.PlanId.ToString() == linked).Select(p => p.PlanId).ToHashSet();
            if (named.Count > 0) return named;
        }
        // 2026-12-13 (user decision): a saved empty selection («Clear all») is a real choice and stays empty after a reload or Refresh. Only a
        // selection never saved (null) starts with every testplan — and one that names only plans since deleted or archived, which is no choice left.
        if (saved is { Count: 0 }) return new HashSet<Guid>();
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
        foreach (var plan in plans.Where(p => selected.Contains(p.PlanId) && !p.Archived))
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
    public static string? CannotRun(CaseRow row, bool sessionActive, bool environmentKnown = false, IReadOnlyDictionary<string, ApiCaseRunAsStatus>? runAs = null,
        SignInContext? signIn = null)
    {
        // 2026-12-11 («Kjør som»): a case run as a person whose sign-in is missing says which person (the backend checks again when it runs).
        if (row.Case.RunAs is { Length: > 0 } who && runAs is not null && runAs.TryGetValue(who, out var status) && !status.Ready) return status.Reason;
        if (!row.Case.Readable) return "This case names no REST route or GraphQL operation (set «REST-rute eller GraphQL-operasjon» in the testplan).";
        if (!row.Case.ReadOnly) return $"A {row.Case.Method} call is never resent by BirkNext. Do the step in the application; the call is judged in Seen in real use.";
        // 2026-12-12 (final hardening): a case sent from the case to an environment that requires sign-in, with no sign-in for it, is held.
        if (FromCase(row, environmentKnown)) return HeldForSignIn(row, signIn);
        if (!sessionActive) return row.Case.Kind == ApiCallKind.GraphQl
            ? "Start the Local HTTPS proxy in Endpoint Discovery and use the application through it — or fill in «GraphQL-spørring» in the case so it runs on its own."
            : "Start the Local HTTPS proxy in Endpoint Discovery and sign in to the application through it.";
        if (row.Call is null) return "Not captured yet: do the step in the application through the proxy, then refresh — or fill in «GraphQL-spørring» in the case so it runs on its own.";
        return null;
    }

    /// <summary>
    /// 2026-12-12 (final hardening): what the client knows about the run's sign-in. <see cref="RequiresSignIn"/> — the Target Environment requires
    /// sign-in (sign-in required, or Microsoft Entra ID); <see cref="NoSignIn"/> — neither unattended login nor a signed-in proxy session is in effect
    /// (the top banner's «Not connected»); <see cref="Credentials"/> — the environment's API credentials (null = not known, then nothing is held
    /// here and the backend decides; it refuses too).
    /// </summary>
    /// <param name="Step">2026-12-13: the header's sign-in state for the environment — the missing step a held case names, with its fix.</param>
    public sealed record SignInContext(bool RequiresSignIn, bool NoSignIn, IReadOnlyList<BirkNext.ExecutionEvidence.ApiServiceCredentialView>? Credentials, string? GraphQlEndpoint = null,
        BirkNext.Web.Components.SignInStatusLight.LightState? Step = null);

    /// <summary>2026-12-12 (final hardening): the environment requires sign-in — configured as required, or its provider is Microsoft Entra ID.</summary>
    public static bool RequiresSignIn(BirkNext.Web.Models.FrontendAuthenticationSettings? authentication) =>
        authentication is not null && (authentication.RequiresAuthentication || authentication.AuthenticationType == BirkNext.Web.Models.FrontendAuthenticationType.MicrosoftEntraId);

    /// <summary>
    /// 2026-12-12 (final hardening): why a case sent from the case is held — the environment requires sign-in and the case's sign-in would be
    /// none (no unattended login, no proxy session, no API credential for its API; «Egen» never uses a credential). Null = not held. A «Kjør som»
    /// case is left to its own readiness.
    /// </summary>
    public static string? HeldForSignIn(CaseRow row, SignInContext? signIn)
    {
        if (signIn is not { RequiresSignIn: true, NoSignIn: true, Credentials: { } credentials }) return null;
        if (row.Case.RunAs is { Length: > 0 }) return null;
        var path = row.Case.Path is { Length: > 0 } p ? p : row.Case.Kind == ApiCallKind.GraphQl ? signIn.GraphQlEndpoint : null;
        if (!row.Case.OwnSignIn && HasCredentialFor(credentials, path)) return null;
        return ApiTestPlans.NoSignInHeld;
    }

    /// <summary>2026-12-12 (final hardening): an API credential applies to the call — the environment's own (no area), or one whose area holds
    /// the path (whole segments, as the backend matches).</summary>
    public static bool HasCredentialFor(IReadOnlyList<BirkNext.ExecutionEvidence.ApiServiceCredentialView> credentials, string? pathOrUrl)
    {
        var path = (Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.AbsolutePath : (pathOrUrl ?? "").Split('?')[0]).TrimEnd('/');
        return credentials.Any(c => c.Kind != BirkNext.ExecutionEvidence.ExecutionAuthenticationKind.None && (c.ApiArea is not { Length: > 0 } area
            || ("/" + area.Trim('/')) is var a && (path.Equals(a, StringComparison.OrdinalIgnoreCase) || path.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>
    /// 2026-12-12 (final hardening): the automatic run's summary — «sent» counts only cases that got an HTTP answer; cases that could not reach
    /// the target and cases held (no sign-in, waiting for sign-in, refused before sending) are listed apart. «0 sent — 13 could not reach the target».
    /// </summary>
    public static string AutoRunSummary(IReadOnlyList<ApiCaseRunResult> latest, bool othersNotSent)
    {
        var sent = latest.Where(r => r.Status is not null).ToList();
        var unreachable = latest.Count(r => r.Status is null && r.Cause == ApiCaseCause.Unreachable);
        var held = latest.Count(r => r.Status is null && r.Cause != ApiCaseCause.Unreachable);
        var text = $"{sent.Count} sent";
        var parts = new List<string>();
        if (sent.Count > 0)
            parts.Add($"{sent.Count(r => r.Outcome == ApiCaseOutcome.Passed)} passed, {sent.Count(r => r.Outcome == ApiCaseOutcome.Failed)} failed, {sent.Count(r => r.Outcome is ApiCaseOutcome.NotAssessed or ApiCaseOutcome.Refused)} not judged");
        if (unreachable > 0) parts.Add($"{unreachable} could not reach the target");
        if (held > 0) parts.Add($"{held} held, not sent (see why below)");
        if (parts.Count > 0) text += " — " + string.Join("; ", parts);
        return text + "." + (othersNotSent ? " Cases without their own request or a captured call were not sent." : "");
    }

    /// <summary>2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»): a case that carries its whole
    /// request is sent from the case itself — no proxy and no captured call — whenever the environment is known.</summary>
    /// <summary>2026-12-11: «Runs as Saksbehandler B» — the person's name from Test Data when known, else the row reference.</summary>
    public static string RunAsLabel(string runAs, IReadOnlyDictionary<string, ApiCaseRunAsStatus>? statuses) =>
        statuses is not null && statuses.TryGetValue(runAs, out var s) ? s.Name : runAs;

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

    // ── 2026-12-10 (user: «planned list of APIs before a run» + «grouped why summary at the top of a plan run») ──────────────────────────────

    /// <summary>One API the selected testplans' cases call: how many cases, which operations, and the dedicated browser's sign-in for it (null = not known).</summary>
    public sealed record PlannedApi(string Api, string Name, int Cases, IReadOnlyList<string> Operations, ApiSignInArea? SignIn);

    /// <summary>«/api/skole» for «/api/skole/graphql/» or a full address; «/x» for a path outside /api; null for nothing.</summary>
    public static string? ApiArea(string? pathOrUrl)
    {
        if (string.IsNullOrWhiteSpace(pathOrUrl)) return null;
        var path = Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.AbsolutePath : pathOrUrl.Split('?')[0];
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return null;
        return segments.Length >= 2 && string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase)
            ? $"/api/{segments[1].ToLowerInvariant()}" : $"/{segments[0].ToLowerInvariant()}";
    }

    /// <summary>«Skole» for «/api/skole».</summary>
    public static string ApiName(string api)
    {
        var last = api.TrimEnd('/').Split('/').LastOrDefault() ?? api;
        return last.Length == 0 ? api : char.ToUpperInvariant(last[0]) + last[1..];
    }

    /// <summary>
    /// The APIs the cases of <paramref name="groups"/> call, most cases first: the case's own path, else the environment's GraphQL endpoint for a
    /// GraphQL case, else the captured call's path. Each carries the dedicated browser's sign-in for it when <paramref name="signIns"/> is known.
    /// </summary>
    public static IReadOnlyList<PlannedApi> PlannedApis(IReadOnlyList<Group> groups, string? graphQlEndpoint, IReadOnlyList<ApiSignInArea>? signIns) =>
        [.. groups.SelectMany(g => g.Rows)
            .Select(r => (Row: r, Api: ApiArea(r.Case.Path) ?? (r.Case.Kind == ApiCallKind.GraphQl ? ApiArea(graphQlEndpoint) : null) ?? ApiArea(r.Call?.Path)))
            .Where(x => x.Api is not null)
            .GroupBy(x => x.Api!, StringComparer.OrdinalIgnoreCase)
            .Select(g => new PlannedApi(g.Key, ApiName(g.Key), g.Select(x => (x.Row.PlanId, x.Row.Case.CaseId)).Distinct().Count(),
                [.. g.Select(x => x.Row.Case.OperationName ?? (x.Row.Case.Method is { } m && x.Row.Case.Path is { } p ? $"{m} {p}" : x.Row.Case.Display)).OfType<string>().Distinct(StringComparer.Ordinal)],
                signIns?.FirstOrDefault(a => string.Equals(a.Path, g.Key, StringComparison.OrdinalIgnoreCase))))
            .OrderByDescending(a => a.Cases).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>One line of the run's «why»: the cases that share a cause (and API), with the first case's full explanation as advice.</summary>
    public sealed record WhyLine(ApiCaseCause Cause, string? Api, int Cases, string Text, string Advice, AlertSeverity Severity);

    /// <summary>The newest run of each case in <paramref name="caseKeys"/> («planId|caseId»; null = every case).</summary>
    public static IReadOnlyList<ApiCaseRunResult> Latest(IReadOnlyList<ApiCaseRunResult> runs, IReadOnlySet<string>? caseKeys) =>
        [.. runs.Where(r => caseKeys is null || caseKeys.Contains($"{r.PlanId}|{r.CaseId}"))
            .GroupBy(r => (r.PlanId, r.CaseId)).Select(g => g.OrderByDescending(r => r.At).First())];

    /// <summary>«9 passed · 5 failed · 16 not judged» for the newest run of each case.</summary>
    public static string Tally(IReadOnlyList<ApiCaseRunResult> latest)
    {
        var parts = new List<string>();
        void Add(int n, string label) { if (n > 0) parts.Add($"{n} {label}"); }
        Add(latest.Count(r => r.Outcome == ApiCaseOutcome.Passed), "passed");
        Add(latest.Count(r => r.Outcome == ApiCaseOutcome.Failed), "failed");
        Add(latest.Count(r => r.Outcome == ApiCaseOutcome.NotAssessed), "not judged");
        Add(latest.Count(r => r.Outcome == ApiCaseOutcome.Refused), "not run");
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// Why the newest runs did not pass, one line per cause and API, most cases first: «Skole (/api/skole): 16 cases waiting for sign-in».
    /// Failed checks are one line of their own; a passed case is not listed.
    /// </summary>
    public static IReadOnlyList<WhyLine> Why(IReadOnlyList<ApiCaseRunResult> latest)
    {
        // 2026-12-12 (Kode67StandInTests): a case that EXPECTS the refusal (K67-API-05/-10: B may not read the audit log / the report) passes with
        // Cause NotPermitted; it was listed in red as «lacks the permission» although every case passed.
        var lines = latest.Where(r => r.Cause != ApiCaseCause.None && r.Outcome != ApiCaseOutcome.Passed)
            .GroupBy(r => (r.Cause, Api: r.Cause is ApiCaseCause.CaseIncomplete ? null : r.Api))
            .Select(g =>
            {
                var n = g.Count();
                var cases = n == 1 ? "1 case" : $"{n} cases";
                var api = g.Key.Api is { } a ? $"{ApiName(a)} ({a}): " : "";
                var (text, severity) = g.Key.Cause switch
                {
                    ApiCaseCause.WaitingForSignIn => ($"{api}{cases} waiting for sign-in — not sent", AlertSeverity.Warning),
                    ApiCaseCause.SignInRefused => ($"{api}{cases} refused the sign-in (HTTP 401)", AlertSeverity.Warning),
                    ApiCaseCause.NotPermitted => ($"{api}{cases} — the signed-in user lacks the permission (a role question, not the sign-in)", AlertSeverity.Danger),
                    ApiCaseCause.SignInNotAvailable => ($"{api}{cases} — no sign-in available", AlertSeverity.Warning),
                    ApiCaseCause.Unreachable => ($"{api}{cases} — the server could not be reached", AlertSeverity.Danger),
                    ApiCaseCause.NotSupported => ($"{api}{cases} — not supported: BirkNext cannot test this API area", AlertSeverity.Info),
                    // 2026-12-12 (Kode67StandInTests): was the default «incomplete — the case lacks what it needs», which sent the tester to the case.
                    ApiCaseCause.WrongIdentity => ($"{api}{cases} — signed in as another person than «Kjør som»: not sent", AlertSeverity.Warning),
                    ApiCaseCause.NeedsApiCredential => ($"{api}{cases} — only an application may call it: add an API credential (Target Environments → Authentication)", AlertSeverity.Warning),
                    _ => ($"{cases} incomplete — the case lacks what it needs to run", AlertSeverity.Info),
                };
                return new WhyLine(g.Key.Cause, g.Key.Api, n, text, g.OrderByDescending(r => r.At).First().Message, severity);
            }).ToList();
        var failed = latest.Count(r => r.Outcome == ApiCaseOutcome.Failed && r.Cause == ApiCaseCause.None);
        if (failed > 0)
            lines.Add(new WhyLine(ApiCaseCause.None, null, failed, $"{(failed == 1 ? "1 case failed its checks" : $"{failed} cases failed their checks")} — see each case below",
                "The API answered; one or more of the case's expected values did not hold.", AlertSeverity.Danger));
        return [.. lines.OrderByDescending(l => l.Cases)];
    }
}
