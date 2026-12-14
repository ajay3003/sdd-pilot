using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-10 (user: «cant we add these to this flow?»; «that is dedicated browser»): Target Environments → Authentication → Sign-in per API.
/// Applications such as M2LB sign in once per API (one Entra scope each) and the dedicated browser only gets that sign-in when the application
/// calls the API — a page that is opened is not enough, and a page the tester's role may not use never calls it. This lists every API the
/// session has seen or a run was refused on, with what the tester can do in the dedicated browser. Nothing here names a project.
/// </summary>
public static class ApiSignInOverview
{
    /// <param name="known">2026-12-13 (user: «In the older version we had /person in Check sign-ins»): APIs the application is known to call
    /// (<see cref="ApiSignInKnownApis"/>): listed even before the dedicated browser calls them in this context («Not used yet»). They bring a page and
    /// operations only, never a sign-in or a refusal: those belong to this context (G4).</param>
    /// <param name="sourcePages">2026-12-14 (no guessed pages): the application's pages and the APIs each signs in to, from the imported source
    /// (<see cref="BirkNext.Api.Services.SignIn.ApiSignInSourcePages"/>). An API no page calls, and that was never seen on a page, has no page.</param>
    public static IReadOnlyList<ApiSignInArea> Build(IReadOnlyList<ObservedCall> calls, IReadOnlyList<(string Area, DateTimeOffset SeenAt, DateTimeOffset ExpiresAt)> signIns,
        IReadOnlyList<(string Area, DateTimeOffset At)> refusals, DateTimeOffset now, IReadOnlyList<KnownApi>? known = null,
        IReadOnlyList<BirkNext.Api.Services.SignIn.ApiSignInSourcePages.SignInPage>? sourcePages = null)
    {
        var areas = new Dictionary<string, (bool Bearer, string? Page)>(StringComparer.OrdinalIgnoreCase);
        var operations = new Dictionary<string, List<(string Name, string? Page)>>(StringComparer.OrdinalIgnoreCase);
        var knownOperations = new List<(string Area, ApiSignInOperation Operation)>();
        foreach (var call in calls.Where(c => !c.Resent).OrderBy(c => c.ObservedAt))
        {
            if (ApiArea(call.Host, call.Path) is not { } area) continue;
            var page = PageOf(call);
            areas[area] = (areas.TryGetValue(area, out var had) && had.Bearer || call.BearerSent, page ?? (had.Page));
            if (!operations.TryGetValue(area, out var ops)) operations[area] = ops = [];
            ops.Add((call.GraphQlOperationName is { Length: > 0 } op ? op : $"{call.Method} {call.Path}", page));
        }
        foreach (var s in signIns) if (IsApi(s.Area)) areas.TryAdd(s.Area, (true, null));
        foreach (var r in refusals) if (IsApi(r.Area)) areas.TryAdd(r.Area, (true, null));
        // Known but not called in this context: listed with what is known (page, operations); a seen API only gains the page and operations it lacks.
        var notUsed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in known ?? [])
        {
            if (!IsApi(k.Area)) continue;
            if (areas.TryAdd(k.Area, (k.SignInNeeded, k.Page))) notUsed[k.Area] = k.Source;
            else if (areas[k.Area].Page is null && k.Page is not null) areas[k.Area] = (areas[k.Area].Bearer, k.Page);
            if (!operations.TryGetValue(k.Area, out var ops)) operations[k.Area] = ops = [];
            var have = ops.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var op in k.Operations.Where(o => !have.Contains(o.Name))) knownOperations.Add((k.Area, op));
        }

        return [.. areas.Select(pair =>
        {
            var (area, (bearer, page)) = (pair.Key, pair.Value);
            var path = "/" + area.Split('/', 2)[1];
            var name = Name(path);
            var fromSource = sourcePages is null ? null : BirkNext.Api.Services.SignIn.ApiSignInSourcePages.PageFor(sourcePages, path);
            var also = fromSource?.Apis.Where(a => !string.Equals(a, path, StringComparison.OrdinalIgnoreCase)).Select(Name).ToList() ?? [];
            var signIn = signIns.Where(s => string.Equals(s.Area, area, StringComparison.OrdinalIgnoreCase)).Select(s => ((DateTimeOffset, DateTimeOffset)?)(s.SeenAt, s.ExpiresAt)).FirstOrDefault();
            var refused = refusals.Where(r => string.Equals(r.Area, area, StringComparison.OrdinalIgnoreCase)).Select(r => (DateTimeOffset?)r.At).FirstOrDefault();
            var ops = operations.TryGetValue(area, out var seenOps)
                ? seenOps.GroupBy(o => o.Name, StringComparer.Ordinal).Select(g => new ApiSignInOperation(g.Key, g.Select(o => o.Page).LastOrDefault(p => p is not null), g.Count()))
                    .Concat(knownOperations.Where(k => string.Equals(k.Area, area, StringComparison.OrdinalIgnoreCase)).Select(k => k.Operation with { Calls = 0 })
                        .DistinctBy(o => o.Name, StringComparer.Ordinal))
                    .OrderByDescending(o => o.Calls).ThenBy(o => o.Name, StringComparer.Ordinal).Take(15).ToList()
                : [];
            var unused = notUsed.TryGetValue(area, out var source) ? source : null;
            var action = ActionText(ops, page);
            // What to do, in the dedicated browser and the tab the tester signed in with: the action that calls the API when it is known.
            var todo = fromSource is { SearchRoute: { } search } ? $"In the dedicated browser, in the tab you signed in with: search on {search} and open the first hit ({fromSource.Route})."
                : fromSource is not null ? $"In the dedicated browser, in the tab you signed in with: open {fromSource.Route}."
                : action is not null ? $"In the dedicated browser, in the tab you signed in with: {action}."
                : page is not null ? $"In the dedicated browser, in the tab you signed in with: open {page} and use it once (a search or a list, not only the page)."
                : NoPage;
            ApiSignInArea Make(ApiSignInState state, DateTimeOffset? seen, DateTimeOffset? refusedAt, string advice) =>
                new ApiSignInArea(name, path, state, seen, refusedAt, page, advice)
                {
                    Operations = ops, Action = action, NotUsedYet = unused is not null, KnownFrom = unused,
                    SignInRoute = fromSource?.Route, SearchRoute = fromSource?.SearchRoute, AlsoSignsIn = also,
                };
            if (signIn is { } si && si.Item2 > now && (refused is null || si.Item1 >= refused))
                return Make(ApiSignInState.SignedIn, si.Item1, null, $"Signed in · seen {si.Item1.ToLocalTime():HH:mm}.");
            if (signIn is { } old && old.Item2 <= now)
                return Make(ApiSignInState.Expired, old.Item1, refused, $"The sign-in expired. {todo}");
            if (refused is { } at)
                return Make(ApiSignInState.Refused, null, at, $"A run was refused (HTTP 401): the dedicated browser has not called this API. {todo} " +
                    "If the application says you have no access, your role does not include this API: ask for it, or use another identity.");
            if (!bearer)
                return Make(ApiSignInState.NoSignInNeeded, null, null, unused is not null ? $"No sign-in needed (known from {unused})." : "The application calls it without a sign-in.");
            if (unused is not null)
                return Make(ApiSignInState.NotSignedIn, null, null, $"Not used yet in this session (known from {unused}), so the dedicated browser has no sign-in for it. {todo}");
            return Make(ApiSignInState.NotSignedIn, null, null, $"Not signed in yet. {todo}");
        }).OrderBy(a => a.State switch { ApiSignInState.Refused => 0, ApiSignInState.Expired => 1, ApiSignInState.NotSignedIn => 2, ApiSignInState.SignedIn => 3, _ => 4 }).ThenBy(a => a.Name)];
    }

    /// <summary>
    /// What the tester does so the application calls the API, from the most used operation and its page: «On /person: search (searchBarn)».
    /// The verb is read from the operation name (search…, get…/hent…, list…/all…); otherwise «use it». Null when nothing was seen.
    /// </summary>
    internal static string? ActionText(IReadOnlyList<ApiSignInOperation> ops, string? page) => ApiSignInActions.Text(ops, page);

    /// <summary>«host/api/person» for an API call; null for pages, files and the application's own settings.</summary>
    internal static string? ApiArea(string host, string path)
    {
        var area = TransientAuthenticatedApiContextStore.Area(host, path);
        return area is not null && IsApi(area) && path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length >= 2 ? area : null;
    }

    private static bool IsApi(string area) => area.Split('/', 2) is [_, var p] && p.StartsWith("api/", StringComparison.OrdinalIgnoreCase);

    /// <summary>«/api/person» → «Person».</summary>
    public static string Name(string path)
    {
        var last = path.TrimEnd('/').Split('/').Last();
        return last.Length == 0 ? path : char.ToUpperInvariant(last[0]) + last[1..];
    }

    /// <summary>The page the call came from (its Referer path), as a full address on the application. 2026-12-13: the start page («/») counts
    /// too — an API the application calls on its start page (access rights, say) was otherwise given a made-up page named after the API.</summary>
    internal static string? PageOf(ObservedCall call)
    {
        var referer = call.RequestHeaders.FirstOrDefault(h => string.Equals(h.Name, "Referer", StringComparison.OrdinalIgnoreCase));
        if (referer is null || referer.Masked || !Uri.TryCreate(referer.Value, UriKind.Absolute, out var page)) return null;
        return $"{page.Scheme}://{page.Authority}{(page.AbsolutePath is "" ? "/" : page.AbsolutePath)}";
    }

    /// <summary>2026-12-14: an API no page of the application calls (by source) and never seen on a page — no page is invented for it.</summary>
    public const string NoPage = ApiSignInRecipes.NoPage;
}
