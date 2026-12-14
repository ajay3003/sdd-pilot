using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.Resilience;

namespace BirkNext.Web.Services;

/// <summary>2026-12-14 (Resilience overview): the two reads of the page (GET only): the snapshots it can choose, and one snapshot's layers.</summary>
public interface IResilienceReviewApiService
{
    Task<(ResilienceReviewSources? Sources, string? Error)> SourcesAsync(CancellationToken ct = default);
    Task<(ResilienceReviewResult? Result, string? Error)> ReviewAsync(Guid? snapshotId, CancellationToken ct = default);
}

public sealed class ResilienceReviewApiService(HttpClient http) : IResilienceReviewApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public async Task<(ResilienceReviewSources? Sources, string? Error)> SourcesAsync(CancellationToken ct = default)
    {
        try { return (await http.GetFromJsonAsync<ResilienceReviewSources>("api/resilience-review/sources", Json, ct), null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Resilience", e, "GET api/resilience-review/sources", ct).UserMessage); }
    }

    public async Task<(ResilienceReviewResult? Result, string? Error)> ReviewAsync(Guid? snapshotId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/resilience-review{(snapshotId is { } id ? $"?snapshotId={id}" : "")}", ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<ResilienceReviewResult>(Json, ct), null);
            var text = await response.Content.ReadAsStringAsync(ct);
            try { if (JsonDocument.Parse(text).RootElement.TryGetProperty("message", out var m)) return (null, m.GetString()); } catch (JsonException) { }
            return (null, $"The overview could not be loaded (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Resilience", e, "GET api/resilience-review", ct).UserMessage); }
    }
}
