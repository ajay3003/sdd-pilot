using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.FindingDecisions;

namespace BirkNext.Web.Services;

/// <summary>2026-12-12: accept / dismiss decisions on Dependency Review and Pipeline Review findings (api/finding-decisions).</summary>
public interface IFindingDecisionApiService
{
    /// <summary>The stored decisions of one tool and project; null (with a message) when they could not be read.</summary>
    Task<(List<FindingDecisionRecordView>? Decisions, string? Error)> ListAsync(string tool, string scope, CancellationToken ct = default);
    Task<(FindingDecisionRecordView? Decision, string? Error)> DecideAsync(FindingDecisionRequest request, CancellationToken ct = default);
    /// <summary>Removes the decision; null when done, otherwise why not.</summary>
    Task<string?> UndoAsync(FindingDecisionUndoRequest request, CancellationToken ct = default);
}

public sealed class FindingDecisionApiService(HttpClient http) : IFindingDecisionApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<(List<FindingDecisionRecordView>? Decisions, string? Error)> ListAsync(string tool, string scope, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/finding-decisions?tool={Uri.EscapeDataString(tool)}&scope={Uri.EscapeDataString(scope)}", ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<List<FindingDecisionRecordView>>(Json, ct) ?? [], null)
                : (null, await Message(response, "The decisions could not be read", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Finding decisions", e, "GET api/finding-decisions", ct).UserMessage); }
    }

    public async Task<(FindingDecisionRecordView? Decision, string? Error)> DecideAsync(FindingDecisionRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/finding-decisions", request, Json, ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<FindingDecisionRecordView>(Json, ct), null)
                : (null, await Message(response, "The decision was not saved", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Finding decisions", e, "POST api/finding-decisions", ct).UserMessage); }
    }

    public async Task<string?> UndoAsync(FindingDecisionUndoRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/finding-decisions/undo", request, Json, ct);
            return response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await Message(response, "The decision was not undone", ct);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return BackendRequestClassifier.FromException("Finding decisions", e, "POST api/finding-decisions/undo", ct).UserMessage; }
    }

    private static async Task<string> Message(HttpResponseMessage response, string what, CancellationToken ct)
    {
        if (response.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
            return $"{what}: you do not have permission to change review decisions here.";
        var text = await response.Content.ReadAsStringAsync(ct);
        try { if (JsonDocument.Parse(text).RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } message) return $"{what}: {message}"; }
        catch (JsonException) { }
        return $"{what} (HTTP {(int)response.StatusCode}).";
    }
}
