using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BirkNext.TestEvidence;

namespace BirkNext.Web.Services;

/// <summary>Developer Test Coverage Review («Utviklertestgjennomgang», 2026-12-02): review groups from developer-test evidence and review plans.</summary>
public interface IDeveloperTestReviewApiService
{
    Task<(DevReviewModel? Value, string? Error)> PreviewAsync(string projectKey, Guid snapshotId, IReadOnlyCollection<string>? modules, CancellationToken ct = default);
    Task<(DevReviewGroupPage? Value, string? Error)> GroupAsync(string projectKey, Guid snapshotId, string groupId, int skip, int take, CancellationToken ct = default);
    Task<(List<DevReviewPlanSummary>? Value, string? Error)> PlansAsync(string projectKey, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> PlanAsync(Guid planId, Guid? currentSnapshotId, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> CreateAsync(CreateDevReviewPlanRequest request, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> DecideAsync(Guid planId, DevReviewDecisionRequest request, Guid? currentSnapshotId, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> FollowUpAsync(Guid planId, DevReviewFollowUpRequest request, Guid? currentSnapshotId, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> AddGroupsAsync(Guid planId, DevReviewAddGroupsRequest request, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> AddClarificationAsync(Guid planId, DevReviewClarificationRequest request, Guid? currentSnapshotId, CancellationToken ct = default);
    Task<(DevReviewPlanView? Value, string? Error)> UpdateClarificationAsync(Guid planId, string clarificationId, DevReviewClarificationUpdate request, Guid? currentSnapshotId, CancellationToken ct = default);
}

/// <summary>One page of a group's tests (the evidence a reviewer expands).</summary>
public sealed record DevReviewGroupPage(DevReviewGroup Group, List<DevReviewTest> Tests, int Total);

public sealed class DeveloperTestReviewApiService(HttpClient http) : IDeveloperTestReviewApiService
{
    private const string Base = "api/developer-test-review";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static string E(string value) => Uri.EscapeDataString(value);
    private static string Current(Guid? snapshot) => snapshot is { } s ? $"?currentSnapshotId={s}" : "";

    public Task<(DevReviewModel?, string?)> PreviewAsync(string projectKey, Guid snapshotId, IReadOnlyCollection<string>? modules, CancellationToken ct = default) =>
        Send<DevReviewModel>(() => http.GetAsync($"{Base}/preview?projectKey={E(projectKey)}&snapshotId={snapshotId}{(modules is { Count: > 0 } m ? $"&modules={E(string.Join(',', m))}" : "")}", ct), ct);

    public Task<(DevReviewGroupPage?, string?)> GroupAsync(string projectKey, Guid snapshotId, string groupId, int skip, int take, CancellationToken ct = default) =>
        Send<DevReviewGroupPage>(() => http.GetAsync($"{Base}/group?projectKey={E(projectKey)}&snapshotId={snapshotId}&groupId={E(groupId)}&skip={skip}&take={take}", ct), ct);

    public Task<(List<DevReviewPlanSummary>?, string?)> PlansAsync(string projectKey, CancellationToken ct = default) =>
        Send<List<DevReviewPlanSummary>>(() => http.GetAsync($"{Base}/plans?projectKey={E(projectKey)}", ct), ct);

    public Task<(DevReviewPlanView?, string?)> PlanAsync(Guid planId, Guid? currentSnapshotId, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.GetAsync($"{Base}/plans/{planId}{Current(currentSnapshotId)}", ct), ct);

    public Task<(DevReviewPlanView?, string?)> CreateAsync(CreateDevReviewPlanRequest request, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.PostAsJsonAsync($"{Base}/plans", request, Json, ct), ct);

    public Task<(DevReviewPlanView?, string?)> DecideAsync(Guid planId, DevReviewDecisionRequest request, Guid? currentSnapshotId, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.PostAsJsonAsync($"{Base}/plans/{planId}/decisions{Current(currentSnapshotId)}", request, Json, ct), ct);

    public Task<(DevReviewPlanView?, string?)> FollowUpAsync(Guid planId, DevReviewFollowUpRequest request, Guid? currentSnapshotId, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.PostAsJsonAsync($"{Base}/plans/{planId}/follow-ups{Current(currentSnapshotId)}", request, Json, ct), ct);

    public Task<(DevReviewPlanView?, string?)> AddGroupsAsync(Guid planId, DevReviewAddGroupsRequest request, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.PostAsJsonAsync($"{Base}/plans/{planId}/groups", request, Json, ct), ct);

    public Task<(DevReviewPlanView?, string?)> AddClarificationAsync(Guid planId, DevReviewClarificationRequest request, Guid? currentSnapshotId, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.PostAsJsonAsync($"{Base}/plans/{planId}/clarifications{Current(currentSnapshotId)}", request, Json, ct), ct);

    public Task<(DevReviewPlanView?, string?)> UpdateClarificationAsync(Guid planId, string clarificationId, DevReviewClarificationUpdate request, Guid? currentSnapshotId, CancellationToken ct = default) =>
        Send<DevReviewPlanView>(() => http.PostAsJsonAsync($"{Base}/plans/{planId}/clarifications/{E(clarificationId)}{Current(currentSnapshotId)}", request, Json, ct), ct);

    private static async Task<(T? Value, string? Error)> Send<T>(Func<Task<HttpResponseMessage>> call, CancellationToken ct)
    {
        try
        {
            using var response = await call();
            if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<T>(Json, ct), null);
            if ((int)response.StatusCode is 401 or 403) return (default, "Du har ikke tilgang til å endre gjennomgangen.");
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { }
            return (default, message ?? $"Forespørselen ble avvist (HTTP {(int)response.StatusCode}).");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return (default, "Utviklertestgjennomgangen svarer ikke. Prøv igjen.");
        }
    }
}
