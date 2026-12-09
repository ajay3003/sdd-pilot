using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.Seeding;

namespace BirkNext.Web.Services;

/// <summary>2026-12-09 (shared seed engine): every set BirkNext seeded and the two actions every set offers (<c>api/seeds</c>).</summary>
public interface ISeedsApiService
{
    Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct = default);
    Task<(SeedActionResult? Result, string? Error)> RunAsync(string source, string key, SeedAction action, SeedScope scope, CancellationToken ct = default);
    /// <summary>Applies every application seed the open project's import is recognised as (once; a delete stays deleted). Never throws.</summary>
    Task<IReadOnlyDictionary<string, int>> EnsureAsync(SeedScope scope, CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, int>>(new Dictionary<string, int>());
}

public sealed class SeedsApiService(HttpClient http) : ISeedsApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The scope of a page: the open project and the Target Environment it looks at.</summary>
    public static SeedScope For(string? projectKey, BirkNext.Web.Models.FrontendAnalysisProfile? profile) =>
        new(string.IsNullOrWhiteSpace(projectKey) ? null : projectKey, profile?.Id, profile?.EnvironmentType.ToString());

    public static string Query(SeedScope scope) => string.Join("&", new[]
    {
        scope.ProjectKey is { Length: > 0 } p ? $"projectKey={Uri.EscapeDataString(p)}" : null,
        scope.EnvironmentId is { Length: > 0 } e ? $"environmentId={Uri.EscapeDataString(e)}" : null,
        scope.EnvironmentType is { Length: > 0 } t ? $"environmentType={Uri.EscapeDataString(t)}" : null,
    }.OfType<string>());

    public async Task<IReadOnlyList<SeedSet>> SetsAsync(SeedScope scope, CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<List<SeedSet>>($"api/seeds?{Query(scope)}", Json, ct) ?? []; }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return []; }
    }

    public async Task<IReadOnlyDictionary<string, int>> EnsureAsync(SeedScope scope, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync($"api/seeds/ensure?{Query(scope)}", null, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Dictionary<string, int>>(Json, ct) ?? [] : new Dictionary<string, int>();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return new Dictionary<string, int>(); }
    }

    public async Task<(SeedActionResult? Result, string? Error)> RunAsync(string source, string key, SeedAction action, SeedScope scope, CancellationToken ct = default)
    {
        var verb = action == SeedAction.RestoreMissing ? "restore-missing" : "reset-to-default";
        try
        {
            using var response = await http.PostAsync($"api/seeds/{Uri.EscapeDataString(source)}/{Uri.EscapeDataString(key)}/{verb}?{Query(scope)}", null, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<SeedActionResult>(Json, ct), null);
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).TryGetProperty("message", out var m) ? m.GetString() : null; }
            catch (Exception e) when (e is JsonException or NotSupportedException) { }
            return (null, message ?? "Nothing was changed: BirkNext did not accept it.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return (null, "BirkNext did not answer. Nothing was changed."); }
    }
}
