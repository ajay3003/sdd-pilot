using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.HeadlessE2E;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14 Headless E2E (phase 1). The backend calls no environment: «Godkjenn og send» pushes a branch with the machine's own git (the
/// tester's Git Credential Manager), and results come only from a TRX file the tester chooses here.
/// </summary>
public interface IHeadlessE2eApiService
{
    Task<(HeadlessE2eOverview? View, string? Error)> OverviewAsync(CancellationToken ct = default);
    Task<(HeadlessE2eSettingsView? View, string? Error)> SettingsAsync(CancellationToken ct = default);
    Task<(HeadlessE2eSettingsView? View, IReadOnlyList<string> Errors)> SaveSettingsAsync(HeadlessE2eSettingsUpdate update, CancellationToken ct = default);
    Task<(IReadOnlyList<HeadlessE2eFlowView>? Flows, string? Error)> FlowsAsync(CancellationToken ct = default);
    Task<HeadlessE2ePrepareResult> PrepareAsync(CancellationToken ct = default);
    Task<HeadlessE2eSendResult> SendAsync(HeadlessE2eSendRequest request, CancellationToken ct = default);
    Task<(IReadOnlyList<HeadlessE2eRunView>? Runs, string? Error)> RunsAsync(CancellationToken ct = default);
    Task<HeadlessE2eImportResult> ImportAsync(string fileName, byte[] content, CancellationToken ct = default);
}

public sealed class HeadlessE2eApiService(HttpClient http) : IHeadlessE2eApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Base = "api/headless-e2e";
    private const string Area = "Headless E2E";

    public Task<(HeadlessE2eOverview? View, string? Error)> OverviewAsync(CancellationToken ct = default) => GetAsync<HeadlessE2eOverview>("overview", ct);
    public Task<(HeadlessE2eSettingsView? View, string? Error)> SettingsAsync(CancellationToken ct = default) => GetAsync<HeadlessE2eSettingsView>("settings", ct);
    public async Task<(IReadOnlyList<HeadlessE2eFlowView>? Flows, string? Error)> FlowsAsync(CancellationToken ct = default) =>
        await GetAsync<List<HeadlessE2eFlowView>>("flows", ct);
    public async Task<(IReadOnlyList<HeadlessE2eRunView>? Runs, string? Error)> RunsAsync(CancellationToken ct = default) =>
        await GetAsync<List<HeadlessE2eRunView>>("runs", ct);

    public async Task<(HeadlessE2eSettingsView? View, IReadOnlyList<string> Errors)> SaveSettingsAsync(HeadlessE2eSettingsUpdate update, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PutAsJsonAsync($"{Base}/settings", update, Json, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<HeadlessE2eSettingsView>(Json, ct), []);
            var text = await response.Content.ReadAsStringAsync(ct);
            try
            {
                if (JsonDocument.Parse(text).RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
                    return (null, [.. errors.EnumerateArray().Select(e => e.GetString() ?? "")]);
            }
            catch (JsonException) { }
            return (null, [$"Oppsettet ble ikke lagret (HTTP {(int)response.StatusCode})."]);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, [BackendRequestClassifier.FromException(Area, e, "PUT " + Base + "/settings", ct).UserMessage]); }
    }

    public async Task<HeadlessE2ePrepareResult> PrepareAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsync($"{Base}/prepare", null, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<HeadlessE2ePrepareResult>(Json, ct) ?? new() { State = HeadlessE2ePrepareState.Failed, Message = "Tomt svar." };
            return new() { State = HeadlessE2ePrepareState.Failed, Message = $"BirkNext kunne ikke generere (HTTP {(int)response.StatusCode})." };
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        {
            return new() { State = HeadlessE2ePrepareState.Failed, Message = BackendRequestClassifier.FromException(Area, e, "POST " + Base + "/prepare", ct).UserMessage };
        }
    }

    public async Task<HeadlessE2eSendResult> SendAsync(HeadlessE2eSendRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/send", request, Json, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<HeadlessE2eSendResult>(Json, ct) ?? new() { Message = "Tomt svar." };
            return new() { Message = $"BirkNext kunne ikke sende (HTTP {(int)response.StatusCode})." };
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new() { Message = BackendRequestClassifier.FromException(Area, e, "POST " + Base + "/send", ct).UserMessage }; }
    }

    public async Task<HeadlessE2eImportResult> ImportAsync(string fileName, byte[] content, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/runs", new HeadlessE2eImportRequest(fileName, Convert.ToBase64String(content)), Json, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<HeadlessE2eImportResult>(Json, ct) ?? new(false, "Tomt svar.", null);
            return new(false, $"Filen ble ikke importert (HTTP {(int)response.StatusCode}).", null);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(false, BackendRequestClassifier.FromException(Area, e, "POST " + Base + "/runs", ct).UserMessage, null); }
    }

    private async Task<(T? Value, string? Error)> GetAsync<T>(string path, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.GetAsync($"{Base}/{path}", ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<T>(Json, ct), null);
            return (null, $"Kunne ikke lese Headless E2E (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException(Area, e, "GET " + Base + "/" + path, ct).UserMessage); }
    }
}
