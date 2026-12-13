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
/// Production), a dedicated browser is in use for it (BirkNext started it, or the proxy has seen signed-in traffic), the companion is connected
/// and exactly one page of the application's origin is open there. Only a page load and a search box are touched: never a button that
/// changes data. The tester's own sign-in (MFA) is reused; BirkNext never types a credential.
/// </para>
/// </summary>
public sealed class ApiSignInOpener(ILocalHttpsProxyStatusQuery proxy, IBrowserCompanionService companion, ILogger<ApiSignInOpener> logger)
{
    /// <summary>How long the page may take to show its search box (an application such as M2LB loads its sign-in and data first).</summary>
    public static readonly TimeSpan SearchFieldWait = TimeSpan.FromSeconds(20);
    /// <summary>How long the dedicated browser may take to load the page after it was told to open it.</summary>
    public static readonly TimeSpan PageLoadWait = TimeSpan.FromSeconds(30);
    /// <summary>Delay between reads of the companion's live pages while waiting for the page to load.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(250);

    public async Task<ApiSignInOpenResult> OpenAsync(ApiSignInOpenRequest request, CancellationToken cancellationToken)
    {
        if (Refusal(request, out var origin, out var page) is { } refused)
        {
            logger.LogInformation("Sign-in per API: open refused for {Api}: {Reason}", request.Api, refused);
            return new ApiSignInOpenResult(false, refused);
        }
        var steps = new List<string>();
        var term = ApiSignInRecipes.SafeTerm(request.SearchTerm);
        // The companion polls every 30 s when idle; this makes it answer within a second for the next minutes.
        companion.OpenAutomationWindow(request.ProfileId);

        var opened = await SendAsync(request, origin!, page!.PageId, CompanionActionKind.Navigate, null, request.Route, TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        if (opened.Status != CriticalE2EStatus.Passed)
            return new ApiSignInOpenResult(false, $"The dedicated browser did not open {request.Route}: {Reason(opened)}") { Steps = steps };
        var loaded = await LoadedPageAsync(request.ProfileId, origin!, page, request.Route, cancellationToken).ConfigureAwait(false);
        if (loaded is null)
            return new ApiSignInOpenResult(false, $"{request.Route} did not finish loading in the dedicated browser within {PageLoadWait.TotalSeconds:0} s. Check that tab, then press Check sign-ins.") { Steps = steps };
        steps.Add($"Opened {request.Route} in the dedicated browser.");
        if (term is null)
            return new ApiSignInOpenResult(true, $"Opened {request.Route} in the dedicated browser.") { Steps = steps };

        // The page's main search box: the first candidate that resolves to exactly one visible field. The first waits for the page to render.
        string? lastProblem = null;
        foreach (var (field, index) in ApiSignInRecipes.SearchFields.Select((f, i) => (f, i)))
        {
            var wait = index == 0 ? SearchFieldWait : TimeSpan.FromSeconds(2);
            var found = await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.WaitForVisible, field, null, wait, cancellationToken).ConfigureAwait(false);
            if (found.Status != CriticalE2EStatus.Passed) { lastProblem = Reason(found); continue; }
            var typed = await SendAsync(request, origin!, loaded.PageId, CompanionActionKind.Fill, field, term, TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (typed.Status != CriticalE2EStatus.Passed)
                return new ApiSignInOpenResult(false, $"Opened {request.Route}, but the search box did not take «{term}»: {Reason(typed)}") { Steps = steps };
            steps.Add($"Searched for «{term}».");
            logger.LogInformation("Sign-in per API: opened {Route} and searched for {Api}", request.Route, request.Api);
            return new ApiSignInOpenResult(true, $"Opened {request.Route} and searched for «{term}» in the dedicated browser.") { Steps = steps };
        }
        return new ApiSignInOpenResult(false, $"Opened {request.Route}, but found no single search box there ({lastProblem ?? "none"}). Search for «{term}» by hand in that tab.") { Steps = steps };
    }

    /// <summary>Why nothing may be sent, or null; also the target origin and the one live page of it.</summary>
    internal string? Refusal(ApiSignInOpenRequest request, out string? origin, out BrowserCompanionLivePage? page)
    {
        origin = null; page = null;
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
        var pages = live.LivePages.Where(p => string.Equals(p.Origin, target, StringComparison.OrdinalIgnoreCase)).ToList();
        if (pages.Count == 0) return $"No page of {target} is open in the dedicated browser: open the application there and sign in first.";
        // The companion takes commands only while exactly one approved page is open, so it never acts on a tab the tester did not mean.
        if (live.LivePages.Count > 1) return $"{live.LivePages.Count} pages of the application are open in the dedicated browser: close all but the one you signed in with.";
        origin = target;
        page = pages[0];
        return null;
    }

    private async Task<CompanionAutomationResult> SendAsync(ApiSignInOpenRequest request, string origin, string pageId, CompanionActionKind action, CompanionSelector? selector,
        string? value, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var commandId = $"api-sign-in:{Guid.NewGuid():N}";
        var dispatch = companion.Dispatch(new CompanionAutomationCommand
        {
            CommandId = commandId, RunId = "api-sign-in", FlowId = "api-sign-in", StepId = action.ToString(),
            ProfileId = request.ProfileId, EnvironmentId = request.ProfileId, TargetOrigin = origin, PageId = pageId,
            Action = action, Selector = selector, Value = value, TimeoutMs = (int)timeout.TotalMilliseconds,
        });
        if (!dispatch.Accepted) return new CompanionAutomationResult { CommandId = commandId, Status = CriticalE2EStatus.Blocked, SanitizedError = dispatch.Message };
        try { return await companion.AwaitResultAsync(commandId, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            companion.CancelCommand(commandId, "The tester left the page.");
            throw;
        }
    }

    /// <summary>The tab's page after the navigation: same tab, a new page instance, on the route. Null when it does not come within <see cref="PageLoadWait"/>.</summary>
    private async Task<BrowserCompanionLivePage?> LoadedPageAsync(string profileId, string origin, BrowserCompanionLivePage before, string route, CancellationToken cancellationToken)
    {
        var attempts = (int)Math.Max(1, PageLoadWait / PollInterval);
        for (var i = 0; i < attempts; i++)
        {
            var loaded = companion.Status(profileId).Live.LivePages.FirstOrDefault(p => p.TabKey == before.TabKey && p.PageId != before.PageId
                && string.Equals(p.Origin, origin, StringComparison.OrdinalIgnoreCase) && CriticalE2ERoutes.Matches(route, p.Route));
            if (loaded is not null) return loaded;
            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
        return null;
    }

    private static string Reason(CompanionAutomationResult result) => result.SanitizedError ?? result.SafeSummary ?? result.Status.ToString();
}
