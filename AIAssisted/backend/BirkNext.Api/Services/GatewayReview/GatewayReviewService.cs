using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Path = System.IO.Path;
using BirkNext.Api.Services.ApiQuality;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.Api.Services.ExecutionEvidence;
using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.ExecutionEvidence;
using BirkNext.GatewayReview;
using BirkNext.Integrations;

namespace BirkNext.Api.Services.GatewayReview;

/// <summary>
/// 2026-12-14: Gateway Review. Routes (read from the stored snapshot's gateway evidence, no network) and the live checks a tester starts against a
/// chosen non-production Target Environment (safe GET calls only, to the gateway host only, with the API area's sign-in). Runs are kept for
/// «Record in testplans» and the story closure check.
/// </summary>
public interface IGatewayReviewService
{
    Task<GatewayReviewSources> SourcesAsync(CancellationToken ct = default);
    Task<GatewayReviewResult> ReviewAsync(string environmentId, Guid? snapshotId, CancellationToken ct = default);
    Task<(GatewayCheckRun? Run, string? Refusal)> RunAsync(GatewayCheckRunRequest request, CancellationToken ct = default);
    GatewayCheckRun? Run(string runId);
    GatewayCheckRun? Latest(string? environmentId);
    Task<GatewayContractFacts?> ContractFactsAsync(Guid? snapshotId, CancellationToken ct = default);
}

/// <summary>Builds the Routes view from snapshots (pure).</summary>
public static class GatewayReviewBuilder
{
    public static GatewayReviewResult Build(IqrSourceSnapshot snapshot, IqrSourceSnapshot? previous, IReadOnlyList<ApiAreaDefinition> areas,
        BirkNext.SourceDomains.PublicRouteFirewallResult? firewall = null)
    {
        var head = new GatewayReviewResult { SnapshotId = snapshot.Id, ArchiveName = snapshot.Archive.FileName, AnalyzedAt = snapshot.AnalyzedAt };
        if (snapshot.GatewayEvidence is not { } e)
            return head with { State = GatewayReviewStates.NoSource, StateReason = "This snapshot was analysed before Gateway Review existed. Analyse the source again (Prosjektkilder or Source Analysis) to read the gateway." };
        if (e.Gateway is null)
            return head with
            {
                State = e.NotReviewed.Count > 0 ? GatewayReviewStates.NotReviewed : GatewayReviewStates.NoGateway, NotReviewed = e.NotReviewed,
                StateReason = e.NotReviewed.Count > 0 ? $"{string.Join(", ", e.NotReviewed.Select(n => n.Product))}: detected, not reviewed." : "No reverse proxy or API gateway was found in this source (YARP: a project that calls AddReverseProxy()).",
            };
        var routes = e.Routes.Select(r => Enrich(r, areas)).ToList();
        var old = previous?.GatewayEvidence?.Routes;
        return head with
        {
            State = GatewayReviewStates.Reviewed, Gateway = e.Gateway, NotReviewed = e.NotReviewed, Environments = e.Environments, HiddenEnvironments = e.HiddenEnvironments,
            Routes = routes, Findings = GatewayFindingRules.For(routes, e.Code), Changes = old is null ? [] : GatewayChanges.Compare(old, e.Routes), Code = e.Code,
            PreviousSnapshotId = old is null ? null : previous!.Id, PreviousAnalyzedAt = old is null ? null : previous!.AnalyzedAt,
            Firewall = firewall,
        };
    }

    /// <summary>The route with its API area (the area its path is in, or an area under its path), service and sign-in kind.</summary>
    public static GatewayRoute Enrich(GatewayRoute r, IReadOnlyList<ApiAreaDefinition> areas)
    {
        var path = GatewayPaths.ProbePath(r);
        var area = ApiAreaRules.Match(areas, path) ?? areas.Where(a => a.Area.Length > 1 && ApiAreaRules.InArea(path, a.Area)).OrderBy(a => a.Area.Length).FirstOrDefault();
        return area is null ? r : r with { ApiArea = area.Area, ApiAreaName = area.Name, Service = area.Service, AreaSignIn = area.SignIn.ToString(), AreaRole = area.Role };
    }

    /// <summary>The previous import of the same source with gateway evidence: same repository (else archive name), analysed earlier.</summary>
    public static IqrSourceSnapshot? Previous(IReadOnlyList<IqrSourceSnapshot> all, IqrSourceSnapshot current) =>
        all.Where(s => s.Id != current.Id && s.AnalyzedAt < current.AnalyzedAt && s.GatewayEvidence?.Gateway is not null && SameSource(s, current))
            .MaxBy(s => s.AnalyzedAt);

    private static bool SameSource(IqrSourceSnapshot a, IqrSourceSnapshot b) =>
        a.Repository?.DisplayName is { Length: > 0 } ra && b.Repository?.DisplayName is { Length: > 0 } rb ? string.Equals(ra, rb, StringComparison.OrdinalIgnoreCase)
            : string.Equals(a.Archive.FileName, b.Archive.FileName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The finished check runs (the latest 40), kept in App_Data so «Record in testplans» and the closure check survive a restart.</summary>
public sealed class GatewayCheckRunStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private readonly string? _path;
    private readonly object _gate = new();
    private List<GatewayCheckRun>? _runs;

    /// <param name="directory">null = memory only (tests).</param>
    public GatewayCheckRunStore(string? directory)
    {
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "gateway-review-runs.json");
    }

    public static string DefaultDirectory(IHostEnvironment environment) => Path.Combine(AppDataLocation.Root(environment), "gateway-review");

    public void Add(GatewayCheckRun run)
    {
        lock (_gate)
        {
            var runs = Load();
            runs.Insert(0, run);
            if (runs.Count > 40) runs.RemoveRange(40, runs.Count - 40);
            if (_path is not null)
                try { File.WriteAllText(_path, JsonSerializer.Serialize(runs, Json)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public GatewayCheckRun? Get(string runId) { lock (_gate) return Load().FirstOrDefault(r => r.RunId == runId); }
    public GatewayCheckRun? Latest(string? environmentId) { lock (_gate) return Load().FirstOrDefault(r => environmentId is null || r.EnvironmentId == environmentId); }

    private List<GatewayCheckRun> Load()
    {
        if (_runs is not null) return _runs;
        _runs = [];
        if (_path is not null && File.Exists(_path))
            try { _runs = JsonSerializer.Deserialize<List<GatewayCheckRun>>(File.ReadAllText(_path), Json) ?? []; } catch (Exception e) when (e is IOException or JsonException) { _runs = []; }
        return _runs;
    }
}

public sealed class GatewayReviewService(IReviewSourceEvidenceProvider sources, GatewayCheckRunStore runs, IHttpClientFactory http,
    ApiAreaStore? areas = null, BirkNext.Api.Services.SignIn.RuntimeSignInEngine? signIn = null, TransientAuthenticatedApiContextStore? attended = null,
    TimeProvider? clock = null) : IGatewayReviewService
{
    public const string HttpClientName = "gateway-review";
    private const int RequestTimeoutMs = 15_000;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<GatewayReviewSources> SourcesAsync(CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new(false, [], null);
        var list = await sources.ListAsync("", ct);
        var items = list.Select(s => new GatewayReviewSource(s.Id, s.Archive.FileName, s.AnalyzedAt, s.Repository?.DisplayName, s.GatewayEvidence?.Gateway is not null)).ToList();
        return new(true, items, Default(list)?.Id);
    }

    private static IqrSourceSnapshot? Default(IReadOnlyList<IqrSourceSnapshot> list) =>
        list.Where(s => s.GatewayEvidence?.Gateway is not null).MaxBy(s => s.AnalyzedAt) ?? list.MaxBy(s => s.AnalyzedAt);

    public async Task<GatewayReviewResult> ReviewAsync(string environmentId, Guid? snapshotId, CancellationToken ct = default)
    {
        if (!sources.SourceAnalysisEnabled) return new() { State = GatewayReviewStates.NoSource, StateReason = ReviewSourceEvidenceProvider.Disabled };
        var list = await sources.ListAsync(environmentId, ct);
        var snapshot = snapshotId is { } id ? list.FirstOrDefault(s => s.Id == id) ?? await sources.ResolveAsync(environmentId, id, ct) : Default(list);
        if (snapshot is null)
            return new() { State = GatewayReviewStates.NoSource, StateReason = snapshotId is null ? "No source is imported yet. Import the project in Prosjektkilder." : "The chosen snapshot is not available; nothing is substituted." };
        var areaList = string.IsNullOrWhiteSpace(environmentId) || areas is null ? [] : areas.Areas(environmentId);
        return GatewayReviewBuilder.Build(snapshot, GatewayReviewBuilder.Previous(list, snapshot), areaList, Firewall(list));
    }

    /// <summary>2026-12-15 (G-WAF): the shared firewall check over the newest imported source with infrastructure (none = a limit).</summary>
    public static BirkNext.SourceDomains.PublicRouteFirewallResult Firewall(IReadOnlyList<IqrSourceSnapshot> list) =>
        BirkNext.SourceDomains.PublicRouteFirewall.Analyze(list.Where(BirkNext.Api.Services.InfrastructureReview.InfrastructureReviewService.HasTerraform)
            .MaxBy(s => s.AnalyzedAt)?.EvidenceDomains?.Infrastructure);

    public GatewayCheckRun? Run(string runId) => runs.Get(runId);
    public GatewayCheckRun? Latest(string? environmentId) => runs.Latest(environmentId);

    public async Task<GatewayContractFacts?> ContractFactsAsync(Guid? snapshotId, CancellationToken ct = default)
    {
        var review = await ReviewAsync("", snapshotId, ct);
        if (review is not { State: GatewayReviewStates.Reviewed, Gateway: { } gateway }) return null;
        var latest = runs.Latest(null) is { } run && run.SnapshotId == review.SnapshotId ? run : runs.Latest(null);
        var paths = new List<string>();
        if (gateway.Project is { Length: > 0 } p) paths.Add(p);
        return new(gateway.DisplayName, gateway.Kind, paths, review.Code.Packages, GatewayNames.SmokePlanName(gateway.Kind),
            latest is null ? null : new(latest.RunId, latest.EnvironmentName, latest.At, latest.Count(GatewayCheckOutcome.Passed), latest.Count(GatewayCheckOutcome.Failed),
                latest.Count(GatewayCheckOutcome.Warning), latest.Count(GatewayCheckOutcome.NotRun)));
    }

    // ── Checks ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<(GatewayCheckRun? Run, string? Refusal)> RunAsync(GatewayCheckRunRequest request, CancellationToken ct = default)
    {
        if (GatewayRunSafety.Refusal(request.EnvironmentId, request.EnvironmentName, request.EnvironmentType, request.BaseUrl) is { } refusal) return (null, refusal);
        var review = await ReviewAsync(request.EnvironmentId, request.SnapshotId, ct);
        if (review is not { State: GatewayReviewStates.Reviewed, Gateway: { } gateway })
            return (null, review.StateReason ?? "No reviewed gateway in the source: nothing to check.");
        var routeEnvironment = review.Environments.FirstOrDefault(e => string.Equals(e, request.RouteEnvironment, StringComparison.OrdinalIgnoreCase))
            ?? GatewayEnvironments.Match(review.Environments, request.EnvironmentName) ?? GatewayEnvironments.Match(review.Environments, request.EnvironmentType)
            ?? review.Environments.FirstOrDefault();
        if (routeEnvironment is null) return (null, "The gateway has no routes in a shown environment.");
        var routes = review.Routes.Where(r => r.Environment == routeEnvironment).ToList();
        var local = GatewayEnvironments.Classify(request.EnvironmentType) == GatewayEnvironmentKind.Local;
        var plan = GatewayCheckPlanner.For(routes, review.Code, local);
        var baseUri = new Uri(request.BaseUrl.TrimEnd('/') + "/");
        var results = new List<GatewayCheckResult>();
        foreach (var check in plan)
        {
            ct.ThrowIfCancellationRequested();
            var route = routes.FirstOrDefault(r => r.RouteId == check.RouteId);
            results.Add(await CheckAsync(check, route, review.Code, request, baseUri, ct));
        }
        var run = new GatewayCheckRun(Guid.NewGuid().ToString("N"), request.EnvironmentId, request.EnvironmentName ?? request.EnvironmentType, baseUri.GetLeftPart(UriPartial.Authority),
            routeEnvironment, _clock.GetUtcNow(), request.P95ThresholdMs, results, gateway.DisplayName, review.SnapshotId);
        runs.Add(run);
        return (run, null);
    }

    private async Task<GatewayCheckResult> CheckAsync(GatewayCheck check, GatewayRoute? route, GatewayCodeFacts code, GatewayCheckRunRequest request, Uri baseUri, CancellationToken ct)
    {
        if (!GatewayCheckPlanner.SafeMethod(check.Method)) return new(check, GatewayCheckOutcome.NotRun, "Not sent: Gateway Review sends only GET, HEAD and OPTIONS.", []);
        var url = new Uri(baseUri, check.Path.TrimStart('/'));
        if (!string.Equals(url.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase)) return new(check, GatewayCheckOutcome.NotRun, "Not sent: only the gateway host is called.", []);

        // The API area's rules first: not supported, or an application-only area without its credential, is not called.
        if (check.SignIn == "area" && areas?.For(request.EnvironmentId, url.ToString()) is { } area)
        {
            if (!area.Supported) return new(check, GatewayCheckOutcome.NotRun, ApiAreaRules.NotSupportedMessage(area), []);
            if (area.SignIn is ApiAreaSignIn.ClientCredentials or ApiAreaSignIn.ApiKey && signIn?.ServiceCredential(request.EnvironmentId, url.ToString()) is null)
                return new(check, GatewayCheckOutcome.NotRun, ApiAreaRules.NeedsCredentialMessage(area), []);
        }
        var (kind, label, notPossible) = check.SignIn switch
        {
            "none" => (ExecutionAuthenticationKind.None, "no sign-in", (string?)null),
            "own" => BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseAreaSignIn(null, signIn?.Unattended(request.TargetUrl ?? request.BaseUrl), AttendedActive(request)),
            _ => BirkNext.Api.Services.SignIn.RuntimeSignInEngine.ChooseAreaSignIn(signIn?.ServiceCredential(request.EnvironmentId, url.ToString()),
                signIn?.Unattended(request.TargetUrl ?? request.BaseUrl), AttendedActive(request)),
        };
        if (check.SignIn != "none" && (kind == ExecutionAuthenticationKind.None || notPossible is not null))
            return new(check, GatewayCheckOutcome.NotRun, notPossible is not null ? $"Not sent: {notPossible}" : "Not sent: no sign-in is set up for this area (Target Environments → Authentication: an API credential, the unattended login or the attended session).", []);

        switch (check.Kind)
        {
            case GatewayCheckKind.Latency:
            {
                var calls = new List<GatewayCallEvidence>();
                var samples = Math.Clamp(request.LatencySamples ?? 5, 1, 20);
                for (var i = 0; i < samples; i++) calls.Add(await SendAsync(check.Method, url, kind, label, request, null, RequestTimeoutMs, ct));
                var (outcome, summary, p50, p95) = GatewayExpectations.Latency(calls.Where(c => c.Status is not null).Select(c => c.DurationMs), request.P95ThresholdMs);
                return new(check, outcome, summary, calls) { P50 = p50, P95 = p95 };
            }
            case GatewayCheckKind.Correlation:
            {
                var header = GatewayCheckPlanner.CorrelationHeaderOf(route ?? new GatewayRoute(), code);
                var sent = "birknext-" + Guid.NewGuid().ToString("N")[..16];
                var call = await SendAsync(check.Method, url, kind, label, request, (header, sent), RequestTimeoutMs, ct);
                if (call.Status is null) return new(check, GatewayCheckOutcome.Failed, $"No answer: {call.Error}.", [call]);
                var returned = call.ResponseHeaders.FirstOrDefault(h => h.Key.Equals(header, StringComparison.OrdinalIgnoreCase)).Value;
                var (outcome, summary) = GatewayExpectations.Correlation(header, sent, returned, code.CorrelationForwarded && !code.CorrelationReturned, code.CorrelationReplacesCaller);
                return new(check, outcome, summary, [call]);
            }
            case GatewayCheckKind.SecurityHeaders:
            {
                var call = await SendAsync(check.Method, url, kind, label, request, null, RequestTimeoutMs, ct);
                if (call.Status is null) return new(check, GatewayCheckOutcome.Failed, $"No answer: {call.Error}.", [call]);
                var (outcome, summary) = GatewayExpectations.SecurityHeaders(code.SecurityHeaders, call.ResponseHeaders);
                return new(check, outcome, summary, [call]);
            }
            default:
            {
                var timeout = check.Kind == GatewayCheckKind.Robustness ? GatewayExpectations.HangMs + 5_000 : RequestTimeoutMs;
                var call = await SendAsync(check.Method, url, kind, label, request, null, timeout, ct);
                var catchAll = check.Kind == GatewayCheckKind.UnknownPath && route is null && check.Expect.StartsWith("Answered by the catch-all", StringComparison.Ordinal);
                var (outcome, summary) = GatewayExpectations.Judge(check.Kind, route?.ExplicitlyAnonymous ?? false, call.Status, call.DurationMs, call.Error, catchAll);
                return new(check, outcome, summary, [call]);
            }
        }
    }

    private bool AttendedActive(GatewayCheckRunRequest request) =>
        attended is not null && request.ContextFingerprint is { Length: > 0 } fp && attended.Describe(request.EnvironmentId, fp) is not null;

    /// <summary>One safe call. The sign-in header's value is never kept: the evidence says which sign-in was applied.</summary>
    private async Task<GatewayCallEvidence> SendAsync(string method, Uri url, ExecutionAuthenticationKind kind, string label, GatewayCheckRunRequest request,
        (string Name, string Value)? extra, int timeoutMs, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(new HttpMethod(method), url);
        message.Headers.TryAddWithoutValidation("X-BirkNext-Client", "gateway-review");
        if (extra is { } h) message.Headers.TryAddWithoutValidation(h.Name, h.Value);
        IReadOnlyCollection<string> signed = [];
        if (kind != ExecutionAuthenticationKind.None && signIn is not null)
        {
            var run = new ExecutionRunRequest
            {
                EnvironmentId = request.EnvironmentId, Authentication = kind, ProfileId = request.EnvironmentId, ContextFingerprint = request.ContextFingerprint,
                EnvironmentType = request.EnvironmentType, TargetUrl = request.TargetUrl ?? request.BaseUrl,
            };
            var applied = await signIn.ApplyAsync(run, message, ct);
            if (applied.Problem is { } problem) return Evidence(message, signed, label, null, new Dictionary<string, string>(), null, 0, $"sign-in not applied: {problem}");
            signed = applied.Headers;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutMs);
        var watch = Stopwatch.StartNew();
        try
        {
            using var response = await http.CreateClient(HttpClientName).SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            watch.Stop();
            var headers = response.Headers.Concat(response.Content.Headers).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => string.Join(", ", g.SelectMany(x => x.Value)), StringComparer.OrdinalIgnoreCase);
            return Evidence(message, signed, label, (int)response.StatusCode, headers, body.Length > 2000 ? body[..2000] + "…" : body, watch.Elapsed.TotalMilliseconds, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Evidence(message, signed, label, null, new Dictionary<string, string>(), null, watch.Elapsed.TotalMilliseconds, $"no answer within {timeoutMs / 1000} s");
        }
        catch (HttpRequestException e)
        {
            return Evidence(message, signed, label, null, new Dictionary<string, string>(), null, watch.Elapsed.TotalMilliseconds, e.Message);
        }
    }

    private static GatewayCallEvidence Evidence(HttpRequestMessage message, IReadOnlyCollection<string> signed, string label, int? status,
        IReadOnlyDictionary<string, string> responseHeaders, string? body, double ms, string? error)
    {
        var requestHeaders = message.Headers.ToDictionary(h => h.Key, h => signed.Contains(h.Key, StringComparer.OrdinalIgnoreCase) || h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)
            ? $"({label}, applied by BirkNext)" : string.Join(", ", h.Value), StringComparer.OrdinalIgnoreCase);
        return new(message.Method.Method, message.RequestUri!.ToString(), requestHeaders, status, responseHeaders, body, Math.Round(ms, 1), error);
    }
}
