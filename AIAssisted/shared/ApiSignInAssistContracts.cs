using BirkNext.CriticalE2E;

namespace BirkNext.LocalHttpsProxy;

/// <summary>
/// 2026-12-13 (user: «After opening dedicated browser I have to go to /person and search for child. Can't we open the dedicated browser
/// directly with /person and Anand as search criteria so that we don't have to check sign-ins manually?»): what BirkNext does in the dedicated
/// browser so the application calls one API and the browser gets that API's sign-in. Data, not code: the page to open and whether to search
/// there. Built from what the session or Endpoint Discovery saw (<see cref="ApiSignInRecipes.For"/>); nothing here names a project.
/// Only a page load and typing in a search box: never a click on a button that changes data.
/// </summary>
public sealed record ApiSignInRecipe
{
    /// <summary>The API this signs in to («/api/person»).</summary>
    public string Api { get; init; } = "";
    /// <summary>The application's page, a path on the Target Environment's origin («/person»).</summary>
    public string Route { get; init; } = "/";
    /// <summary>Type a search term in the page's search box (the application then calls its search operation).</summary>
    public bool Search { get; init; }
    /// <summary>The operation the action makes the application call («SearchBarn»), as a note; null when none is known.</summary>
    public string? Operation { get; init; }
    /// <summary>2026-12-14: after the search, open the first hit whose link starts with this path («/person/»): the page that signs in is a
    /// profile page with a route parameter. Null = the page itself signs in.</summary>
    public string? OpenResult { get; init; }

    /// <summary>The same page opened the same way: «Sign in to all remaining» opens it once for every API it signs in to.</summary>
    public string Key => $"{Route}|{Search}|{OpenResult}";

    /// <summary>«opens /person and searches for «Anand»» or «opens /autorisasjon».</summary>
    public string Describe(string? term) => Search && term is { Length: > 0 }
        ? $"opens {Route} and searches for «{term}»{(OpenResult is not null ? " and opens the first hit" : "")}"
        : $"opens {Route}";
}

/// <summary>«Open in the dedicated browser» for one API: the page and, for a search, the term. The backend drives only the dedicated browser of
/// the running proxy session of this environment, through the paired Browser Companion. No credential is sent or returned.</summary>
public sealed record ApiSignInOpenRequest(string SessionId, string ProfileId, string ContextFingerprint, string Api, string Route, string? SearchTerm = null, string? OpenResult = null);

/// <summary>What happened in the dedicated browser, in plain words. <see cref="Done"/> = the page was opened (and the term typed); the sign-in
/// itself is seen by «Check sign-ins», never claimed here.</summary>
public sealed record ApiSignInOpenResult(bool Done, string Message)
{
    /// <summary>One line per step that ran («Opened /person», «Searched for «Anand»»).</summary>
    public List<string> Steps { get; init; } = [];
    /// <summary>2026-12-13 (G3): the page was opened in a NEW tab of the dedicated browser, because no open tab could be told to be the signed-in one.</summary>
    public bool NewTab { get; init; }
    /// <summary>Known gaps 2026-12-14: the first search hit was opened (its page is shown). False when the tester opens it by hand.</summary>
    public bool HitOpened { get; init; }
}

public static class ApiSignInRecipes
{
    public const int MinTermLength = 2, MaxTermLength = 80, MaxRouteLength = 200;

    /// <summary>2026-12-14: an API no page of the application calls (by source) — no page is invented for it.</summary>
    public const string NoPage = "No page in the application calls this API. It can't be signed in attended. Use Unattended or an API credential.";

    /// <summary>
    /// Where a page's main search box is, most specific first; the first that matches exactly ONE visible field is used (an ambiguous
    /// candidate is skipped, never guessed). «Søk etter …»/«Search for …» is a page's main search, not a list filter.
    /// </summary>
    public static IReadOnlyList<CompanionSelector> SearchFields { get; } =
    [
        new() { Kind = CompanionSelectorKind.Css, Value = "input[aria-label^=\"Søk etter\"], input[aria-label^=\"Search for\"]" },
        new() { Kind = CompanionSelectorKind.Css, Value = "[role=search] input" },
        new() { Kind = CompanionSelectorKind.Css, Value = "input[type=search]" },
        new() { Kind = CompanionSelectorKind.Css, Value = "input[placeholder^=\"Søk\"], input[placeholder^=\"Search\"]" },
    ];

    /// <summary>
    /// The recipe for an API that needs a sign-in: the page of the operation a tester would use (a search first, see
    /// <see cref="ApiSignInActions.Pick"/>), else the API's page (where it was seen, or its likely page). Null when the API needs no action, no
    /// page is known, or the page is not on the Target Environment's origin.
    /// </summary>
    public static ApiSignInRecipe? For(ApiSignInArea area, string? targetUrl)
    {
        if (area.State is ApiSignInState.SignedIn or ApiSignInState.NoSignInNeeded) return null;
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var target)) return null;
        // 2026-12-14: the page read from the application's source wins; a page with a parameter is reached by a search and its first hit.
        if (area.SignInRoute is { } route)
        {
            if (area.SearchRoute is { } search)
                return SafeRoute(search) && route.IndexOf('{') is > 0 and var cut && SafeRoute(route[..cut])
                    ? new ApiSignInRecipe { Api = area.Path, Route = search, Search = true, OpenResult = route[..cut] } : null;
            return SafeRoute(route) ? new ApiSignInRecipe { Api = area.Path, Route = route } : null;
        }
        var op = ApiSignInActions.Pick(area.Operations);
        // Another operation's page is the last resort: «GetBarn» is called on /person/{id}, which is not where a search starts.
        var page = op?.Page ?? area.Page ?? area.Operations.Select(o => o.Page).FirstOrDefault(p => p is not null);
        if (!Uri.TryCreate(page, UriKind.Absolute, out var url) || !SameOrigin(url, target) || !SafeRoute(url.AbsolutePath)) return null;
        return new ApiSignInRecipe
        {
            Api = area.Path, Route = url.AbsolutePath, Operation = op?.Name,
            Search = op is not null && ApiSignInActions.Verb(op.Name) == "search",
        };
    }

    public static bool SameOrigin(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) && string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;

    /// <summary>A path on the application's own origin: starts with one «/», no scheme, no backslash, no whitespace or control characters.</summary>
    public static bool SafeRoute(string? route) =>
        route is { Length: > 0 and <= MaxRouteLength } && route[0] == '/' && !route.StartsWith("//", StringComparison.Ordinal) && !route.Contains('\\')
        && !route.Contains("://", StringComparison.Ordinal) && !route.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));

    /// <summary>
    /// Known gaps 2026-12-14 (open the first search hit when it isn't a link): where the hit that opens the page with the route parameter may be,
    /// most specific first — a link to that page, an element with the link role in a result, a button inside a result row (M2LB's PersonTable:
    /// <c>tr</c> with a click handler and a «Name – Åpne profil» button), the result row itself. A row's click handler cannot be seen in the DOM,
    /// so the row is the last resort and the page change is confirmed after the click. Resolved with the Browser Companion's own resolver
    /// (VerifySelectors), which counts visible matches.
    /// </summary>
    public static IReadOnlyList<CompanionSelector> ResultHits(string prefix) =>
    [
        new() { Kind = CompanionSelectorKind.Css, Value = $"a[href^=\"{prefix.Replace("\"", "", StringComparison.Ordinal)}\"]" },
        new() { Kind = CompanionSelectorKind.Css, Value = "tbody [role=link], [role=row] [role=link], [role=listitem] [role=link]" },
        new() { Kind = CompanionSelectorKind.Css, Value = "tbody tr button, [role=row] button" },
        new() { Kind = CompanionSelectorKind.Css, Value = "tbody tr, [role=row]:not(:has([role=columnheader]))" },
    ];

    /// <summary>A button whose name says it changes data is never pressed to open a hit.</summary>
    private static readonly string[] ChangingWords =
        ["slett", "fjern", "lagre", "send", "godkjenn", "avvis", "avslutt", "endre", "rediger", "delete", "remove", "save", "submit", "approve", "reject", "edit"];

    /// <summary>
    /// The hit to click among <see cref="ResultHits"/> checks (request order): the first candidate that matches anything decides. It is chosen
    /// only when it matches exactly ONE visible, enabled element (several hits are never guessed) and, for a button, its name does not say it
    /// changes data. Null with why otherwise; <see cref="HitChoice.Waiting"/> = nothing shown yet.
    /// </summary>
    public static HitChoice ChooseHit(IReadOnlyList<CompanionSelectorCheck> checks)
    {
        var first = checks.FirstOrDefault(c => c.MatchCount > 0);
        if (first is null) return new(null, "no hit was shown", Waiting: true);
        if (first.MatchCount > 1) return new(null, $"{first.MatchCount} hits were shown and BirkNext does not guess which one");
        if (!first.Visible || !first.Enabled) return new(null, "the hit is not visible or not enabled");
        var isButton = string.Equals(first.TagName, "button", StringComparison.OrdinalIgnoreCase) || string.Equals(first.Role, "button", StringComparison.OrdinalIgnoreCase);
        var name = first.AccessibleName ?? "";
        if (isButton && ChangingWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            return new(null, "the only button in the hit may change data");
        return new(first.Selector, null);
    }

    /// <summary>The hit to click, or why none is clicked.</summary>
    public sealed record HitChoice(CompanionSelector? Selector, string? Why, bool Waiting = false);

    /// <summary>The search term as it is typed: trimmed, 2–80 characters, no control characters; null otherwise.</summary>
    public static string? SafeTerm(string? term)
    {
        var t = term?.Trim();
        return t is { Length: >= MinTermLength and <= MaxTermLength } && !t.Any(char.IsControl) ? t : null;
    }
}
