using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.DeliveryReporting;
using BirkNext.SourceControl;

namespace BirkNext.Web.Services;

/// <summary>
/// GitHub (2026-12-15), read-only: the connection (a PAT is sent on save only and never read back), validation, owner/repository/branch lists,
/// Delivery Reporting import, Change Traceability and Actions runs. Every GitHub call happens in the backend.
/// </summary>
public interface IGitHubApiService
{
    Task<(GitHubConnectionView? Connection, string? Error)> ConnectionAsync(CancellationToken ct = default);
    Task<(GitHubConnectionView? Connection, string? Error)> SaveConnectionAsync(GitHubConnectionRequest request, CancellationToken ct = default);
    Task<string?> DeleteConnectionAsync(CancellationToken ct = default);
    Task<GitHubValidationResult> ValidateAsync(CancellationToken ct = default);
    Task<GitHubList<GitHubOwnerItem>> OwnersAsync(CancellationToken ct = default);
    Task<GitHubList<GitHubRepositoryItem>> RepositoriesAsync(string owner, CancellationToken ct = default);
    Task<GitHubList<GitHubBranchItem>> BranchesAsync(string owner, string repository, CancellationToken ct = default);
    Task<AzureDevOpsResolveResult> ResolveAsync(GitHubResolveRequest request, CancellationToken ct = default);
    Task<(DeliveryImportPreview? Preview, string? Note, string? Error)> PreviewAsync(GitHubResolveRequest request, CancellationToken ct = default);
    Task<GitHubTraceabilityReport> TraceAsync(GitHubTraceabilityRequest request, CancellationToken ct = default);
    Task<GitHubActionsRunsResult> RunsAsync(string? repository, string? branch, int max = 50, CancellationToken ct = default);
}

public sealed class GitHubApiService(HttpClient http) : IGitHubApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private const string Unreachable = "BirkNext's service could not be reached. Try again.";

    private sealed record PreviewResponse(DeliveryImportPreview? Preview, string? Note);

    private static bool Failure(Exception e) => e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException;

    private static async Task<string> MessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if ((int)response.StatusCode is 401 or 403) return "You do not have permission to change these settings.";
        try { return (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString() ?? $"The request failed (HTTP {(int)response.StatusCode})."; }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or NotSupportedException) { return $"The request failed (HTTP {(int)response.StatusCode})."; }
    }

    public async Task<(GitHubConnectionView? Connection, string? Error)> ConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.GetAsync("api/github/connection", ct);
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent) return (null, null);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<GitHubConnectionView>(Json, ct), null) : (null, await MessageAsync(response, ct));
        }
        catch (Exception e) when (Failure(e)) { return (null, Unreachable); }
    }

    public async Task<(GitHubConnectionView? Connection, string? Error)> SaveConnectionAsync(GitHubConnectionRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync("api/github/connection", request, Json, ct);
            return response.IsSuccessStatusCode ? (await response.Content.ReadFromJsonAsync<GitHubConnectionView>(Json, ct), null) : (null, await MessageAsync(response, ct));
        }
        catch (Exception e) when (Failure(e)) { return (null, Unreachable); }
    }

    public async Task<string?> DeleteConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.DeleteAsync("api/github/connection", ct);
            return response.IsSuccessStatusCode ? null : await MessageAsync(response, ct);
        }
        catch (Exception e) when (Failure(e)) { return Unreachable; }
    }

    public async Task<GitHubValidationResult> ValidateAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync("api/github/connection/validate", null, ct);
            return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<GitHubValidationResult>(Json, ct) is { } r ? r
                : new(false, "Failed", await MessageAsync(response, ct), GitHubCredentialSource.GitCredentialManager);
        }
        catch (Exception e) when (Failure(e)) { return new(false, "Failed", Unreachable, GitHubCredentialSource.GitCredentialManager); }
    }

    private async Task<GitHubList<T>> ListAsync<T>(string url, CancellationToken ct)
    {
        try { return await http.GetFromJsonAsync<GitHubList<T>>(url, Json, ct) ?? new([], "Empty answer."); }
        catch (Exception e) when (Failure(e)) { return new([], Unreachable); }
    }

    public Task<GitHubList<GitHubOwnerItem>> OwnersAsync(CancellationToken ct = default) => ListAsync<GitHubOwnerItem>("api/github/owners", ct);

    public Task<GitHubList<GitHubRepositoryItem>> RepositoriesAsync(string owner, CancellationToken ct = default) =>
        ListAsync<GitHubRepositoryItem>($"api/github/repositories?owner={Uri.EscapeDataString(owner)}", ct);

    public Task<GitHubList<GitHubBranchItem>> BranchesAsync(string owner, string repository, CancellationToken ct = default) =>
        ListAsync<GitHubBranchItem>($"api/github/branches?owner={Uri.EscapeDataString(owner)}&repository={Uri.EscapeDataString(repository)}", ct);

    public async Task<AzureDevOpsResolveResult> ResolveAsync(GitHubResolveRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/delivery-reporting/github/resolve", request, Json, ct);
            return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<AzureDevOpsResolveResult>(Json, ct) is { } r ? r : new(null, null, await MessageAsync(response, ct));
        }
        catch (Exception e) when (Failure(e)) { return new(null, null, Unreachable); }
    }

    public async Task<(DeliveryImportPreview? Preview, string? Note, string? Error)> PreviewAsync(GitHubResolveRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/delivery-reporting/github/preview", request, Json, ct);
            if (!response.IsSuccessStatusCode) return (null, null, await MessageAsync(response, ct));
            var body = await response.Content.ReadFromJsonAsync<PreviewResponse>(Json, ct);
            return (body?.Preview, body?.Note, body?.Preview is null ? "Empty answer." : null);
        }
        catch (Exception e) when (Failure(e)) { return (null, null, Unreachable); }
    }

    public async Task<GitHubTraceabilityReport> TraceAsync(GitHubTraceabilityRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/implementation-traceability/github/fetch", request, Json, ct);
            return response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<GitHubTraceabilityReport>(Json, ct) is { } r ? r
                : new GitHubTraceabilityReport { Error = await MessageAsync(response, ct) };
        }
        catch (Exception e) when (Failure(e)) { return new GitHubTraceabilityReport { Error = Unreachable }; }
    }

    public async Task<GitHubActionsRunsResult> RunsAsync(string? repository, string? branch, int max = 50, CancellationToken ct = default)
    {
        var url = $"api/github/actions/runs?max={max}" + (string.IsNullOrWhiteSpace(repository) ? "" : $"&repository={Uri.EscapeDataString(repository)}")
            + (string.IsNullOrWhiteSpace(branch) ? "" : $"&branch={Uri.EscapeDataString(branch)}");
        try { return await http.GetFromJsonAsync<GitHubActionsRunsResult>(url, Json, ct) ?? new("", "", branch, [], "Empty answer."); }
        catch (Exception e) when (Failure(e)) { return new("", "", branch, [], Unreachable); }
    }
}

/// <summary>2026-12-15: whether the GitHub parts of a page show — Feature Visibility «GitHub» is on AND the project's code is on GitHub
/// (System Settings › Source control & work items › GitHub). Optional services: a host without them (a component test) answers false.</summary>
public static class GitHubCodeProvider
{
    public const string AzureDevOpsOnlyTip = "This project's code is on GitHub. GitHub has no equivalent, so this feature keeps working with Azure DevOps only.";

    public static async Task<bool> ActiveAsync(IServiceProvider services)
    {
        if (services.GetService(typeof(FeatureVisibilityService)) is not FeatureVisibilityService { GitHub: true }
            || services.GetService(typeof(ISourceControlSettingsApiService)) is not ISourceControlSettingsApiService sourceControl) return false;
        return (await sourceControl.StatusAsync()).Status?.CodeProvider == SourceControlProvider.GitHub;
    }
}
