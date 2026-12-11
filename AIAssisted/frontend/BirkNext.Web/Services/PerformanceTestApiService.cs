using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.PerformanceTests;

namespace BirkNext.Web.Services;

public sealed record PerformanceApiResult<T>(T? Value, string? Error, List<string> Blockers)
{
    public static PerformanceApiResult<T> Ok(T value) => new(value, null, []);
    public static PerformanceApiResult<T> Fail(string error, List<string>? blockers = null) => new(default, error, blockers ?? []);
}

/// <summary>Performance Test Review backend client. The backend owns safety and readiness; this client never sends a script or a credential.</summary>
public interface IPerformanceTestApiService
{
    Task<PerformanceTestOverview?> OverviewAsync(string environmentId, CancellationToken ct = default);
    /// <summary>Why the last read returned null, classified (an HTTP error is not "the backend did not answer"). Null after a successful read.</summary>
    BackendRequestError? LastReadError => null;
    /// <summary>Installation-level provider availability and capabilities (System Settings → Performance Test Engines).</summary>
    Task<List<PerformanceProviderStatus>> ProvidersAsync(CancellationToken ct = default) => Task.FromResult<List<PerformanceProviderStatus>>([]);
    /// <summary>Explicit container-network check (one request from the k6 container). Null when the backend did not answer.</summary>
    Task<PerformanceApiResult<PerformanceReachability>> NetworkCheckAsync(string environmentId, string definitionId, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceReachability>.Fail("Unavailable."));
    /// <summary>Pulls the provider image when the backend policy allows it.</summary>
    /// <summary>Local execution setup → Container TLS trust (machine-local; never certificate content).</summary>
    Task<PerformanceLocalExecutionStatus?> LocalExecutionAsync(CancellationToken ct = default) => Task.FromResult<PerformanceLocalExecutionStatus?>(null);
    Task<PerformanceApiResult<PerformanceLocalExecutionStatus>> ConfigureCaBundleAsync(string path, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail("Not available."));
    Task<PerformanceApiResult<PerformanceLocalExecutionStatus>> RemoveCaBundleAsync(CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail("Not available."));
    /// <summary>TLS trust → automatic missing-intermediate repair: Automatic or ManualOnly (never a mode that disables verification).</summary>
    Task<PerformanceApiResult<PerformanceLocalExecutionStatus>> SetTlsRepairModeAsync(string mode, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail("Not available."));
    Task<PerformanceApiResult<PerformanceProviderStatus>> PrepareProviderAsync(string providerId, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceProviderStatus>.Fail("Unavailable."));
    /// <summary>Approved Resource Stability targets of the environment (configured by the administrator) with provider status.</summary>
    Task<List<ResourceTargetStatus>> ResourceTargetsAsync(string environmentId, string environmentType, CancellationToken ct = default) => Task.FromResult<List<ResourceTargetStatus>>([]);
    /// <summary>Resource observation providers and what each can measure (System Settings).</summary>
    Task<List<ResourceProviderCapability>> ResourceProvidersAsync(CancellationToken ct = default) => Task.FromResult<List<ResourceProviderCapability>>([]);
    /// <summary>Like <see cref="ProvidersAsync"/>, but null when the backend did not answer (an error, not "no providers installed").</summary>
    async Task<List<PerformanceProviderStatus>?> ProvidersOrNullAsync(CancellationToken ct = default) => await ProvidersAsync(ct);
    /// <summary>Like <see cref="ResourceProvidersAsync"/>, but null when the backend did not answer.</summary>
    async Task<List<ResourceProviderCapability>?> ResourceProvidersOrNullAsync(CancellationToken ct = default) => await ResourceProvidersAsync(ct);
    Task<PerformanceApiResult<PerformanceTestDefinition>> SaveDefinitionAsync(string environmentId, PerformanceTestDefinition definition, bool create, CancellationToken ct = default);
    Task<PerformanceApiResult<PerformanceTestDataProfile>> SaveDataProfileAsync(string environmentId, PerformanceTestDataProfile profile, CancellationToken ct = default);
    Task<PerformanceTestReadiness?> ReadinessAsync(string environmentId, string definitionId, CancellationToken ct = default);
    /// <summary>Readiness with the Target Environment's proxy identity (as a run start sends it): the API credential a scenario uses is then
    /// checked exactly as the run would check it, so readiness is never Ready for a run that would be refused.</summary>
    Task<PerformanceTestReadiness?> ReadinessAsync(string environmentId, string definitionId, BirkNext.LocalHttpsProxy.AuthenticatedReviewIdentity? identity, CancellationToken ct = default) =>
        ReadinessAsync(environmentId, definitionId, ct);
    /// <summary>The coordinated Check readiness (explicit action only): readiness plus, when eligible, one bounded container-network check from the
    /// k6 container (never a load test). Without a coordinating backend it falls back to stored readiness and says connectivity was not checked.</summary>
    async Task<PerformanceApiResult<PerformanceReadinessCheck>> ReadinessCheckAsync(string environmentId, string definitionId,
        BirkNext.LocalHttpsProxy.AuthenticatedReviewIdentity? identity, CancellationToken ct = default) =>
        await ReadinessAsync(environmentId, definitionId, identity, ct) is { } readiness
            ? PerformanceApiResult<PerformanceReadinessCheck>.Ok(new PerformanceReadinessCheck { Readiness = readiness, Connectivity = PerformanceConnectivityOutcomes.NotRun })
            : PerformanceApiResult<PerformanceReadinessCheck>.Fail("Readiness could not be evaluated.");
    Task<PerformanceApiResult<PerformanceTestRun>> StartAsync(string environmentId, PerformanceRunRequest request, CancellationToken ct = default);
    Task<PerformanceTestRun?> RunAsync(string environmentId, Guid runId, CancellationToken ct = default);
    Task<List<PerformanceTestRun>> RunsAsync(string environmentId, string? definitionId, CancellationToken ct = default);
    Task<PerformanceTestRun?> CancelAsync(string environmentId, Guid runId, CancellationToken ct = default);
    Task<List<PerformanceBaseline>> BaselinesAsync(string environmentId, string? definitionId, CancellationToken ct = default);
    Task<PerformanceBaselinePromotionResult> PromoteAsync(string environmentId, PerformanceBaselinePromotion request, CancellationToken ct = default);
    Task<PerformanceRunComparison?> CompareAsync(string environmentId, Guid current, Guid? reference, string? baselineId, CancellationToken ct = default);
    /// <summary>Proposes a run as the next baseline (inert until approved).</summary>
    Task<PerformanceBaselineDecisionResult> ProposeBaselineAsync(string environmentId, PerformanceBaselineProposal request, CancellationToken ct = default) =>
        Task.FromResult(new PerformanceBaselineDecisionResult(null, null, "Baseline approval is not available."));
    Task<PerformanceBaselineDecisionResult> ApproveBaselineAsync(string environmentId, string baselineId, string? note, CancellationToken ct = default) =>
        Task.FromResult(new PerformanceBaselineDecisionResult(null, null, "Baseline approval is not available."));
    Task<PerformanceBaselineDecisionResult> RejectBaselineAsync(string environmentId, string baselineId, string reason, CancellationToken ct = default) =>
        Task.FromResult(new PerformanceBaselineDecisionResult(null, null, "Baseline approval is not available."));
    /// <summary>Regression of runs against an approved baseline (read-only, nothing stored).</summary>
    Task<PerformanceApiResult<PerformanceRegressionReport>> RegressionAsync(string environmentId, string baselineId, IReadOnlyCollection<Guid> runs, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceRegressionReport>.Fail("Regression analysis is not available."));
    Task<PerformanceApiResult<byte[]>> RegressionExportAsync(string environmentId, string baselineId, IReadOnlyCollection<Guid> runs, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<byte[]>.Fail("Export is not available."));
    Task<PerformanceTrend?> TrendsAsync(string environmentId, string definitionId, string? baselineId, CancellationToken ct = default) => Task.FromResult<PerformanceTrend?>(null);
    /// <summary>Deletes one finished run; null = deleted, otherwise why not (e.g. the run of a baseline is protected).</summary>
    Task<string?> DeleteRunAsync(string environmentId, Guid runId, CancellationToken ct = default) => Task.FromResult<string?>("Deleting runs is not available.");
    /// <summary>2026-12-11 (Load tests home): deletes a load test definition; null on success, otherwise the reason.</summary>
    Task<string?> DeleteDefinitionAsync(string environmentId, string definitionId, CancellationToken ct = default) => Task.FromResult<string?>("Deleting load tests is not available.");
    /// <summary>Source Analysis snapshots holding API contracts (for an explicit choice; none is selected automatically).</summary>
    Task<List<ScenarioSourceSnapshot>> ScenarioSourcesAsync(string environmentId, CancellationToken ct = default) => Task.FromResult<List<ScenarioSourceSnapshot>>([]);
    /// <summary>Send validation request: each enabled step once (no load); bounded, redacted request/response samples. Nothing is stored.</summary>
    Task<PerformanceApiResult<PerformanceTrialResult>> TrialAsync(string environmentId, PerformanceTrialRequest request, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<PerformanceTrialResult>.Fail("Validation requests are not available."));
    /// <summary>The stored API contracts of exactly one snapshot.</summary>
    Task<ScenarioContractCatalog?> ScenarioContractsAsync(string environmentId, Guid snapshotId, CancellationToken ct = default) => Task.FromResult<ScenarioContractCatalog?>(null);
    /// <summary>Persisted Endpoint Discovery history (runs + observed operations) of the environment and target host; null when it could not be read.</summary>
    Task<BirkNext.LocalHttpsProxy.EndpointObservationHistoryView?> ObservationHistoryAsync(string environmentId, string targetUrl, CancellationToken ct = default) =>
        Task.FromResult<BirkNext.LocalHttpsProxy.EndpointObservationHistoryView?>(null);
    /// <summary>One-time import of this browser's earlier observations as the baseline (ignored once any run exists).</summary>
    Task<bool> ImportObservationBaselineAsync(string environmentId, string host, IReadOnlyList<BirkNext.LocalHttpsProxy.ObservedNetworkEndpoint> observations, CancellationToken ct = default) =>
        Task.FromResult(false);
    /// <summary>Validates and previews a Performance setup profile against the current Target Environment (never mutates).</summary>
    Task<PerformanceApiResult<BirkNext.Integrations.SetupProfilePreview>> PreviewSetupAsync(string environmentId, PerformanceTestDefinition target, BirkNext.Integrations.SetupProfileRequest request, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<BirkNext.Integrations.SetupProfilePreview>.Fail("Performance setup profiles are not available."));
    /// <summary>Applies the selected changes (saves a definition version; never runs anything).</summary>
    Task<PerformanceApiResult<BirkNext.Integrations.SetupApplyResult>> ApplySetupAsync(string environmentId, PerformanceTestDefinition target, BirkNext.Integrations.SetupApplyRequest request, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<BirkNext.Integrations.SetupApplyResult>.Fail("Performance setup profiles are not available."));
    /// <summary>The definition's safe setup (null environment = the placeholder example).</summary>
    Task<PerformanceApiResult<BirkNext.Integrations.SetupProfileExport>> ExportSetupAsync(string? environmentId, string? definitionId, BirkNext.Integrations.SetupProfileFormat format, CancellationToken ct = default) =>
        Task.FromResult(PerformanceApiResult<BirkNext.Integrations.SetupProfileExport>.Fail("Performance setup profiles are not available."));
}

public sealed class PerformanceTestApiService(HttpClient http) : IPerformanceTestApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Base = "api/performance-tests";
    private static string Env(string environmentId) => "environmentId=" + Uri.EscapeDataString(environmentId);

    public async Task<PerformanceTestOverview?> OverviewAsync(string environmentId, CancellationToken ct = default) =>
        await Get<PerformanceTestOverview>($"{Base}?{Env(environmentId)}", ct);

    public async Task<PerformanceApiResult<PerformanceTestDefinition>> SaveDefinitionAsync(string environmentId, PerformanceTestDefinition definition, bool create, CancellationToken ct = default)
    {
        try
        {
            using var response = create
                ? await http.SendJsonForEnvironmentAsync(HttpMethod.Post, $"{Base}/definitions?{Env(environmentId)}", definition, Json, environmentId, ct)
                : await http.SendJsonForEnvironmentAsync(HttpMethod.Put, $"{Base}/definitions/{Uri.EscapeDataString(definition.Id)}?{Env(environmentId)}", definition, Json, environmentId, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceTestDefinition>.Ok((await response.Content.ReadFromJsonAsync<PerformanceTestDefinition>(Json, ct))!)
                : PerformanceApiResult<PerformanceTestDefinition>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceTestDefinition>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public async Task<PerformanceApiResult<PerformanceTestDataProfile>> SaveDataProfileAsync(string environmentId, PerformanceTestDataProfile profile, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.SendJsonForEnvironmentAsync(HttpMethod.Post, $"{Base}/data-profiles?{Env(environmentId)}", profile, Json, environmentId, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceTestDataProfile>.Ok((await response.Content.ReadFromJsonAsync<PerformanceTestDataProfile>(Json, ct))!)
                : PerformanceApiResult<PerformanceTestDataProfile>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceTestDataProfile>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public async Task<List<PerformanceProviderStatus>> ProvidersAsync(CancellationToken ct = default) => await Get<List<PerformanceProviderStatus>>($"{Base}/providers", ct) ?? [];

    public async Task<List<ResourceTargetStatus>> ResourceTargetsAsync(string environmentId, string environmentType, CancellationToken ct = default) =>
        await Get<List<ResourceTargetStatus>>($"{Base}/resource-targets?{Env(environmentId)}&environmentType={Uri.EscapeDataString(environmentType)}", ct) ?? [];

    public async Task<List<ResourceProviderCapability>> ResourceProvidersAsync(CancellationToken ct = default) => await Get<List<ResourceProviderCapability>>($"{Base}/resource-providers", ct) ?? [];

    public Task<List<PerformanceProviderStatus>?> ProvidersOrNullAsync(CancellationToken ct = default) => Get<List<PerformanceProviderStatus>>($"{Base}/providers", ct);

    public Task<List<ResourceProviderCapability>?> ResourceProvidersOrNullAsync(CancellationToken ct = default) => Get<List<ResourceProviderCapability>>($"{Base}/resource-providers", ct);

    public Task<PerformanceApiResult<PerformanceReachability>> NetworkCheckAsync(string environmentId, string definitionId, CancellationToken ct = default) =>
        Post<PerformanceReachability>($"{Base}/definitions/{Uri.EscapeDataString(definitionId)}/network-check?{Env(environmentId)}", ct);

    public Task<PerformanceApiResult<PerformanceProviderStatus>> PrepareProviderAsync(string providerId, CancellationToken ct = default) =>
        Post<PerformanceProviderStatus>($"{Base}/providers/{Uri.EscapeDataString(providerId)}/prepare", ct);

    public Task<PerformanceLocalExecutionStatus?> LocalExecutionAsync(CancellationToken ct = default) => Get<PerformanceLocalExecutionStatus>($"{Base}/local-execution", ct);

    public async Task<PerformanceApiResult<PerformanceLocalExecutionStatus>> ConfigureCaBundleAsync(string path, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync($"{Base}/local-execution/ca-bundle", new ContainerCaBundleRequest(path), Json, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceLocalExecutionStatus>.Ok((await response.Content.ReadFromJsonAsync<PerformanceLocalExecutionStatus>(Json, ct))!)
                : PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public async Task<PerformanceApiResult<PerformanceLocalExecutionStatus>> SetTlsRepairModeAsync(string mode, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync($"{Base}/local-execution/tls-repair-mode", new ContainerTlsRepairModeRequest(mode), Json, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceLocalExecutionStatus>.Ok((await response.Content.ReadFromJsonAsync<PerformanceLocalExecutionStatus>(Json, ct))!)
                : PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public async Task<PerformanceApiResult<PerformanceLocalExecutionStatus>> RemoveCaBundleAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.DeleteAsync($"{Base}/local-execution/ca-bundle", ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceLocalExecutionStatus>.Ok((await response.Content.ReadFromJsonAsync<PerformanceLocalExecutionStatus>(Json, ct))!)
                : PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceLocalExecutionStatus>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    private async Task<PerformanceApiResult<T>> Post<T>(string url, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsync(url, null, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<T>.Ok((await response.Content.ReadFromJsonAsync<T>(Json, ct))!) : PerformanceApiResult<T>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<T>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public Task<PerformanceTestReadiness?> ReadinessAsync(string environmentId, string definitionId, BirkNext.LocalHttpsProxy.AuthenticatedReviewIdentity? identity, CancellationToken ct = default) =>
        Get<PerformanceTestReadiness>($"{Base}/definitions/{Uri.EscapeDataString(definitionId)}/readiness?{Env(environmentId)}"
            + (identity is { ProfileId.Length: > 0, ContextFingerprint.Length: > 0 }
                ? $"&profileId={Uri.EscapeDataString(identity.ProfileId)}&contextFingerprint={Uri.EscapeDataString(identity.ContextFingerprint)}" : ""), ct);

    public Task<PerformanceApiResult<PerformanceReadinessCheck>> ReadinessCheckAsync(string environmentId, string definitionId,
        BirkNext.LocalHttpsProxy.AuthenticatedReviewIdentity? identity, CancellationToken ct = default) =>
        Post<PerformanceReadinessCheck>($"{Base}/definitions/{Uri.EscapeDataString(definitionId)}/readiness-check?{Env(environmentId)}"
            + (identity is { ProfileId.Length: > 0, ContextFingerprint.Length: > 0 }
                ? $"&profileId={Uri.EscapeDataString(identity.ProfileId)}&contextFingerprint={Uri.EscapeDataString(identity.ContextFingerprint)}" : ""), ct);

    public Task<PerformanceTestReadiness?> ReadinessAsync(string environmentId, string definitionId, CancellationToken ct = default) =>
        Get<PerformanceTestReadiness>($"{Base}/definitions/{Uri.EscapeDataString(definitionId)}/readiness?{Env(environmentId)}", ct);

    public async Task<PerformanceApiResult<PerformanceTestRun>> StartAsync(string environmentId, PerformanceRunRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.SendJsonForEnvironmentAsync(HttpMethod.Post, $"{Base}/runs?{Env(environmentId)}", request, Json, environmentId, ct);
            if (response.IsSuccessStatusCode) return PerformanceApiResult<PerformanceTestRun>.Ok((await response.Content.ReadFromJsonAsync<PerformanceTestRun>(Json, ct))!);
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity && await response.Content.ReadFromJsonAsync<BlockedBody>(Json, ct) is { } blocked)
                return PerformanceApiResult<PerformanceTestRun>.Fail(blocked.Message ?? "The performance test cannot run.", blocked.Blockers ?? []);
            return PerformanceApiResult<PerformanceTestRun>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceTestRun>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public Task<PerformanceTestRun?> RunAsync(string environmentId, Guid runId, CancellationToken ct = default) => Get<PerformanceTestRun>($"{Base}/runs/{runId}?{Env(environmentId)}", ct);

    public async Task<List<PerformanceTestRun>> RunsAsync(string environmentId, string? definitionId, CancellationToken ct = default) =>
        await Get<List<PerformanceTestRun>>($"{Base}/runs?{Env(environmentId)}{(definitionId is null ? "" : "&definitionId=" + Uri.EscapeDataString(definitionId))}", ct) ?? [];

    public async Task<PerformanceTestRun?> CancelAsync(string environmentId, Guid runId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync($"{Base}/runs/{runId}/cancel?{Env(environmentId)}", null, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<PerformanceTestRun>(Json, ct) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    public async Task<List<PerformanceBaseline>> BaselinesAsync(string environmentId, string? definitionId, CancellationToken ct = default) =>
        await Get<List<PerformanceBaseline>>($"{Base}/baselines?{Env(environmentId)}{(definitionId is null ? "" : "&definitionId=" + Uri.EscapeDataString(definitionId))}", ct) ?? [];

    public async Task<PerformanceBaselinePromotionResult> PromoteAsync(string environmentId, PerformanceBaselinePromotion request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.SendJsonForEnvironmentAsync(HttpMethod.Post, $"{Base}/baselines?{Env(environmentId)}", request, Json, environmentId, ct);
            return await response.Content.ReadFromJsonAsync<PerformanceBaselinePromotionResult>(Json, ct) ?? new(null, null, "No answer.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return new(null, null, BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public Task<PerformanceBaselineDecisionResult> ProposeBaselineAsync(string environmentId, PerformanceBaselineProposal request, CancellationToken ct = default) =>
        Decide($"{Base}/baselines/proposals?{Env(environmentId)}", request, environmentId, ct);

    public Task<PerformanceBaselineDecisionResult> ApproveBaselineAsync(string environmentId, string baselineId, string? note, CancellationToken ct = default) =>
        Decide($"{Base}/baselines/{Uri.EscapeDataString(baselineId)}/approve?{Env(environmentId)}", new PerformanceBaselineDecision { Reason = note }, environmentId, ct);

    public Task<PerformanceBaselineDecisionResult> RejectBaselineAsync(string environmentId, string baselineId, string reason, CancellationToken ct = default) =>
        Decide($"{Base}/baselines/{Uri.EscapeDataString(baselineId)}/reject?{Env(environmentId)}", new PerformanceBaselineDecision { Reason = reason }, environmentId, ct);

    private async Task<PerformanceBaselineDecisionResult> Decide<TBody>(string url, TBody body, string environmentId, CancellationToken ct)
    {
        try
        {
            using var response = await http.SendJsonForEnvironmentAsync(HttpMethod.Post, url, body, Json, environmentId, ct);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                return new(null, null, "You do not have permission to decide baselines (configuration write permission).");
            return await response.Content.ReadFromJsonAsync<PerformanceBaselineDecisionResult>(Json, ct) ?? new(null, null, "No answer.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return new(null, null, BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    private static string RegressionQuery(string environmentId, string baselineId, IReadOnlyCollection<Guid> runs) =>
        $"{Env(environmentId)}&baselineId={Uri.EscapeDataString(baselineId)}{(runs.Count == 0 ? "" : "&runs=" + string.Join(",", runs))}";

    public async Task<PerformanceApiResult<PerformanceRegressionReport>> RegressionAsync(string environmentId, string baselineId, IReadOnlyCollection<Guid> runs, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"{Base}/regression?{RegressionQuery(environmentId, baselineId, runs)}", ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceRegressionReport>.Ok((await response.Content.ReadFromJsonAsync<PerformanceRegressionReport>(Json, ct))!)
                : PerformanceApiResult<PerformanceRegressionReport>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceRegressionReport>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public async Task<PerformanceApiResult<byte[]>> RegressionExportAsync(string environmentId, string baselineId, IReadOnlyCollection<Guid> runs, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"{Base}/regression/export?{RegressionQuery(environmentId, baselineId, runs)}", ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<byte[]>.Ok(await response.Content.ReadAsByteArrayAsync(ct)) : PerformanceApiResult<byte[]>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return PerformanceApiResult<byte[]>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public Task<PerformanceTrend?> TrendsAsync(string environmentId, string definitionId, string? baselineId, CancellationToken ct = default) =>
        Get<PerformanceTrend>($"{Base}/trends?{Env(environmentId)}&definitionId={Uri.EscapeDataString(definitionId)}{(baselineId is null ? "" : "&baselineId=" + Uri.EscapeDataString(baselineId))}", ct);

    public async Task<string?> DeleteDefinitionAsync(string environmentId, string definitionId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.SendForEnvironmentAsync(HttpMethod.Delete, $"{Base}/definitions/{Uri.EscapeDataString(definitionId)}?{Env(environmentId)}", null, environmentId, ct);
            if (response.IsSuccessStatusCode) return null;
            return response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized ? "You do not have permission to delete load tests." : await Message(response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return BackendRequestClassifier.FromException("Performance test request", ex).UserMessage; }
    }

    public async Task<string?> DeleteRunAsync(string environmentId, Guid runId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.SendJsonForEnvironmentAsync(HttpMethod.Post, $"{Base}/runs/{runId}/delete?{Env(environmentId)}", new PerformanceRunDeletion { Confirm = 1 }, Json, environmentId, ct);
            if (response.IsSuccessStatusCode) return null;
            return response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized ? "You do not have permission to delete runs." : await Message(response, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return BackendRequestClassifier.FromException("Performance test request", ex).UserMessage; }
    }

    public Task<PerformanceRunComparison?> CompareAsync(string environmentId, Guid current, Guid? reference, string? baselineId, CancellationToken ct = default) =>
        Get<PerformanceRunComparison>($"{Base}/compare?{Env(environmentId)}&current={current}{(reference is { } r ? "&reference=" + r : "")}{(baselineId is null ? "" : "&baselineId=" + Uri.EscapeDataString(baselineId))}", ct);

    public async Task<PerformanceApiResult<PerformanceTrialResult>> TrialAsync(string environmentId, PerformanceTrialRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/trial?{Env(environmentId)}", request, Json, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<PerformanceTrialResult>.Ok((await response.Content.ReadFromJsonAsync<PerformanceTrialResult>(Json, ct))!)
                : PerformanceApiResult<PerformanceTrialResult>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<PerformanceTrialResult>.Fail(BackendRequestClassifier.FromException("Validation request", ex).UserMessage); }
    }

    public async Task<List<ScenarioSourceSnapshot>> ScenarioSourcesAsync(string environmentId, CancellationToken ct = default) =>
        await Get<List<ScenarioSourceSnapshot>>($"{Base}/scenario-sources?{Env(environmentId)}", ct) ?? [];

    public Task<ScenarioContractCatalog?> ScenarioContractsAsync(string environmentId, Guid snapshotId, CancellationToken ct = default) =>
        Get<ScenarioContractCatalog>($"{Base}/scenario-contracts?{Env(environmentId)}&snapshotId={snapshotId}", ct);

    public Task<BirkNext.LocalHttpsProxy.EndpointObservationHistoryView?> ObservationHistoryAsync(string environmentId, string targetUrl, CancellationToken ct = default) =>
        Get<BirkNext.LocalHttpsProxy.EndpointObservationHistoryView>($"api/endpoint-discovery/history?{Env(environmentId)}&targetUrl={Uri.EscapeDataString(targetUrl)}", ct);

    public async Task<bool> ImportObservationBaselineAsync(string environmentId, string host, IReadOnlyList<BirkNext.LocalHttpsProxy.ObservedNetworkEndpoint> observations, CancellationToken ct = default) =>
        (await PostJson<BirkNext.LocalHttpsProxy.EndpointDiscoveryRunSummary?>($"api/endpoint-discovery/baseline?{Env(environmentId)}",
            new BirkNext.LocalHttpsProxy.EndpointObservationBaselineRequest(host, observations), ct)).Value is not null;

    private static string Target(PerformanceTestDefinition d) =>
        $"targetOrigin={Uri.EscapeDataString(d.TargetOrigin)}&environmentType={Uri.EscapeDataString(d.EnvironmentType)}&environmentName={Uri.EscapeDataString(d.EnvironmentName)}";

    public Task<PerformanceApiResult<BirkNext.Integrations.SetupProfilePreview>> PreviewSetupAsync(string environmentId, PerformanceTestDefinition target, BirkNext.Integrations.SetupProfileRequest request, CancellationToken ct = default) =>
        PostJson<BirkNext.Integrations.SetupProfilePreview>($"{Base}/setup-profile/preview?{Env(environmentId)}&{Target(target)}", request, ct);

    public Task<PerformanceApiResult<BirkNext.Integrations.SetupApplyResult>> ApplySetupAsync(string environmentId, PerformanceTestDefinition target, BirkNext.Integrations.SetupApplyRequest request, CancellationToken ct = default) =>
        PostJson<BirkNext.Integrations.SetupApplyResult>($"{Base}/setup-profile/apply?{Env(environmentId)}&{Target(target)}", request, ct);

    public async Task<PerformanceApiResult<BirkNext.Integrations.SetupProfileExport>> ExportSetupAsync(string? environmentId, string? definitionId, BirkNext.Integrations.SetupProfileFormat format, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync(environmentId is null ? $"{Base}/setup-profile/example"
                : $"{Base}/setup-profile/export?{Env(environmentId)}&format={format}{(definitionId is null ? "" : "&definitionId=" + Uri.EscapeDataString(definitionId))}", ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<BirkNext.Integrations.SetupProfileExport>.Ok((await response.Content.ReadFromJsonAsync<BirkNext.Integrations.SetupProfileExport>(Json, ct))!)
                : PerformanceApiResult<BirkNext.Integrations.SetupProfileExport>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<BirkNext.Integrations.SetupProfileExport>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    private async Task<PerformanceApiResult<T>> PostJson<T>(string url, object body, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(url, body, Json, ct);
            return response.IsSuccessStatusCode ? PerformanceApiResult<T>.Ok((await response.Content.ReadFromJsonAsync<T>(Json, ct))!) : PerformanceApiResult<T>.Fail(await Message(response, ct));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return PerformanceApiResult<T>.Fail(BackendRequestClassifier.FromException("Performance test request", ex).UserMessage); }
    }

    public BackendRequestError? LastReadError { get; private set; }

    private async Task<T?> Get<T>(string url, CancellationToken ct)
    {
        try
        {
            var value = await http.GetFromJsonAsync<T>(url, Json, ct);
            LastReadError = null;
            return value;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            // The route template only: never the query string (environment id, run ids).
            LastReadError = BackendRequestClassifier.FromException("Performance tests", ex, "GET " + url.Split('?')[0], ct);
            return default;
        }
    }

    private static async Task<string> Message(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        try { if (JsonDocument.Parse(text).RootElement is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("message", out var m)) return m.GetString() ?? text; }
        catch (JsonException) { }
        return string.IsNullOrWhiteSpace(text) ? $"The request failed (HTTP {(int)response.StatusCode})." : text.Trim('"');
    }

    private sealed record BlockedBody(string? Message, List<string>? Blockers);
}
