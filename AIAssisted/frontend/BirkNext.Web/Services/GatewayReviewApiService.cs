using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.GatewayReview;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14: Gateway Review. Reads (GET) the gateway's routes from the stored source snapshot; POST checks/run is the tester-started live
/// check (safe GET calls, never production; the backend refuses on its own); POST testplans/record writes results onto testplan cases.
/// </summary>
public interface IGatewayReviewApiService
{
    Task<GatewayReviewSources> SourcesAsync(CancellationToken ct = default);
    Task<(GatewayReviewResult? Result, string? Error)> ReviewAsync(string environmentId, Guid? snapshotId, CancellationToken ct = default);
    Task<(GatewayCheckRun? Run, string? Error)> RunAsync(GatewayCheckRunRequest request, CancellationToken ct = default);
    Task<GatewayCheckRun?> LatestAsync(string environmentId, CancellationToken ct = default);
    Task<(GatewayCheckedView? View, string? Error)> TestplansAsync(string environmentId, string? projectKey, string? runId, CancellationToken ct = default);
    Task<(List<ReviewCaseWrite>? Writes, string? Error)> RecordAsync(string projectKey, string runId, CancellationToken ct = default);
}

public sealed class GatewayReviewApiService(HttpClient http) : IGatewayReviewApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Base = "api/gateway-review";

    public async Task<GatewayReviewSources> SourcesAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<GatewayReviewSources>($"{Base}/sources", Json, ct) ?? new(true, [], null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(true, [], null); }
    }

    public async Task<(GatewayReviewResult? Result, string? Error)> ReviewAsync(string environmentId, Guid? snapshotId, CancellationToken ct = default)
    {
        try
        {
            var url = $"{Base}?environmentId={Uri.EscapeDataString(environmentId)}{(snapshotId is { } id ? $"&snapshotId={id}" : "")}";
            using var response = await http.GetAsync(url, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<GatewayReviewResult>(Json, ct), null);
            return (null, await MessageAsync(response, "The gateway could not be read", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Gateway Review", e, "GET " + Base, ct).UserMessage); }
    }

    public async Task<(GatewayCheckRun? Run, string? Error)> RunAsync(GatewayCheckRunRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/checks/run", request, Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<GatewayCheckRun>(Json, ct), null);
            return (null, await MessageAsync(response, "The checks could not start", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Gateway Review", e, "POST " + Base + "/checks/run", ct).UserMessage); }
    }

    public async Task<GatewayCheckRun?> LatestAsync(string environmentId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"{Base}/checks/latest?environmentId={Uri.EscapeDataString(environmentId)}", ct);
            return response.StatusCode == System.Net.HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<GatewayCheckRun>(Json, ct) : null;
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return null; }
    }

    public async Task<(GatewayCheckedView? View, string? Error)> TestplansAsync(string environmentId, string? projectKey, string? runId, CancellationToken ct = default)
    {
        try
        {
            var url = $"{Base}/testplans?environmentId={Uri.EscapeDataString(environmentId)}{(projectKey is { Length: > 0 } p ? $"&projectKey={Uri.EscapeDataString(p)}" : "")}{(runId is { Length: > 0 } r ? $"&runId={Uri.EscapeDataString(r)}" : "")}";
            using var response = await http.GetAsync(url, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<GatewayCheckedView>(Json, ct), null);
            return (null, await MessageAsync(response, "The testplans could not be read", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Gateway Review", e, "GET " + Base + "/testplans", ct).UserMessage); }
    }

    public async Task<(List<ReviewCaseWrite>? Writes, string? Error)> RecordAsync(string projectKey, string runId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/testplans/record", new GatewayRecordRequest(projectKey, runId), Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<List<ReviewCaseWrite>>(Json, ct), null);
            return (null, await MessageAsync(response, "Nothing was recorded", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Gateway Review", e, "POST " + Base + "/testplans/record", ct).UserMessage); }
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response, string what, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        try { if (JsonDocument.Parse(text).RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } message) return message; } catch (JsonException) { }
        return text is { Length: > 0 and < 300 } && !text.TrimStart().StartsWith('<') && !text.TrimStart().StartsWith('{') ? text.Trim('"') : $"{what} (HTTP {(int)response.StatusCode}).";
    }
}
