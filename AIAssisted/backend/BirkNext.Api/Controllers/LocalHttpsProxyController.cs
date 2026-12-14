using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Workstation-only control surface for the DEV HTTPS inspection proxy and the approved authenticated API checks it enables.
/// Same loopback-peer / loopback-host / configured-frontend-Origin gate as the managed Edge bridge. No response ever carries a credential.
/// </summary>
[ApiController]
[Route("api/local-https-proxy")]
[ServiceFilter(typeof(ManagedEdgeLocalCallerFilter))]
public sealed class LocalHttpsProxyController(ILocalHttpsProxyService proxy, IAuthenticatedApiExecutionService execution) : ControllerBase
{
    [HttpGet("runtime")]
    public Task<IActionResult> Runtime() => Run(async () => Ok(await proxy.GetRuntimeAsync()));

    /// <summary>2026-12-13: whether runs in one Target Environment (its id and context fingerprint, as a run sends them) would use the proxy
    /// sign-in, and if not why. The top banner reads this instead of «any session with a sign-in».</summary>
    [HttpPost("binding")]
    public Task<IActionResult> Binding(LocalHttpsProxyBindingRequest request) => Run(async () => Ok(await proxy.BindingAsync(request)));

    [HttpPost("compatibility")]
    public Task<IActionResult> Compatibility(LocalHttpsProxyScopeRequest request, CancellationToken ct) => Run(async () => Ok(await proxy.CheckCompatibilityAsync(request, ct)));

    [HttpPost("start")]
    public Task<IActionResult> Start(LocalHttpsProxyScopeRequest request, CancellationToken ct) => Run(async () => Ok(await proxy.StartAsync(request, ct)));

    [HttpPost("status")]
    public Task<IActionResult> Status(LocalHttpsProxySessionRequest request) => Run(async () => Ok(await proxy.StatusAsync(request)));

    /// <summary>Cookie attributes (name, Secure, HttpOnly, SameSite, Domain, Path, persistence) observed in this session. Never a cookie value.</summary>
    [HttpPost("observed-cookie-attributes")]
    public Task<IActionResult> ObservedCookieAttributes(LocalHttpsProxySessionRequest request) => Run(async () => Ok(await proxy.ObservedCookieAttributesAsync(request)));

    /// <summary>The newest captured calls of one endpoint for the call inspector. Memory only; credentials always masked; values only while switched on.</summary>
    [HttpPost("observed-calls")]
    public Task<IActionResult> ObservedCalls(ObservedCallQuery request) => Run(async () => Ok(await proxy.ObservedCallsAsync(request)));

    /// <summary>2026-12-11: forgets every captured call of the running session («Clear all» in Endpoint Discovery). Memory only; the session,
    /// its sign-in and the values switch are kept.</summary>
    [HttpPost("observed-calls/clear")]
    public Task<IActionResult> ClearObservedCalls(LocalHttpsProxySessionRequest request) => Run(async () => Ok(new { cleared = await proxy.ClearObservedCallsAsync(request) }));

    /// <summary>Turns real values on or off for the running session. Off wipes values already captured.</summary>
    [HttpPost("observed-calls/values")]
    public Task<IActionResult> ObservedCallValues(ObservedCallValuesRequest request) => Run(async () => Ok(await proxy.SetObservedCallValuesAsync(request)));

    /// <summary>
    /// "Resend with changes": sends an edited read-only copy of a captured call with the tester's own signed-in session (REST GET/HEAD or
    /// one GraphQL query; approved hosts only) and adds the result to the inspector as a resent call. Refusals come back as plain messages.
    /// </summary>
    [HttpPost("observed-calls/resend")]
    public async Task<IActionResult> ResendObservedCall(ObservedCallResendRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await ResendAsync(request, ct));
    }

    private async Task<ObservedCallResendResult> ResendAsync(ObservedCallResendRequest request, CancellationToken ct)
    {
        var session = new LocalHttpsProxySessionRequest(request.SessionId, request.ProfileId, request.ContextFingerprint);
        try
        {
            string? body = null;
            if (!string.IsNullOrWhiteSpace(request.GraphQlQuery))
            {
                System.Text.Json.Nodes.JsonNode? variables = null;
                if (!string.IsNullOrWhiteSpace(request.GraphQlVariablesJson))
                {
                    try { variables = System.Text.Json.Nodes.JsonNode.Parse(request.GraphQlVariablesJson); }
                    catch (System.Text.Json.JsonException) { return (new ObservedCallResendResult(false, "The variables are not valid JSON. Check quotes, commas and brackets.")); }
                    if (variables is not System.Text.Json.Nodes.JsonObject) return (new ObservedCallResendResult(false, "The variables must be a JSON object, like { \"search\": \"25-\" }."));
                }
                body = System.Text.Json.JsonSerializer.Serialize(new { query = request.GraphQlQuery, variables, operationName = request.GraphQlOperationName });
            }
            var sent = await execution.SendForInspectionAsync(session, request.Method, request.Url, body, ct);
            var call = await proxy.RecordResentCallAsync(session, sent);
            return (new ObservedCallResendResult(true, $"Sent. The server answered HTTP {call.StatusCode}.", call));
        }
        catch (ArgumentException ex) { return (new ObservedCallResendResult(false, ex.Message.StartsWith("Only", StringComparison.Ordinal) || ex.Message.StartsWith("The", StringComparison.Ordinal) ? ex.Message : "The URL must be an HTTPS address on one of this environment's approved hosts.")); }
        catch (System.Collections.Generic.KeyNotFoundException) { return (new ObservedCallResendResult(false, "The proxy session has ended. Start the proxy again and repeat the action in the app.")); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("context", StringComparison.OrdinalIgnoreCase))
        { return (new ObservedCallResendResult(false, "Your signed-in session is not available yet (or expired). Use the app in the proxy browser once, then resend.")); }
        catch (HttpRequestException) { return (new ObservedCallResendResult(false, "The server could not be reached.")); }
        catch (TaskCanceledException) { return (new ObservedCallResendResult(false, "The server did not answer within 15 seconds.")); }
    }

    // ── Saved calls (2026-12-10, user: «use review real calls to manipulate the calls and save … delete and delete all») ─────────────

    /// <summary>The environment's saved calls, newest first (request and response; never a sign-in).</summary>
    [HttpGet("saved-calls")]
    public IActionResult SavedCalls([FromServices] SavedCallStore saved, [FromQuery] string profileId)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(saved.For(profileId));
    }

    /// <summary>Saves the chosen calls of the running proxy session, with their request and response as captured.</summary>
    [HttpPost("saved-calls")]
    public Task<IActionResult> SaveCalls([FromServices] SavedCallStore saved, SaveCallsRequest request) => Run(async () =>
    {
        var session = new LocalHttpsProxySessionRequest(request.SessionId, request.ProfileId, request.ContextFingerprint);
        var calls = new List<ObservedCall>();
        foreach (var id in request.CallIds.Distinct(StringComparer.Ordinal))
            if (await proxy.ObservedCallAsync(session, id) is { } call) calls.Add(call);
        var added = saved.Add(request.ProfileId, calls, request.Tags);
        var skipped = request.CallIds.Count - added.Count;
        return Ok(new SaveCallsResult(added.Count, added.Count == 0
            ? "Nothing new was saved: the calls are already saved, or no longer in the proxy session."
            : $"Saved {added.Count} {(added.Count == 1 ? "call" : "calls")}{(skipped > 0 ? $" ({skipped} already saved or gone)" : "")}.", [.. added]));
    });

    [HttpPut("saved-calls/{id}")]
    public IActionResult UpdateSavedCall([FromServices] SavedCallStore saved, string id, [FromQuery] string profileId, SavedCallUpdate update) =>
        saved.Update(profileId, id, update) is { } call ? Ok(call) : NotFound(new { message = "The saved call is gone." });

    [HttpDelete("saved-calls/{id}")]
    public IActionResult DeleteSavedCall([FromServices] SavedCallStore saved, string id, [FromQuery] string profileId) =>
        saved.Delete(profileId, id) ? NoContent() : NotFound(new { message = "The saved call is gone." });

    /// <summary>«Delete all»: every saved call of this environment.</summary>
    [HttpDelete("saved-calls")]
    public IActionResult DeleteAllSavedCalls([FromServices] SavedCallStore saved, [FromQuery] string profileId) => Ok(new { deleted = saved.DeleteAll(profileId) });

    /// <summary>«Run again»: the saved request, sent read-only with the current sign-in of the running proxy session; the answer is kept as the
    /// call's last run so it can be compared with the saved response.</summary>
    [HttpPost("saved-calls/{id}/run")]
    public async Task<IActionResult> RunSavedCall([FromServices] SavedCallStore saved, string id, SavedCallRunRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (saved.Find(request.ProfileId, id) is not { } item) return NotFound(new { message = "The saved call is gone." });
        var c = item.Call;
        var graphQl = c.GraphQlOperationType == GraphQlOperationType.Query && c.GraphQlQuery is { Length: > 0 };
        if (!graphQl && c.Method is not ("GET" or "HEAD"))
            return Ok(new ObservedCallResendResult(false, "Only read calls are run again (REST GET/HEAD or a GraphQL query). BirkNext never sends changes."));
        var result = await ResendAsync(new ObservedCallResendRequest(request.SessionId, request.ProfileId, request.ContextFingerprint,
            graphQl ? "POST" : c.Method, c.Url, graphQl ? c.GraphQlQuery : null, graphQl ? c.GraphQlVariables?.Text : null, c.GraphQlOperationName), ct);
        if (result.Call is { } run) saved.SetLastRun(request.ProfileId, id, run);
        return Ok(result);
    }

    /// <summary>2026-12-06: «Kjør» on a testplan's API case in API Quality Review — the case's changes applied to a captured read call, sent through
    /// the backend with the tester's session, judged and stored (outcome and checks only).</summary>
    [HttpPost("observed-calls/run-case")]
    public async Task<IActionResult> RunApiCase([FromServices] ApiCaseRunService runner, BirkNext.TestPlanning.ApiCaseRunRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.CallId)) return BadRequest(new { message = "The environment and the captured call are required." });
        if (await PlanNotActiveAsync(request.PlanId, ct) is { } refused) return refused;
        return Ok(await runner.RunAsync(request, ct));
    }

    /// <summary>2026-12-10: «Kjør» on an API case sent from the case itself — no captured call and no proxy needed. Read-only, approved HTTPS hosts only.</summary>
    [HttpPost("observed-calls/run-case-direct")]
    public async Task<IActionResult> RunApiCaseDirect([FromServices] ApiCaseDirectRunService runner, BirkNext.TestPlanning.ApiCaseDirectRunRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.TargetUrl)) return BadRequest(new { message = "The environment and its address are required." });
        if (await PlanNotActiveAsync(request.PlanId, ct) is { } refused) return refused;
        return Ok(await runner.RunAsync(request, ct));
    }

    /// <summary>2026-12-11 («Kjør som»): per person of the listed cases, whether a run as that person can sign in now, else which sign-in is missing.
    /// Names and reasons only — never a token.</summary>
    [HttpPost("observed-calls/run-as-status")]
    public IActionResult RunAsStatus([FromServices] ApiCaseDirectRunService runner, BirkNext.TestPlanning.ApiCaseRunAsStatusRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.ProfileId) || request.RunAs is null) return BadRequest(new { message = "The environment and the persons are required." });
        return Ok(runner.RunAsStatus(request));
    }

    /// <summary>2026-12-10 (user: «When a testplan is deleted or archived … what happens in AQR»): a case of a plan archived or deleted in Testplaner
    /// (maybe in another tab, after this page loaded) is never run: 409 with the reason.</summary>
    private async Task<IActionResult?> PlanNotActiveAsync(string? planId, CancellationToken ct)
    {
        if (!Guid.TryParse(planId, out var id) || HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService)) is not BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService plans) return null;
        return await plans.PlanLifecycleAsync(id, ct) switch
        {
            BirkNext.TestPlanning.TestPlanLifecycle.Archived => Conflict(new { code = "plan-archived", message = "The testplan is archived in Testplaner. Restore it there to run it." }),
            BirkNext.TestPlanning.TestPlanLifecycle.Deleted => Conflict(new { code = "plan-deleted", message = "The testplan was deleted in Testplaner." }),
            _ => null,
        };
    }

    /// <summary>2026-12-10: the request and response of an API case sent from the case (memory only), or 404 when BirkNext restarted since.</summary>
    [HttpPost("observed-calls/case-exchange")]
    public IActionResult ApiCaseExchange([FromServices] ApiCaseExchangeStore exchanges, BirkNext.TestPlanning.ApiCaseExchangeQuery query)
    {
        Response.Headers.CacheControl = "no-store";
        return exchanges.Find(query.ProfileId, query.CallId) is { } call ? Ok(call) : NotFound();
    }

    /// <summary>The stored API case runs of the environment, newest first; optionally only these testplans.</summary>
    [HttpPost("observed-calls/case-runs")]
    public IActionResult ApiCaseRuns([FromServices] ApiCaseRunStore store, ApiCaseRunsQuery query)
    {
        if (string.IsNullOrWhiteSpace(query.ProfileId)) return BadRequest(new { message = "The environment is required." });
        return Ok(store.For(query.ProfileId, query.PlanIds));
    }

    /// <summary>2026-12-10: Target Environments → Authentication → Sign-in per API: which APIs the dedicated browser has signed in to. Never a token.
    /// 2026-12-13: also the APIs the application is known to call that this context has not used yet (<see cref="ApiSignInKnownApis"/>).</summary>
    [HttpPost("sign-in-areas")]
    public async Task<IActionResult> SignInAreas(LocalHttpsProxySessionRequest request, [FromServices] TransientAuthenticatedApiContextStore attended,
        [FromServices] ApiSignInKnownApis? known = null, [FromServices] BirkNext.Api.Services.SignIn.ApiSignInSourcePageProvider? pages = null, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.ContextFingerprint)) return BadRequest(new { message = "The environment and its context are required." });
        var calls = proxy.ObservedCallsForProfile(request.ProfileId, request.ContextFingerprint).Calls;
        known?.Remember(request.ProfileId, calls);
        var apis = known?.For(request.ProfileId, proxy.TargetUrlForProfile(request.ProfileId, request.ContextFingerprint));
        var sourcePages = pages is null ? null : await pages.GetAsync(ct);
        return Ok(ApiSignInOverview.Build(calls, attended.AreaSignIns(request.ProfileId, request.ContextFingerprint), attended.Refusals(request.ProfileId, request.ContextFingerprint), DateTimeOffset.UtcNow, apis,
            sourcePages));
    }

    /// <summary>2026-12-13: Sign-in per API → «Open in dedicated browser»: opens the API's page there and types the search term, through the
    /// Browser Companion, so the application calls the API. Refused (with the reason) unless this environment's dedicated browser is in use.</summary>
    [HttpPost("sign-in-areas/open")]
    public async Task<IActionResult> OpenSignInArea(ApiSignInOpenRequest request, [FromServices] ApiSignInOpener opener, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await opener.OpenAsync(request, ct));
    }

    /// <summary>Every captured call of the environment's running session, without bodies (API Quality Review: "Seen in real use").</summary>
    [HttpPost("observed-calls/all")]
    public IActionResult AllObservedCalls(LocalHttpsProxySessionRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.ContextFingerprint)) return BadRequest(new { message = "The environment and its context are required." });
        return Ok(proxy.ObservedCallsForProfile(request.ProfileId, request.ContextFingerprint));
    }

    [HttpPost("stop")]
    public Task<IActionResult> Stop(LocalHttpsProxySessionRequest request) => Run(async () => Ok(await proxy.StopAsync(request)));

    /// <summary>The attended session of the environment (metadata only). Needs the environment's current context fingerprint.</summary>
    [HttpPost("attended-session")]
    public IActionResult AttendedSession([FromServices] ITransientAuthenticatedApiContextStore store, LocalHttpsProxySessionRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(Describe(store, request));
    }

    /// <summary>
    /// Ends the attended session ("sign out of BirkNext's use of it"): the in-memory credential is wiped; the proxy keeps running and a new
    /// sign-in through it starts the next generation. Runs that need it then wait or are Blocked for authentication — never sent anonymously.
    /// </summary>
    [HttpPost("attended-session/end")]
    public IActionResult EndAttendedSession([FromServices] ITransientAuthenticatedApiContextStore store, LocalHttpsProxySessionRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.ContextFingerprint)) return BadRequest(new { message = "The environment and its context are required." });
        // Only a caller that knows the environment's current context ends its session.
        if (store.Describe(request.ProfileId, request.ContextFingerprint) is null) return Ok(Describe(store, request));
        store.Invalidate(request.ProfileId);
        return Ok(new AttendedSessionView(false, null, null, null, 0, null, "The attended session was ended. Sign in through the proxy again to start a new one."));
    }

    private static AttendedSessionView Describe(ITransientAuthenticatedApiContextStore store, LocalHttpsProxySessionRequest request) =>
        string.IsNullOrWhiteSpace(request.ProfileId) || string.IsNullOrWhiteSpace(request.ContextFingerprint) || store.Describe(request.ProfileId, request.ContextFingerprint) is not { } d
            ? new(false, null, null, null, 0, null, "No attended session: sign in to the application through the Local HTTPS proxy.")
            : new(true, d.ObservedHost, d.ObservedAt, d.ExpiresAt, d.Generation, d.Identity, $"Attended session active (generation {d.Generation}); expires {d.ExpiresAt:HH:mm:ss} UTC.");

    /// <summary>Adds the BirkNext DEV inspection root to the current user's trusted roots. Requires explicit confirmation; Windows asks again.</summary>
    [HttpPost("certificate/install")]
    public Task<IActionResult> InstallCertificate(LocalHttpsProxyCertificateRequest request) => Run(async () => Ok(await proxy.InstallCertificateAsync(request)));

    [HttpPost("certificate/remove")]
    public Task<IActionResult> RemoveCertificate(LocalHttpsProxyCertificateRequest request) => Run(async () => Ok(await proxy.RemoveCertificateAsync(request)));

    /// <summary>Starts a separate Edge instance with --proxy-server for the running session. Never changes global proxy settings.</summary>
    [HttpPost("launch-edge")]
    public Task<IActionResult> LaunchEdge(LocalHttpsProxyEdgeLaunchRequest request, CancellationToken ct) => Run(async () => Ok(await proxy.LaunchEdgeAsync(request, ct)));

    /// <summary>Closes only the dedicated browser this runtime launched, then starts it again on the current proxy port.</summary>
    [HttpPost("edge/restart")]
    public Task<IActionResult> RestartEdge(LocalHttpsProxyEdgeLaunchRequest request, CancellationToken ct) => Run(async () => Ok(await proxy.RestartEdgeAsync(request, ct)));

    [HttpPost("execute/rest")]
    public Task<IActionResult> ExecuteRest(AuthenticatedRestRequest request, CancellationToken ct) => Run(async () => Ok(await execution.ExecuteRestAsync(request, ct)));

    [HttpPost("execute/graphql")]
    public Task<IActionResult> ExecuteGraphQl(AuthenticatedGraphQlRequest request, CancellationToken ct) => Run(async () => Ok(await execution.ExecuteGraphQlQueryAsync(request, ct)));

    private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "no-store";
        try { return await action(); }
        catch (ArgumentException) { return BadRequest(new { message = "Request rejected by the local HTTPS proxy safety policy." }); }
        catch (System.Collections.Generic.KeyNotFoundException) { return NotFound(new { message = "Proxy session expired or does not match this environment." }); }
        catch (Exception) { return Conflict(new { message = "Local HTTPS proxy operation unavailable. Check the proxy status and retry." }); }
    }
}
