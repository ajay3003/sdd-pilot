using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>2026-12-06: Local Tester trust (backend api/local-tester-trust): the System Settings switch and the registration of the selected Target
/// Environment from a test page. The backend decides; this client only carries the request.</summary>
public interface ILocalTesterTrustApiService
{
    Task<LocalTesterTrustSettings?> SettingsAsync(CancellationToken ct = default);
    Task<(LocalTesterTrustSettings? Settings, string? Error)> UpdateAsync(bool enabled, IReadOnlyList<string> environmentTypes, CancellationToken ct = default);
    Task<LocalTesterTrustRegistration?> RegisterAsync(FrontendAnalysisProfile profile, CancellationToken ct = default);
}

public sealed record LocalTesterTrustEnvironment(string EnvironmentId, string DisplayName, string EnvironmentType, string? TargetUrl, DateTimeOffset At);
public sealed record LocalTesterTrustSettings(bool Enabled, IReadOnlyList<string> EnvironmentTypes, bool ModeActive, string ModeDescription, IReadOnlyList<LocalTesterTrustEnvironment> Environments);
public sealed record LocalTesterTrustRegistration(bool Trusted, string Detail);

public sealed class LocalTesterTrustApiService(HttpClient http) : ILocalTesterTrustApiService
{
    public static readonly IReadOnlyList<string> AllowedTypes = ["Local", "Development", "Test", "QA"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<LocalTesterTrustSettings?> SettingsAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<LocalTesterTrustSettings>("api/local-tester-trust/settings", Json, ct); }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException) { return null; }
    }

    public async Task<(LocalTesterTrustSettings? Settings, string? Error)> UpdateAsync(bool enabled, IReadOnlyList<string> environmentTypes, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync("api/local-tester-trust/settings", new { enabled, environmentTypes }, Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<LocalTesterTrustSettings>(Json, ct), null);
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or NotSupportedException) { }
            return (null, message ?? $"The backend refused the change (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException) { return (null, "The backend could not be reached."); }
    }

    public async Task<LocalTesterTrustRegistration?> RegisterAsync(FrontendAnalysisProfile profile, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/local-tester-trust/environments", new
            {
                environmentId = profile.Id, displayName = string.IsNullOrWhiteSpace(profile.Name) ? profile.Id : profile.Name,
                environmentType = profile.EnvironmentType.ToString(), targetUrl = profile.TargetUrl,
            }, Json, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<LocalTesterTrustRegistration>(Json, ct) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException) { return null; }
    }
}
