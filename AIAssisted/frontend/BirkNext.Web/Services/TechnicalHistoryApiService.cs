using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.ApiReview;
using BirkNext.TechnicalHistory;

namespace BirkNext.Web.Services;

/// <summary>Server-side technical run history (API Quality Review) and the follow-up of findings. Runs are stored once and never changed.</summary>
public interface ITechnicalHistoryApiService
{
    Task<(StoredApiReviewRun? Run, string? Error)> StoreApiReviewRunAsync(string? projectKey, string environmentId, ApiReviewReport report, CancellationToken ct = default);
    Task<(IReadOnlyList<StoredApiReviewRun>? Runs, string? Error)> ApiReviewRunsAsync(string? environmentId, string? projectKey, CancellationToken ct = default);
    Task<(ApiReviewReport? Report, string? Error)> ApiReviewReportAsync(Guid runId, CancellationToken ct = default);
    Task<(IReadOnlyList<TechnicalFinding>? Findings, string? Error)> FindingsAsync(string projectKey, CancellationToken ct = default);
    Task<(TechnicalFinding? Finding, string? Error)> TrackAsync(TrackTechnicalFindingRequest request, CancellationToken ct = default);
    Task<(TechnicalFinding? Finding, string? Error)> UpdateAsync(string projectKey, Guid id, UpdateTechnicalFindingRequest request, CancellationToken ct = default);
    /// <summary>Stores a finished Frontend Quality Review, safe fuzzing or authorization run on the server (append-only, idempotent).</summary>
    Task<(StoredTechnicalReviewRun? Run, string? Error)> StoreReviewRunAsync(StoreTechnicalReviewRunRequest request, CancellationToken ct = default) =>
        Task.FromResult<(StoredTechnicalReviewRun?, string?)>((null, "Not available."));
    Task<(IReadOnlyList<StoredTechnicalReviewRun>? Runs, string? Error)> ReviewRunsAsync(string? kind, string? environmentId, string? projectKey, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<StoredTechnicalReviewRun>?, string?)>((null, "Not available."));
    /// <summary>The stored report JSON of a specialist review (another project's run is not found).</summary>
    Task<(string? Json, string? Error)> ReviewRunReportAsync(Guid runId, string? projectKey, CancellationToken ct = default) =>
        Task.FromResult<(string?, string?)>((null, "Not available."));
    /// <summary>Follow up a failed stage of a composite integration suite run.</summary>
    Task<(TechnicalFinding? Finding, string? Error)> TrackStageAsync(TrackStageFindingRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TechnicalFinding?, string?)>((null, "Not available."));
    /// <summary>2026-12-10: «Testplans checked by API review» — the project's plans with cases proved by review checks, judged against the latest
    /// stored run of the environment.</summary>
    /// <summary>2026-12-11: the project's testplans a tool runs automatically (Performance Test Review → Automated testplans).</summary>
    Task<(List<BirkNext.TestPlanning.ToolTestPlanView>? Plans, string? Error)> ToolTestPlansAsync(string tool, string? projectKey, CancellationToken ct = default) =>
        Task.FromResult<(List<BirkNext.TestPlanning.ToolTestPlanView>?, string?)>((null, "Not available."));
    Task<(BirkNext.TestPlanning.ApiReviewCheckedView? View, string? Error)> ApiReviewCheckedAsync(string? environmentId, string? projectKey, CancellationToken ct = default) =>
        Task.FromResult<(BirkNext.TestPlanning.ApiReviewCheckedView?, string?)>((null, "Not available."));
    /// <summary>2026-12-11: Frontend Quality Review → Automated testplans → «Record in testplan» (POST): the page's verdicts from the latest run.</summary>
    Task<(List<BirkNext.TestPlanning.ReviewCaseWrite>? Writes, string? Error)> RecordFrontendQualityAsync(BirkNext.TestPlanning.FrontendQualityRecordRequest request, CancellationToken ct = default) =>
        Task.FromResult<(List<BirkNext.TestPlanning.ReviewCaseWrite>?, string?)>((null, "Not available."));
}

public sealed class TechnicalHistoryApiService(HttpClient http) : ITechnicalHistoryApiService
{
    private const string Base = "api/technical-history";
    // Web defaults: enums travel as numbers, as the API reads and writes them (a string enum here made every status change a 400).
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string E(string v) => Uri.EscapeDataString(v);

    public Task<(StoredApiReviewRun?, string?)> StoreApiReviewRunAsync(string? projectKey, string environmentId, ApiReviewReport report, CancellationToken ct = default) =>
        Send<StoredApiReviewRun>(() => http.PostAsJsonAsync($"{Base}/api-review-runs", new StoreApiReviewRunRequest(projectKey, environmentId, report), Json, ct), "The run could not be stored", ct);

    public Task<(IReadOnlyList<StoredApiReviewRun>?, string?)> ApiReviewRunsAsync(string? environmentId, string? projectKey, CancellationToken ct = default) =>
        Send<IReadOnlyList<StoredApiReviewRun>>(() => http.GetAsync($"{Base}/api-review-runs?environmentId={E(environmentId ?? "")}&projectKey={E(projectKey ?? "")}", ct), "Stored runs could not be read", ct);

    public Task<(ApiReviewReport?, string?)> ApiReviewReportAsync(Guid runId, CancellationToken ct = default) =>
        Send<ApiReviewReport>(() => http.GetAsync($"{Base}/api-review-runs/{runId:D}", ct), "The stored run could not be read", ct);

    public Task<(List<BirkNext.TestPlanning.ToolTestPlanView>?, string?)> ToolTestPlansAsync(string tool, string? projectKey, CancellationToken ct = default) =>
        Send<List<BirkNext.TestPlanning.ToolTestPlanView>>(() => http.GetAsync($"{Base}/tool-testplans?tool={E(tool)}&projectKey={E(projectKey ?? "")}", ct), "The automated testplans could not be read", ct);
    public Task<(List<BirkNext.TestPlanning.ReviewCaseWrite>?, string?)> RecordFrontendQualityAsync(BirkNext.TestPlanning.FrontendQualityRecordRequest request, CancellationToken ct = default) =>
        Send<List<BirkNext.TestPlanning.ReviewCaseWrite>>(() => http.PostAsJsonAsync("api/frontend-quality/testplans/record", request, Json, ct), "The results could not be recorded", ct);
    public Task<(BirkNext.TestPlanning.ApiReviewCheckedView?, string?)> ApiReviewCheckedAsync(string? environmentId, string? projectKey, CancellationToken ct = default) =>
        Send<BirkNext.TestPlanning.ApiReviewCheckedView>(() => http.GetAsync($"{Base}/api-review-checked?environmentId={E(environmentId ?? "")}&projectKey={E(projectKey ?? "")}", ct),
            "The testplans checked by API review could not be read", ct);

    public Task<(IReadOnlyList<TechnicalFinding>?, string?)> FindingsAsync(string projectKey, CancellationToken ct = default) =>
        Send<IReadOnlyList<TechnicalFinding>>(() => http.GetAsync($"{Base}/findings?projectKey={E(projectKey)}", ct), "Finding follow-ups could not be read", ct);

    public Task<(TechnicalFinding?, string?)> TrackAsync(TrackTechnicalFindingRequest request, CancellationToken ct = default) =>
        Send<TechnicalFinding>(() => http.PostAsJsonAsync($"{Base}/findings", request, Json, ct), "The follow-up could not be started", ct);

    public Task<(TechnicalFinding?, string?)> UpdateAsync(string projectKey, Guid id, UpdateTechnicalFindingRequest request, CancellationToken ct = default) =>
        Send<TechnicalFinding>(() => http.PostAsJsonAsync($"{Base}/findings/{id:D}?projectKey={E(projectKey)}", request, Json, ct), "The follow-up was not saved", ct);

    public Task<(StoredTechnicalReviewRun?, string?)> StoreReviewRunAsync(StoreTechnicalReviewRunRequest request, CancellationToken ct = default) =>
        Send<StoredTechnicalReviewRun>(() => http.PostAsJsonAsync($"{Base}/review-runs", request, Json, ct), "The review could not be stored on the server", ct);

    public Task<(IReadOnlyList<StoredTechnicalReviewRun>?, string?)> ReviewRunsAsync(string? kind, string? environmentId, string? projectKey, CancellationToken ct = default) =>
        Send<IReadOnlyList<StoredTechnicalReviewRun>>(() => http.GetAsync($"{Base}/review-runs?kind={E(kind ?? "")}&environmentId={E(environmentId ?? "")}&projectKey={E(projectKey ?? "")}", ct),
            "Stored reviews could not be read", ct);

    public async Task<(string?, string?)> ReviewRunReportAsync(Guid runId, string? projectKey, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"{Base}/review-runs/{runId:D}/report?projectKey={E(projectKey ?? "")}", ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadAsStringAsync(ct), null) : (null, $"The stored review could not be read (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (null, "The stored review could not be read: the backend could not be reached."); }
    }

    public Task<(TechnicalFinding?, string?)> TrackStageAsync(TrackStageFindingRequest request, CancellationToken ct = default) =>
        Send<TechnicalFinding>(() => http.PostAsJsonAsync($"{Base}/findings/stage", request, Json, ct), "The follow-up could not be started", ct);

    private static async Task<(T?, string?)> Send<T>(Func<Task<HttpResponseMessage>> call, string prefix, CancellationToken ct)
    {
        try
        {
            using var response = await call();
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<T>(Json, ct), null);
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).TryGetProperty("message", out var m) ? m.GetString() : null; } catch (JsonException) { }
            return (default, message ?? $"{prefix} (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return (default, $"{prefix}: the backend could not be reached."); }
    }
}
