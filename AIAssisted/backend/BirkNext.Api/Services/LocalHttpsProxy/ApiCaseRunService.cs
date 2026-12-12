using System.Text.Json;
using System.Text.Json.Nodes;
using BirkNext.LocalHttpsProxy;
using BirkNext.TestPlanning;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// 2026-12-06 (user: «in AQR we can select different testplans with real calls and run tests for each restapi / graphql … manipulate»; «Make sure API
/// calls work through APIs»; «both RestAPI and graphql»): «Kjør» on one API case in API Quality Review. Starts from a call the tester's own application
/// made through the proxy (a REST GET/HEAD or a GraphQL query), applies the case's changes, sends it through the backend with the tester's signed-in
/// session (the same read-only path as «Resend with changes»), records it in the inspector as a resent call, judges the answer against the case's
/// expectations and stores the outcome. Never a write: a REST call other than GET/HEAD and any GraphQL mutation are refused. Never a body in storage.
/// </summary>
public sealed class ApiCaseRunService(ILocalHttpsProxyService proxy, IAuthenticatedApiExecutionService execution, ApiCaseRunStore store,
    BirkNext.Api.Services.TestData.AuthoredTestDataStore? testData = null, BirkNext.Api.Services.ApiQuality.ApiCaseExchangeStore? exchanges = null)
{
    public async Task<ApiCaseRunResult> RunAsync(ApiCaseRunRequest request, CancellationToken ct)
    {
        var session = new LocalHttpsProxySessionRequest(request.SessionId, request.ProfileId, request.ContextFingerprint);
        ApiCaseRunResult Result(ApiCaseOutcome outcome, string message, int? status = null, IReadOnlyList<ApiCaseCheck>? checks = null, ObservedCall? resent = null) =>
            new(Guid.NewGuid(), request.PlanId, request.PlanName, request.CaseId, request.CaseTitle, request.ProfileId, outcome, message, status, checks ?? [],
                resent?.Id, resent?.SignedInAs, DateTimeOffset.UtcNow);

        // 2026-12-09 (US 52881): «{testdata:alias/row/field}» in the changes is the Test Data value of this workstation; nothing is sent without it.
        // 2026-12-10: and in the expected answer («inneholder ikke: {testdata:kode67-barn/kode6/birkId}»).
        global::BirkNext.TestData.TestDataResourceContent? Find(string alias) => testData?.Find(alias)?.Current.Content;
        var (changes, testDataProblem) = ApiCaseRunner.ResolveTestData(request.Changes, Find);
        var (expect, expectProblem) = ApiCaseRunner.ResolveTestData(request.Expect, Find);
        if ((testDataProblem ?? expectProblem) is { } problem) return Result(ApiCaseOutcome.Refused, problem);
        var spec = ApiCaseSpec.Parse(request.Operation, changes, expect);
        if (spec is null) return Result(ApiCaseOutcome.Refused, "The test case has no readable API call. Write it as «GraphQL getBarn» or «GET /api/path/{id}».");
        if (!spec.ReadOnly) return store.Add(Result(ApiCaseOutcome.Refused, $"BirkNext resends read calls only (REST GET/HEAD or a GraphQL query). Do the {spec.Method} step in the application; its call is still judged in Seen in real use."));
        ObservedCall? call;
        try { call = await proxy.ObservedCallAsync(session, request.CallId); }
        catch (System.Collections.Generic.KeyNotFoundException) { return Result(ApiCaseOutcome.Refused, "The proxy session has ended. Start the proxy again and repeat the step in the application."); }
        if (call is null) return Result(ApiCaseOutcome.Refused, "The captured call is gone (the proxy was restarted or the call was pushed out). Repeat the step in the application.");
        if (!spec.Matches(call.Method, call.Path, call.GraphQlOperationName, call.GraphQlQuery))
            return Result(ApiCaseOutcome.Refused, $"The chosen call is not the case's call ({spec.Display}).");
        // Hidden values are placeholders («string», masked query values): resending them would test something the tester never sent.
        if (!call.ValuesShown || call.GraphQlVariables is { ValuesShown: false })
            return Result(ApiCaseOutcome.Refused, "The call's values are hidden. Turn on «Show real values» in Endpoint Discovery, repeat the step in the application and run again.");

        string method = call.Method, url = call.Url;
        string? body = null;
        if (spec.Kind == ApiCallKind.GraphQl)
        {
            if (string.IsNullOrWhiteSpace(call.GraphQlQuery)) return Result(ApiCaseOutcome.Refused, "The captured call has no GraphQL query text to resend.");
            if (call.GraphQlOperationType is not (GraphQlOperationType.Query or GraphQlOperationType.None))
                return store.Add(Result(ApiCaseOutcome.Refused, "Only a GraphQL query is resent; this call is a mutation or subscription. Do the step in the application."));
            string variables;
            try { variables = ApiCaseRunner.ApplyVariables(call.GraphQlVariables?.Text, spec.Changes); }
            catch (JsonException) { return Result(ApiCaseOutcome.Refused, "The captured variables are not a JSON object."); }
            body = JsonSerializer.Serialize(new { query = call.GraphQlQuery, variables = JsonNode.Parse(variables), operationName = call.GraphQlOperationName });
            method = "POST";
        }
        else
        {
            try { url = ApiCaseRunner.ApplyRest(call.Url, spec.Path ?? call.Path, spec.Changes); }
            catch (UriFormatException) { return Result(ApiCaseOutcome.Refused, "The captured call's address could not be read."); }
        }

        try
        {
            var sent = await execution.SendForInspectionAsync(session, method, url, body, ct);
            var resent = await proxy.RecordResentCallAsync(session, sent);
            exchanges?.Add(request.ProfileId, resent);
            var checks = ApiCaseRunner.Evaluate(spec.Expectations, resent.StatusCode, resent.ResponseBody?.Text, resent.ResponseBody?.ValuesShown == true,
                resent.GraphQl?.ErrorMessages ?? []);
            var outcome = ApiCaseRunner.Outcome(checks, resent.StatusCode, spec.Expectations);
            var message = outcome switch
            {
                ApiCaseOutcome.Passed => $"Passed: HTTP {resent.StatusCode}, every check held.",
                ApiCaseOutcome.Failed => $"Failed: HTTP {resent.StatusCode}, {checks.Count(c => c.Passed == false)} of {checks.Count} checks did not hold.",
                _ when ApiCaseRunner.SignInRefused(resent.StatusCode, spec.Expectations) => $"Not judged: HTTP 401, the API refused the sign-in, so the answer says nothing about the case.",
                _ => checks.Count == 0 ? $"Sent: HTTP {resent.StatusCode}. The case states no expected answer, so nothing was judged."
                    : $"Sent: HTTP {resent.StatusCode}. Some checks could not be assessed.",
            };
            return store.Add(Result(outcome, message, resent.StatusCode, checks, resent));
        }
        catch (ArgumentException ex) { return store.Add(Result(ApiCaseOutcome.Refused, ex.Message.StartsWith("Only", StringComparison.Ordinal) || ex.Message.StartsWith("The", StringComparison.Ordinal) ? ex.Message : "The address must be an HTTPS address on one of this environment's approved hosts.")); }
        catch (System.Collections.Generic.KeyNotFoundException) { return Result(ApiCaseOutcome.Refused, "The proxy session has ended. Start the proxy again and repeat the step in the application."); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("context", StringComparison.OrdinalIgnoreCase))
        { return Result(ApiCaseOutcome.Refused, "Your signed-in session is not available yet (or expired). Use the application in the proxy browser once, then run again."); }
        catch (HttpRequestException) { return store.Add(Result(ApiCaseOutcome.Refused, "The server could not be reached.")); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return store.Add(Result(ApiCaseOutcome.Refused, "The server did not answer in time.")); }
    }
}

/// <summary>Which stored API case runs to list: the environment, and optionally only these testplans.</summary>
public sealed record ApiCaseRunsQuery(string ProfileId, List<string>? PlanIds = null);

/// <summary>The stored API case runs (newest 500): outcome, checks and the resent call's id — never a request or response body.</summary>
public sealed class ApiCaseRunStore(string directory)
{
    private const int Keep = 500;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object _gate = new();
    private string FilePath => Path.Combine(directory, "testplan-api-case-runs.json");

    public ApiCaseRunStore(IHostEnvironment environment) : this(Path.Combine(AppDataLocation.Root(environment), "api-quality")) { }

    public ApiCaseRunResult Add(ApiCaseRunResult run)
    {
        lock (_gate)
        {
            var all = Read();
            all.Insert(0, run);
            try { Directory.CreateDirectory(directory); File.WriteAllText(FilePath, JsonSerializer.Serialize(all.Take(Keep).ToList(), Json)); }
            catch (IOException) { }
        }
        return run;
    }

    /// <summary>
    /// 2026-12-12 (Kode67StandInTests): marks a stored run as written to its testplan. Before, only the answer to «Kjør» said «recorded in the
    /// testplan»; the stored copy did not, so after Refresh or a reload the panel no longer said so for runs that were recorded.
    /// </summary>
    public ApiCaseRunResult MarkRecorded(ApiCaseRunResult run)
    {
        var recorded = run with { RecordedInPlan = true };
        lock (_gate)
        {
            var all = Read();
            var at = all.FindIndex(r => r.Id == run.Id);
            if (at < 0) return recorded;
            all[at] = recorded;
            try { File.WriteAllText(FilePath, JsonSerializer.Serialize(all, Json)); }
            catch (IOException) { }
        }
        return recorded;
    }

    public IReadOnlyList<ApiCaseRunResult> For(string profileId, IReadOnlyCollection<string>? planIds = null)
    {
        lock (_gate)
            return [.. Read().Where(r => r.ProfileId == profileId && (planIds is null || planIds.Count == 0 || planIds.Contains(r.PlanId))).OrderByDescending(r => r.At)];
    }

    public int Forget(string profileId, string planId)
    {
        lock (_gate)
        {
            var all = Read();
            var removed = all.RemoveAll(r => r.ProfileId == profileId && r.PlanId == planId);
            if (removed > 0) try { File.WriteAllText(FilePath, JsonSerializer.Serialize(all, Json)); } catch (IOException) { }
            return removed;
        }
    }

    private List<ApiCaseRunResult> Read()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<ApiCaseRunResult>>(File.ReadAllText(FilePath), Json) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }
}
