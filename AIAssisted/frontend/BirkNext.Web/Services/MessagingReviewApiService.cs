using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.MessagingReview;
using BirkNext.TestPlanning;

namespace BirkNext.Web.Services;

/// <summary>Messaging Review's calls. Reads are GETs; the only writes are «Run stand-in checks» (in-process in the backend, never QA or a real
/// broker) and «Record in testplans» (results on testplan cases).</summary>
public interface IMessagingReviewApiService
{
    Task<MessagingReviewSources> SourcesAsync(CancellationToken ct = default);
    Task<(MessagingReviewResult? Result, string? Error)> ReviewAsync(Guid? snapshotId, CancellationToken ct = default);
    Task<MessagingReviewComparison?> ChangesAsync(Guid snapshotId, CancellationToken ct = default);
    Task<MessagingCheckRun?> LatestChecksAsync(Guid snapshotId, CancellationToken ct = default);
    Task<(MessagingCheckRun? Run, string? Error)> RunChecksAsync(Guid snapshotId, CancellationToken ct = default);
    Task<(MessagingTestplansView? View, string? Error)> TestplansAsync(Guid? snapshotId, string? projectKey, CancellationToken ct = default);
    Task<(List<ReviewCaseWrite>? Writes, string? Error)> RecordAsync(Guid snapshotId, string projectKey, CancellationToken ct = default);
}

public sealed class MessagingReviewApiService(HttpClient http) : IMessagingReviewApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Tool = "Messaging Review";

    private static async Task<string?> MessageOf(HttpResponseMessage response, string fallback, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        try { if (text.Length > 0 && JsonDocument.Parse(text).RootElement.TryGetProperty("message", out var m)) return m.GetString(); } catch (JsonException) { }
        return text.Length is > 0 and < 300 ? text : $"{fallback} (HTTP {(int)response.StatusCode}).";
    }

    public async Task<MessagingReviewSources> SourcesAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<MessagingReviewSources>("api/messaging-review/sources", Json, ct) ?? new(true, [], null, null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(true, [], null, null); }
    }

    public async Task<(MessagingReviewResult? Result, string? Error)> ReviewAsync(Guid? snapshotId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/messaging-review{(snapshotId is { } id ? $"?snapshotId={id}" : "")}", ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<MessagingReviewResult>(Json, ct), null)
                : (null, await MessageOf(response, "The review could not be loaded", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException(Tool, e, "GET api/messaging-review", ct).UserMessage); }
    }

    public async Task<MessagingReviewComparison?> ChangesAsync(Guid snapshotId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/messaging-review/changes?snapshotId={snapshotId}", ct);
            return response.StatusCode == System.Net.HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<MessagingReviewComparison>(Json, ct) : null;
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return null; }
    }

    public async Task<MessagingCheckRun?> LatestChecksAsync(Guid snapshotId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/messaging-review/checks?snapshotId={snapshotId}", ct);
            return response.StatusCode == System.Net.HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<MessagingCheckRun>(Json, ct) : null;
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return null; }
    }

    public async Task<(MessagingCheckRun? Run, string? Error)> RunChecksAsync(Guid snapshotId, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync($"api/messaging-review/checks/run?snapshotId={snapshotId}", null, ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<MessagingCheckRun>(Json, ct), null)
                : (null, await MessageOf(response, "The stand-in checks did not run", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException(Tool, e, "POST api/messaging-review/checks/run", ct).UserMessage); }
    }

    public async Task<(MessagingTestplansView? View, string? Error)> TestplansAsync(Guid? snapshotId, string? projectKey, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/messaging-review/testplans?projectKey={Uri.EscapeDataString(projectKey ?? "")}{(snapshotId is { } id ? $"&snapshotId={id}" : "")}", ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<MessagingTestplansView>(Json, ct), null)
                : (null, await MessageOf(response, "The testplans could not be read", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException(Tool, e, "GET api/messaging-review/testplans", ct).UserMessage); }
    }

    public async Task<(List<ReviewCaseWrite>? Writes, string? Error)> RecordAsync(Guid snapshotId, string projectKey, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/messaging-review/testplans/record", new MessagingRecordRequest(projectKey, null, snapshotId), Json, ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<List<ReviewCaseWrite>>(Json, ct), null)
                : (null, await MessageOf(response, "Nothing was recorded", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException(Tool, e, "POST api/messaging-review/testplans/record", ct).UserMessage); }
    }
}
