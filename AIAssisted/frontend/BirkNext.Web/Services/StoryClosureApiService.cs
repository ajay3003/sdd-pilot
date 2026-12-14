using System.Net.Http.Json;
using BirkNext.StoryClosure;

namespace BirkNext.Web.Services;

/// <summary>Story closure check (Change Traceability › Story closure check): the read-only check, the «scope limited» confirmation and the
/// Teknisk testing cases. Every method returns its result or a plain error; it never throws for a failed request.</summary>
public interface IStoryClosureApiService
{
    Task<(StoryClosureResult? Result, string? Error)> CheckAsync(StoryClosureRequest request, CancellationToken ct = default);
    Task<string?> SetScopeAsync(int workItemId, bool limited, CancellationToken ct = default);
    Task<(StoryClosureCreateCasesResult? Result, string? Error)> CreateCasesAsync(StoryClosureCreateCasesRequest request, CancellationToken ct = default);
}

public sealed class StoryClosureApiService(HttpClient client) : IStoryClosureApiService
{
    public async Task<(StoryClosureResult? Result, string? Error)> CheckAsync(StoryClosureRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await client.PostAsJsonAsync("api/story-closure/check", request, ct);
            if (!response.IsSuccessStatusCode) return (null, await ErrorAsync(response, "The story could not be checked"));
            return (await response.Content.ReadFromJsonAsync<StoryClosureResult>(cancellationToken: ct), null);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        {
            return (null, BackendRequestClassifier.FromException("Story closure check", e, "POST api/story-closure/check").UserMessage);
        }
    }

    public async Task<string?> SetScopeAsync(int workItemId, bool limited, CancellationToken ct = default)
    {
        try
        {
            using var response = await client.PostAsJsonAsync("api/story-closure/scope", new StoryClosureScopeRequest { WorkItemId = workItemId, Limited = limited }, ct);
            return response.IsSuccessStatusCode ? null : await ErrorAsync(response, "The scope could not be saved");
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        {
            return BackendRequestClassifier.FromException("Story closure scope", e, "POST api/story-closure/scope").UserMessage;
        }
    }

    public async Task<(StoryClosureCreateCasesResult? Result, string? Error)> CreateCasesAsync(StoryClosureCreateCasesRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await client.PostAsJsonAsync("api/story-closure/test-cases", request, ct);
            if (!response.IsSuccessStatusCode) return (null, await ErrorAsync(response, "The test cases could not be created"));
            return (await response.Content.ReadFromJsonAsync<StoryClosureCreateCasesResult>(cancellationToken: ct), null);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        {
            return (null, BackendRequestClassifier.FromException("Story closure test cases", e, "POST api/story-closure/test-cases").UserMessage);
        }
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response, string what)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            if (doc.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } message) return message;
        }
        catch (System.Text.Json.JsonException) { }
        return (int)response.StatusCode is 401 or 403 ? $"{what}: you may not change this here." : $"{what} (HTTP {(int)response.StatusCode}).";
    }
}
