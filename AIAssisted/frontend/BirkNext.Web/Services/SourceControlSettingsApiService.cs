using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.SourceControl;

namespace BirkNext.Web.Services;

/// <summary>
/// System Settings › Azure DevOps › Connection › «Work items and code» (2026-12-15): what the shared connection resolves to and its defaults
/// (connection, project, default repository, default branch). Local only; no token is sent or received here.
/// </summary>
public interface ISourceControlSettingsApiService
{
    Task<(SourceControlStatus? Status, string? Error)> StatusAsync(CancellationToken ct = default);
    Task<(SourceControlStatus? Status, string? Error)> SaveDefaultsAsync(SourceControlDefaults defaults, CancellationToken ct = default);
    /// <summary>2026-12-15: where this project's code lives (GitHub needs a saved GitHub connection). Changes nothing else.</summary>
    Task<(SourceControlStatus? Status, string? Error)> SetCodeProviderAsync(SourceControlProvider provider, CancellationToken ct = default) =>
        Task.FromResult<(SourceControlStatus?, string?)>((null, "Not supported."));
}

public sealed class SourceControlSettingsApiService(HttpClient http) : ISourceControlSettingsApiService
{
    private const string Base = "api/source-control";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public Task<(SourceControlStatus?, string?)> StatusAsync(CancellationToken ct = default) => Send(() => http.GetAsync($"{Base}/status", ct), ct);

    public Task<(SourceControlStatus?, string?)> SaveDefaultsAsync(SourceControlDefaults defaults, CancellationToken ct = default) =>
        Send(() => http.PutAsJsonAsync($"{Base}/defaults", defaults, Json, ct), ct);

    public Task<(SourceControlStatus?, string?)> SetCodeProviderAsync(SourceControlProvider provider, CancellationToken ct = default) =>
        Send(() => http.PutAsJsonAsync($"{Base}/code-provider", new { provider }, Json, ct), ct);

    private static async Task<(SourceControlStatus?, string?)> Send(Func<Task<HttpResponseMessage>> call, CancellationToken ct)
    {
        try
        {
            using var response = await call();
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<SourceControlStatus>(Json, ct), null);
            if ((int)response.StatusCode is 401 or 403) return (null, "You do not have permission to change these settings.");
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
            return (null, message ?? $"The request failed (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return (null, "BirkNext's service could not be reached. Try again.");
        }
    }
}
