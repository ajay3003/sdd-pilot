using System.Text.RegularExpressions;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.CriticalE2E;

namespace BirkNext.Api.Services.SignIn;

/// <summary>
/// 2026-12-14 (coordinator: «APIs except person don't have pages»): which page of the application signs in to which API, read from the
/// imported source — never guessed from the API's name. A Blazor page (or a component it composes) injects services; a service's
/// implementation names the API path it calls («api/person»). So BarnProfilePage (/person/{id}) injecting IPersonService, IHendelseService,
/// ITjenesteService … signs in to /api/person, /api/hendelse, /api/tjeneste … at once. A page with a route parameter is reached by searching
/// (the page whose result navigates to it) and opening the first hit. An API no page calls cannot be signed in attended.
/// </summary>
public static partial class ApiSignInSourcePages
{
    /// <summary>A page that signs in to <see cref="Apis"/> when it is opened. <see cref="SearchRoute"/>: for a route with a parameter
    /// («/person/{id}»), the page to search on whose result opens it; null when the page opens directly.</summary>
    public sealed record SignInPage(string Route, bool RouteParameter, string? SearchRoute, IReadOnlyList<string> Apis, string File)
    {
        /// <summary>«/person/{id}» → «/person/» (the prefix a result link has).</summary>
        public string? ResultPrefix => RouteParameter ? Route[..Route.IndexOf('{')] : null;
    }

    [GeneratedRegex(@"[""'`]/?(?<path>api/[A-Za-z0-9_\-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex ApiLiteral();

    [GeneratedRegex(@"\b(?:class|record)\s+(?<name>\w+)(?:<[^>{]*>)?(?:\s*\([^)]*\))?\s*(?::\s*(?<bases>[^{\r\n]+))?", RegexOptions.CultureInvariant)]
    private static partial Regex TypeDeclaration();

    [GeneratedRegex(@"^\s*@inject\s+(?<type>[\w.<>,\s]+?)\s+(?<name>\w+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex RazorInject();

    [GeneratedRegex(@"\[Inject\][^;{]*?\b(?<type>[\w.]+(?:<[^>]*>)?)\??\s+(?<name>\w+)\s*\{", RegexOptions.CultureInvariant)]
    private static partial Regex PropertyInject();

    /// <summary>Service type (class name and each interface it implements) → the API paths its source names («/api/person»).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ServiceApis(IReadOnlyList<SourceFile> codeFiles)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var file in codeFiles.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            var paths = ApiLiteral().Matches(file.Content).Select(m => "/" + m.Groups["path"].Value.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
            if (paths.Count == 0) continue;
            foreach (Match type in TypeDeclaration().Matches(file.Content))
            {
                var names = new List<string> { type.Groups["name"].Value };
                if (type.Groups["bases"].Success)
                    names.AddRange(type.Groups["bases"].Value.Split(',').Select(b => Simple(b.Trim())).Where(b => b.Length > 1 && b[0] == 'I' && char.IsUpper(b[1])));
                foreach (var name in names)
                {
                    if (!map.TryGetValue(name, out var set)) map[name] = set = new(StringComparer.Ordinal);
                    set.UnionWith(paths);
                }
            }
        }
        return map.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)[.. p.Value.Order(StringComparer.Ordinal)], StringComparer.Ordinal);
    }

    /// <summary>The APIs one Razor file calls through the services it injects (@inject, or [Inject] in its code-behind / @code).</summary>
    public static List<SourceUiApiUse> ApiUses(SourceFile file, string? codeBehind, IReadOnlyDictionary<string, IReadOnlyList<string>> serviceApis)
    {
        var services = RazorInject().Matches(file.Content).Select(m => m.Groups["type"].Value)
            .Concat(PropertyInject().Matches(file.Content + "\n" + (codeBehind ?? "")).Select(m => m.Groups["type"].Value))
            .Select(Simple).Distinct(StringComparer.Ordinal);
        var path = file.Path.Replace('\\', '/');
        return [.. services.SelectMany(s => serviceApis.TryGetValue(s, out var apis) ? apis.Select(a => new SourceUiApiUse(s, a, path)) : [])
            .DistinctBy(u => u.ApiPath, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The routed pages that call APIs, each with the search page that leads to it when its route has a parameter.</summary>
    public static IReadOnlyList<SignInPage> Pages(SourceUiSurface? surface)
    {
        if (surface is null) return [];
        var routed = surface.Pages.Where(p => p.Routes.Count > 0 && p.ApiUses.Count > 0).ToList();
        return [.. routed.Select(p =>
        {
            var route = p.Routes.FirstOrDefault(r => !r.Contains('{')) ?? p.Routes[0];
            var parameter = route.Contains('{');
            string? search = null;
            if (parameter)
            {
                var prefix = route[..route.IndexOf('{')];
                search = surface.Pages.Where(h => h.Routes.Count > 0 && h.ResultNavigations.Any(n => n.Route.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    .Select(h => h.Routes.FirstOrDefault(r => !r.Contains('{'))).FirstOrDefault(r => r is not null);
            }
            return new SignInPage(route, parameter, search, [.. p.ApiUses.Select(u => u.ApiPath).Distinct(StringComparer.OrdinalIgnoreCase)], p.File);
        })];
    }

    /// <summary>
    /// The page that signs in to <paramref name="apiPath"/>: one that opens directly first (cheapest), else one reached by a search; among
    /// equals, the one that signs in to the most APIs (fewest pages to open in all). Null = no page in the application calls it.
    /// </summary>
    public static SignInPage? PageFor(IReadOnlyList<SignInPage> pages, string apiPath) =>
        pages.Where(p => p.Apis.Contains(apiPath, StringComparer.OrdinalIgnoreCase) && (!p.RouteParameter || p.SearchRoute is not null))
            .OrderBy(p => p.RouteParameter).ThenByDescending(p => p.Apis.Count).ThenBy(p => p.Route, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>«IFoo.Bar&lt;T&gt;» → «Bar»; «global::A.IFoo» → «IFoo».</summary>
    private static string Simple(string type)
    {
        var t = type.Trim().TrimEnd('?');
        var generic = t.IndexOf('<');
        if (generic > 0) t = t[..generic];
        return t[(t.LastIndexOf('.') + 1)..].Replace("global::", "", StringComparison.Ordinal);
    }
}

/// <summary>The source pages of the newest imported source analysis that has them, read at most once a minute (a page load, not a run).</summary>
public sealed class ApiSignInSourcePageProvider(IServiceScopeFactory scopes, TimeProvider? clock = null)
{
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(60);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private IReadOnlyList<ApiSignInSourcePages.SignInPage> _cached = [];
    private DateTimeOffset _at = DateTimeOffset.MinValue;

    /// <summary>Tests: a provider that always answers <paramref name="pages"/> (no source store is read).</summary>
    internal static ApiSignInSourcePageProvider Fixed(IReadOnlyList<ApiSignInSourcePages.SignInPage> pages) =>
        new(null!) { _cached = pages, _at = DateTimeOffset.MaxValue };

    /// <summary>The last pages read (empty before the first read): for callers that cannot wait.</summary>
    public IReadOnlyList<ApiSignInSourcePages.SignInPage> Cached => _cached;

    public async Task<IReadOnlyList<ApiSignInSourcePages.SignInPage>> GetAsync(CancellationToken ct)
    {
        if (_clock.GetUtcNow() - _at < Fresh) return _cached;
        try
        {
            using var scope = scopes.CreateScope();
            if (scope.ServiceProvider.GetService<Integrations.SourceEvidence.IqrSourceStore>() is not { } store) return _cached;
            var snapshots = await store.ListSourceAnalysisAsync(10, ct);
            var surface = snapshots.OrderByDescending(s => s.AnalyzedAt).Select(s => s.UiSurface).FirstOrDefault(u => u?.Pages.Any(p => p.ApiUses.Count > 0) == true);
            _cached = ApiSignInSourcePages.Pages(surface);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Data.Common.DbException or TimeoutException) { /* no source: no pages, never a guess */ }
        _at = _clock.GetUtcNow();
        return _cached;
    }
}
