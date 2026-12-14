using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.ManagedEdge;
using BirkNext.LocalHttpsProxy;
using Microsoft.Extensions.Options;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// Executes approved authenticated API checks with the memory-only credential: REST GET/HEAD/OPTIONS and GraphQL QUERY only, HTTPS
/// only, approved hosts of the same environment only, bounded timeout, sanitized result (status, media type, length, elapsed,
/// GraphQL error/data presence). The credential never leaves this service.
/// </summary>
public interface IAuthenticatedApiExecutionService
{
    Task<AuthenticatedApiExecutionResult> ExecuteRestAsync(AuthenticatedRestRequest request, CancellationToken cancellationToken = default);
    Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryAsync(AuthenticatedGraphQlRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Profile-keyed authenticated REST execution for reviews: resolves the approved host scope from the memory-only context store
    /// (no runtime session id needed), re-validates the context at execution time, applies the credential internally and returns a
    /// sanitized result. Throws <see cref="AuthenticatedContextUnavailableException"/> when there is no usable context or the host is out of scope.
    /// </summary>
    Task<AuthenticatedApiExecutionResult> ExecuteRestForProfileAsync(string profileId, string contextFingerprint, string method, string url, CancellationToken cancellationToken = default);

    /// <summary>Profile-keyed authenticated GraphQL QUERY execution for reviews. Same contract as <see cref="ExecuteRestForProfileAsync"/>; mutations/subscriptions/variables rejected.</summary>
    Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryForProfileAsync(string profileId, string contextFingerprint, string endpointUrl, string query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Profile-keyed authenticated GraphQL introspection (the standard IntrospectionQuery, a QUERY). Returns the introspection document
    /// (schema metadata only — type and field names, never user data) or a typed "introspection disabled" outcome. Bounded size.
    /// </summary>
    Task<AuthenticatedGraphQlSchemaOutcome> ExecuteGraphQlIntrospectionForProfileAsync(string profileId, string contextFingerprint, string endpointUrl, CancellationToken cancellationToken = default);

    /// <summary>
    /// Profile-keyed parameter-capable read-only request (safe fuzzing). Re-validates: REST GET/HEAD/OPTIONS only, GraphQL one query without
    /// variables (or the bounded malformed-syntax case), approved host scope, non-sensitive declared headers, bounded sizes. Throws
    /// <see cref="ArgumentException"/> for anything else; the credential is applied only after every check passed.
    /// </summary>
    Task<AuthenticatedApiExecutionResult> ExecuteSafeRequestForProfileAsync(string profileId, string contextFingerprint, ApiQuality.Fuzzing.ApiSafeRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Parameter-capable authenticated requests are not supported.");

    /// <summary>
    /// "Resend with changes" for the call inspector: one read-only request with the session's memory-only credential — REST GET/HEAD, or a
    /// single GraphQL query (variables allowed; any mutation or subscription is refused). Approved hosts only. Returns the exchange for
    /// inspection; the credential is applied here and replaced by a placeholder in what is returned.
    /// </summary>
    Task<InspectionExchange> SendForInspectionAsync(LocalHttpsProxySessionRequest session, string method, string url, string? graphQlBody, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Resending calls is not supported in this host.");

    /// <summary>2026-12-14 (common sign-in engine): the review requests above with a sign-in the engine gives (Unattended / Service credential), no proxy.</summary>
    Task<AuthenticatedApiExecutionResult> ExecuteRestWithSignInAsync(ReviewSignIn signIn, string method, string url, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Engine sign-in is not supported in this host.");
    Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryWithSignInAsync(ReviewSignIn signIn, string endpointUrl, string query, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Engine sign-in is not supported in this host.");
    Task<AuthenticatedGraphQlSchemaOutcome> ExecuteGraphQlIntrospectionWithSignInAsync(ReviewSignIn signIn, string endpointUrl, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Engine sign-in is not supported in this host.");
    Task<AuthenticatedApiExecutionResult> ExecuteSafeRequestWithSignInAsync(ReviewSignIn signIn, ApiQuality.Fuzzing.ApiSafeRequest request, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Engine sign-in is not supported in this host.");

    /// <summary>2026-12-10: the same read-only request with a caller-given host scope and sign-in (API cases sent from the case itself).</summary>
    Task<InspectionExchange> SendReadOnlyAsync(ApprovedHostSet scope, string method, string url, string? graphQlBody,
        Func<HttpRequestMessage, CancellationToken, Task<IReadOnlyCollection<string>>> signIn, string credentialLabel, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Sending calls is not supported in this host.");
}

/// <summary>
/// 2026-12-14 (common sign-in engine): where a review request may go and how it is signed in — the proxy session (attended) or the engine's
/// headless sign-in. <paramref name="Apply"/> puts the credential on the request or throws <see cref="AuthenticatedContextUnavailableException"/>.
/// </summary>
public sealed record ReviewSignIn(ApprovedHostSet Scope, Func<HttpRequestMessage, CancellationToken, Task> Apply, ReviewExecutionMode Mode);

/// <summary>One request/response exchange made for the call inspector, as raw parts (credential already replaced). Memory only.</summary>
public sealed class InspectionExchange
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 443;
    public string RequestLine { get; init; } = "";
    public List<KeyValuePair<string, string>> RequestHeaders { get; init; } = [];
    public byte[] RequestBody { get; init; } = [];
    public int StatusCode { get; init; }
    public string? ReasonPhrase { get; init; }
    public List<KeyValuePair<string, string>> ResponseHeaders { get; init; } = [];
    /// <summary>At most the inspector's capture limit; <see cref="ResponseBytes"/> counts the whole body.</summary>
    public byte[] ResponseBody { get; set; } = [];
    public long ResponseBytes { get; init; }
    public bool ResponseComplete { get; init; }
    public double WaitMs { get; init; }
    public double DownloadMs { get; init; }
    public double TotalMs { get; init; }
}

/// <summary>Thrown when a profile-keyed authenticated execution cannot run because the memory-only context is missing/expired or the target host is out of scope. Carries no credential.</summary>
public sealed class AuthenticatedContextUnavailableException(AuthenticatedExecutionStatus status, string message) : Exception(message)
{
    public AuthenticatedExecutionStatus Status { get; } = status;
}

public sealed class AuthenticatedApiExecutionService : IAuthenticatedApiExecutionService, IDisposable
{
    private static readonly HashSet<string> SafeMethods = new(StringComparer.OrdinalIgnoreCase) { "GET", "HEAD", "OPTIONS" };
    private const long MaxObservedBytes = 1024 * 1024;

    private readonly ILocalHttpsProxySessionAccess _sessions;
    private readonly TransientAuthenticatedApiContextStore _store;
    private readonly HttpClient _http;

    public AuthenticatedApiExecutionService(ILocalHttpsProxySessionAccess sessions, TransientAuthenticatedApiContextStore store, IOptions<LocalHttpsProxyOptions> options, HttpMessageHandler? handler = null)
    {
        _sessions = sessions;
        _store = store;
        _http = new HttpClient(handler ?? CreateHandler(options.Value.UpstreamProxy), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("BirkNext-AuthenticatedApiCheck/1.0");
        _http.DefaultRequestHeaders.TryAddWithoutValidation(BirkNext.LocalHttpsProxy.NetworkEvidencePolicy.ProvenanceHeader, "BirkNextDiagnostic");
    }

    private static HttpMessageHandler CreateHandler(string? upstreamProxy)
    {
        // Never route through the loopback inspection proxy itself (the user may have set it as the system proxy).
        var handler = new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
        if (!string.IsNullOrWhiteSpace(upstreamProxy))
        {
            handler.UseProxy = true;
            handler.Proxy = new WebProxy($"http://{upstreamProxy}") { BypassProxyOnLocal = true };
        }
        return handler;
    }

    public async Task<AuthenticatedApiExecutionResult> ExecuteRestAsync(AuthenticatedRestRequest request, CancellationToken cancellationToken = default)
    {
        var session = new LocalHttpsProxySessionRequest(request.SessionId, request.ProfileId, request.ContextFingerprint);
        var scope = _sessions.GetScope(session);
        if (string.IsNullOrWhiteSpace(request.Method) || !SafeMethods.Contains(request.Method.Trim()))
            throw new ArgumentException("Only GET, HEAD and OPTIONS are allowed for authenticated REST checks in this phase; no request may mutate DEV data.");
        var uri = ApprovedUri(scope, request.Url);
        using var message = new HttpRequestMessage(new HttpMethod(request.Method.Trim().ToUpperInvariant()), uri);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        Apply(session, message);
        return await SendAsync(message, graphQl: false, cancellationToken);
    }

    public async Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryAsync(AuthenticatedGraphQlRequest request, CancellationToken cancellationToken = default)
    {
        var session = new LocalHttpsProxySessionRequest(request.SessionId, request.ProfileId, request.ContextFingerprint);
        var scope = _sessions.GetScope(session);
        ManagedEdgePolicy.QueryOnly(request.Query); // exactly one QUERY operation, no variables; mutations and subscriptions are rejected
        var uri = ApprovedUri(scope, request.EndpointUrl);
        using var message = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query = request.Query }), Encoding.UTF8, "application/json")
        };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/graphql-response+json"));
        Apply(session, message);
        return await SendAsync(message, graphQl: true, cancellationToken);
    }

    /// <summary>The proxy session of one environment as a review sign-in (throws when it has no current context).</summary>
    private ReviewSignIn ProxySignIn(string profileId, string contextFingerprint) => BirkNext.Api.Services.SignIn.AttendedProxyCredential.ReviewSignIn(_store, profileId, contextFingerprint);

    public Task<AuthenticatedApiExecutionResult> ExecuteRestForProfileAsync(string profileId, string contextFingerprint, string method, string url, CancellationToken cancellationToken = default) =>
        ExecuteRestWithSignInAsync(ProxySignIn(profileId, contextFingerprint), method, url, cancellationToken);

    public async Task<AuthenticatedApiExecutionResult> ExecuteRestWithSignInAsync(ReviewSignIn signIn, string method, string url, CancellationToken cancellationToken = default)
    {
        var scope = signIn.Scope;
        if (string.IsNullOrWhiteSpace(method) || !SafeMethods.Contains(method.Trim()))
            throw new ArgumentException("Only GET, HEAD and OPTIONS are allowed for authenticated REST checks in this phase; no request may mutate DEV data.");
        var uri = ApprovedUriForProfile(scope, url);
        using var message = new HttpRequestMessage(new HttpMethod(method.Trim().ToUpperInvariant()), uri);
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        await signIn.Apply(message, cancellationToken);
        return await SendAsync(message, graphQl: false, cancellationToken);
    }

    public Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryForProfileAsync(string profileId, string contextFingerprint, string endpointUrl, string query, CancellationToken cancellationToken = default) =>
        ExecuteGraphQlQueryWithSignInAsync(ProxySignIn(profileId, contextFingerprint), endpointUrl, query, cancellationToken);

    public async Task<AuthenticatedApiExecutionResult> ExecuteGraphQlQueryWithSignInAsync(ReviewSignIn signIn, string endpointUrl, string query, CancellationToken cancellationToken = default)
    {
        var scope = signIn.Scope;
        ManagedEdgePolicy.QueryOnly(query);
        var uri = ApprovedUriForProfile(scope, endpointUrl);
        using var message = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query }), Encoding.UTF8, "application/json")
        };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/graphql-response+json"));
        await signIn.Apply(message, cancellationToken);
        return await SendAsync(message, graphQl: true, cancellationToken);
    }

    public Task<AuthenticatedApiExecutionResult> ExecuteSafeRequestForProfileAsync(string profileId, string contextFingerprint, ApiQuality.Fuzzing.ApiSafeRequest request, CancellationToken cancellationToken = default) =>
        ExecuteSafeRequestWithSignInAsync(ProxySignIn(profileId, contextFingerprint), request, cancellationToken);

    public async Task<AuthenticatedApiExecutionResult> ExecuteSafeRequestWithSignInAsync(ReviewSignIn signIn, ApiQuality.Fuzzing.ApiSafeRequest request, CancellationToken cancellationToken = default)
    {
        var scope = signIn.Scope;
        var graphQl = request.GraphQlQuery is not null;
        var hasBody = request.Body is not null || request.BodyApproval is not null;
        if (hasBody)
        {
            // Re-validated here, before the credential is applied: an opted-in read-only body case of a trusted target only.
            if (ApiQuality.Fuzzing.ApiSafeRequestGuard.BodyRejection(request, BirkNext.ApiReview.ApiFuzzingLimits.MaxBodyBytes) is { } bodyRejection)
                throw new ArgumentException(bodyRejection);
        }
        else if (graphQl)
        {
            if (!string.Equals(request.Method, "POST", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("GraphQL queries are sent as POST only.");
            if (ApiQuality.Fuzzing.ApiSafeRequestGuard.GraphQlQueryRejection(request.GraphQlQuery!, request.AllowGraphQlSyntaxError, BirkNext.ApiReview.ApiFuzzingLimits.MaxPayloadBytes) is { } rejection)
                throw new ArgumentException(rejection);
        }
        else if (string.IsNullOrWhiteSpace(request.Method) || !SafeMethods.Contains(request.Method.Trim()))
            throw new ArgumentException("Only GET, HEAD and OPTIONS are allowed for authenticated REST checks in this phase; no request may mutate DEV data.");
        if (request.Url.Length > BirkNext.ApiReview.ApiFuzzingLimits.MaxUrlLength) throw new ArgumentException("The request URL exceeds the safe-fuzzing limit.");
        var uri = ApprovedUriForProfile(scope, request.Url);
        using var message = new HttpRequestMessage(graphQl ? HttpMethod.Post : new HttpMethod(request.Method.Trim().ToUpperInvariant()), uri);
        if (graphQl) message.Content = new StringContent(JsonSerializer.Serialize(new { query = request.GraphQlQuery }), Encoding.UTF8, "application/json");
        else if (hasBody)
        {
            message.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(request.Body!));
            if (request.ContentType is { } bodyType) message.Content.Headers.ContentType = new MediaTypeHeaderValue(bodyType) { CharSet = "utf-8" };
        }
        // 2026-12-09: the GraphQL exposure checks ask as a browser would (text/html for Nitro, text/plain for the schema); only a plain media list.
        if (request.Accept is { Length: > 0 } accept)
        {
            if (accept.Length > 200 || accept.Contains('\r') || accept.Contains('\n')) throw new ArgumentException("The Accept value is not allowed.");
            message.Headers.TryAddWithoutValidation("Accept", accept);
        }
        else
        {
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (graphQl) message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/graphql-response+json"));
        }
        foreach (var (name, value) in request.Headers)
        {
            if (ApiQuality.Fuzzing.ApiSafeRequestGuard.IsForbiddenHeader(name) || value.Length > BirkNext.ApiReview.ApiFuzzingLimits.MaxParameterLength || value.Contains('\r') || value.Contains('\n'))
                throw new ArgumentException($"The header {name} is not allowed for safe fuzzing.");
            if (!message.Headers.TryAddWithoutValidation(name, value)) throw new ArgumentException($"The header {name} could not be set.");
        }
        await signIn.Apply(message, cancellationToken);
        return await SendAsync(message, graphQl, cancellationToken, request.ReadMarkers);
    }

    /// <summary>Standard introspection query (schema metadata only). Kept in sync with the contract-analysis fetcher.</summary>
    internal const string IntrospectionQuery = """
        query IntrospectionQuery {
          __schema {
            types { ...FullType }
            queryType { name }
            mutationType { name }
            subscriptionType { name }
            directives { name }
          }
        }
        fragment FullType on __Type {
          kind name description
          fields(includeDeprecated: true) { name description args { ...InputValue } type { ...TypeRef } isDeprecated deprecationReason }
          inputFields { ...InputValue }
          interfaces { ...TypeRef }
          enumValues(includeDeprecated: true) { name description isDeprecated deprecationReason }
          possibleTypes { ...TypeRef }
        }
        fragment InputValue on __InputValue { name description type { ...TypeRef } defaultValue }
        fragment TypeRef on __Type { kind name ofType { ...TypeRef } }
        """;
    private const long MaxSchemaBytes = 4 * 1024 * 1024;

    public Task<AuthenticatedGraphQlSchemaOutcome> ExecuteGraphQlIntrospectionForProfileAsync(string profileId, string contextFingerprint, string endpointUrl, CancellationToken cancellationToken = default) =>
        ExecuteGraphQlIntrospectionWithSignInAsync(ProxySignIn(profileId, contextFingerprint), endpointUrl, cancellationToken);

    public async Task<AuthenticatedGraphQlSchemaOutcome> ExecuteGraphQlIntrospectionWithSignInAsync(ReviewSignIn signIn, string endpointUrl, CancellationToken cancellationToken = default)
    {
        var scope = signIn.Scope;
        ManagedEdgePolicy.QueryOnly(IntrospectionQuery);
        var uri = ApprovedUriForProfile(scope, endpointUrl);
        using var message = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query = IntrospectionQuery }), Encoding.UTF8, "application/json")
        };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/graphql-response+json"));
        await signIn.Apply(message, cancellationToken);
        var stopwatch = Stopwatch.StartNew();
        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        while (buffer.Length < MaxSchemaBytes)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read <= 0) break;
            buffer.Write(chunk, 0, read);
        }
        stopwatch.Stop();
        var status = (int)response.StatusCode;
        var text = Encoding.UTF8.GetString(buffer.ToArray());
        var disabled = false;
        string? schemaJson = null;
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("__schema", out var schema) && schema.ValueKind == JsonValueKind.Object)
                schemaJson = text;
            else disabled = document.RootElement.TryGetProperty("errors", out _) || status is >= 200 and < 300;
        }
        catch (JsonException) { }
        return new AuthenticatedGraphQlSchemaOutcome
        {
            Status = AuthenticatedExecutionStatus.Executed, Mode = signIn.Mode, StatusCode = status,
            IntrospectionDisabled = schemaJson is null && disabled, SchemaJson = schemaJson, ElapsedMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
            GraphQlServerFingerprints = schemaJson is null ? ApiQuality.GraphQlServerFingerprints.From(text) : [],
            Message = schemaJson is not null ? $"HTTP {status}; introspection schema returned." : disabled ? $"HTTP {status}; introspection is disabled or rejected." : $"HTTP {status}; response was not a GraphQL result document.",
        };
    }

    private static Uri ApprovedUriForProfile(ApprovedHostSet scope, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
            throw new ArgumentException("Only HTTPS URLs are allowed for authenticated checks.");
        if (!scope.ContainsUri(uri))
            throw new AuthenticatedContextUnavailableException(AuthenticatedExecutionStatus.OutOfScope, "The requested host is not approved for the selected Target Environment.");
        return uri;
    }

    private static Uri ApprovedUri(ApprovedHostSet scope, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || !scope.ContainsUri(uri))
            throw new ArgumentException("Only HTTPS URLs on the approved hosts of the selected Target Environment are allowed.");
        return uri;
    }

    private void Apply(LocalHttpsProxySessionRequest session, HttpRequestMessage message) =>
        BirkNext.Api.Services.SignIn.AttendedProxyCredential.ApplyForSession(_store, session.ProfileId, session.ContextFingerprint, message);

    private async Task<AuthenticatedApiExecutionResult> SendAsync(HttpRequestMessage message, bool graphQl, CancellationToken cancellationToken, bool readMarkers = false)
    {
        var stopwatch = Stopwatch.StartNew();
        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        // The body is read into memory only to derive structural evidence (JSON shape, error-leak indicators); it is never returned.
        var keepSample = graphQl || readMarkers || ApiQuality.JsonBodyInspector.IsJsonMediaType(mediaType) || (int)response.StatusCode >= 400;
        var (length, sample) = await ReadBoundedAsync(response, keepSample, cancellationToken);
        stopwatch.Stop();
        var status = (int)response.StatusCode;
        int? errors = null;
        bool? hasData = null;
        bool? jsonValid = null;
        List<string> errorCodes = [];
        IReadOnlyList<BirkNext.ApiReview.JsonShapeEntry> shape = [];
        var leaks = new List<string>();
        var fingerprints = new List<string>();
        List<string> markers = [];
        if (sample is not null && sample.Length > 0)
        {
            var text = Encoding.UTF8.GetString(sample);
            if (readMarkers) markers = BirkNext.RuntimeSecurity.GraphQlExposureRules.Markers(text);
            leaks = ApiQuality.JsonBodyInspector.LeakIndicators(text);
            if (graphQl) fingerprints = ApiQuality.GraphQlServerFingerprints.From(text);
            try
            {
                using var document = JsonDocument.Parse(sample);
                jsonValid = true;
                shape = ApiQuality.JsonBodyInspector.Shape(document.RootElement);
                if (graphQl && document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    errors = document.RootElement.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Array ? e.GetArrayLength() : 0;
                    hasData = document.RootElement.TryGetProperty("data", out var d) && d.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);
                    errorCodes = BirkNext.RuntimeSecurity.GraphQlErrorCodeReader.Codes(document.RootElement);
                }
            }
            catch (JsonException) { jsonValid = false; }
            Array.Clear(sample);
        }
        return new AuthenticatedApiExecutionResult
        {
            StatusCode = status, ContentType = mediaType, ContentLength = length, ElapsedMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
            GraphQlErrorCount = errors, GraphQlHasData = hasData, GraphQlErrorCodes = errorCodes, GraphQlServerFingerprints = fingerprints, Outcome = DescribeOutcome(status, mediaType, length, graphQl, errors, hasData),
            SecurityHeaders = CollectSecurityHeaders(response), BodyShape = shape, LeakIndicators = leaks, JsonValid = jsonValid,
            ProblemDetails = ApiQuality.JsonBodyInspector.IsProblemDetails(mediaType, shape), BodyMarkers = markers,
        };
    }

    public Task<InspectionExchange> SendForInspectionAsync(LocalHttpsProxySessionRequest session, string method, string url, string? graphQlBody, CancellationToken cancellationToken = default) =>
        SendReadOnlyAsync(_sessions.GetScope(session), method, url, graphQlBody,
            (message, _) => { Apply(session, message); return Task.FromResult<IReadOnlyCollection<string>>(["Authorization"]); },
            "Bearer (your signed-in session, applied by BirkNext)", cancellationToken);

    /// <summary>
    /// 2026-12-10: one read-only request for the inspector, shared by «Resend with changes» (the proxy session's credential) and API cases sent
    /// from the case itself (the environment's unattended credential, or none). REST GET/HEAD, or one GraphQL query; HTTPS on an approved host
    /// only. <paramref name="signIn"/> puts the
    /// credential on the request and names the headers it set; their values are replaced by <paramref name="credentialLabel"/> in what is returned.
    /// </summary>
    public async Task<InspectionExchange> SendReadOnlyAsync(ApprovedHostSet scope, string method, string url, string? graphQlBody,
        Func<HttpRequestMessage, CancellationToken, Task<IReadOnlyCollection<string>>> signIn, string credentialLabel, CancellationToken cancellationToken = default)
    {
        var verb = (method ?? "").Trim().ToUpperInvariant();
        var uri = ApprovedUri(scope, url);
        using var message = new HttpRequestMessage(graphQlBody is null ? new HttpMethod(verb) : HttpMethod.Post, uri);
        byte[] requestBody = [];
        if (graphQlBody is null)
        {
            if (verb is not ("GET" or "HEAD")) throw new ArgumentException("Only GET and HEAD calls can be resent: a resend never changes data.");
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }
        else
        {
            requestBody = Encoding.UTF8.GetBytes(graphQlBody);
            if (requestBody.Length > ObservedCallBuilder.MaxRequestCaptureBytes) throw new ArgumentException("The GraphQL request is too large to resend.");
            var (type, _, _) = GraphQlBodyInspector.ClassifyWithDocument(graphQlBody);
            JsonDocument parsedBody;
            try { parsedBody = JsonDocument.Parse(graphQlBody); }
            catch (JsonException) { throw new ArgumentException("The GraphQL request is not valid JSON."); }
            using (var parsed = parsedBody)
            {
                var query = parsed.RootElement.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() ?? "" : "";
                // One read-only operation only: a document that also contains a mutation/subscription is refused, whatever operationName says.
                if (type != GraphQlOperationType.Query || WriteOperation().IsMatch(StripGraphQlStrings(query)))
                    throw new ArgumentException("Only GraphQL queries can be resent: mutations and subscriptions change or stream data.");
            }
            message.Content = new ByteArrayContent(requestBody);
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/graphql-response+json"));
        }
        var secretHeaders = await signIn(message, cancellationToken);
        // What the inspector shows of the request: every header that was sent, the credential replaced before anything leaves this method.
        var sentHeaders = message.Headers.Concat(message.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .Select(h => new KeyValuePair<string, string>(h.Key, h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
                || secretHeaders.Contains(h.Key, StringComparer.OrdinalIgnoreCase) ? credentialLabel : string.Join(", ", h.Value)))
            .Prepend(new KeyValuePair<string, string>("Host", uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}"))
            .ToList();

        var stopwatch = Stopwatch.StartNew();
        using var response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var waitMs = stopwatch.Elapsed.TotalMilliseconds;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var kept = new MemoryStream();
        var buffer = new byte[16384];
        long total = 0;
        var complete = true;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read <= 0) break;
            total += read;
            var room = ObservedCallBuilder.MaxResponseCaptureBytes - (int)kept.Length;
            if (room > 0) kept.Write(buffer, 0, Math.Min(room, read));
            if (total > 16 * 1024 * 1024) { complete = false; break; }   // never read an unbounded body
        }
        stopwatch.Stop();
        return new InspectionExchange
        {
            Host = uri.Host, Port = uri.Port,
            RequestLine = $"{message.Method.Method} {uri.PathAndQuery} HTTP/1.1",
            RequestHeaders = sentHeaders, RequestBody = requestBody,
            StatusCode = (int)response.StatusCode, ReasonPhrase = response.ReasonPhrase,
            ResponseHeaders = response.Headers.Concat(response.Content.Headers).SelectMany(h => h.Value.Select(v => new KeyValuePair<string, string>(h.Key, v))).ToList(),
            ResponseBody = kept.ToArray(), ResponseBytes = total, ResponseComplete = complete,
            WaitMs = Math.Round(waitMs, 1), DownloadMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds - waitMs, 1), TotalMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1),
        };
    }

    private static string StripGraphQlStrings(string query) => System.Text.RegularExpressions.Regex.Replace(query, "\"\"\"[\\s\\S]*?\"\"\"|\"(?:\\\\.|[^\"\\\\])*\"|#[^\\n]*", " ");

    private static System.Text.RegularExpressions.Regex WriteOperation() => WriteOperationPattern;
    private static readonly System.Text.RegularExpressions.Regex WriteOperationPattern = new(@"(^|[\s}])(mutation|subscription)\b", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>Allow-listed security posture headers only (transport, content-type sniffing, framing, CORS). Nothing else leaves the service.</summary>
    internal static IReadOnlyDictionary<string, string> CollectSecurityHeaders(HttpResponseMessage response)
    {
        const int maxValueLength = 512;
        var collected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in AuthenticatedApiExecutionResult.SecurityHeaderAllowList)
        {
            if (response.Headers.TryGetValues(name, out var values) || response.Content.Headers.TryGetValues(name, out values))
            {
                var value = string.Join(", ", values);
                collected[name] = value.Length > maxValueLength ? value[..maxValueLength] : value;
            }
        }
        return collected;
    }

    private static string DescribeOutcome(int status, string? mediaType, long length, bool graphQl, int? errors, bool? hasData)
    {
        if (status is 401 or 403) return $"Access denied with the in-memory credential (HTTP {status}). The credential may not be valid for this API audience.";
        if (!graphQl) return $"HTTP {status}{(mediaType is null ? "" : " " + mediaType)}; {length} bytes; response body not captured.";
        if (status is < 200 or >= 300) return $"HTTP {status} from the GraphQL endpoint.";
        if (hasData == true && errors == 0) return $"HTTP {status}; GraphQL data returned without errors.";
        if (hasData == true) return $"HTTP {status}; GraphQL data returned with {errors} error(s).";
        if (errors is > 0) return $"HTTP {status}; GraphQL returned {errors} error(s) and no data.";
        return $"HTTP {status}; response was not a GraphQL result document.";
    }

    private static async Task<(long Length, byte[]? Sample)> ReadBoundedAsync(HttpResponseMessage response, bool keepSample, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[16384];
        long total = 0;
        using var sample = keepSample ? new MemoryStream() : null;
        while (total < MaxObservedBytes)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read <= 0) break;
            total += read;
            sample?.Write(buffer, 0, read);
        }
        return (total, sample?.ToArray());
    }

    public void Dispose() => _http.Dispose();
}
