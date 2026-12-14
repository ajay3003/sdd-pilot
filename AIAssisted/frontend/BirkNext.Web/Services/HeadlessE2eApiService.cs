using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.HeadlessE2E;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-14 Headless E2E (phase 1). The backend calls no environment: «Godkjenn og send» pushes a branch with the machine's own git (the
/// tester's Git Credential Manager), and results come only from a TRX file the tester chooses here. Phase 2 adds flows from saved real calls
/// (propose, edit, approve, delete); the saved calls are read from this PC's AQR store, nothing is sent to QA.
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
    // Phase 2: flows from saved real calls.
    Task<(HeadlessE2eSavedCallsView? View, string? Error)> SavedCallsAsync(CancellationToken ct = default);
    Task<(IReadOnlyList<HeadlessE2eTestDataOption>? Options, string? Error)> TestDataOptionsAsync(CancellationToken ct = default);
    Task<HeadlessE2eProposeResult> ProposeAsync(HeadlessE2eProposeRequest request, CancellationToken ct = default);
    Task<HeadlessE2eFlowActionResult> EditFlowAsync(string flowId, HeadlessE2eFlowEdit edit, CancellationToken ct = default);
    Task<HeadlessE2eFlowActionResult> ApproveFlowAsync(string flowId, HeadlessE2eApproveRequest request, CancellationToken ct = default);
    Task<string?> DeleteFlowAsync(string flowId, CancellationToken ct = default);
    // Proof of concept: flows from code and by hand, refresh, checks, the pipeline confirmation.
    Task<(HeadlessE2eSourceView? View, string? Error)> SourceAsync(CancellationToken ct = default);
    Task<HeadlessE2eProposeResult> ProposeFromCodeAsync(HeadlessE2eCodeProposeRequest request, CancellationToken ct = default);
    Task<(HeadlessE2eRefreshPreview? View, string? Error)> RefreshPreviewAsync(string flowId, CancellationToken ct = default);
    Task<HeadlessE2eFlowActionResult> RefreshAsync(string flowId, CancellationToken ct = default);
    Task<(HeadlessE2eSetupCheck? View, string? Error)> SetupCheckAsync(CancellationToken ct = default);
    Task<(HeadlessE2eSendCheck? View, string? Error)> SendCheckAsync(string previewId, CancellationToken ct = default);
    Task<string?> PipelineCreatedAsync(bool created, CancellationToken ct = default);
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

    public Task<(HeadlessE2eSavedCallsView? View, string? Error)> SavedCallsAsync(CancellationToken ct = default) => GetAsync<HeadlessE2eSavedCallsView>("saved-calls", ct);
    public async Task<(IReadOnlyList<HeadlessE2eTestDataOption>? Options, string? Error)> TestDataOptionsAsync(CancellationToken ct = default) =>
        await GetAsync<List<HeadlessE2eTestDataOption>>("test-data-options", ct);

    public async Task<HeadlessE2eProposeResult> ProposeAsync(HeadlessE2eProposeRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/flows/propose", request, Json, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<HeadlessE2eProposeResult>(Json, ct) ?? new(false, "Tomt svar.", null, [], []);
            return new(false, $"BirkNext kunne ikke foreslå en flyt (HTTP {(int)response.StatusCode}).", null, [], []);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(false, BackendRequestClassifier.FromException(Area, e, "POST " + Base + "/flows/propose", ct).UserMessage, null, [], []); }
    }

    public Task<HeadlessE2eFlowActionResult> EditFlowAsync(string flowId, HeadlessE2eFlowEdit edit, CancellationToken ct = default) =>
        FlowActionAsync(HttpMethod.Put, $"{Base}/flows/{Uri.EscapeDataString(flowId)}", edit, "Endringene ble ikke lagret", ct);

    public Task<HeadlessE2eFlowActionResult> ApproveFlowAsync(string flowId, HeadlessE2eApproveRequest request, CancellationToken ct = default) =>
        FlowActionAsync(HttpMethod.Post, $"{Base}/flows/{Uri.EscapeDataString(flowId)}/approve", request, "Flyten ble ikke godkjent", ct);

    public async Task<string?> DeleteFlowAsync(string flowId, CancellationToken ct = default)
    {
        var path = $"{Base}/flows/{Uri.EscapeDataString(flowId)}";
        try
        {
            using var response = await http.DeleteAsync(path, ct);
            return response.IsSuccessStatusCode ? null : $"Flyten ble ikke slettet (HTTP {(int)response.StatusCode}).";
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return BackendRequestClassifier.FromException(Area, e, "DELETE " + path, ct).UserMessage; }
    }

    public Task<(HeadlessE2eSourceView? View, string? Error)> SourceAsync(CancellationToken ct = default) => GetAsync<HeadlessE2eSourceView>("source", ct);

    public async Task<HeadlessE2eProposeResult> ProposeFromCodeAsync(HeadlessE2eCodeProposeRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync($"{Base}/flows/from-code", request, Json, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<HeadlessE2eProposeResult>(Json, ct) ?? new(false, "Tomt svar.", null, [], []);
            return new(false, $"BirkNext kunne ikke lage flyten (HTTP {(int)response.StatusCode}).", null, [], []);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(false, BackendRequestClassifier.FromException(Area, e, "POST " + Base + "/flows/from-code", ct).UserMessage, null, [], []); }
    }

    public Task<(HeadlessE2eRefreshPreview? View, string? Error)> RefreshPreviewAsync(string flowId, CancellationToken ct = default) =>
        GetAsync<HeadlessE2eRefreshPreview>($"flows/{Uri.EscapeDataString(flowId)}/refresh", ct);

    public Task<HeadlessE2eFlowActionResult> RefreshAsync(string flowId, CancellationToken ct = default) =>
        FlowActionAsync<object?>(HttpMethod.Post, $"{Base}/flows/{Uri.EscapeDataString(flowId)}/refresh", null, "Flyten ble ikke oppdatert", ct);

    public Task<(HeadlessE2eSetupCheck? View, string? Error)> SetupCheckAsync(CancellationToken ct = default) => PostForAsync<HeadlessE2eSetupCheck>("setup-check", ct);

    public Task<(HeadlessE2eSendCheck? View, string? Error)> SendCheckAsync(string previewId, CancellationToken ct = default) =>
        PostForAsync<HeadlessE2eSendCheck>($"send-check/{Uri.EscapeDataString(previewId)}", ct);

    public async Task<string?> PipelineCreatedAsync(bool created, CancellationToken ct = default)
    {
        var path = $"{Base}/pipeline-created?created={(created ? "true" : "false")}";
        try
        {
            using var response = await http.PutAsync(path, null, ct);
            return response.IsSuccessStatusCode ? null : $"Ble ikke lagret (HTTP {(int)response.StatusCode}).";
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return BackendRequestClassifier.FromException(Area, e, "PUT " + path, ct).UserMessage; }
    }

    private async Task<(T? Value, string? Error)> PostForAsync<T>(string path, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await http.PostAsync($"{Base}/{path}", null, ct);
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<T>(Json, ct), null);
            return (null, $"Sjekken kunne ikke kjøres (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return (null, BackendRequestClassifier.FromException(Area, e, "POST " + Base + "/" + path, ct).UserMessage); }
    }

    private async Task<HeadlessE2eFlowActionResult> FlowActionAsync<T>(HttpMethod method, string path, T body, string failed, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Json) };
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<HeadlessE2eFlowActionResult>(Json, ct) ?? new(false, "Tomt svar.", null, []);
            return new(false, $"{failed} (HTTP {(int)response.StatusCode}).", null, []);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e)) { return new(false, BackendRequestClassifier.FromException(Area, e, method + " " + path, ct).UserMessage, null, []); }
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
