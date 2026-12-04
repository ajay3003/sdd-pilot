using System.Net;
using System.Net.Http.Json;
using BirkNext.CriticalE2E;

namespace BirkNext.Web.Services;

/// <summary>UI Test Automation ↔ test plans: choose scenarios and test cases to automate and read their derived status (never changes a plan).</summary>
public interface IUiTestAutomationApiService
{
    Task<List<AutomationPlanOption>> PlansAsync(string environmentId, CancellationToken ct = default);
    Task<AutomationPlanView?> PlanAsync(Guid planId, string environmentId, CancellationToken ct = default);
    /// <summary>Manual Testing: the automation status of a plan's linked scenarios and test cases (empty when nothing is linked).</summary>
    Task<List<PlanAutomationStatus>> PlanStatusAsync(Guid planId, CancellationToken ct = default);
    Task<AutomationPlanView> LinkAsync(AutomationLinkRequest request, CancellationToken ct = default);
    Task<AutomationLinkStatus> LinkFlowAsync(AutomationFlowLinkRequest request, CancellationToken ct = default);
    Task<AutomationLinkStatus> CreateFlowAsync(AutomationCreateFlowRequest request, CancellationToken ct = default);
    Task<AutomationLinkStatus> ConfirmAsync(AutomationConfirmRequest request, CancellationToken ct = default);
    Task UnlinkAsync(string linkId, CancellationToken ct = default);
    Task<List<AutomationLink>> LinksOfFlowAsync(string flowId, CancellationToken ct = default);
}

/// <summary>A refusal from the backend with its own message (e.g. "Link a flow before marking the item automated.").</summary>
public sealed class UiTestAutomationException(string message) : Exception(message);

public sealed class UiTestAutomationApiService(HttpClient http) : IUiTestAutomationApiService
{
    private const string Base = "api/ui-test-automation";

    public async Task<List<AutomationPlanOption>> PlansAsync(string environmentId, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<AutomationPlanOption>>($"{Base}/plans?environmentId={Uri.EscapeDataString(environmentId)}", ct) ?? [];

    public async Task<AutomationPlanView?> PlanAsync(Guid planId, string environmentId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"{Base}/plans/{planId}?environmentId={Uri.EscapeDataString(environmentId)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        await EnsureAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<AutomationPlanView>(cancellationToken: ct);
    }

    public async Task<List<PlanAutomationStatus>> PlanStatusAsync(Guid planId, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<PlanAutomationStatus>>($"{Base}/plans/{planId}/status", ct) ?? [];

    public Task<AutomationPlanView> LinkAsync(AutomationLinkRequest request, CancellationToken ct = default) => PostAsync<AutomationPlanView>($"{Base}/links", request, ct);
    public Task<AutomationLinkStatus> LinkFlowAsync(AutomationFlowLinkRequest request, CancellationToken ct = default) => PostAsync<AutomationLinkStatus>($"{Base}/links/flow", request, ct);
    public Task<AutomationLinkStatus> CreateFlowAsync(AutomationCreateFlowRequest request, CancellationToken ct = default) => PostAsync<AutomationLinkStatus>($"{Base}/links/create-flow", request, ct);
    public Task<AutomationLinkStatus> ConfirmAsync(AutomationConfirmRequest request, CancellationToken ct = default) => PostAsync<AutomationLinkStatus>($"{Base}/links/confirm", request, ct);

    public async Task UnlinkAsync(string linkId, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"{Base}/links/{Uri.EscapeDataString(linkId)}", ct);
        await EnsureAsync(response, ct);
    }

    public async Task<List<AutomationLink>> LinksOfFlowAsync(string flowId, CancellationToken ct = default) =>
        await http.GetFromJsonAsync<List<AutomationLink>>($"{Base}/flows/{Uri.EscapeDataString(flowId)}/links", ct) ?? [];

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync(path, body, ct);
        await EnsureAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct))!;
    }

    /// <summary>400/409 carry a plain message for the person; anything else is an ordinary HTTP failure.</summary>
    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.NotFound)
        {
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<MessageBody>(cancellationToken: ct))?.Message; } catch (Exception e) when (e is System.Text.Json.JsonException or NotSupportedException) { }
            throw new UiTestAutomationException(string.IsNullOrWhiteSpace(message) ? "The automation change was refused." : message);
        }
        response.EnsureSuccessStatusCode();
    }

    private sealed record MessageBody(string? Message);
}
