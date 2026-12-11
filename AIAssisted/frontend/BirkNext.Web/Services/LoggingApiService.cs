using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.Logging;

namespace BirkNext.Web.Services;

/// <summary>2026-12-11: System Settings → Logging (<c>api/logging</c>): log levels, the live log and the last unattended login trace. Never throws.</summary>
public interface ILoggingApiService
{
    Task<LoggingSettings?> SettingsAsync(CancellationToken ct = default);
    /// <summary>The settings in force after saving, or the reason they were not saved.</summary>
    Task<(LoggingSettings? Settings, string? Error)> SaveAsync(LoggingSettings settings, CancellationToken ct = default);
    Task<LogEntriesPage?> EntriesAsync(string? minLevel, string? area, string? search, long after, CancellationToken ct = default);
    Task<bool> ClearAsync(CancellationToken ct = default);
    /// <summary>The stored log: entries, oldest entry, retention, entries not stored. Null when BirkNext did not answer.</summary>
    Task<LogStoreStats?> StatsAsync(CancellationToken ct = default);
    /// <summary>Deletes stored entries older than the retention period now; the number deleted, or null.</summary>
    Task<int?> DeleteExpiredAsync(CancellationToken ct = default);
    /// <summary>«Delete all logs»: the number of stored entries deleted, and a message when not all could be deleted.</summary>
    Task<(int Deleted, string? Message)> DeleteAllAsync(CancellationToken ct = default);
    Task<UnattendedLoginTraceView?> UnattendedTraceAsync(CancellationToken ct = default);
    /// <summary>A trace screenshot as a data: address for an &lt;img&gt; (read through the same client, so the local session applies), or null.</summary>
    Task<string?> ImageAsync(string name, CancellationToken ct = default);
}

public sealed class LoggingApiService(HttpClient http) : ILoggingApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<LoggingSettings?> SettingsAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<LoggingSettings>("api/logging/settings", Json, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return null; }
    }

    public async Task<(LoggingSettings? Settings, string? Error)> SaveAsync(LoggingSettings settings, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync("api/logging/settings", settings, Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<LoggingSettings>(Json, ct), null);
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).TryGetProperty("message", out var m) ? m.GetString() : null; }
            catch (Exception e) when (e is JsonException or NotSupportedException) { }
            return (null, message ?? "The log levels were not saved: BirkNext did not accept them.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return (null, "BirkNext did not answer. Nothing was changed."); }
    }

    public async Task<LogEntriesPage?> EntriesAsync(string? minLevel, string? area, string? search, long after, CancellationToken ct = default)
    {
        var query = string.Join("&", new[]
        {
            string.IsNullOrWhiteSpace(minLevel) ? null : $"minLevel={Uri.EscapeDataString(minLevel)}",
            string.IsNullOrWhiteSpace(area) ? null : $"area={Uri.EscapeDataString(area)}",
            string.IsNullOrWhiteSpace(search) ? null : $"search={Uri.EscapeDataString(search)}",
            after > 0 ? $"after={after}" : null,
        }.OfType<string>());
        try { return await http.GetFromJsonAsync<LogEntriesPage>($"api/logging/entries{(query.Length > 0 ? "?" + query : "")}", Json, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return null; }
    }

    public async Task<bool> ClearAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync("api/logging/entries/clear", null, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    public async Task<LogStoreStats?> StatsAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<LogStoreStats>("api/logging/stats", Json, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return null; }
    }

    public async Task<int?> DeleteExpiredAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync("api/logging/entries/delete-expired", null, ct);
            if (!response.IsSuccessStatusCode) return null;
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            return body.TryGetProperty("deleted", out var d) && d.TryGetInt32(out var n) ? n : 0;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return null; }
    }

    public async Task<(int Deleted, string? Message)> DeleteAllAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync("api/logging/entries/clear", null, ct);
            if (!response.IsSuccessStatusCode) return (0, "BirkNext did not delete the logs.");
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct);
            var deleted = body.TryGetProperty("deleted", out var d) && d.TryGetInt32(out var n) ? n : 0;
            return (deleted, body.TryGetProperty("message", out var m) ? m.GetString() : null);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return (0, "BirkNext did not answer. Nothing was deleted."); }
    }

    public async Task<UnattendedLoginTraceView?> UnattendedTraceAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<UnattendedLoginTraceView>("api/logging/unattended-trace", Json, ct); }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException or NotSupportedException) { return null; }
    }

    public async Task<string?> ImageAsync(string name, CancellationToken ct = default)
    {
        if (!UnattendedTraceFiles.IsImageName(name)) return null;
        try { return "data:image/png;base64," + Convert.ToBase64String(await http.GetByteArrayAsync($"api/logging/unattended-trace/image/{Uri.EscapeDataString(name)}", ct)); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }
}
