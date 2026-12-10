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
/// the request and response are kept in memory only (<see cref="ApiCaseExchangeStore"/>) and shown in «Request &amp; response».
/// </summary>
public sealed class ApiCaseDirectRunService(IAuthenticatedApiExecutionService execution, ApiCaseRunStore store, ApiCaseExchangeStore exchanges,
    ExecutionCredentialResolver? credentials = null, ApiServiceCredentialStore? serviceCredentials = null, TransientAuthenticatedApiContextStore? attended = null,
    BirkNext.Api.Services.TestData.AuthoredTestDataStore? testData = null, TimeProvider? clock = null,
    BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider? unattendedTokens = null,
    ILocalHttpsProxyPageOpener? pageOpener = null, BirkNext.Api.Services.CriticalE2E.Automation.ObservedJourneyRecorder? journeys = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>When the area page was last opened in the dedicated Edge: once a minute per area, however many cases need it.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _opened = new(StringComparer.Ordinal);
    internal static TimeSpan AreaTokenWait = TimeSpan.FromSeconds(25);

    /// <summary>
    /// 2026-12-10 (real QA run: 28 of 30 cases HTTP 401): M2LB gives one token per API, and the proxy has only the tokens of the APIs the
    /// tester's Edge has called. Before an attended run to an API area without a token, the application's page for it (/api/person → /person)
    /// is opened in the dedicated Edge, and the run waits until the application has sent that API's token. Returns a note for the message.
    /// </summary>
    private async Task<string?> EnsureAttendedAreaTokenAsync(ApiCaseDirectRunRequest request, string url, CancellationToken ct)
    {
        if (attended is null || request.ContextFingerprint is not { Length: > 0 } fp || !Uri.TryCreate(url, UriKind.Absolute, out var api)) return null;
        if (attended.HasAreaSignIn(request.ProfileId, fp, api)) return null;
        var page = BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.AreaPage(request.TargetUrl, api);
        // Never while the tester records a journey: the opened page would become a step of their recording.
        if (journeys?.IsRecording(request.ProfileId) == true)
            return $" No sign-in for {api.AbsolutePath} was seen. BirkNext does not open pages in your Edge while you record a journey: open the page that uses it yourself, or stop the recording.";
        if (page is null || pageOpener is null)
            return $" Your Edge has not called {api.AbsolutePath} yet, so no sign-in for that API was seen: open the page in the application that uses it once, then run again.";
        var key = $"{request.ProfileId}|{page}";
        var now = _clock.GetUtcNow();
        if (!_opened.TryGetValue(key, out var last) || now - last > TimeSpan.FromMinutes(1))
        {
            _opened[key] = now;
            var (opened, reason) = await pageOpener.OpenInDedicatedEdgeAsync(request.ProfileId, fp, page, ct);
            if (!opened) return $" No sign-in for {api.AbsolutePath} was seen, and BirkNext could not open {new Uri(page).AbsolutePath} in your Edge: {reason}";
        }
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (waited.Elapsed < AreaTokenWait)
        {
            if (attended.HasAreaSignIn(request.ProfileId, fp, api)) return null;
            await Task.Delay(500, ct);
        }
        return $" BirkNext opened {new Uri(page).AbsolutePath} in your Edge, but the application did not call {api.AbsolutePath} within {AreaTokenWait.TotalSeconds:0} seconds. Check that the page loaded signed in, then run again.";
    }

    public async Task<ApiCaseRunResult> RunAsync(ApiCaseDirectRunRequest request, CancellationToken ct)
    {
        ApiCaseRunResult Result(ApiCaseOutcome outcome, string message, int? status = null, IReadOnlyList<ApiCaseCheck>? checks = null, ObservedCall? call = null,
            string? signIn = null, double? elapsed = null) =>
            new(Guid.NewGuid(), request.PlanId, request.PlanName, request.CaseId, request.CaseTitle, request.ProfileId, outcome, message, status, checks ?? [],
                call?.Id, call?.SignedInAs, _clock.GetUtcNow()) { FromCase = true, SignIn = signIn, ElapsedMs = elapsed };

        // 2026-12-10 (user: «I dont want any hardcoded testdata»): Test Data references are resolved in the changes, the expected answer and
        // the GraphQL variables alike.
        global::BirkNext.TestData.TestDataResourceContent? Find(string alias) => testData?.Find(alias)?.Current.Content;
        var (changes, testDataProblem) = ApiCaseRunner.ResolveTestData(request.Changes, Find);
        var (expect, expectProblem) = ApiCaseRunner.ResolveTestData(request.Expect, Find);
        var (graphQlVariables, variablesProblem) = ApiCaseRunner.ResolveTestData(request.GraphQlVariables, Find);
        if ((testDataProblem ?? expectProblem ?? variablesProblem) is { } problem) return Result(ApiCaseOutcome.Refused, problem);
        var spec = ApiCaseSpec.Parse(request.Operation, changes, expect);
        if (spec is null) return Result(ApiCaseOutcome.Refused, "The test case has no readable API call. Write it as «GraphQL reportMonth» or «GET /api/path/{id}».");
        if (!spec.ReadOnly) return store.Add(Result(ApiCaseOutcome.Refused, $"BirkNext sends read calls only (REST GET/HEAD or a GraphQL query). The {spec.Method} step is done in the application."));

        ApprovedHostSet scope;
        try { scope = ApprovedHostSet.Create(request.TargetUrl, request.ApprovedHosts); }
        catch (ArgumentException e) { return Result(ApiCaseOutcome.Refused, $"The Target Environment's address cannot be used: {e.Message}"); }

        string url, method = spec.Method ?? "GET";
        string? body = null;
        try
        {
            if (spec.Kind == ApiCallKind.GraphQl)
            {
                if (string.IsNullOrWhiteSpace(request.GraphQlQuery))
                    return Result(ApiCaseOutcome.Refused, "The test case has no GraphQL query. Fill in «GraphQL-spørring» in the case (Planlegg og klargjør), or use the application once through the proxy.");
                // M2LB has one GraphQL endpoint per service (/api/person/graphql/, /api/skole/graphql/), so a case names its path; the host is the
                // environment's (GraphQL endpoint, else REST base, else target). The application sends the path with a trailing slash.
                var endpoint = spec.Path is { Length: > 0 } path ? Resolve(request.GraphQlEndpoint ?? request.RestBaseUrl ?? request.TargetUrl, path.EndsWith('/') ? path : path + "/")
                    : request.GraphQlEndpoint is { Length: > 0 } configured ? Resolve(request.TargetUrl, configured)
                    : null;
                if (endpoint is null) return Result(ApiCaseOutcome.Refused, "No GraphQL address: write it in the case («POST /api/skole/graphql reportMonth») or set the GraphQL endpoint on the Target Environment.");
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
        catch (JsonException) { return Result(ApiCaseOutcome.Refused, "«GraphQL-variabler» in the case is not a JSON object."); }
        catch (UriFormatException) { return Result(ApiCaseOutcome.Refused, "The address could not be built from the Target Environment and the case."); }

        var (kind, label, notPossible) = SignInFor(request);
        if (notPossible is not null) return store.Add(Result(ApiCaseOutcome.Refused, $"Sign-in ({label}): {notPossible}", signIn: label));
        var run = new ExecutionRunRequest
        {
            EnvironmentId = request.ProfileId, Authentication = kind, ProfileId = request.ProfileId, ContextFingerprint = request.ContextFingerprint,
            EnvironmentType = request.EnvironmentType, TargetUrl = request.TargetUrl,
        };
        string? signInProblem = null, signedInAs = null;
        async Task<IReadOnlyCollection<string>> SignIn(HttpRequestMessage message, CancellationToken token)
        {
            if (kind == ExecutionAuthenticationKind.None || credentials is null) return [];
            var applied = await credentials.ApplyAsync(run, message, token);
            if (applied.Problem is { } problem) { signInProblem = problem; throw new InvalidOperationException(problem); }
            signedInAs = applied.Identity;
            return applied.Headers;
        }

        var areaNote = kind == ExecutionAuthenticationKind.AttendedSession ? await EnsureAttendedAreaTokenAsync(request, url, ct) : null;
        try
        {
            var sent = await execution.SendReadOnlyAsync(scope, method, url, body, SignIn, $"({label}, applied by BirkNext)", ct);
            // A refused unattended sign-in is not reused: the next run signs in again.
            if (sent.StatusCode == 401 && kind == ExecutionAuthenticationKind.UnattendedLogin) unattendedTokens?.Forget();
            var id = Guid.NewGuid().ToString("N");
            var call = ObservedCallBuilder.FromInspection(sent, showValues: true, bearerSent: kind != ExecutionAuthenticationKind.None, _clock.GetUtcNow(), id)
                with { Resent = true, SignedInAs = signedInAs ?? (kind == ExecutionAuthenticationKind.AttendedSession && request.ContextFingerprint is { } fp ? attended?.Describe(request.ProfileId, fp)?.Identity : null) };
            exchanges.Add(request.ProfileId, call);
            // Values are always shown for a run from the case; an answer without a body is an empty body, not hidden values.
            var checks = ApiCaseRunner.Evaluate(spec.Expectations, sent.StatusCode, call.ResponseBody?.Text ?? "", true,
                call.GraphQl?.ErrorMessages ?? [], sent.TotalMs, sent.ResponseHeaders);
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
            }) + signInHint + (sent.StatusCode is 401 or 403 ? areaNote ?? "" : "");
            return store.Add(Result(outcome, message, sent.StatusCode, checks, call, label, sent.TotalMs));
        }
        catch (InvalidOperationException) when (signInProblem is not null) { return store.Add(Result(ApiCaseOutcome.Refused, $"Sign-in ({label}): {signInProblem}", signIn: label)); }
        catch (ArgumentException e) { return store.Add(Result(ApiCaseOutcome.Refused, e.Message.StartsWith("Only", StringComparison.Ordinal) ? e.Message : "The address must be an HTTPS address on one of this environment's approved hosts.", signIn: label)); }
        catch (HttpRequestException) { return store.Add(Result(ApiCaseOutcome.Refused, "The server could not be reached.", signIn: label)); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return store.Add(Result(ApiCaseOutcome.Refused, "The server did not answer in time.", signIn: label)); }
    }

    /// <summary>The environment's unattended API credential when one is configured; else the tester's proxy session when it is signed in; else none.</summary>
    /// <summary>
    /// 2026-12-10 (user: «We should support both Attended and Unattended»): the run's sign-in, chosen before anything is sent and never switched
    /// after a failure. Auto: the environment's API credential, else the validated unattended login (for its own application), else the tester's
    /// proxy session, else none. «unattended» / «attended» use only that one, and say why when it is not available.
    /// </summary>
    private (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) SignInFor(ApiCaseDirectRunRequest request) =>
        ChooseSignIn(serviceCredentials?.Get(request.ProfileId)?.Kind, unattendedTokens?.For(request.TargetUrl),
            attended is not null && request.ContextFingerprint is { Length: > 0 } fp && attended.Describe(request.ProfileId, fp) is not null);

    /// <summary>
    /// 2026-12-10 (user: «We have unattended and attended switch in system settings. why we need this in AQR??»): System Settings decides, no
    /// choice per run. The environment's API credential first (set per environment); then, with the unattended login switched on, only the
    /// unattended login (a run stops with the reason while it is not ready, never falls back to the tester's session); with it off, the proxy
    /// session; otherwise no sign-in.
    /// </summary>
    internal static (ExecutionAuthenticationKind Kind, string Label, string? NotPossible) ChooseSignIn(ExecutionAuthenticationKind? credential,
        BirkNext.Api.Services.BrowserAuthentication.UnattendedApiTokenProvider.Applicability? unattended, bool attendedActive)
    {
        if (credential is { } configured && configured != ExecutionAuthenticationKind.None)
            return (configured, configured == ExecutionAuthenticationKind.ApiKey ? "API credential (API key)" : "API credential (client credentials)", null);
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
/// The request and response of API cases sent from the case itself, per environment, in memory only (the newest 200; gone when BirkNext restarts),
/// so «Request &amp; response» shows them like a captured call. Never written to disk: M2LB data is personal.
/// </summary>
public sealed class ApiCaseExchangeStore
{
    private const int Keep = 200;
    private readonly ConcurrentDictionary<string, (string Profile, ObservedCall Call)> _calls = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _order = new();

    public void Add(string profileId, ObservedCall call)
    {
        _calls[call.Id] = (profileId, call);
        _order.Enqueue(call.Id);
        while (_order.Count > Keep && _order.TryDequeue(out var old)) _calls.TryRemove(old, out _);
    }

    public ObservedCall? Find(string profileId, string callId) =>
        _calls.TryGetValue(callId, out var entry) && entry.Profile == profileId ? entry.Call : null;
}
