using System.Net;
using System.Net.Http.Json;
using BirkNext.CriticalE2E;

namespace BirkNext.Web.Services;

/// <summary>Journey recording (2026-12-04): start/stop a recording in the active environment, list recordings, make read-only draft flows.</summary>
public interface IObservedJourneyApiService
{
    Task<List<ObservedJourneySummary>> ListAsync(CancellationToken ct = default);
    Task<ObservedJourney?> GetAsync(string id, CancellationToken ct = default);
    /// <summary>The environment's active recording, or null when nothing is recording.</summary>
    Task<ObservedJourney?> CurrentAsync(string profileId, CancellationToken ct = default);
    Task<ObservedJourneySummary> StartAsync(ObservedJourneyStartRequest request, CancellationToken ct = default);
    Task<ObservedJourneySummary> StopAsync(ObservedJourneyStopRequest request, CancellationToken ct = default);
    Task<ObservedJourneyDraftResult> CreateDraftsAsync(string id, ObservedJourneyDraftRequest request, CancellationToken ct = default);
    Task DeleteAsync(string id, CancellationToken ct = default);
    /// <summary>Adds a check (the picked element is visible, or shows its text) to the active recording.</summary>
    Task<ObservedJourneyEvent> AddCheckAsync(ObservedJourneyCheckRequest request, CancellationToken ct = default);
}

public sealed class ObservedJourneyApiService(HttpClient http) : IObservedJourneyApiService
{
    private const string Base = "api/ui-test-automation/journeys";

    public async Task<List<ObservedJourneySummary>> ListAsync(CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<ObservedJourneySummary>>(Base, ct) ?? [];

    public async Task<ObservedJourney?> GetAsync(string id, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"{Base}/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ObservedJourney>(cancellationToken: ct);
    }

    public async Task<ObservedJourney?> CurrentAsync(string profileId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"{Base}/current?profileId={Uri.EscapeDataString(profileId)}", ct);
        if (response.StatusCode == HttpStatusCode.NoContent) return null;
        await EnsureAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ObservedJourney>(cancellationToken: ct);
    }

    public Task<ObservedJourneySummary> StartAsync(ObservedJourneyStartRequest request, CancellationToken ct = default) => PostAsync<ObservedJourneySummary>($"{Base}/start", request, ct);
    public Task<ObservedJourneySummary> StopAsync(ObservedJourneyStopRequest request, CancellationToken ct = default) => PostAsync<ObservedJourneySummary>($"{Base}/stop", request, ct);
    public Task<ObservedJourneyDraftResult> CreateDraftsAsync(string id, ObservedJourneyDraftRequest request, CancellationToken ct = default) =>
        PostAsync<ObservedJourneyDraftResult>($"{Base}/{Uri.EscapeDataString(id)}/drafts", request, ct);

    public Task<ObservedJourneyEvent> AddCheckAsync(ObservedJourneyCheckRequest request, CancellationToken ct = default) => PostAsync<ObservedJourneyEvent>($"{Base}/check", request, ct);

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"{Base}/{Uri.EscapeDataString(id)}", ct);
        await EnsureAsync(response, ct);
    }

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(path, body, ct);
        await EnsureAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct))!;
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.NotFound)
        {
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<MessageBody>(cancellationToken: ct))?.Message; } catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException) { }
            throw new UiTestAutomationException(string.IsNullOrWhiteSpace(message) ? "The recording request was refused." : message);
        }
        response.EnsureSuccessStatusCode();
    }

    private sealed record MessageBody(string? Message);
}
