using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.InfrastructureReview;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14: Infrastructure Review. Everything reads the stored Source Analysis snapshot (no environment is called): the review is a POST only
/// because the page sends this browser's Target Environments; GET testplans seeds «Infrastruktur røyktest i QA» (add-missing only) and lists it.
/// </summary>
public interface IInfrastructureReviewApiService
{
    Task<InfraReviewSources> SourcesAsync(CancellationToken ct = default);
    Task<(InfraReviewResult? Result, string? Error)> ReviewAsync(InfraReviewRequest request, CancellationToken ct = default);
    /// <param name="snapshotId">2026-12-15: the snapshot the page reviews; its Terraform seeds «Infrastruktur røyktest i QA» when the project's own
    /// import has none (the Terraform is often a separate import).</param>
    Task<(InfraTestplansView? View, string? Error)> TestplansAsync(string? projectKey, CancellationToken ct = default, Guid? snapshotId = null);
}

public sealed class InfrastructureReviewApiService(HttpClient http) : IInfrastructureReviewApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Base = "api/infrastructure-review";

    public async Task<InfraReviewSources> SourcesAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<InfraReviewSources>($"{Base}/sources", Json, ct) ?? new(true, [], null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(true, [], null); }
    }

    public async Task<(InfraReviewResult? Result, string? Error)> ReviewAsync(InfraReviewRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(Base, request, Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<InfraReviewResult>(Json, ct), null);
            return (null, await MessageAsync(response, "The infrastructure could not be read", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Infrastructure Review", e, "POST " + Base, ct).UserMessage); }
    }

    public async Task<(InfraTestplansView? View, string? Error)> TestplansAsync(string? projectKey, CancellationToken ct = default, Guid? snapshotId = null)
    {
        try
        {
            var url = $"{Base}/testplans{(projectKey is { Length: > 0 } p ? $"?projectKey={Uri.EscapeDataString(p)}" : "")}"
                + (snapshotId is { } id ? $"{(projectKey is { Length: > 0 } ? "&" : "?")}snapshotId={id}" : "");
            using var response = await http.GetAsync(url, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<InfraTestplansView>(Json, ct), null);
            return (null, await MessageAsync(response, "The testplans could not be read", ct));
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException("Infrastructure Review", e, "GET " + Base + "/testplans", ct).UserMessage); }
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response, string what, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        try { if (JsonDocument.Parse(text).RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } message) return message; } catch (JsonException) { }
        return text is { Length: > 0 and < 300 } && !text.TrimStart().StartsWith('<') && !text.TrimStart().StartsWith('{') ? text.Trim('"') : $"{what} (HTTP {(int)response.StatusCode}).";
    }
}
