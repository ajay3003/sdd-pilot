using BirkNext.LocalHttpsProxy;
using BirkNext.TestData;

namespace BirkNext.Web.Services;

/// <summary>The search term «Open in dedicated browser» types: a QA test child's surname from Test Data, and where it came from.</summary>
/// <param name="Term">«Anand».</param>
/// <param name="Child">The test child it was taken from («M2LB Ajaybarn Anand»).</param>
/// <param name="Source">The Test Data resource's label («M2LB QA – alle testbarn»).</param>
public sealed record ApiSignInSearchTerm(string Term, string Child, string Source, string Alias);

/// <summary>
/// 2026-12-13 (user: «… /person and Anand as search criteria …»; «do not hardcode the name»): the search term comes from Test Data — the test
/// children of the active Target Environment. No name is written here.
/// </summary>
public static class ApiSignInSearchTerms
{
    private static readonly string[] NameColumns = ["navn", "name", "fulltNavn", "fullName"];

    /// <summary>
    /// A dataset of test children is one whose rows have a name and a BirkId. Resources of this environment come before shared ones, then
    /// one whose label names the environment type («QA»), then the one with most children. In it, the first ordinary child (a value starting
    /// with «Ordin»: no protected address, no Kode 6/7) is preferred, else the first child. The term is the child's surname (the last word
    /// of the name). Null when Test Data has no test children.
    /// </summary>
    public static ApiSignInSearchTerm? Choose(IEnumerable<TestDataResourceView>? resources, string? profileId, string? environmentType)
    {
        var candidates = (resources ?? [])
            .Where(r => r.Content.Kind == TestDataResourceKind.Dataset && (r.EnvironmentId is null || string.Equals(r.EnvironmentId, profileId, StringComparison.Ordinal)))
            .Select(r => (Resource: r, Children: r.Content.Rows.Select(row => (Row: row, Name: NameOf(row))).Where(c => c.Name is not null && IsChild(c.Row)).ToList()))
            .Where(c => c.Children.Count > 0)
            .OrderByDescending(c => c.Resource.EnvironmentId is not null)
            .ThenByDescending(c => MentionsType(c.Resource.Label, environmentType))
            .ThenByDescending(c => c.Children.Count)
            .ThenBy(c => c.Resource.Alias, StringComparer.Ordinal)
            .ToList();
        foreach (var (resource, children) in candidates)
        {
            var (_, name) = children.FirstOrDefault(c => c.Row.Values.Any(v => v.Value?.StartsWith("Ordin", StringComparison.OrdinalIgnoreCase) == true)) is { Name: not null } ordinary
                ? ordinary : children[0];
            var surname = name!.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1];
            var term = ApiSignInRecipes.SafeTerm(surname) ?? ApiSignInRecipes.SafeTerm(name);
            if (term is not null) return new ApiSignInSearchTerm(term, name, resource.Label is { Length: > 0 } label ? label : resource.Alias, resource.Alias);
        }
        return null;
    }

    /// <summary>
    /// 2026-12-13 (user decision: «use Anand as the Person search term»): the default when Test Data offers no test child — the surname of
    /// M2LB QA's ordinary test child «M2LB Ajaybarn Anand» (B022-0059, Test Data «qa-testbarn»), which Test Data gives anyway when imported.
    /// </summary>
    public static readonly ApiSignInSearchTerm Default = new("Anand", "M2LB Ajaybarn Anand (B022-0059)", "BirkNext default", "default");

    private static string? NameOf(TestDataDatasetRow row) =>
        row.Values.FirstOrDefault(v => v.Type == TestDataPrimitive.String && NameColumns.Contains(v.Name, StringComparer.OrdinalIgnoreCase))?.Value?.Trim() is { Length: > 0 } name ? name : null;

    private static bool IsChild(TestDataDatasetRow row) => row.Values.Any(v => v.Type == TestDataPrimitive.BirkId && !string.IsNullOrWhiteSpace(v.Value));

    private static bool MentionsType(string? label, string? environmentType) =>
        label is { Length: > 0 } && environmentType is { Length: > 0 }
        && label.Split([' ', '–', '-', '(', ')', ',', '/'], StringSplitOptions.RemoveEmptyEntries).Contains(environmentType, StringComparer.OrdinalIgnoreCase);
}

public enum ApiSignInWatch { Continue, SignedIn, TimedOut, Stopped }

/// <summary>2026-12-13 (user: «so that we don't have to check sign-ins manually»): after an action the sign-ins are read again by themselves,
/// briefly and bounded — every 2.5 s for at most 60 s — and stop as soon as every API waited for is signed in or the tester leaves.</summary>
public static class ApiSignInPolling
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2.5);
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <param name="areas">The newest read; null = no proxy session any more (nothing to wait for).</param>
    public static ApiSignInWatch Decide(IReadOnlyList<ApiSignInArea>? areas, IReadOnlyCollection<string> apis, TimeSpan elapsed, bool stopped)
    {
        if (stopped || areas is null || apis.Count == 0) return ApiSignInWatch.Stopped;
        if (apis.All(api => areas.FirstOrDefault(a => string.Equals(a.Path, api, StringComparison.OrdinalIgnoreCase)) is { State: ApiSignInState.SignedIn or ApiSignInState.NoSignInNeeded }))
            return ApiSignInWatch.SignedIn;
        return elapsed >= Limit ? ApiSignInWatch.TimedOut : ApiSignInWatch.Continue;
    }
}

public enum ApiSignInStepState { Working, Waiting, SignedIn, Failed }

/// <summary>One API's line under «Open in dedicated browser»: «Searched for «Anand» — waiting for /api/person…», «Signed in».</summary>
public sealed record ApiSignInProgress(ApiSignInStepState State, string Text);

/// <summary>
/// 2026-12-13: Target Environments → Authentication → Sign-in per API, «Open in dedicated browser» and «Sign in to all remaining». Opens each
/// API's page in the dedicated browser (through the backend and the Browser Companion), types the Test Data search term where the page has a
/// search, then watches the sign-ins (<see cref="ApiSignInPolling"/>) so the tester does not press Check sign-ins. Sends nothing without a
/// running proxy session of this environment (the dedicated browser's session).
/// </summary>
public sealed class ApiSignInAssistant(
    Func<LocalHttpsProxySessionRequest?> session,
    Func<string?> targetUrl,
    Func<ApiSignInOpenRequest, Task<ApiSignInOpenResult>> open,
    Func<Task<IReadOnlyList<ApiSignInArea>?>> check,
    Func<Task> changed,
    Func<TimeSpan, CancellationToken, Task>? delay = null,
    Func<DateTimeOffset>? clock = null) : IDisposable
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<string, ApiSignInProgress> _progress = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _watch;
    private string? _termFor;

    /// <summary>The term Test Data suggests, or <see cref="ApiSignInSearchTerms.Default"/> («Anand») when it has no test children.</summary>
    public ApiSignInSearchTerm? Suggested { get; private set; }
    /// <summary>The term that is typed (the suggestion, or what the tester wrote instead).</summary>
    public string Term { get; set; } = ApiSignInSearchTerms.Default.Term;
    public IReadOnlyDictionary<string, ApiSignInProgress> Progress => _progress;
    /// <summary>An «Open in dedicated browser» is being sent (one at a time).</summary>
    public bool Busy { get; private set; }
    public bool Watching => _watch is { IsCancellationRequested: false };

    public ApiSignInRecipe? RecipeFor(ApiSignInArea area) => ApiSignInRecipes.For(area, targetUrl());

    /// <summary>The term from Test Data, once per environment; the tester's own term is kept.</summary>
    public async Task LoadTermAsync(string? profileId, string? environmentType, Func<Task<IReadOnlyList<TestDataResourceView>?>> resources)
    {
        var key = $"{profileId}|{environmentType}";
        if (_termFor == key) return;
        _termFor = key;
        IReadOnlyList<TestDataResourceView>? list = null;
        try { list = await resources(); } catch (Exception) { /* Test Data is optional: the page is still opened */ }
        var typedOwn = Term.Length > 0 && Term != (Suggested ?? ApiSignInSearchTerms.Default).Term;
        Suggested = ApiSignInSearchTerms.Choose(list, profileId, environmentType) ?? ApiSignInSearchTerms.Default;
        if (!typedOwn) Term = Suggested.Term;
    }

    /// <summary>«Open in dedicated browser» for one API, or «Sign in to all remaining» for several, one after the other; then watches them.</summary>
    public async Task OpenAsync(IReadOnlyList<ApiSignInArea> areas)
    {
        if (Busy || session() is not { } request) return;
        var todo = areas.Select(a => (Area: a, Recipe: RecipeFor(a))).Where(x => x.Recipe is not null).ToList();
        if (todo.Count == 0) return;
        // 2026-12-14: one page signs in to several APIs (a profile page calls Person, Hendelse, Tjeneste …): each page is opened once.
        var byPage = todo.GroupBy(t => t.Recipe!.Key, StringComparer.Ordinal).ToList();
        Busy = true;
        Stop();
        try
        {
            foreach (var group in byPage)
            {
                var (area, recipe) = group.First();
                var term = recipe!.Search ? ApiSignInRecipes.SafeTerm(Term) : null;
                foreach (var (a, _) in group) _progress[a.Path] = new(ApiSignInStepState.Working, $"Opening {recipe.Route} in the dedicated browser…");
                await changed();
                ApiSignInOpenResult result;
                try { result = await open(new ApiSignInOpenRequest(request.SessionId, request.ProfileId, request.ContextFingerprint, area.Path, recipe.Route, term, recipe.OpenResult)); }
                catch (Exception) { result = new ApiSignInOpenResult(false, "BirkNext could not reach the dedicated browser. Open the page by hand (Copy); the sign-in is checked automatically."); }
                foreach (var (a, _) in group)
                    _progress[a.Path] = result.Done
                        ? new(ApiSignInStepState.Waiting, $"{(term is null ? $"Opened {recipe.Route}" : $"Searched for «{term}»{(recipe.OpenResult is null ? "" : result.HitOpened ? " and opened the first hit" : $"; open the hit for «{term}» by hand")}")}{(result.NewTab ? " in a new tab" : "")} — waiting for {a.Path}…")
                        : new(ApiSignInStepState.Failed, result.Message);
                await changed();
            }
        }
        finally { Busy = false; }
        await WatchAsync([.. todo.Select(t => t.Area.Path)]);
    }

    /// <summary>Reads the sign-ins every <see cref="ApiSignInPolling.Interval"/> until <paramref name="apis"/> are signed in, the limit, or <see cref="Stop"/>.</summary>
    public async Task WatchAsync(IReadOnlyCollection<string> apis)
    {
        Stop();
        if (apis.Count == 0 || session() is null) return;
        var cts = _watch = new CancellationTokenSource();
        var started = _clock();
        foreach (var api in apis) if (!_progress.ContainsKey(api)) _progress[api] = new(ApiSignInStepState.Waiting, $"Waiting for {api}…");
        await changed();
        try
        {
            while (true)
            {
                await _delay(ApiSignInPolling.Interval, cts.Token);
                IReadOnlyList<ApiSignInArea>? areas;
                try { areas = await check(); } catch (Exception) { areas = []; }
                var decision = ApiSignInPolling.Decide(areas, apis, _clock() - started, cts.IsCancellationRequested);
                foreach (var area in areas ?? [])
                    if (apis.Contains(area.Path, StringComparer.OrdinalIgnoreCase) && area.State == ApiSignInState.SignedIn)
                        _progress[area.Path] = new(ApiSignInStepState.SignedIn, $"Waiting for {area.Path}… signed in");
                if (decision == ApiSignInWatch.TimedOut)
                    foreach (var api in apis.Where(a => _progress.TryGetValue(a, out var p) && p.State is ApiSignInStepState.Waiting or ApiSignInStepState.Working))
                        _progress[api] = new(ApiSignInStepState.Failed,
                            $"Not signed in to {api} after {ApiSignInPolling.Limit.TotalSeconds:0} s. Do it by hand in the dedicated browser (the tab you signed in with), then press Refresh status.");
                await changed();
                if (decision != ApiSignInWatch.Continue) break;
            }
        }
        catch (OperationCanceledException) { /* the tester left: stop quietly */ }
        finally
        {
            if (ReferenceEquals(_watch, cts)) _watch = null;
            cts.Dispose();
        }
    }

    /// <summary>Stops watching (the tester left the Authentication tab, the environment or the session changed).</summary>
    public void Stop()
    {
        try { _watch?.Cancel(); } catch (ObjectDisposedException) { }
        _watch = null;
    }

    public void Dispose() => Stop();
}
