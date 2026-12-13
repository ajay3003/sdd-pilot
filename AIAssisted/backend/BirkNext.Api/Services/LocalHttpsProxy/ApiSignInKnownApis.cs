using System.Collections.Concurrent;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.ExecutionEvidence;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>One API the application is known to call: its area («host/api/person»), whether a person's sign-in is needed, the page that calls it
/// and its operations (Calls = 0). Never a token, a sign-in or a refusal.</summary>
public sealed record KnownApi(string Area, bool SignInNeeded, string? Page, IReadOnlyList<ApiSignInOperation> Operations, string Source);

/// <summary>
/// 2026-12-13 (user: «In the older version we had /person in Check sign-ins. How is it handled now?»): Sign-in per API listed an API only after the
/// dedicated browser called it in the current environment context, so after a restart, a new proxy session or a changed environment only the
/// start page's APIs were there (Autorisasjon) and Person — with its «Open in dedicated browser» — was missing until the tester went to /person by
/// hand. These are the APIs the application is known to call, from (1) the environment's API areas (seeded from the application's source; a
/// person's sign-in only, supported only), (2) the saved «Real calls» of the environment and (3) the calls the dedicated browser made in earlier
/// contexts of the same environment (memory only). Pages and operation names only: no header, body, value or token is kept.
/// </summary>
public sealed class ApiSignInKnownApis(ApiAreaStore? areas = null, SavedCallStore? saved = null)
{
    public const string FromAreas = "the application's API areas", FromSavedCalls = "saved real calls", FromEarlierSession = "an earlier session";
    private const int MaxAreas = 50, MaxOperations = 15;

    /// <summary>profile → area → what an earlier context saw (operations by name, the page each was called from, whether a sign-in was sent).</summary>
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Remembered>> _earlier = new(StringComparer.Ordinal);

    private sealed class Remembered
    {
        public bool Bearer;
        public string? Page;
        public readonly Dictionary<string, string?> Operations = new(StringComparer.Ordinal);
    }

    /// <summary>Keeps the APIs (pages and operation names) the dedicated browser called, per environment, for later contexts of it.</summary>
    public void Remember(string profileId, IReadOnlyList<ObservedCall> calls)
    {
        if (string.IsNullOrWhiteSpace(profileId) || calls.Count == 0) return;
        var mine = _earlier.GetOrAdd(profileId, _ => new(StringComparer.OrdinalIgnoreCase));
        foreach (var call in calls.Where(c => !c.Resent).OrderBy(c => c.ObservedAt))
        {
            if (ApiSignInOverview.ApiArea(call.Host, call.Path) is not { } area) continue;
            if (!mine.ContainsKey(area) && mine.Count >= MaxAreas) continue;
            var r = mine.GetOrAdd(area, _ => new Remembered());
            lock (r)
            {
                var page = ApiSignInOverview.PageOf(call);
                r.Bearer |= call.BearerSent;
                r.Page ??= page;
                var name = call.GraphQlOperationName is { Length: > 0 } op ? op : $"{call.Method} {call.Path.Split('?')[0]}";
                if (r.Operations.ContainsKey(name)) { if (page is not null) r.Operations[name] = page; }
                else if (r.Operations.Count < MaxOperations) r.Operations[name] = page;
            }
        }
    }

    /// <summary>Forgets what earlier contexts saw (local data reset).</summary>
    public void Forget(string? profileId = null)
    {
        if (profileId is null) _earlier.Clear();
        else _earlier.TryRemove(profileId, out _);
    }

    /// <summary>
    /// The known APIs of the environment. <paramref name="targetUrl"/> gives the host of the API areas (they are paths); without it the areas are
    /// left out. An area that needs no sign-in is known as such; an area that is not supported, or that is called with an API credential (client
    /// credentials, API key) and not with a person's sign-in, is not listed by its definition (the dedicated browser never signs in to it).
    /// </summary>
    public IReadOnlyList<KnownApi> For(string profileId, string? targetUrl)
    {
        var all = new Dictionary<string, KnownApi>(StringComparer.OrdinalIgnoreCase);
        void Add(KnownApi api)
        {
            if (!all.TryGetValue(api.Area, out var have)) { all[api.Area] = api; return; }
            var names = have.Operations.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
            all[api.Area] = have with
            {
                SignInNeeded = have.SignInNeeded || api.SignInNeeded, Page = have.Page ?? api.Page,
                Operations = [.. have.Operations, .. api.Operations.Where(o => !names.Contains(o.Name))],
            };
        }

        if (areas is not null && Uri.TryCreate(targetUrl, UriKind.Absolute, out var target))
        {
            var origin = $"{target.Scheme}://{target.Authority}";
            foreach (var group in areas.Areas(profileId).Where(a => a.Supported).Select(a => (Def: WithSeedHints(a), Area: TransientAuthenticatedApiContextStore.Area(target.IdnHost, a.Area)))
                         .Where(x => x.Area is not null).GroupBy(x => x.Area!, StringComparer.OrdinalIgnoreCase))
            {
                var person = group.Where(x => x.Def.SignIn == ApiAreaSignIn.Person).Select(x => x.Def).ToList();
                var none = group.Any(x => x.Def.SignIn == ApiAreaSignIn.None);
                if (person.Count == 0 && !none) continue; // only API credentials: the dedicated browser never signs in to it
                var withPage = person.FirstOrDefault(d => d.Page is not null);
                var page = withPage?.Page is { } p && ApiSignInRecipes.SafeRoute(p) ? origin + p : null;
                var ops = person.Where(d => d.Operation is { Length: > 0 }).Select(d => new ApiSignInOperation(d.Operation!, d.Page is { } dp && ApiSignInRecipes.SafeRoute(dp) ? origin + dp : null, 0))
                    .DistinctBy(o => o.Name, StringComparer.Ordinal).ToList();
                Add(new KnownApi(group.Key, person.Count > 0, page, ops, FromAreas));
            }
        }

        foreach (var call in saved?.For(profileId).Select(s => s.Call) ?? [])
        {
            if (ApiSignInOverview.ApiArea(call.Host, call.Path) is not { } area) continue;
            var page = ApiSignInOverview.PageOf(call);
            var name = call.GraphQlOperationName is { Length: > 0 } op ? op : $"{call.Method} {call.Path.Split('?')[0]}";
            Add(new KnownApi(area, call.BearerSent, page, [new ApiSignInOperation(name, page, 0)], FromSavedCalls));
        }

        if (_earlier.TryGetValue(profileId, out var earlier))
            foreach (var (area, r) in earlier)
                lock (r) Add(new KnownApi(area, r.Bearer, r.Page, [.. r.Operations.Select(o => new ApiSignInOperation(o.Key, o.Value, 0))], FromEarlierSession));

        // With a target, only its host: an earlier context may have had another address (the same «/api/person» twice would mislead).
        var host = Uri.TryCreate(targetUrl, UriKind.Absolute, out var t) ? t.IdnHost.ToLowerInvariant() + "/" : null;
        return [.. all.Values.Where(a => host is null || a.Area.StartsWith(host, StringComparison.OrdinalIgnoreCase)).Take(MaxAreas)
            .Select(a => a with { Operations = [.. a.Operations.Take(MaxOperations)] })];
    }

    /// <summary>A seeded area stored before its page and operation were in the seed gets them from BirkNext's seed (unless a person edited it).</summary>
    private static ApiAreaDefinition WithSeedHints(ApiAreaDefinition a)
    {
        if (a.Page is not null || a.Edited || a.SeedKey is not { } key || ApiAreaCatalog.Find(key) is not { } seed) return a;
        return seed.Areas.FirstOrDefault(s => string.Equals(s.Area, a.Area, StringComparison.OrdinalIgnoreCase)) is { } s ? a with { Page = s.Page, Operation = s.Operation } : a;
    }
}
