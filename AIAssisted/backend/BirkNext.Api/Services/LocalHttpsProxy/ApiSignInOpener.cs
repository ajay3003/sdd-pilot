using System.Collections.Concurrent;
using BirkNext.Api.Services.BrowserCompanion;
using BirkNext.BrowserCompanion;
using BirkNext.CriticalE2E;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-13 (user: «Can't we open the dedicated browser directly with /person and Anand as search criteria so that we don't have to check
/// sign-ins manually?»): Target Environments → Authentication → Sign-in per API → «Open in dedicated browser». Opens the API's page in the
/// dedicated browser's signed-in tab and, for a search, types the term, so the application itself calls the API and the dedicated browser
/// gets that API's sign-in (Entra, one per API) — which the Local HTTPS proxy then sees as usual.
/// <para>
/// How: typed Browser Companion commands (Navigate, WaitForVisible, Fill), the same channel Critical E2E uses — no CDP and no remote debugging
/// (Edge's RemoteDebuggingAllowed=0 policy does not apply), no script and no credential crosses it. Fails closed: nothing is sent unless the
/// proxy session of exactly this environment, session and context fingerprint is running, the environment allows automation (never
/// Production), a dedicated browser is in use for it (BirkNext started it, or the proxy has seen signed-in traffic) and the companion is
/// connected. Only a page load, a search box and the ONE hit of the search are touched: never a button that changes data. The tester's own sign-in (MFA) is reused;
/// BirkNext never types a credential.
/// </para>
/// <para>
/// 2026-12-13 (audit G3, user: «fix»): several tabs of the application may be open. BirkNext acts on the tab the tester signed in with
/// (<see cref="ChooseTab"/>): the tab whose calls carried the sign-in the proxy holds, the tab it used for the previous sign-in, or the tab the
/// tester used last — and when none can be told apart, it opens the page in a NEW tab of the dedicated browser on the application's origin.
/// A tab of another origin is never acted on (the companion does not even report one).
/// </para>
/// </summary>
public sealed class ApiSignInOpener(ILocalHttpsProxyStatusQuery proxy, IBrowserCompanionService companion, ILogger<ApiSignInOpener> logger,
    TransientAuthenticatedApiContextStore? attended = null)
{
    /// <summary>The tab (TabKey) BirkNext last opened a sign-in page in, per environment, context and proxy session.</summary>
    private readonly ConcurrentDictionary<string, string> _signInTabs = new(StringComparer.Ordinal);

    private static string TabMemoryKey(ApiSignInOpenRequest request) => $"{request.ProfileId}|{request.ContextFingerprint}|{request.SessionId}";

    /// <summary>Which open tab of the application to use, and why in plain words; <see cref="Page"/> null = open the page in a new tab.</summary>
    internal sealed record TabChoice(BrowserCompanionLivePage? Page, string Why);

    /// <summary>How long the page may take to show its search box (an application such as M2LB loads its sign-in and data first).</summary>
    public static readonly TimeSpan SearchFieldWait = TimeSpan.FromSeconds(20);
    /// <summary>How long the dedicated browser may take to load the page after it was told to open it.</summary>
    public static readonly TimeSpan PageLoadWait = TimeSpan.FromSeconds(30);
    /// <summary>Delay between reads of the companion's live pages while waiting for the page to load.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    public async Task<ApiSignInOpenResult> OpenAsync(ApiSignInOpenRequest request, CancellationToken cancellationToken)
    {
        if (Refusal(request, out var origin, out var choice) is { } refused)
        {
            logger.LogInformation("Sign-in per API: open refused for {Api}: {Reason}", request.Api, refused);
            return new ApiSignInOpenResult(false, refused);
        }
        var steps = new List<string>();
        var term = ApiSignInRecipes.SafeTerm(request.SearchTerm);
        // The companion polls every 30 s when idle; this makes it answer within a second for the next minutes.
        companion.OpenAutomationWindow(request.ProfileId);

        BrowserCompanionLivePage? loaded;
        string where;
        if (choice!.Page is { } page)
        {
            var opened = await SendAsync(request, origin!, page.PageId, CompanionActionKind.Navigate, null, request.Route, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            if (opened.Status != CriticalE2EStatus.Passed)
                return new ApiSignInOpenResult(false, $"The dedicated browser did not open {request.Route}: {Reason(opened)}") { Steps = steps };
            loaded = await LoadedPageAsync(request.ProfileId, p => p.TabKey == page.TabKey && p.PageId != page.PageId, origin!, request.Route, cancellationToken).ConfigureAwait(false);
            where = "the dedicated browser";
        }
        else
        {
            // No tab can be told to be the signed-in one: a new tab of the dedicated browser, on the application's origin, touches none of them.
            var before = companion.Status(request.ProfileId).Live.LivePages.Select(p => p.TabKey).ToHashSet(StringComparer.Ordinal);
            var opened = await SendAsync(request, origin!, null, CompanionActionKind.OpenTab, null, request.Route, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            if (opened.Status != CriticalE2EStatus.Passed)
                return new ApiSignInOpenResult(false, $"The dedicated browser did not open {request.Route} in a new tab: {Reason(opened)}") { Steps = steps };
            loaded = await LoadedPageAsync(request.ProfileId, p => !before.Contains(p.TabKey), origin!, request.Route, cancellationToken).ConfigureAwait(false);
            where = "a new tab of the dedicated browser";
        }
        if (loaded is null)
            return new ApiSignInOpenResult(false, $"{request.Route} did not finish loading in {where} within {PageLoadWait.TotalSeconds:0} s. If the application asks you to sign in, do it in that tab; then press Refresh status.") { Steps = steps };
        // The next sign-in («Sign in to all remaining») goes to the same tab.
        _signInTabs[TabMemoryKey(request)] = loaded.TabKey;
        steps.Add($"Opened {request.Route} in {where} ({choice.Why}).");
        var newTab = choice.Page is null;
        if (term is null)
            return new ApiSignInOpenResult(true, $"Opened {request.Route} in {where}.") { Steps = steps, NewTab = newTab };

        // The page's main search box: the first candidate that resolves to exactly one visible field. The first waits for the page to render.
        string? lastProblem = null;
        foreach (var (field, index) in ApiSignInRecipes.SearchFields.Select((f, i) => (f, i)))
        {
            var wait = index == 0 ? SearchFieldWait : TimeSpan.FromSeconds(2);
            var found = await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.WaitForVisible, field, null, wait, cancellationToken).ConfigureAwait(false);
            if (found.Status != CriticalE2EStatus.Passed) { lastProblem = Reason(found); continue; }
            var typed = await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.Fill, field, term, TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (typed.Status != CriticalE2EStatus.Passed)
                return new ApiSignInOpenResult(false, $"Opened {request.Route}, but the search box did not take «{term}»: {Reason(typed)}") { Steps = steps, NewTab = newTab };
            steps.Add($"Searched for «{term}».");
            logger.LogInformation("Sign-in per API: opened {Route} and searched for {Api}", request.Route, request.Api);
            if (request.OpenResult is { } prefix && ApiSignInRecipes.SafeRoute(prefix))
            {
                // 2026-12-14: the page that signs in has a route parameter (a profile page): open the first hit of the search. Without one, the
                // tester opens it by hand.
                // Missing things 3.9: the message says why no hit was opened, and asks for the hit of the searched child, not «the first».
                ApiSignInOpenResult ByHand(string? why) => new(true, why is null
                    ? $"Searched for «{term}» on {request.Route}; open the hit for «{term}» by hand in that tab."
                    : $"Searched for «{term}» on {request.Route}, but {why}; open the hit for «{term}» by hand in that tab.") { Steps = steps, NewTab = newTab };
                if (companion.Status(request.ProfileId).Live.SupportsSelectorVerify)
                {
                    // Known gaps 2026-12-14: the hit need not be a link (M2LB: a table row with a click handler and a button inside). The
                    // companion's resolver counts the ranked candidates; exactly ONE hit is clicked, and the page change is confirmed.
                    var hitChoice = await FirstHitAsync(request, origin!, loaded.PageId, prefix, cancellationToken).ConfigureAwait(false);
                    if (hitChoice.Selector is not { } chosen)
                    {
                        steps.Add($"Did not open a hit: {hitChoice.Why}.");
                        return ByHand(hitChoice.Why);
                    }
                    var clicked = await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.Click, chosen, null, TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
                    if (clicked.Status != CriticalE2EStatus.Passed) return ByHand("the click on the hit did not go through");
                    var profile = await LoadedPageAsync(request.ProfileId, p => p.TabKey == loaded.TabKey && p.Route.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
                        origin!, null, cancellationToken, HitOpenWait).ConfigureAwait(false);
                    if (profile is null)
                    {
                        steps.Add($"Clicked the only hit, but no {prefix}… page opened.");
                        return ByHand($"the click opened no {prefix}… page");
                    }
                    steps.Add($"Opened the first hit ({profile.Route}).");
                    return new ApiSignInOpenResult(true, $"Searched for «{term}» on {request.Route} and opened the first hit in {where}.") { Steps = steps, NewTab = newTab, HitOpened = true };
                }
                // An older companion: only a link to that page is followed.
                var hit = ApiSignInRecipes.ResultHits(prefix)[0];
                var shown = await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.WaitForVisible, hit, null, SearchFieldWait, cancellationToken).ConfigureAwait(false);
                var opened = shown.Status == CriticalE2EStatus.Passed
                    ? await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.Click, hit, null, TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false)
                    : shown;
                if (opened.Status != CriticalE2EStatus.Passed) return ByHand(null);
                steps.Add($"Opened the first hit ({prefix}…).");
                return new ApiSignInOpenResult(true, $"Searched for «{term}» on {request.Route} and opened the first hit in {where}.") { Steps = steps, NewTab = newTab, HitOpened = true };
            }
            return new ApiSignInOpenResult(true, $"Opened {request.Route} and searched for «{term}» in {where}.") { Steps = steps, NewTab = newTab };
        }
        return new ApiSignInOpenResult(false, $"Opened {request.Route}, but found no single search box there ({lastProblem ?? "none"}). Search for «{term}» by hand in that tab.") { Steps = steps, NewTab = newTab };
    }

    /// <summary>Why nothing may be sent, or null; also the target origin and the tab to use (or a new one).</summary>
    internal string? Refusal(ApiSignInOpenRequest request, out string? origin, out TabChoice? choice)
    {
        origin = null; choice = null;
        if (string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.ContextFingerprint))
            return "The environment, its proxy session and its context are required.";
        if (!ApiSignInRecipes.SafeRoute(request.Route)) return "The page must be a path of the application («/person»).";
        if (request.SearchTerm is { Length: > 0 } && ApiSignInRecipes.SafeTerm(request.SearchTerm) is null)
            return $"The search term must be {ApiSignInRecipes.MinTermLength}–{ApiSignInRecipes.MaxTermLength} characters.";
        var status = proxy.StatusForProfile(request.ProfileId, request.ContextFingerprint);
        if (status is null || !string.Equals(status.SessionId, request.SessionId, StringComparison.Ordinal) || !status.ProxyListening)
            return "The Local HTTPS proxy is not running for this Target Environment: start it and the dedicated browser first.";
        if (!CriticalE2EEnvironmentPolicy.AllowsAutomation(status.EnvironmentType)) return CriticalE2EEnvironmentPolicy.BlockedReason(status.EnvironmentType);
        if (!status.EdgeRunning && status.AuthenticatedRequestsObserved == 0)
            return "No dedicated browser is in use for this Target Environment: start it (Open dedicated browser) and sign in there first.";
        var target = ApplicationPagePolicy.CanonicalOrigin(status.TargetOrigin);
        if (target is null) return "The Target Environment has no application address.";
        var live = companion.Status(request.ProfileId).Live;
        if (!live.ExtensionConnected)
            return "The Browser Companion in the dedicated browser is not connected, so BirkNext cannot open the page there. Open it by hand (Copy), then the sign-in is checked automatically.";
        // Only pages of the application's own origin: a tab of any other origin is never a candidate.
        var pages = live.LivePages.Where(p => string.Equals(p.Origin, target, StringComparison.OrdinalIgnoreCase)).ToList();
        var signedIn = attended?.AreaSignIns(request.ProfileId, request.ContextFingerprint).Where(a => a.ExpiresAt > DateTimeOffset.UtcNow).Select(a => a.Area)
            .ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var chosen = ChooseTab(pages, signedIn, _signInTabs.GetValueOrDefault(TabMemoryKey(request)));
        if (chosen.Page is null && !live.SupportsOpenTab)
            return pages.Count == 0
                ? $"No page of {target} is open in the dedicated browser, and this Browser Companion cannot open one. Open the application there and sign in, or reload the extension to update it."
                : $"{pages.Count} tabs of the application are open in the dedicated browser and BirkNext cannot tell which one you signed in with. Use the application once in that tab (then BirkNext knows it), or reload the Browser Companion so BirkNext can open the page in a new tab.";
        origin = target;
        choice = chosen;
        return null;
    }

    /// <summary>
    /// 2026-12-13 (G3): the tab the tester signed in with, among the open pages of the application's origin. In order: the tabs whose calls
    /// carried a sign-in the proxy holds (a tab without the sign-in gets 401, not 2xx, from those APIs); among them — or among all pages when
    /// none shows it — the tab BirkNext used for the previous sign-in, the only one, or the one the tester switched to last. Null page = none
    /// can be told apart (or none is open): open the page in a new tab instead of guessing.
    /// </summary>
    internal static TabChoice ChooseTab(IReadOnlyList<BrowserCompanionLivePage> pages, IReadOnlySet<string> signedInAreas, string? previousTab)
    {
        if (pages.Count == 0) return new(null, "no page of the application was open");
        var carrying = pages.Where(p => p.ApiAreas.Any(signedInAreas.Contains)).ToList();
        var pool = carrying.Count > 0 ? carrying : [.. pages];
        if (previousTab is not null && pool.FirstOrDefault(p => p.TabKey == previousTab) is { } again) return new(again, "the tab used for the previous sign-in");
        if (pool.Count == 1) return new(pool[0], carrying.Count > 0 ? "the tab you signed in with" : "the only tab of the application");
        var latest = pool.Where(p => p.ActivatedAt > 0).OrderByDescending(p => p.ActivatedAt).ToList();
        if (latest.Count > 0 && (latest.Count == 1 || latest[0].ActivatedAt != latest[1].ActivatedAt))
            return new(latest[0], carrying.Count > 0 ? "the tab you signed in with and used last" : "the tab of the application you used last");
        if (carrying.Count > 0) return new(carrying.OrderBy(p => p.RegisteredAt).First(), "the tab you signed in with");
        return new(null, $"{pages.Count} tabs of the application were open and none showed which one you signed in with");
    }

    private async Task<CompanionAutomationResult> SendAsync(ApiSignInOpenRequest request, string origin, string? pageId, CompanionActionKind action, CompanionSelector? selector,
        string? value, TimeSpan timeout, CancellationToken cancellationToken, List<CompanionSelector>? selectors = null)
    {
        var commandId = $"api-sign-in:{Guid.NewGuid():N}";
        var dispatch = companion.Dispatch(new CompanionAutomationCommand
        {
            CommandId = commandId, RunId = "api-sign-in", FlowId = "api-sign-in", StepId = action.ToString(),
            ProfileId = request.ProfileId, EnvironmentId = request.ProfileId, TargetOrigin = origin, PageId = pageId,
            Action = action, Selector = selector, Value = value, TimeoutMs = (int)timeout.TotalMilliseconds, Selectors = selectors,
        });
        if (!dispatch.Accepted) return new CompanionAutomationResult { CommandId = commandId, Status = CriticalE2EStatus.Blocked, SanitizedError = dispatch.Message };
        try { return await companion.AwaitResultAsync(commandId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            companion.CancelCommand(commandId, "The tester left the page.");
            throw;
        }
    }

    /// <summary>The page after the navigation (the same tab's new page instance, or the new tab), on the origin and the route. Null when it does not
    /// come within <see cref="PageLoadWait"/>.</summary>
    private async Task<BrowserCompanionLivePage?> LoadedPageAsync(string profileId, Func<BrowserCompanionLivePage, bool> which, string origin, string? route, CancellationToken cancellationToken,
        TimeSpan? wait = null)
    {
        var attempts = (int)Math.Max(1, (wait ?? PageLoadWait) / PollInterval);
        for (var i = 0; i < attempts; i++)
        {
            var loaded = companion.Status(profileId).Live.LivePages.FirstOrDefault(p => which(p)
                && string.Equals(p.Origin, origin, StringComparison.OrdinalIgnoreCase) && (route is null || CriticalE2ERoutes.Matches(route, p.Route)));
            if (loaded is not null) return loaded;
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>
    /// Known gaps 2026-12-14: reads the ranked hit candidates (<see cref="ApiSignInRecipes.ResultHits"/>) until the search shows something, and
    /// decides only on two equal reads in a row (the list that was on the page before the search may still be shown on the first one).
    /// </summary>
    private async Task<ApiSignInRecipes.HitChoice> FirstHitAsync(ApiSignInOpenRequest request, string origin, string pageId, string prefix, CancellationToken cancellationToken)
    {
        var candidates = ApiSignInRecipes.ResultHits(prefix).ToList();
        var attempts = (int)Math.Max(1, SearchFieldWait / HitPollInterval);
        string? previous = null;
        var last = new ApiSignInRecipes.HitChoice(null, "no hit was shown", Waiting: true);
        for (var i = 0; i < attempts; i++)
        {
            var read = await SendAsync(request, origin, pageId, CompanionActionKind.VerifySelectors, null, null, TimeSpan.FromSeconds(5), cancellationToken, candidates).ConfigureAwait(false);
            if (read.Status != CriticalE2EStatus.Passed || read.SelectorChecks is not { } checks)
                return new(null, $"the hits could not be read ({Reason(read)})");
            last = ApiSignInRecipes.ChooseHit(checks);
            var counts = string.Join(',', checks.Select(c => c.MatchCount));
            if (!last.Waiting && counts == previous) return last;
            previous = last.Waiting ? null : counts;
            await Task.Delay(HitPollInterval, cancellationToken).ConfigureAwait(false);
        }
        return last;
    }

    /// <summary>How long the page the hit opens may take to show after the click.</summary>
    public TimeSpan HitOpenWait { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Delay between reads of the search hits.</summary>
    public TimeSpan HitPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    private static string Reason(CompanionAutomationResult result) => result.SanitizedError ?? result.SafeSummary ?? result.Status.ToString();
}
