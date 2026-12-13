using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.ExecutionEvidence;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;

/// <remarks>2026-12-10: lives outside Services/LocalHttpsProxy (attended only) because it chooses between the proxy session and the unattended login.</remarks>
namespace BirkNext.Api.Services.ApiQuality;

/// <summary>
/// 2026-12-10 (user: «all the tests run automatically in AQR should not depend on captured calls»; «In some cases we dont have frontend»): «Kjør» on
/// an API case built from the case itself. The REST path or the GraphQL document and variables come from the case, the address from the selected
/// Target Environment, and the sign-in from the environment's unattended API credential (client credentials or API key), else the tester's proxy
/// session when there is one, else none. Read-only and approved HTTPS hosts only, like «Resend with changes». The outcome and checks are stored;
/// the request and response are kept (<see cref="ApiCaseExchangeStore"/>) and shown in «Request &amp; response».
/// </summary>
public sealed class ApiCaseDirectRunService(IAuthenticatedApiExecutionService execution, ApiCaseRunStore store, ApiCaseExchangeStore exchanges,
    ExecutionCredentialResolver? credentials = null, ApiServiceCredentialStore? serviceCredentials = null, TransientAuthenticatedApiContextStore? attended = null,
    BirkNext.Api.Services.TestData.AuthoredTestDataStore? testData = null, TimeProvider? clock = null,
    BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider? unattendedTokens = null, ILocalHttpsProxyService? proxy = null,
    ApiAreaStore? areas = null, IApiCaseResultRecorder? recorder = null, ApiSignInKnownApis? knownApis = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>
    /// 2026-12-10 (real QA run: 28 of 30 cases HTTP 401): M2LB gives one token per API, and the proxy has only the tokens of the APIs the
    /// tester's Edge has called. A run to an API area without a token says which page of the application to open first. BirkNext does not open
    /// it: M2LB keeps its sign-in per tab (MSAL session storage), so a tab opened from outside is not signed in (tried and removed the same day).
    /// </summary>
    private string? AttendedAreaNote(ApiCaseDirectRunRequest request, string url)
    {
        if (attended is null || request.ContextFingerprint is not { Length: > 0 } fp || !Uri.TryCreate(url, UriKind.Absolute, out var api)) return null;
        if (attended.HasAreaSignIn(request.ProfileId, fp, api)) return null;
        // 2026-12-10 (user: «make automated testplans smart enough … so that they know why skole is not working»): what the dedicated
        // browser's session knows about this API (the action that calls it, a refusal, an expired sign-in) comes first.
        if (Known(request, fp, api) is { } known)
            return $" {known.Name} ({known.Path}): {known.Advice} Target Environments → Authentication → Sign-in per API shows every API.";
        var page = BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.AreaPage(request.TargetUrl, api);
        return page is null
            ? $" The dedicated browser has not called {api.AbsolutePath} yet, so BirkNext has no sign-in for that API: use the part of the application that calls it once, in the tab you signed in with, then run again. Target Environments → Authentication → Sign-in per API shows every API."
            : $" The dedicated browser has not called {api.AbsolutePath} yet, so BirkNext has no sign-in for that API: open {page} in the dedicated browser, in the tab you signed in with (the sign-in is kept per tab), and use it once; then run again. Target Environments → Authentication → Sign-in per API shows every API.";
    }

    /// <summary>The Sign-in per API entry of <paramref name="api"/> from the dedicated browser's session; null when the session has not seen it.</summary>
    private ApiSignInArea? Known(ApiCaseDirectRunRequest request, string fingerprint, Uri api)
    {
        if (attended is null || TransientAuthenticatedApiContextStore.Area(api.IdnHost, api.AbsolutePath) is not { } area) return null;
        var calls = proxy?.ObservedCallsForProfile(request.ProfileId, fingerprint).Calls ?? [];
        var path = area[api.IdnHost.Length..];
        // 2026-12-13: the same list as Sign-in per API, known-but-unused APIs included, so a held case names the same step («Not used yet … /person»).
        knownApis?.Remember(request.ProfileId, calls);
        return ApiSignInOverview.Build(calls, attended.AreaSignIns(request.ProfileId, fingerprint), attended.Refusals(request.ProfileId, fingerprint), _clock.GetUtcNow(),
                knownApis?.For(request.ProfileId, request.TargetUrl))
            .FirstOrDefault(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 2026-12-10: a GraphQL error or 403 that says the operation is not allowed is a permission of the signed-in user, not a missing sign-in:
    /// «not authorized», «forbidden», «access denied», «ikke tilgang».
    /// </summary>
    internal static readonly System.Text.RegularExpressions.Regex NotPermitted = new(@"not\s+authori[sz]ed|unauthori[sz]ed|forbidden|access\s+denied|ikke\s+tilgang|mangler\s+tilgang|AUTH_NOT_AUTHORI[SZ]ED",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static string? PermissionNote(int status, IReadOnlyList<string> graphQlErrors, string? identity)
    {
        var said = graphQlErrors.FirstOrDefault(e => NotPermitted.IsMatch(e));
        if (status != 403 && said is null) return null;
        var who = identity is { Length: > 0 } ? $"the signed-in user ({identity})" : "the signed-in user";
        return $" The API accepted the sign-in but refused the operation{(said is null ? "" : $" («{(said.Length > 160 ? said[..160] + "…" : said)}»)")}: {who} lacks the permission for it." +
            " This is the user's role, not the sign-in — signing in again does not help. If the case expects access, run it with an identity whose role has it (the case handler from Test Data).";
    }

    /// <summary>«/api/skole» for «https://host/api/skole/graphql/» (host-less API area); the path when it has no area.</summary>
    internal static string? ApiOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? (TransientAuthenticatedApiContextStore.Area(u.IdnHost, u.AbsolutePath) is { } a ? a[u.IdnHost.Length..] : u.AbsolutePath) : null;

    public async Task<ApiCaseRunResult> RunAsync(ApiCaseDirectRunRequest request, CancellationToken ct)
    {
        ApiCaseRunResult Result(ApiCaseOutcome outcome, string message, int? status = null, IReadOnlyList<ApiCaseCheck>? checks = null, ObservedCall? call = null,
            string? signIn = null, double? elapsed = null) =>
            new(Guid.NewGuid(), request.PlanId, request.PlanName, request.CaseId, request.CaseTitle, request.ProfileId, outcome, message, status, checks ?? [],
                call?.Id, call?.SignedInAs, _clock.GetUtcNow()) { FromCase = true, SignIn = signIn, ElapsedMs = elapsed };
        // 2026-12-12 (final hardening): stored, then written to the testplan — not only after an answer: a run that could not be executed
        // (unreachable target, no sign-in, held for sign-in) is recorded as Blocked by the recorder instead of vanishing.
        async Task<ApiCaseRunResult> Keep(ApiCaseRunResult result)
        {
            var stored = store.Add(result);
            return recorder is not null && Guid.TryParse(request.PlanId, out var planId) && await recorder.RecordAsync(planId, stored, ct)
                ? store.MarkRecorded(stored) : stored; // stored as recorded too, so the panel still says so after Refresh
        }

        // 2026-12-10 (user: «I dont want any hardcoded testdata»): Test Data references are resolved in the changes, the expected answer and
        // the GraphQL variables alike.
        global::BirkNext.TestData.TestDataResourceContent? Find(string alias) => testData?.Find(alias)?.Current.Content;
        var (changes, testDataProblem) = ApiCaseRunner.ResolveTestData(request.Changes, Find);
        var (expect, expectProblem) = ApiCaseRunner.ResolveTestData(request.Expect, Find);
        var (graphQlVariables, variablesProblem) = ApiCaseRunner.ResolveTestData(request.GraphQlVariables, Find);
        if ((testDataProblem ?? expectProblem ?? variablesProblem) is { } problem) return Result(ApiCaseOutcome.Refused, problem) with { Cause = ApiCaseCause.CaseIncomplete };
        var spec = ApiCaseSpec.Parse(request.Operation, changes, expect);
        if (spec is null) return Result(ApiCaseOutcome.Refused, "The test case has no readable API call. Write it as «GraphQL reportMonth» or «GET /api/path/{id}».") with { Cause = ApiCaseCause.CaseIncomplete };
        // 2026-12-11 (Kode 6/7 → API Quality Review): «Kjør som» — the person from Test Data. Locally (development login) the brukerId is the token;
        // elsewhere the run's own sign-in is used and must be that person, else nothing is sent. Never a pasted or stored password or token.
        Guid? runAsId = null;
        string? runAsName = null;
        if (!string.IsNullOrWhiteSpace(request.RunAs))
        {
            if (ApiCaseRunAs.Parse(request.RunAs) is not { } who)
                return Result(ApiCaseOutcome.Refused, $"«Kjør som» «{request.RunAs}» is not a Test Data row. Write it as «alias/row», for example «kode67-saksbehandlere/saksbehandler-b».") with { Cause = ApiCaseCause.CaseIncomplete };
            var (userId, name, runAsProblem) = who.Resolve(Find);
            if (runAsProblem is not null) return Result(ApiCaseOutcome.Refused, runAsProblem) with { Cause = ApiCaseCause.CaseIncomplete, RunAs = name };
            (runAsId, runAsName) = (userId, name);
        }
        var localRunAs = runAsId is not null && ApiCaseRunAs.LocalDevelopmentLogin(request.TargetUrl, request.EnvironmentType);
        if (runAsId is not null) request = request with { OwnSignIn = true }; // a person, never an application's API credential
        // 2026-12-11 (user: «add areas that are not supported, user should get message not supported»): a case whose call is in an API area BirkNext
        // cannot test says so, with the reason, before anything else.
        if (spec.Path is { Length: > 0 } casePath && areas is not null && ApiAreaRules.Match(areas.Areas(request.ProfileId), casePath.Split('?')[0]) is { Supported: false } unsupported)
            return store.Add(Result(ApiCaseOutcome.Refused, ApiAreaRules.NotSupportedMessage(unsupported)) with { Cause = ApiCaseCause.NotSupported, Api = unsupported.Area });
        if (!spec.ReadOnly) return store.Add(Result(ApiCaseOutcome.Refused, $"BirkNext sends read calls only (REST GET/HEAD or a GraphQL query). The {spec.Method} step is done in the application."));

        ApprovedHostSet scope;
        try { scope = ApprovedHostSet.Create(request.TargetUrl, request.ApprovedHosts); }
        catch (ArgumentException e) { return Result(ApiCaseOutcome.Refused, $"The Target Environment's address cannot be used: {e.Message}") with { Cause = ApiCaseCause.CaseIncomplete }; }

        string url, method = spec.Method ?? "GET";
        string? body = null;
        (string Url, string? Body) BuildWith(IReadOnlyList<ApiCaseChange> with) => spec.Kind == ApiCallKind.GraphQl
            ? (url, JsonSerializer.Serialize(new { query = request.GraphQlQuery, variables = JsonNode.Parse(ApiCaseRunner.ApplyVariables(graphQlVariables, with)), operationName = OperationName(request.GraphQlQuery!) }))
            : (ApiCaseRunner.ApplyRest(Resolve(request.RestBaseUrl ?? request.TargetUrl, spec.Path ?? "/"), spec.Path ?? "/", with), null);
        try
        {
            if (spec.Kind == ApiCallKind.GraphQl)
            {
                if (string.IsNullOrWhiteSpace(request.GraphQlQuery))
                    return Result(ApiCaseOutcome.Refused, "The test case has no GraphQL query. Fill in «GraphQL-spørring» in the case (Planlegg og klargjør), or use the application once through the proxy.") with { Cause = ApiCaseCause.CaseIncomplete };
                // M2LB has one GraphQL endpoint per service (/api/person/graphql/, /api/skole/graphql/), so a case names its path; the host is the
                // environment's (GraphQL endpoint, else REST base, else target). The application sends the path with a trailing slash.
                var endpoint = spec.Path is { Length: > 0 } path ? Resolve(request.GraphQlEndpoint ?? request.RestBaseUrl ?? request.TargetUrl, path.EndsWith('/') ? path : path + "/")
                    : request.GraphQlEndpoint is { Length: > 0 } configured ? Resolve(request.TargetUrl, configured)
                    : null;
                if (endpoint is null) return Result(ApiCaseOutcome.Refused, "No GraphQL address: write it in the case («POST /api/skole/graphql reportMonth») or set the GraphQL endpoint on the Target Environment.") with { Cause = ApiCaseCause.CaseIncomplete };
                var variables = ApiCaseRunner.ApplyVariables(graphQlVariables, spec.Changes);
                body = JsonSerializer.Serialize(new { query = request.GraphQlQuery, variables = JsonNode.Parse(variables), operationName = OperationName(request.GraphQlQuery) });
                (url, method) = (endpoint, "POST");
            }
            else
            {
                var template = Resolve(request.RestBaseUrl ?? request.TargetUrl, spec.Path ?? "/");
                url = ApiCaseRunner.ApplyRest(template, spec.Path ?? "/", spec.Changes);
            }
        }
        catch (JsonException) { return Result(ApiCaseOutcome.Refused, "«GraphQL-variabler» in the case is not a JSON object.") with { Cause = ApiCaseCause.CaseIncomplete }; }
        catch (UriFormatException) { return Result(ApiCaseOutcome.Refused, "The address could not be built from the Target Environment and the case.") with { Cause = ApiCaseCause.CaseIncomplete }; }

        if (areas?.For(request.ProfileId, url) is { } area)
        {
            if (!area.Supported)
                return store.Add(Result(ApiCaseOutcome.Refused, ApiAreaRules.NotSupportedMessage(area)) with { Cause = ApiCaseCause.NotSupported, Api = area.Area });
            // An area only an application may call, and no API credential for it: not sent (a person's sign-in would only get 403), unless the case
            // asks for the tester's own sign-in on purpose («Pålogging for kallet: Egen»).
            if (area.SignIn is ApiAreaSignIn.ClientCredentials or ApiAreaSignIn.ApiKey && !request.OwnSignIn && serviceCredentials?.For(request.ProfileId, url) is null)
                return store.Add(Result(ApiCaseOutcome.Refused, ApiAreaRules.NeedsCredentialMessage(area)) with { Cause = ApiCaseCause.NeedsApiCredential, Api = area.Area });
        }
        var (kind, label, notPossible) = localRunAs ? (ExecutionAuthenticationKind.None, $"{runAsName} (local development login)", (string?)null) : SignInFor(request, url);
        // 2026-12-12 (final hardening): the sign-in refusals below go through Keep, so the testplan records them as Blocked («Ikke kjørt: …»).
        if (runAsId is not null && !localRunAs && kind == ExecutionAuthenticationKind.None)
            return await Keep(Result(ApiCaseOutcome.Refused, $"«Kjør som» {runAsName}: there is no sign-in for this person. {RunAsSignInAdvice}", signIn: label)
                with { Cause = ApiCaseCause.SignInNotAvailable, Api = ApiOf(url), RunAs = runAsName });
        if (notPossible is not null) return await Keep(Result(ApiCaseOutcome.Refused, $"Sign-in ({label}): {notPossible}", signIn: label) with { Cause = ApiCaseCause.SignInNotAvailable, Api = ApiOf(url) });
        // 2026-12-12 (final hardening): fail closed — an environment that requires sign-in (sign-in required / Microsoft Entra ID) never gets a call
        // without one. The case is held with the reason (the client disables Run with the same text; the server refuses regardless).
        if (request.RequiresAuthentication && !localRunAs && kind == ExecutionAuthenticationKind.None)
            return await Keep(Result(ApiCaseOutcome.Refused, ApiTestPlans.NoSignInHeld, signIn: label) with { Cause = ApiCaseCause.SignInNotAvailable, Api = ApiOf(url) });
        var run = new ExecutionRunRequest
        {
            EnvironmentId = request.ProfileId, Authentication = kind, ProfileId = request.ProfileId, ContextFingerprint = request.ContextFingerprint,
            EnvironmentType = request.EnvironmentType, TargetUrl = request.TargetUrl,
        };
        string? signInProblem = null, signedInAs = null;
        var wrongIdentity = false;
        async Task<IReadOnlyCollection<string>> SignIn(HttpRequestMessage message, CancellationToken token)
        {
            if (localRunAs)
            {
                // M2LB's local development login: the user's brukerId is its Bearer token (loopback and Local/Development only).
                message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", runAsId!.Value.ToString());
                signedInAs = runAsName;
                return ["Authorization"];
            }
            if (kind == ExecutionAuthenticationKind.None || credentials is null) return [];
            var applied = await credentials.ApplyAsync(run, message, token);
            if (applied.Problem is { } problem) { signInProblem = problem; throw new InvalidOperationException(problem); }
            // «Kjør som»: the sign-in must be the person's own (compared in memory; the token is never logged or stored).
            if (runAsId is { } expected && (message.Headers.Authorization?.Parameter is not { } bearer || !BearerTokenInspector.IsFor(bearer, expected)))
            {
                message.Headers.Authorization = null;
                wrongIdentity = true;
                signInProblem = $"«Kjør som» {runAsName}: the sign-in ({label}) is another person, so nothing was sent. {RunAsSignInAdvice}";
                throw new InvalidOperationException(signInProblem);
            }
            signedInAs = applied.Identity;
            return applied.Headers;
        }

        var areaNote = kind == ExecutionAuthenticationKind.AttendedSession ? AttendedAreaNote(request, url) : null;
        // 2026-12-10 (user: «smart enough … know why skole is not working»): an API without a sign-in in the dedicated browser that already
        // refused a run is not called again — every further case would only collect the same 401. The case says why and what to do, once per API.
        if (areaNote is not null && attended is not null && Uri.TryCreate(url, UriKind.Absolute, out var heldApi)
            && TransientAuthenticatedApiContextStore.Area(heldApi.IdnHost, heldApi.AbsolutePath) is { } heldArea
            && attended.Refusals(request.ProfileId, request.ContextFingerprint ?? "").Where(x => string.Equals(x.Area, heldArea, StringComparison.OrdinalIgnoreCase)).Select(x => (DateTimeOffset?)x.At).FirstOrDefault() is { } refusedAt)
            // 2026-12-12 (final hardening): Keep — recorded on the testplan as Blocked («Ikke kjørt»), not dropped.
            return await Keep(Result(ApiCaseOutcome.NotAssessed,
                $"Not sent: waiting for sign-in to {heldApi.AbsolutePath}. A run on this API was refused (HTTP 401) at {refusedAt.ToLocalTime():HH:mm} and the dedicated browser has not signed in to it since, so this case would only be refused too.{areaNote}",
                signIn: label) with { Cause = ApiCaseCause.WaitingForSignIn, Api = ApiOf(url) });
        try
        {
            var sent = await execution.SendReadOnlyAsync(scope, method, url, body, SignIn, $"({label}, applied by BirkNext)", ct);
            // A refused unattended sign-in is not reused: the next run signs in again.
            if (sent.StatusCode == 401 && kind == ExecutionAuthenticationKind.UnattendedLogin) unattendedTokens?.Forget();
            // 2026-12-10: Target Environments → Authentication → Sign-in per API lists the API as refused until the dedicated browser signs in to it.
            if (sent.StatusCode == 401 && areaNote is not null && Uri.TryCreate(url, UriKind.Absolute, out var refusedApi)) attended?.NoteRefused(request.ProfileId, request.ContextFingerprint ?? "", refusedApi);
            var id = Guid.NewGuid().ToString("N");
            var call = ObservedCallBuilder.FromInspection(sent, showValues: true, bearerSent: kind != ExecutionAuthenticationKind.None, _clock.GetUtcNow(), id)
                with { Resent = true, SignedInAs = signedInAs ?? (kind == ExecutionAuthenticationKind.AttendedSession && request.ContextFingerprint is { } fp ? attended?.Describe(request.ProfileId, fp)?.Identity : null) };
            exchanges.Add(request.ProfileId, call);
            // Values are always shown for a run from the case; an answer without a body is an empty body, not hidden values.
            var checks = ApiCaseRunner.Evaluate(spec.Expectations, sent.StatusCode, call.ResponseBody?.Text ?? "", true,
                call.GraphQl?.ErrorMessages ?? [], sent.TotalMs, sent.ResponseHeaders);
            if (spec.Expectations.Any(x => x.Kind == ApiExpectationKind.SameAsNonexistent))
                checks = [.. checks, await AntiDisclosureAsync(scope, method, spec, call, sent.StatusCode, BuildWith, SignIn, label, ct)];
            var outcome = ApiCaseRunner.Outcome(checks, sent.StatusCode, spec.Expectations);
            var signInHint = sent.StatusCode is 401 or 403
                ? $" The API refused the sign-in ({label}). {(kind == ExecutionAuthenticationKind.None ? "Set up and validate unattended login, configure an API credential for the environment, or start the Local HTTPS proxy and sign in." : "Check that this identity has access in the environment.")}"
                : "";
            var message = (outcome switch
            {
                ApiCaseOutcome.Passed => $"Passed: HTTP {sent.StatusCode} in {sent.TotalMs:0} ms, every check held.",
                ApiCaseOutcome.Failed => $"Failed: HTTP {sent.StatusCode} in {sent.TotalMs:0} ms, {checks.Count(c => c.Passed == false)} of {checks.Count} checks did not hold.",
                _ when ApiCaseRunner.SignInRefused(sent.StatusCode, spec.Expectations) => $"Not judged: HTTP 401, the API refused the sign-in, so the answer says nothing about the case.",
                _ => checks.Count == 0 ? $"Sent: HTTP {sent.StatusCode}. The case states no expected answer, so nothing was judged."
                    : $"Sent: HTTP {sent.StatusCode}. Some checks could not be assessed.",
            }) + (PermissionNote(sent.StatusCode, call.GraphQl?.ErrorMessages ?? [], call.SignedInAs) is { } permission
                ? permission // a refused operation is a role question: the sign-in hints would send the tester the wrong way
                : signInHint + (sent.StatusCode is 401 ? areaNote ?? "" : ""));
            var cause = PermissionNote(sent.StatusCode, call.GraphQl?.ErrorMessages ?? [], null) is not null ? ApiCaseCause.NotPermitted
                : sent.StatusCode == 401 ? ApiCaseCause.SignInRefused : ApiCaseCause.None;
            return await Keep(Result(outcome, message, sent.StatusCode, checks, call, label, sent.TotalMs) with { Cause = cause, Api = ApiOf(url), RunAs = runAsName });
        }
        catch (InvalidOperationException) when (wrongIdentity) { return store.Add(Result(ApiCaseOutcome.Refused, signInProblem!, signIn: label) with { Cause = ApiCaseCause.WrongIdentity, Api = ApiOf(url), RunAs = runAsName }); }
        // 2026-12-12 (final hardening): no sign-in and an unreachable target are recorded on the testplan as Blocked («Ikke kjørt: …») via Keep.
        catch (InvalidOperationException) when (signInProblem is not null) { return await Keep(Result(ApiCaseOutcome.Refused, $"Sign-in ({label}): {signInProblem}", signIn: label) with { Cause = ApiCaseCause.SignInNotAvailable, Api = ApiOf(url) }); }
        catch (ArgumentException e) { return store.Add(Result(ApiCaseOutcome.Refused, e.Message.StartsWith("Only", StringComparison.Ordinal) ? e.Message : "The address must be an HTTPS address on one of this environment's approved hosts.", signIn: label)); }
        catch (HttpRequestException e) { return await Keep(Result(ApiCaseOutcome.Refused, $"The server could not be reached{(e.HttpRequestError is HttpRequestError.NameResolutionError ? " (its name could not be resolved)" : e.HttpRequestError is HttpRequestError.ConnectionError ? " (no connection)" : "")}.", signIn: label) with { Cause = ApiCaseCause.Unreachable, Api = ApiOf(url) }); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return await Keep(Result(ApiCaseOutcome.Refused, "The server did not answer in time.", signIn: label) with { Cause = ApiCaseCause.Unreachable, Api = ApiOf(url) }); }
    }

    internal const string RunAsSignInAdvice = "Sign in as this person in Target Environments → Authentication (the dedicated browser, or unattended login for that user), then run again. BirkNext never stores a password or token for a person.";

    /// <summary>
    /// 2026-12-11 (anti-disclosure, ported from the Kode 6/7 probe): the same call with the case's id replaced by a random one that does not exist,
    /// same sign-in. The answers must not differ by status, data or error codes.
    /// </summary>
    private async Task<ApiCaseCheck> AntiDisclosureAsync(ApprovedHostSet scope, string method, ApiCaseSpec spec, ObservedCall first, int firstStatus,
        Func<IReadOnlyList<ApiCaseChange>, (string Url, string? Body)> build, Func<HttpRequestMessage, CancellationToken, Task<IReadOnlyCollection<string>>> signIn, string label, CancellationToken ct)
    {
        if (ApiCaseAntiDisclosure.IdChange(spec.Changes) is not { } id)
            return new(ApiCaseAntiDisclosure.Label, null, "Not assessed: the case has no id among «Endringer i kallet» to replace with a nonexistent one.");
        var swapped = spec.Changes.Select(c => ReferenceEquals(c, id) ? c with { Value = Guid.NewGuid().ToString() } : c).ToList();
        try
        {
            var (otherUrl, otherBody) = build(swapped);
            var other = await execution.SendReadOnlyAsync(scope, method, otherUrl, otherBody, signIn, $"({label}, nonexistent id, applied by BirkNext)", ct);
            var otherCall = ObservedCallBuilder.FromInspection(other, showValues: true, bearerSent: true, _clock.GetUtcNow(), Guid.NewGuid().ToString("N"));
            var field = spec.Kind == ApiCallKind.GraphQl ? spec.Operation : null;
            return ApiCaseAntiDisclosure.Check(ApiCaseAntiDisclosure.Signature(firstStatus, first.ResponseBody?.Text, field),
                ApiCaseAntiDisclosure.Signature(other.StatusCode, otherCall.ResponseBody?.Text, field));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or ArgumentException)
        {
            return new(ApiCaseAntiDisclosure.Label, null, "Not assessed: the call with a nonexistent id could not be sent.");
        }
    }

    /// <summary>
    /// 2026-12-11: «Kjør som» per person — Ready when a run as that person can sign in now: locally by the development login; else when the
    /// dedicated browser's or the unattended login's held sign-in is that person. Otherwise the reason names the person. Never a token out.
    /// </summary>
    public IReadOnlyList<ApiCaseRunAsStatus> RunAsStatus(ApiCaseRunAsStatusRequest request)
    {
        global::BirkNext.TestData.TestDataResourceContent? Find(string alias) => testData?.Find(alias)?.Current.Content;
        var local = ApiCaseRunAs.LocalDevelopmentLogin(request.TargetUrl, request.EnvironmentType);
        var list = new List<ApiCaseRunAsStatus>();
        foreach (var reference in request.RunAs.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ApiCaseRunAs.Parse(reference) is not { } who) { list.Add(new(reference, reference, false, $"«Kjør som» «{reference}» is not a Test Data row (alias/row).")); continue; }
            var (id, name, problem) = who.Resolve(Find);
            if (problem is not null) { list.Add(new(reference, name, false, problem)); continue; }
            if (local) { list.Add(new(reference, name, true, "Local development login: the person's brukerId is sent as the token.")); continue; }
            var browser = attended is not null && request.ContextFingerprint is { Length: > 0 } fp && attended.SignedInAs(request.ProfileId, fp, id);
            var unattended = unattendedTokens?.SignedInAs(id);
            list.Add(browser ? new(reference, name, true, "The dedicated browser is signed in as this person.")
                : unattended == true ? new(reference, name, true, "The unattended login is this person.")
                : new(reference, name, false, $"No sign-in as {name}. {RunAsSignInAdvice}"));
        }
        return list;
    }

    /// <summary>The environment's unattended API credential when one is configured; else the tester's proxy session when it is signed in; else none.</summary>
    /// <summary>
    /// 2026-12-10 (user: «We should support both Attended and Unattended»): the run's sign-in, chosen before anything is sent and never switched
    /// after a failure. Auto: the environment's API credential, else the validated unattended login (for its own application), else the tester's
    /// proxy session, else none. «unattended» / «attended» use only that one, and say why when it is not available.
    /// </summary>
    private (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) SignInFor(ApiCaseDirectRunRequest request, string url) =>
        ChooseAreaSignIn(!request.OwnSignIn && serviceCredentials?.For(request.ProfileId, url) is { } credential ? (credential.Kind, credential.ApiArea) : null, unattendedTokens?.For(request.TargetUrl),
            attended is not null && request.ContextFingerprint is { Length: > 0 } fp && attended.Describe(request.ProfileId, fp) is not null);

    /// <summary>
    /// 2026-12-10 (user: «We have unattended and attended switch in system settings. why we need this in AQR??»): System Settings decides, no
    /// choice per run. The environment's API credential first (set per environment); then, with the unattended login switched on, only the
    /// unattended login (a run stops with the reason while it is not ready, never falls back to the tester's session); with it off, the proxy
    /// session; otherwise no sign-in.
    /// </summary>
    internal static (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) ChooseSignIn(ExecutionAuthenticationKind? credential,
        BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability? unattended, bool attendedActive) =>
        ChooseAreaSignIn(credential is { } k ? (k, null) : null, unattended, attendedActive);

    /// <summary>2026-12-11 (user: «yes, build all three»): the credential of the call's API area (or the environment's own) comes first; the label
    /// names the area, so a run says «API credential for /api/skole/v1/utdanning (client credentials)».</summary>
    internal static (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) ChooseAreaSignIn((ExecutionAuthenticationKind Kind, string? Area)? credential,
        BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability? unattended, bool attendedActive)
    {
        if (credential is { Kind: var configured, Area: var area } && configured != ExecutionAuthenticationKind.None)
            return (configured, $"API credential{(area is null ? "" : $" for {area}")} ({(configured == ExecutionAuthenticationKind.ApiKey ? "API key" : "client credentials")})", null);
        if (unattended is { SwitchedOn: true } u)
            return u.Applies ? (ExecutionAuthenticationKind.UnattendedLogin, $"unattended login ({u.Identity})", null)
                : (ExecutionAuthenticationKind.UnattendedLogin, "unattended login",
                    $"{u.Reason} Unattended login is switched on in System Settings: validate it there, or switch it off to use your proxy session.");
        if (attendedActive) return (ExecutionAuthenticationKind.AttendedSession, "your signed-in proxy session", null);
        return (ExecutionAuthenticationKind.None, "no sign-in", null);
    }

    private static string Resolve(string baseUrl, string pathOrUrl) =>
        Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https" ? absolute.ToString()
            : new Uri(new Uri(baseUrl), pathOrUrl).ToString();

    /// <summary>The first operation's name in the document («query GetReportMonth(…)» → GetReportMonth), or null.</summary>
    private static string? OperationName(string document) =>
        System.Text.RegularExpressions.Regex.Match(document, @"^\s*(?:#[^\n]*\n\s*)*query\s+([A-Za-z_][A-Za-z0-9_]*)") is { Success: true } m ? m.Groups[1].Value : null;
}

/// <summary>
/// The request and response of API case runs, per environment (the newest 200), so «Request &amp; response» shows them like a captured call.
/// 2026-12-10 (user: «where is request and response in Automated testplans tab» — after a restart they were gone; «Request + response» chosen
/// for saved calls, QA data): kept in App_Data on this PC as well, so they survive a restart. The sign-in is never kept (masked in the call).
/// Without a directory (tests) it is memory only.
/// </summary>
public sealed class ApiCaseExchangeStore
{
    private const int Keep = 200;
    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly string? _file;
    private List<Entry>? _entries;

    private sealed record Entry(string Profile, ObservedCall Call);

    public ApiCaseExchangeStore() { }
    public ApiCaseExchangeStore(string directory) => _file = System.IO.Path.Combine(directory, "testplan-api-case-exchanges.json");
    public ApiCaseExchangeStore(IHostEnvironment environment) : this(System.IO.Path.Combine(AppDataLocation.Root(environment), "api-quality")) { }

    public void Add(string profileId, ObservedCall call)
    {
        lock (_gate)
        {
            var all = Load();
            all.RemoveAll(e => e.Call.Id == call.Id);
            all.Insert(0, new Entry(profileId, call));
            if (all.Count > Keep) all.RemoveRange(Keep, all.Count - Keep);
            Save(all);
        }
    }

    public ObservedCall? Find(string profileId, string callId)
    {
        lock (_gate) return Load().FirstOrDefault(e => e.Call.Id == callId && e.Profile == profileId)?.Call;
    }

    private List<Entry> Load()
    {
        if (_entries is not null) return _entries;
        try { _entries = _file is not null && File.Exists(_file) ? System.Text.Json.JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(_file), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { _entries = []; }
        return _entries;
    }

    private void Save(List<Entry> all)
    {
        if (_file is null) return;
        try { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!); File.WriteAllText(_file, System.Text.Json.JsonSerializer.Serialize(all, Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
