using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.ProjectImport;

namespace BirkNext.Web.Services.ProjectImport;

/// <summary>
/// Project Sources (2026-12-09): each project's sources and the folder of their ZIP files (System Settings → Target Environments → Project), and
/// one ZIP of that folder read for an import. The backend only reads the folder; the archive then goes through the ordinary import preview.
/// </summary>
public interface IProjectSourcesApiService
{
    Task<IReadOnlyList<ProjectSourcesView>> AllAsync(CancellationToken ct = default);
    Task<(ProjectSourcesView? View, string? Error)> SaveAsync(ProjectSourcesDefinition project, CancellationToken ct = default);
    /// <summary>2026-12-09: the seeded sources that were removed come back as shipped.</summary>
    Task<(ProjectSourcesView? View, string? Error)> RestoreSeedAsync(string key, CancellationToken ct = default) => Task.FromResult<(ProjectSourcesView?, string?)>((null, "Not available."));
    /// <summary>2026-12-09: «Reset to default»: the project becomes BirkNext's seed again.</summary>
    Task<(ProjectSourcesView? View, string? Error)> ResetSeedAsync(string key, CancellationToken ct = default) => Task.FromResult<(ProjectSourcesView?, string?)>((null, "Not available."));
    /// <summary>The ZIP file's bytes from the project's folder, or why it cannot be read.</summary>
    Task<(byte[]? Bytes, string? Error)> ReadArchiveAsync(string key, string fileName, CancellationToken ct = default);
    /// <summary>2026-12-09: folder names for «Browse…» (the drives when <paramref name="path"/> is null).</summary>
    Task<(ProjectSourcesFolderListing? Listing, string? Error)> BrowseAsync(string? path, CancellationToken ct = default);
}

public sealed class ProjectSourcesApiService(HttpClient http) : IProjectSourcesApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<ProjectSourcesView>> AllAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<List<ProjectSourcesView>>("api/project-sources", Json, ct) ?? []; }
        catch (Exception e) when (e is HttpRequestException or JsonException or NotSupportedException) { return []; }
    }

    public async Task<(ProjectSourcesView? View, string? Error)> SaveAsync(ProjectSourcesDefinition project, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync($"api/project-sources/{Uri.EscapeDataString(project.Key)}", new SaveProjectSourcesRequest(project), Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<ProjectSourcesView>(Json, ct), null);
            return (null, await MessageAsync(response, "The project sources were not saved.", ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return (null, "BirkNext did not answer. Try again."); }
    }

    public Task<(ProjectSourcesView? View, string? Error)> RestoreSeedAsync(string key, CancellationToken ct = default) => PostSeedAsync(key, "restore-seed", ct);

    public Task<(ProjectSourcesView? View, string? Error)> ResetSeedAsync(string key, CancellationToken ct = default) => PostSeedAsync(key, "reset-seed", ct);

    private async Task<(ProjectSourcesView? View, string? Error)> PostSeedAsync(string key, string action, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsync($"api/project-sources/{Uri.EscapeDataString(key)}/{action}", null, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<ProjectSourcesView>(Json, ct), null);
            return (null, await MessageAsync(response, "The seeded sources were not restored.", ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return (null, "BirkNext did not answer. Try again."); }
    }

    public async Task<(byte[]? Bytes, string? Error)> ReadArchiveAsync(string key, string fileName, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync($"api/project-sources/{Uri.EscapeDataString(key)}/archive?file={Uri.EscapeDataString(fileName)}", ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadAsByteArrayAsync(ct), null);
            return (null, await MessageAsync(response, $"{fileName} could not be read.", ct));
        }
        catch (Exception e) when ((e is HttpRequestException or TaskCanceledException) && !ct.IsCancellationRequested) { return (null, $"{fileName} could not be read: BirkNext did not answer."); }
    }

    public async Task<(ProjectSourcesFolderListing? Listing, string? Error)> BrowseAsync(string? path, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync("api/project-sources/browse" + (path is { Length: > 0 } ? "?path=" + Uri.EscapeDataString(path) : ""), ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<ProjectSourcesFolderListing>(Json, ct), null);
            return (null, await MessageAsync(response, "The folders could not be listed.", ct));
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException) { return (null, "BirkNext did not answer. Try again."); }
    }

    private static async Task<string> MessageAsync(HttpResponseMessage response, string fallback, CancellationToken ct)
    {
        try { return (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } text ? text : fallback; }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return fallback; }
    }
}
