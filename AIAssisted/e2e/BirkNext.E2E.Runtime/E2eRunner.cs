using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BirkNext.E2E.Runtime;

/// <summary>A bearer token per API area («/api/person»), from the hidden sign-in. Never written or logged.</summary>
public interface IE2eTokenSource
{
    /// <summary>The token for <paramref name="apiArea"/>, or a block (cause + plain sentence) when there is none.</summary>
    Task<E2eToken> GetAsync(string apiArea, CancellationToken ct);
}

public sealed record E2eToken(string? Value, E2eBlockCause Cause = E2eBlockCause.None, string? Problem = null)
{
    public static E2eToken Blocked(E2eBlockCause cause, string problem) => new(null, cause, problem);
}

/// <summary>
/// Runs one flow (design sections 4 and 7): production block first, then the read-only rule, then each step in order with its token, a
/// timeout and a correlation header; captures variables; checks status, shape and key fields. The first blocked or failed step stops the flow
/// (later steps are «Ikke kjørt»). 401 → Blokkert (sign-in); 403 or «ikke tilgang» → Blokkert (role); no connection, a timeout or a gateway
/// error (502/503/504) → Blokkert (QA not reachable); a wrong answer → Feilet. Messages name the step and the check, never a payload, and are masked.
/// </summary>
/// <remarks>
/// A step with <see cref="E2eStep.Identity"/> signs in as that named identity (<paramref name="identityTokens"/>, from qa.json and its own
/// password variable); a step without one uses the primary test account. A step with <see cref="E2eStep.Expect"/> treats an expected refusal or
/// an expected empty answer as Bestått and anything else as Feilet with expected vs actual (see <see cref="E2eExpect"/>).
/// </remarks>
public sealed class E2eRunner(HttpClient http, IE2eTokenSource tokens, E2eTarget target, IReadOnlyDictionary<string, E2eInputValue> inputs, Action<string>? output = null,
    IReadOnlyDictionary<string, IE2eTokenSource>? identityTokens = null)
{
    public static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);
    public const string CorrelationHeader = "x-correlation-id";

    public async Task<E2eFlowResult> RunAsync(E2eFlow flow, CancellationToken ct = default)
    {
        var safety = E2eProductionGuard.Evaluate(target);
        if (!safety.Allowed) return Finish(flow, [], E2eOutcome.Blocked, E2eBlockCause.Environment, safety.Reason);
        if (flow.Integration is not null)
            return Finish(flow, [], E2eOutcome.Failed, E2eBlockCause.None, "Testflyten ble ikke sendt: en integrasjonsflyt kjøres av E2eIntegrationSession, ikke av E2eRunner.");
        if (E2eReadOnlyRule.Violations(flow) is { Count: > 0 } violations)
            return Finish(flow, [], E2eOutcome.Failed, E2eBlockCause.None, "Testflyten ble ikke sendt: " + string.Join(" ", violations));

        var values = new E2eValues(inputs);
        var results = new List<E2eStepResult>();
        foreach (var step in flow.Steps.OrderBy(s => s.Number))
        {
            var (result, cause) = await RunStepAsync(flow, step, values, ct);
            results.Add(result);
            output?.Invoke(E2eMarkers.StepLine(flow.FlowId, result));
            if (result.Outcome is E2eOutcome.Blocked or E2eOutcome.Failed)
            {
                foreach (var rest in flow.Steps.Where(s => s.Number > step.Number).OrderBy(s => s.Number))
                {
                    var skipped = new E2eStepResult(rest.Number, rest.Name, E2eOutcome.NotRun, $"Ikke kjørt: steg {step.Number} stoppet testflyten.");
                    results.Add(skipped);
                    output?.Invoke(E2eMarkers.StepLine(flow.FlowId, skipped));
                }
                var message = $"Steg {step.Number} «{step.Name}»: {result.Detail}";
                return Finish(flow, results, result.Outcome, cause, message);
            }
        }
        return Finish(flow, results, E2eOutcome.Passed, E2eBlockCause.None, $"Alle {results.Count} steg bestått.");
    }

    private E2eFlowResult Finish(E2eFlow flow, List<E2eStepResult> steps, E2eOutcome outcome, E2eBlockCause cause, string message)
    {
        var masked = E2eMasking.Mask(message, target.TestAccount);
        var result = new E2eFlowResult(flow.FlowId, outcome, cause, masked, steps);
        if (result.Blocked) output?.Invoke(result.SkipReason!);
        return result;
    }

    /// <summary>One read step with its token, timeout, correlation header and checks (also used by an integration flow's M2LB read stage).</summary>
    internal async Task<(E2eStepResult Result, E2eBlockCause Cause)> RunStepAsync(E2eFlow flow, E2eStep step, E2eValues values, CancellationToken ct)
    {
        E2eStepResult Result(E2eOutcome outcome, string detail) => new(step.Number, step.Name, outcome, E2eMasking.Mask(detail, target.TestAccount));

        HttpRequestMessage request;
        try { request = Build(step, values); }
        catch (E2eValueMissingException e) { return (Result(E2eOutcome.Failed, e.Message), E2eBlockCause.None); }

        var source = tokens;
        if (step.Identity is { Length: > 0 } identity && !E2eIdentities.IsPrimary(identity, target))
        {
            if (identityTokens is null || !identityTokens.TryGetValue(identity, out var named))
                return (Result(E2eOutcome.Blocked, $"Identiteten «{identity}» er ikke satt opp: qa.json har ingen konto for den, eller {E2eIdentities.PasswordVariable(identity)} mangler i variabelgruppen."), E2eBlockCause.SignIn);
            source = named;
        }
        var token = await source.GetAsync(step.ApiArea, ct);
        if (token.Value is null)
            return (Result(E2eOutcome.Blocked, token.Problem ?? $"Ingen innlogging for {step.ApiArea}."), token.Cause == E2eBlockCause.None ? E2eBlockCause.SignIn : token.Cause);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
        request.Headers.TryAddWithoutValidation(CorrelationHeader, $"birknext-e2e-{Guid.NewGuid():N}");

        var watch = Stopwatch.StartNew();
        HttpResponseMessage response;
        string body;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(StepTimeout);
        try
        {
            response = await http.SendAsync(request, timeout.Token);
            body = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (Result(E2eOutcome.Blocked, $"QA svarte ikke innen {StepTimeout.TotalSeconds:0} sekunder."), E2eBlockCause.QaUnreachable);
        }
        catch (HttpRequestException e)
        {
            return (Result(E2eOutcome.Blocked, $"QA kunne ikke nås ({e.HttpRequestError})."), E2eBlockCause.QaUnreachable);
        }
        var took = $"{(int)response.StatusCode} · {watch.ElapsedMilliseconds} ms";
        var code = (int)response.StatusCode;

        if (step.Expect is { } expect)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return (Result(E2eOutcome.Blocked, $"QA svarte 401: {Who(step)} er ikke logget inn for {step.ApiArea}."), E2eBlockCause.SignIn);
            if (response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
                return (Result(E2eOutcome.Blocked, $"QA svarte {code}: tjenesten er ikke tilgjengelig."), E2eBlockCause.QaUnreachable);
            JsonNode? body0 = null;
            if (body.Length > 0) { try { body0 = JsonNode.Parse(body); } catch (JsonException) { body0 = null; } }
            var deniedInGraphQl = step.Kind == E2eStepKind.GraphQl && GraphQlAccessProblem(body0) is { Cause: E2eBlockCause.Role };
            switch (expect.Kind)
            {
                case E2eExpectKind.Denied:
                    if (expect.Status is { } wanted ? code == wanted : code is 403 or 404 || deniedInGraphQl)
                        return (Result(E2eOutcome.Passed, $"Nektet som forventet ({(deniedInGraphQl ? "GraphQL «ikke tilgang»" : code.ToString(System.Globalization.CultureInfo.InvariantCulture))}) · {watch.ElapsedMilliseconds} ms"), E2eBlockCause.None);
                    return (Result(E2eOutcome.Failed, $"Forventet {(expect.Status is { } w ? w.ToString(System.Globalization.CultureInfo.InvariantCulture) : "403 eller 404")}, fikk {code} ({took})."), E2eBlockCause.None);
                case E2eExpectKind.NotServerError:
                    if (code >= 500) return (Result(E2eOutcome.Failed, $"Forventet ikke 5xx, fikk {code}: en serverfeil er aldri bestått ({took})."), E2eBlockCause.None);
                    if (code is >= 200 and < 300)
                        foreach (var check in step.Checks)
                            if (Check(check, response.StatusCode, body0, values) is { } notServerProblem)
                                return (Result(E2eOutcome.Failed, $"Sjekken «{check.Describe()}» feilet: {notServerProblem} ({took})."), E2eBlockCause.None);
                    return (Result(E2eOutcome.Passed, $"Ikke 5xx som forventet ({took})"), E2eBlockCause.None);
                case E2eExpectKind.NotFoundOrEmpty:
                    if (code == 404) return (Result(E2eOutcome.Passed, $"Ikke funnet som forventet (404) · {watch.ElapsedMilliseconds} ms"), E2eBlockCause.None);
                    if (code >= 500) return (Result(E2eOutcome.Failed, $"Forventet 404 eller tomt svar, fikk {code}: et ukjent oppslag skal aldri gi serverfeil ({took})."), E2eBlockCause.None);
                    if (code == 403) return (Result(E2eOutcome.Blocked, $"QA svarte 403: {Who(step)} mangler rollen {flow.RequiredRole} eller tilgang til dataene."), E2eBlockCause.Role);
                    if (code is < 200 or >= 300) return (Result(E2eOutcome.Failed, $"Forventet 404 eller tomt svar, fikk {code} ({took})."), E2eBlockCause.None);
                    if (deniedInGraphQl) return (Result(E2eOutcome.Blocked, "GraphQL svarte «ikke tilgang»: testkontoen mangler rollen eller tilgang til dataene."), E2eBlockCause.Role);
                    foreach (var check in step.Checks)
                        if (Check(check, response.StatusCode, body0, values) is { } emptyProblem)
                            return (Result(E2eOutcome.Failed, $"Forventet 404 eller tomt svar, men sjekken «{check.Describe()}» feilet: {emptyProblem} ({took})."), E2eBlockCause.None);
                    return (Result(E2eOutcome.Passed, $"Tomt svar som forventet ({took})"), E2eBlockCause.None);
                default:
                    if (code is 403 or 404 || deniedInGraphQl)
                        return (Result(E2eOutcome.Passed, $"Skjult som forventet: nektet ({(deniedInGraphQl ? "GraphQL «ikke tilgang»" : code.ToString(System.Globalization.CultureInfo.InvariantCulture))}) · {watch.ElapsedMilliseconds} ms"), E2eBlockCause.None);
                    if (code is < 200 or >= 300) return (Result(E2eOutcome.Failed, $"Forventet 403/404 eller skjulte felt, fikk {code} ({took})."), E2eBlockCause.None);
                    foreach (var check in step.Checks)
                        if (Check(check, response.StatusCode, body0, values) is { } hiddenProblem)
                            return (Result(E2eOutcome.Failed, $"Forventet skjult eller nektet: sjekken «{check.Describe()}» feilet: {hiddenProblem} ({took})."), E2eBlockCause.None);
                    return (Result(E2eOutcome.Passed, $"Skjult som forventet: feltene mangler eller er skjermet ({took})"), E2eBlockCause.None);
            }
        }

        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                return (Result(E2eOutcome.Blocked, $"QA svarte 401: testkontoen er ikke logget inn for {step.ApiArea}."), E2eBlockCause.SignIn);
            case HttpStatusCode.Forbidden:
                return (Result(E2eOutcome.Blocked, $"QA svarte 403: testkontoen mangler rollen {flow.RequiredRole} eller tilgang til dataene."), E2eBlockCause.Role);
            case HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout:
                return (Result(E2eOutcome.Blocked, $"QA svarte {(int)response.StatusCode}: tjenesten er ikke tilgjengelig."), E2eBlockCause.QaUnreachable);
        }

        JsonNode? json = null;
        if (body.Length > 0)
        {
            try { json = JsonNode.Parse(body); }
            catch (JsonException) { json = null; }
        }
        if (step.Kind == E2eStepKind.GraphQl && GraphQlAccessProblem(json) is { } access)
            return (Result(E2eOutcome.Blocked, access.Text), access.Cause);

        foreach (var check in step.Checks)
        {
            if (check.Kind == E2eCheckKind.Readable && E2eJsonPath.Scalar(E2eJsonPath.Select(json, check.Path ?? "")) is "false" or "False")
                return (Result(E2eOutcome.Blocked, $"Tjenesten svarte at {Who(step)} ikke har tilgang til posten ({check.Path} = false): {check.Label ?? "tilgangen mangler"}. Ikke en feil i testflyten ({took})."), E2eBlockCause.Role);
            if (Check(check, response.StatusCode, json, values) is { } problem)
                return (Result(E2eOutcome.Failed, $"Sjekken «{check.Describe()}» feilet: {problem} ({took})."), E2eBlockCause.None);
        }
        foreach (var capture in step.Captures)
        {
            if (E2eJsonPath.Scalar(E2eJsonPath.Select(json, capture.Path)) is not { Length: > 0 } value)
                return (Result(E2eOutcome.Failed, $"Fant ikke {capture.Path} for variabelen «{capture.Name}» ({took})."), E2eBlockCause.None);
            values.Set(capture.Name, value);
        }
        return (Result(E2eOutcome.Passed, took), E2eBlockCause.None);
    }

    private string Who(E2eStep step) => step.Identity is { Length: > 0 } identity && !E2eIdentities.IsPrimary(identity, target) ? $"identiteten «{identity}»" : "testkontoen";

    private HttpRequestMessage Build(E2eStep step, E2eValues values)
    {
        var url = new Uri(new Uri(target.ApiBaseUrl.TrimEnd('/') + "/"), values.Text(step.Path).TrimStart('/'));
        if (step.Kind == E2eStepKind.Rest) return new HttpRequestMessage(new HttpMethod(step.Method.Trim().ToUpperInvariant()), url);
        var payload = new JsonObject { ["query"] = step.Document ?? "" };
        if (step.OperationName is { Length: > 0 } operation) payload["operationName"] = operation;
        if (values.Json(step.VariablesJson) is { } variables) payload["variables"] = variables;
        return new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json") };
    }

    /// <summary>A GraphQL «errors» entry that means the account may not read the data (role) or is not signed in.</summary>
    internal static (E2eBlockCause Cause, string Text)? GraphQlAccessProblem(JsonNode? json)
    {
        if (json?["errors"] is not JsonArray errors) return null;
        foreach (var error in errors.OfType<JsonObject>())
        {
            var code = E2eJsonPath.Scalar(error["extensions"]?["code"])?.ToUpperInvariant() ?? "";
            var message = (E2eJsonPath.Scalar(error["message"]) ?? "").ToLowerInvariant();
            if (code is "AUTH_NOT_AUTHENTICATED" or "UNAUTHENTICATED")
                return (E2eBlockCause.SignIn, "GraphQL svarte at testkontoen ikke er logget inn.");
            if (code is "AUTH_NOT_AUTHORIZED" or "FORBIDDEN" or "ACCESS_DENIED" || message.Contains("ikke tilgang") || message.Contains("not authorized")
                || message.Contains("access denied") || message.Contains("forbidden"))
                return (E2eBlockCause.Role, "GraphQL svarte «ikke tilgang»: testkontoen mangler rollen eller tilgang til dataene.");
        }
        return null;
    }

    /// <summary>Why the check fails, or null when it passes. Never the value itself: only what was expected and what kind of thing was found.</summary>
    internal static string? Check(E2eCheck check, HttpStatusCode status, JsonNode? json, E2eValues values)
    {
        JsonNode? At() => check.Path is { Length: > 0 } p ? E2eJsonPath.Select(json, p) : json;
        switch (check.Kind)
        {
            case E2eCheckKind.Status:
                return (int)status is >= 200 and < 300 ? null : $"status {(int)status}";
            case E2eCheckKind.NoGraphQlErrors:
                return json?["errors"] is JsonArray { Count: > 0 } e ? $"{e.Count} feil i svaret" : json is null ? "svaret er ikke JSON" : null;
            case E2eCheckKind.Present:
                return At() is null ? "verdien mangler" : null;
            case E2eCheckKind.NotEmpty:
                return At() switch
                {
                    null => "verdien mangler",
                    JsonArray { Count: 0 } => "listen er tom",
                    JsonObject { Count: 0 } => "objektet er tomt",
                    JsonValue v when E2eJsonPath.Scalar(v) is not { Length: > 0 } => "verdien er tom",
                    _ => null,
                };
            case E2eCheckKind.IsArray:
                return At() is JsonArray ? null : "ikke en liste";
            case E2eCheckKind.CountEquals:
                return At() is JsonArray a
                    ? a.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) == values.Expected(check.Expected ?? "") ? null : $"{a.Count} treff"
                    : "ikke en liste";
            case E2eCheckKind.EqualsValue:
                string expected;
                try { expected = values.Expected(check.Expected ?? ""); }
                catch (E2eValueMissingException missing) { return missing.Message; }
                return E2eJsonPath.Scalar(At()) is { } actual
                    ? string.Equals(actual, expected, StringComparison.Ordinal) ? null : "verdien er en annen enn forventet"
                    : "verdien mangler";
            case E2eCheckKind.AbsentOrMasked:
                return At() switch
                {
                    null => null,
                    JsonArray { Count: 0 } or JsonObject { Count: 0 } => null,
                    JsonValue v when E2eJsonPath.Scalar(v) is not { Length: > 0 } text || E2eMasking.LooksMasked(text) => null,
                    _ => "feltet er synlig",
                };
            case E2eCheckKind.Readable:
                return E2eJsonPath.Scalar(At()) is "true" or "True" ? null : "tilgangsflagget mangler";
            case E2eCheckKind.Absent:
                return At() is null ? null : "feltet finnes";
            default:
                return $"ukjent sjekk {check.Kind}";
        }
    }
}
