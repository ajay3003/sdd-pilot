using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.Dependencies;

namespace BirkNext.Web.Services;

/// <summary>
/// Client for the backend Dependency Review. Source review: reviews Source Analysis snapshots (one primary + explicitly included related
/// snapshots) — Dependency Review uploads no source; nothing is written to a repository and Renovate is never run; simulations use synthetic
/// candidate versions only. Dependency health: runs over a stored inventory
/// (no source upload); stored runs are returned exactly as recorded and a refresh creates a new run.
/// </summary>
public interface IDependencyReviewApiService
{
    /// <summary>Source Analysis snapshots of the environment and, for a chosen primary, its related-source candidates. Reads only.</summary>
    /// <summary>Source Analysis snapshots and, for a chosen scope, its related-source candidates, newer snapshots and problems (read-only).</summary>
    Task<ReviewSourceOptions> SourceScopeAsync(string environmentId, ReviewSourceScopeRequest? scope, CancellationToken ct = default);
    /// <summary>Reviews exactly the selected snapshots; a config override is optional and replaces that repository's in-repository configuration.</summary>
    Task<(DependencyReviewResult? Result, string? Error)> RunSourceAsync(SourceDependencyReviewRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<DependencyReviewRunSummary>> HistoryAsync(CancellationToken ct = default);
    Task<DependencyReviewResult?> GetAsync(Guid runId, CancellationToken ct = default);
    /// <summary>2026-12-08: what an update of one package could affect (modules, connections, test cases to run). Null when it could not be read.</summary>
    Task<PackageImpact?> PackageImpactAsync(Guid runId, string package, string? projectKey, CancellationToken ct = default) => Task.FromResult<PackageImpact?>(null);
    /// <summary>2026-12-08 «Rule check» of one repository (summary, findings, linked testplan cases). Null when it could not be read.</summary>
    Task<RuleCheckReport?> RuleCheckAsync(Guid runId, string repository, string? projectKey, CancellationToken ct = default) => Task.FromResult<RuleCheckReport?>(null);
    /// <summary>2026-12-08 (gap #7): public API changes of the run's published packages since the previous import of their source.</summary>
    Task<PublicApiChangeReport?> ApiChangesAsync(Guid runId, CancellationToken ct = default) => Task.FromResult<PublicApiChangeReport?>(null);
    /// <summary>2026-12-08 «Rule check»: every synthetic scenario for one declared package. Null when it could not be read.</summary>
    Task<List<PolicySimulation>?> RuleCheckPackageAsync(Guid runId, string repository, string package, string? file, CancellationToken ct = default) => Task.FromResult<List<PolicySimulation>?>(null);
    /// <summary>2026-12-08 (#5): attaches the rule-check answer to a linked case; returns the refreshed report, or the reason it could not.</summary>
    Task<(RuleCheckReport? Report, string? Error)> AttachRuleCheckAsync(Guid runId, RuleCheckAttachRequest request, CancellationToken ct = default) =>
        Task.FromResult<(RuleCheckReport?, string?)>((null, "Not available."));
    /// <summary>2026-12-08 «files only»: attaches a Renovate log's facts to a linked case; returns the refreshed report, or the reason it could not.</summary>
    Task<(RuleCheckReport? Report, string? Error)> AttachRenovateLogAsync(Guid runId, RenovateLogAttachRequest request, CancellationToken ct = default) =>
        Task.FromResult<(RuleCheckReport?, string?)>((null, "Not available."));
    Task<(PolicySimulation? Simulation, string? Error)> SimulateAsync(PolicySimulationRequest request, CancellationToken ct = default);

    // ── 2026-12-08 package descriptions: a local copy of nuget.org, refreshed only on request (System Settings → Package descriptions) ──
    Task<List<PackageInfo>?> PackageInfosAsync(CancellationToken ct = default) => Task.FromResult<List<PackageInfo>?>(null);
    Task<(PackageInfoResult? Result, string? Error)> RefreshPackageInfoAsync(string packageId, Guid? runId, CancellationToken ct = default) =>
        Task.FromResult<(PackageInfoResult?, string?)>((null, "Not available."));
    Task<(PackageInfoRefreshAllResult? Result, string? Error)> RefreshAllPackageInfoAsync(Guid runId, bool staleOnly, CancellationToken ct = default) =>
        Task.FromResult<(PackageInfoRefreshAllResult?, string?)>((null, "Not available."));
    Task<PackageInfoOverview?> PackageInfoSettingsAsync(CancellationToken ct = default) => Task.FromResult<PackageInfoOverview?>(null);
    Task<(PackageInfoOverview? Overview, string? Error)> SavePackageInfoSettingsAsync(PackageInfoSettings settings, CancellationToken ct = default) =>
        Task.FromResult<(PackageInfoOverview?, string?)>((null, "Not available."));
    Task<PackageInfoConnection?> CheckPackageInfoConnectionAsync(CancellationToken ct = default) => Task.FromResult<PackageInfoConnection?>(null);
    Task<(PackageInfoRefreshAllResult? Result, string? Error)> RefreshStoredPackageInfoAsync(CancellationToken ct = default) =>
        Task.FromResult<(PackageInfoRefreshAllResult?, string?)>((null, "Not available."));
    Task<(int? Removed, string? Error)> ClearPackageInfoAsync(CancellationToken ct = default) => Task.FromResult<(int?, string?)>((null, "Not available."));

    Task<IReadOnlyList<InventorySummary>> InventoriesAsync(CancellationToken ct = default);
    /// <summary>Uploads an SBOM or lock file; the result carries the validation and, only when valid, the stored inventory.</summary>
    Task<InventoryImportResult> ImportInventoryAsync(string fileName, Stream content, SbomRole role, string? environment, string? name, CancellationToken ct = default);
    Task<InventoryImportResult> CaptureDeployedAsync(DeployedCaptureRequest request, CancellationToken ct = default);
    Task<(DependencyHealthRun? Run, string? Error)> RunHealthAsync(DependencyHealthRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<DependencyHealthRunSummary>> HealthHistoryAsync(CancellationToken ct = default);
    Task<DependencyHealthRun?> GetHealthAsync(Guid runId, CancellationToken ct = default);
    Task<(DependencyHealthRun? Run, string? Error)> RefreshHealthAsync(Guid runId, CancellationToken ct = default);
    /// <summary>SBOM / lock-file candidates in the given Source Analysis snapshots, by file name (read-only; nothing is imported).</summary>
    Task<SbomCandidateScan> SbomCandidatesAsync(string environmentId, IReadOnlyList<Guid> snapshotIds, CancellationToken ct = default) => Task.FromResult(new SbomCandidateScan());
}

public sealed class DependencyReviewApiService(HttpClient http) : IDependencyReviewApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ReviewSourceOptions> SourceScopeAsync(string environmentId, ReviewSourceScopeRequest? scope, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<ReviewSourceOptions>($"api/dependency-review/source-scope?environmentId={Uri.EscapeDataString(environmentId)}{ReviewSourceQuery.Of(scope)}", Json, ct) ?? new();

    public async Task<(DependencyReviewResult? Result, string? Error)> RunSourceAsync(SourceDependencyReviewRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/dependency-review/source-runs", request, Json, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) return (null, (await response.Content.ReadAsStringAsync(ct)).Trim('"'));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DependencyReviewResult>(Json, ct), null);
    }

    public async Task<IReadOnlyList<DependencyReviewRunSummary>> HistoryAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<DependencyReviewRunSummary>>("api/dependency-review/runs", Json, ct) ?? [];

    public async Task<DependencyReviewResult?> GetAsync(Guid runId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/dependency-review/runs/{runId}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DependencyReviewResult>(Json, ct);
    }

    public async Task<PackageImpact?> PackageImpactAsync(Guid runId, string package, string? projectKey, CancellationToken ct = default)
    {
        var url = $"api/dependency-review/runs/{runId}/package-impact?package={Uri.EscapeDataString(package)}"
            + (string.IsNullOrWhiteSpace(projectKey) ? "" : $"&projectKey={Uri.EscapeDataString(projectKey)}");
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<PackageImpact>(Json, ct);
    }

    public async Task<List<PackageInfo>?> PackageInfosAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("api/dependency-review/package-info", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<List<PackageInfo>>(Json, ct) : null;
    }

    public async Task<(PackageInfoResult? Result, string? Error)> RefreshPackageInfoAsync(string packageId, Guid? runId, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/dependency-review/package-info/refresh", new PackageInfoRefreshRequest(packageId, runId), Json, ct);
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<PackageInfoResult>(Json, ct), null) : (null, await ErrorText(response, ct));
    }

    public async Task<(PackageInfoRefreshAllResult? Result, string? Error)> RefreshAllPackageInfoAsync(Guid runId, bool staleOnly, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/dependency-review/runs/{runId}/package-info/refresh-all?staleOnly={(staleOnly ? "true" : "false")}", null, ct);
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<PackageInfoRefreshAllResult>(Json, ct), null) : (null, await ErrorText(response, ct));
    }

    public async Task<PackageInfoOverview?> PackageInfoSettingsAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("api/dependency-review/package-info/settings", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<PackageInfoOverview>(Json, ct) : null;
    }

    public async Task<(PackageInfoOverview? Overview, string? Error)> SavePackageInfoSettingsAsync(PackageInfoSettings settings, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync("api/dependency-review/package-info/settings", settings, Json, ct);
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<PackageInfoOverview>(Json, ct), null) : (null, await ErrorText(response, ct));
    }

    public async Task<PackageInfoConnection?> CheckPackageInfoConnectionAsync(CancellationToken ct = default)
    {
        using var response = await http.PostAsync("api/dependency-review/package-info/connection", null, ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<PackageInfoConnection>(Json, ct) : null;
    }

    public async Task<(PackageInfoRefreshAllResult? Result, string? Error)> RefreshStoredPackageInfoAsync(CancellationToken ct = default)
    {
        using var response = await http.PostAsync("api/dependency-review/package-info/refresh-stored", null, ct);
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<PackageInfoRefreshAllResult>(Json, ct), null) : (null, await ErrorText(response, ct));
    }

    public async Task<(int? Removed, string? Error)> ClearPackageInfoAsync(CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync("api/dependency-review/package-info", ct);
        return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<int>(Json, ct), null) : (null, await ErrorText(response, ct));
    }

    private static async Task<string> ErrorText(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden) return "You do not have permission to change this.";
        var text = await response.Content.ReadAsStringAsync(ct);
        return string.IsNullOrWhiteSpace(text) || text.Length > 300 ? $"The server answered HTTP {(int)response.StatusCode}." : text.Trim('"');
    }

    public async Task<PublicApiChangeReport?> ApiChangesAsync(Guid runId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/dependency-review/runs/{runId}/api-changes", ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<PublicApiChangeReport>(Json, ct);
    }

    public async Task<RuleCheckReport?> RuleCheckAsync(Guid runId, string repository, string? projectKey, CancellationToken ct = default)
    {
        var url = $"api/dependency-review/runs/{runId}/rule-check?repository={Uri.EscapeDataString(repository)}"
            + (string.IsNullOrWhiteSpace(projectKey) ? "" : $"&projectKey={Uri.EscapeDataString(projectKey)}");
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<RuleCheckReport>(Json, ct);
    }

    public async Task<(RuleCheckReport? Report, string? Error)> AttachRuleCheckAsync(Guid runId, RuleCheckAttachRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/dependency-review/runs/{runId}/rule-check/attach", request, Json, ct);
        if (!response.IsSuccessStatusCode) return (null, (await response.Content.ReadAsStringAsync(ct)).Trim('"') is { Length: > 0 } why ? why : "The answer could not be attached.");
        return (await response.Content.ReadFromJsonAsync<RuleCheckReport>(Json, ct), null);
    }

    public async Task<(RuleCheckReport? Report, string? Error)> AttachRenovateLogAsync(Guid runId, RenovateLogAttachRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/dependency-review/runs/{runId}/rule-check/attach-log", request, Json, ct);
        if (!response.IsSuccessStatusCode) return (null, (await response.Content.ReadAsStringAsync(ct)).Trim('"') is { Length: > 0 } why ? why : "The log facts could not be attached.");
        return (await response.Content.ReadFromJsonAsync<RuleCheckReport>(Json, ct), null);
    }

    public async Task<List<PolicySimulation>?> RuleCheckPackageAsync(Guid runId, string repository, string package, string? file, CancellationToken ct = default)
    {
        var url = $"api/dependency-review/runs/{runId}/rule-check/package?repository={Uri.EscapeDataString(repository)}&package={Uri.EscapeDataString(package)}"
            + (file is null ? "" : $"&file={Uri.EscapeDataString(file)}");
        using var response = await http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode) return null;
        return await response.Content.ReadFromJsonAsync<List<PolicySimulation>>(Json, ct);
    }

    public async Task<(PolicySimulation? Simulation, string? Error)> SimulateAsync(PolicySimulationRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/dependency-review/simulate", request, Json, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) return (null, (await response.Content.ReadAsStringAsync(ct)).Trim('"'));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PolicySimulation>(Json, ct), null);
    }
    public async Task<IReadOnlyList<InventorySummary>> InventoriesAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<InventorySummary>>("api/dependency-review/inventories", Json, ct) ?? [];

    public async Task<InventoryImportResult> ImportInventoryAsync(string fileName, Stream content, SbomRole role, string? environment, string? name, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        var part = new StreamContent(content);
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(fileName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? "application/xml" : "application/json");
        form.Add(part, "document", fileName);
        form.Add(new StringContent(role.ToString()), "role");
        form.Add(new StringContent(environment ?? ""), "environment");
        form.Add(new StringContent(name ?? ""), "name");
        using var response = await http.PostAsync("api/dependency-review/inventories/import", form, ct);
        return await ImportResultAsync(response, ct);
    }

    public async Task<InventoryImportResult> CaptureDeployedAsync(DeployedCaptureRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/dependency-review/inventories/deployed", request, Json, ct);
        return await ImportResultAsync(response, ct);
    }

    private static async Task<InventoryImportResult> ImportResultAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) return new InventoryImportResult(null, null, (await response.Content.ReadAsStringAsync(ct)).Trim('"'));
        if (response.StatusCode != System.Net.HttpStatusCode.UnprocessableEntity) response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<InventoryImportResult>(Json, ct) ?? new InventoryImportResult(null, null, "Empty response.");
    }

    public async Task<(DependencyHealthRun? Run, string? Error)> RunHealthAsync(DependencyHealthRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/dependency-review/health", request, Json, ct);
        return await HealthAsync(response, ct);
    }

    public async Task<IReadOnlyList<DependencyHealthRunSummary>> HealthHistoryAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<DependencyHealthRunSummary>>("api/dependency-review/health", Json, ct) ?? [];

    public async Task<DependencyHealthRun?> GetHealthAsync(Guid runId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/dependency-review/health/{runId}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<DependencyHealthRun>(Json, ct);
    }

    public async Task<(DependencyHealthRun? Run, string? Error)> RefreshHealthAsync(Guid runId, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/dependency-review/health/{runId}/refresh", null, ct);
        return await HealthAsync(response, ct);
    }

    public async Task<SbomCandidateScan> SbomCandidatesAsync(string environmentId, IReadOnlyList<Guid> snapshotIds, CancellationToken ct = default) =>
        snapshotIds.Count == 0 ? new SbomCandidateScan()
        : await http.GetFromJsonAsync<SbomCandidateScan>($"api/dependency-review/sbom-candidates?environmentId={Uri.EscapeDataString(environmentId)}{string.Concat(snapshotIds.Select(id => $"&snapshot={id:D}"))}", Json, ct) ?? new();

    private static async Task<(DependencyHealthRun?, string?)> HealthAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest) return (null, (await response.Content.ReadAsStringAsync(ct)).Trim('"'));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DependencyHealthRun>(Json, ct), null);
    }
}
