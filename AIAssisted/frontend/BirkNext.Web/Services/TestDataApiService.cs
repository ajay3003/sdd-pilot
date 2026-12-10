using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.TestData;
using BirkNext.Web.Configuration;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

namespace BirkNext.Web.Services;

/// <summary>Test Data catalog calls (read-only): safe summaries and bounded previews of non-sensitive values. No value is ever sent here.</summary>
public interface ITestDataApiService
{
    Task<(TestDataCatalogView? Catalog, string? Error)> CatalogAsync(CancellationToken ct = default);
    Task<(TestDataAssetDetail? Detail, string? Error)> AssetAsync(string id, CancellationToken ct = default);
    /// <summary>Structural candidates of one exact snapshot (GET api/test-data/candidates); never approved by listing.</summary>
    Task<IReadOnlyList<TestDataCandidate>?> CandidatesAsync(Guid snapshotId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<TestDataCandidate>?>(null);

    // Catalog actions Test Data owns. Each returns an error text or null; none sends or receives a value.
    Task<(TestDataConsumerView? View, string? Error)> ConsumersAsync(CancellationToken ct = default) => Task.FromResult<(TestDataConsumerView?, string?)>((null, Unavailable));
    Task<(string? AssetId, string? Error)> RegisterAsync(TestDataRegistrationRequest request, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, Unavailable));
    Task<string?> ApproveAsync(string assetId, CancellationToken ct = default) => Task.FromResult<string?>(Unavailable);
    /// <summary>Approves one version of a versioned payload (a regenerated draft). Refused for XML that is invalid against its XSD.</summary>
    Task<string?> ApproveVersionAsync(string assetId, int version, CancellationToken ct = default) => Task.FromResult<string?>(Unavailable);
    Task<string?> DeprecateAsync(string assetId, CancellationToken ct = default) => Task.FromResult<string?>(Unavailable);
    /// <summary>Renames a registered asset's alias; its TestDataAssetId and references are kept (POST api/test-data/assets/{id}/rename).</summary>
    Task<string?> RenameAsync(string assetId, string alias, CancellationToken ct = default) => Task.FromResult<string?>(Unavailable);
    Task<(ConsumerTestDataRequirement? Requirement, string? Error)> AddRequirementAsync(ConsumerTestDataRequirement requirement, CancellationToken ct = default) =>
        Task.FromResult<(ConsumerTestDataRequirement?, string?)>((null, Unavailable));
    Task<(List<TestDataMatch>? Matches, string? Error)> MatchesAsync(ConsumerTestDataRequirement requirement, CancellationToken ct = default) => Task.FromResult<(List<TestDataMatch>?, string?)>((null, Unavailable));
    Task<(TestDataUsageReference? Usage, string? Error)> BindAsync(TestDataUsageReference usage, CancellationToken ct = default) => Task.FromResult<(TestDataUsageReference?, string?)>((null, Unavailable));
    /// <summary>Removes one usage reference (DELETE api/test-data/usages/{id}); the asset and the consumer's requirement stay.</summary>
    Task<string?> UnbindAsync(string usageId, CancellationToken ct = default) => Task.FromResult<string?>(Unavailable);
    /// <summary>Removes one consumer requirement (DELETE api/test-data/requirements/{id}); bound usages stay until unbound.</summary>
    Task<string?> RemoveRequirementAsync(string requirementId, CancellationToken ct = default) => Task.FromResult<string?>(Unavailable);

    /// <summary>
    /// Sends a value (with <see cref="EditAsync"/>, the only calls that do): a Live Discovery value, in the POST body only, for a backend-only comparison with approved Test Data. The
    /// answer is an alias or nothing; nothing is stored, approved or created (POST api/test-data/observed-value/match).
    /// </summary>
    Task<(ObservedValueMatchResult? Result, string? Error)> MatchObservedValueAsync(ObservedValueMatchRequest request, CancellationToken ct = default) =>
        Task.FromResult<(ObservedValueMatchResult?, string?)>((null, Unavailable));

    /// <summary>Fills generated XML with Test Data values by alias (POST api/test-data/xml-fixtures/bind); the values are resolved by the backend.</summary>
    Task<(string? Xml, IReadOnlyList<string> Problems)> BindXmlFixtureAsync(TestDataXmlBindRequest request, CancellationToken ct = default) =>
        Task.FromResult<(string?, IReadOnlyList<string>)>((null, [Unavailable]));

    /// <summary>Stores a validated canonical fixture (one saved-XML item) as the next version of its one asset in the backend canonical fixture
    /// store (POST api/test-data/canonical-fixtures). Returns the stored version or the backend's refusal.</summary>
    Task<(int? Version, string? Error)> SaveCanonicalFixtureAsync(string itemJson, CancellationToken ct = default) =>
        Task.FromResult<(int?, string?)>((null, Unavailable));

    // Asset lifecycle: references, Edit, Restore default value, Delete, Replace references, Reset Test Data. Results carry the backend's own
    // outcome (also for a refusal), so a dialog can show exactly why — for example the references an in-use asset still has.
    Task<(IReadOnlyList<TestDataAssetUsage>? References, string? Error)> ReferencesAsync(CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<TestDataAssetUsage>?, string?)>((null, Unavailable));
    /// <summary>The Edit surface. The one read that may carry an actual value: only for an asset whose value Test Data may edit.</summary>
    Task<(TestDataEditView? View, string? Error)> EditViewAsync(string assetId, CancellationToken ct = default) => Task.FromResult<(TestDataEditView?, string?)>((null, Unavailable));
    /// <summary>Saves an edit (PUT api/test-data/assets/{id}); a changed value is sent in the body only.</summary>
    Task<(TestDataEditResult? Result, string? Error)> EditAsync(string assetId, TestDataEditRequest request, CancellationToken ct = default) =>
        Task.FromResult<(TestDataEditResult?, string?)>((null, Unavailable));
    Task<(TestDataEditResult? Result, string? Error)> RestoreDefaultAsync(string assetId, CancellationToken ct = default) =>
        Task.FromResult<(TestDataEditResult?, string?)>((null, Unavailable));
    Task<(TestDataDeleteResult? Result, string? Error)> DeleteAsync(string assetId, bool leaveReferencesUnresolved, CancellationToken ct = default) =>
        Task.FromResult<(TestDataDeleteResult?, string?)>((null, Unavailable));
    Task<(IReadOnlyList<TestDataAssetSummary>? Replacements, string? Error)> ReplacementsAsync(string assetId, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<TestDataAssetSummary>?, string?)>((null, Unavailable));
    Task<(TestDataReplaceResult? Result, string? Error)> ReplaceAsync(string assetId, string replacementAssetId, CancellationToken ct = default) =>
        Task.FromResult<(TestDataReplaceResult?, string?)>((null, Unavailable));
    Task<(TestDataResetPreview? Preview, string? Error)> ResetPreviewAsync(CancellationToken ct = default) => Task.FromResult<(TestDataResetPreview?, string?)>((null, Unavailable));
    Task<(TestDataResetResult? Result, string? Error)> ResetAsync(int generatedFixturesRemoved, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResetResult?, string?)>((null, Unavailable));
    /// <summary>The built-in Test Data sets (key, label, items present/missing/edited) and whether any item is missing; null when the host has none.</summary>
    Task<TestDataBuiltInDefaults?> BuiltInDefaultsAsync(CancellationToken ct = default) => Task.FromResult<TestDataBuiltInDefaults?>(null);
    /// <summary>Test Data → Restore: the missing items of one built-in set (<paramref name="set"/>), or of every set when null. Returns the
    /// aliases that exist again, or an error. An existing (edited) item is never overwritten.</summary>
    Task<(IReadOnlyList<string>? Restored, string? Error)> RestoreBuiltInDefaultsAsync(string? set = null, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<string>?, string?)>((null, Unavailable));
    /// <summary>2026-12-09: «Reset to default»: every item of the set (or of every set) gets BirkNext's original values, edited ones too.</summary>
    Task<(IReadOnlyList<string>? Restored, string? Error)> ResetBuiltInDefaultsAsync(string? set = null, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<string>?, string?)>((null, Unavailable));

    // Added data (typed resources): saved as Draft versions; never approved, bound or executed by these calls.
    Task<(IReadOnlyList<TestDataResourceView>? Resources, string? Error)> ResourcesAsync(CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<TestDataResourceView>?, string?)>((null, Unavailable));
    Task<(TestDataResourceView? Resource, string? Error)> ResourceAsync(string alias, CancellationToken ct = default) => Task.FromResult<(TestDataResourceView?, string?)>((null, Unavailable));
    Task<(TestDataResourceValidation? Validation, string? Error)> ValidateResourceAsync(TestDataResourceDraft draft, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResourceValidation?, string?)>((null, Unavailable));
    /// <summary>Creates (<paramref name="alias"/> null) or saves a new version (PUT, with the version the editor started from).</summary>
    Task<(TestDataResourceSaveResult? Result, string? Error)> SaveResourceAsync(string? alias, TestDataResourceDraft draft, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResourceSaveResult?, string?)>((null, Unavailable));
    Task<(TestDataResourceView? Resource, string? Error)> ResourceVersionAsync(string alias, int version, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResourceView?, string?)>((null, Unavailable));
    Task<(TestDataResourceSaveResult? Result, string? Error)> RestoreResourceVersionAsync(string alias, int version, int expectedVersion, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResourceSaveResult?, string?)>((null, Unavailable));
    Task<(TestDataResourceSaveResult? Result, string? Error)> DuplicateResourceAsync(string alias, string newAlias, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResourceSaveResult?, string?)>((null, Unavailable));
    Task<(IReadOnlyList<TestDataOperationOption>? Operations, string? Error)> ResourceOperationsAsync(string kind, CancellationToken ct = default) =>
        Task.FromResult<(IReadOnlyList<TestDataOperationOption>?, string?)>((null, Unavailable));
    Task<(TestDataResourceReadiness? Readiness, string? Error)> ResourceReadinessAsync(string alias, TestDataOperationRef operation, CancellationToken ct = default) =>
        Task.FromResult<(TestDataResourceReadiness?, string?)>((null, Unavailable));

    /// <summary>Assets a stored Source Change Impact run marked for review (GET api/test-data/review-flags). Read-only.</summary>
    Task<IReadOnlyList<TestDataReviewFlag>> ReviewFlagsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<TestDataReviewFlag>>([]);

    /// <summary>The project's testplan cases that name a Test Data alias (GET api/test-data/testplan-usages?project=…). Read-only.</summary>
    Task<(TestDataTestPlanUsages? Usages, string? Error)> TestPlanUsagesAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult<(TestDataTestPlanUsages?, string?)>((null, Unavailable));

    const string Unavailable = "This Test Data action is not available in this host.";
}

public sealed class TestDataApiService(HttpClient http) : ITestDataApiService
{
    public const string Title = "Test Data";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<TestDataReviewFlag>> ReviewFlagsAsync(CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<List<TestDataReviewFlag>>("api/test-data/review-flags", Json, ct) ?? []; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException) { return []; }
    }

    public async Task<IReadOnlyList<TestDataCandidate>?> CandidatesAsync(Guid snapshotId, CancellationToken ct = default)
    {
        try { return await http.GetFromJsonAsync<List<TestDataCandidate>>($"api/test-data/candidates?snapshotId={snapshotId}", Json, ct); }
        catch (HttpRequestException) { return null; }
    }

    /// <summary>
    /// A client for the one configured backend address (the same <c>BackendUrl</c> rule every API client uses), for a page that is not wired
    /// through Program.cs. A registered <see cref="ITestDataApiService"/> always wins.
    /// </summary>
    public static ITestDataApiService Resolve(IServiceProvider services)
    {
        if (services.GetService(typeof(ITestDataApiService)) is ITestDataApiService registered) return registered;
        var configuration = (IConfiguration)services.GetService(typeof(IConfiguration))!;
        var environment = (IWebAssemblyHostEnvironment)services.GetService(typeof(IWebAssemblyHostEnvironment))!;
        var factory = (IHttpClientFactory)services.GetService(typeof(IHttpClientFactory))!;
        var backendUrl = configuration["BackendUrl"] ?? "https://localhost:5000";
        BackendUrlValidator.Validate(backendUrl, environment.Environment);
        var client = factory.CreateClient(nameof(TestDataApiService));
        client.BaseAddress = BackendUrlValidator.BaseAddress(backendUrl);
        return new TestDataApiService(client);
    }

    public async Task<(TestDataCatalogView? Catalog, string? Error)> CatalogAsync(CancellationToken ct = default)
    {
        try { return (await http.GetFromJsonAsync<TestDataCatalogView>("api/test-data", Json, ct), null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        { return (null, BackendRequestClassifier.FromException(Title, e, "GET api/test-data", ct).UserMessage); }
    }

    public async Task<(TestDataConsumerView? View, string? Error)> ConsumersAsync(CancellationToken ct = default)
    {
        try { return (await http.GetFromJsonAsync<TestDataConsumerView>("api/test-data/consumers", Json, ct), null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        { return (null, BackendRequestClassifier.FromException(Title, e, "GET api/test-data/consumers", ct).UserMessage); }
    }

    public async Task<(string? AssetId, string? Error)> RegisterAsync(TestDataRegistrationRequest request, CancellationToken ct = default)
    {
        var (body, error) = await PostAsync("api/test-data/registrations", request, ct);
        return error is not null ? (null, error) : (body is { } b && b.TryGetProperty("assetId", out var id) ? id.GetString() : null, null);
    }

    public async Task<(string? Xml, IReadOnlyList<string> Problems)> BindXmlFixtureAsync(TestDataXmlBindRequest request, CancellationToken ct = default)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/test-data/xml-fixtures/bind", request, Json, ct);
            var result = await response.Content.ReadFromJsonAsync<TestDataXmlBindResult>(Json, ct);
            return result is null ? (null, [$"The request failed ({(int)response.StatusCode})."]) : (result.Xml, result.Problems);
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        { return (null, [BackendRequestClassifier.FromException(Title, e, "POST api/test-data/xml-fixtures/bind", ct).UserMessage]); }
    }

    public async Task<(int? Version, string? Error)> SaveCanonicalFixtureAsync(string itemJson, CancellationToken ct = default)
    {
        var (body, error) = await PostAsync("api/test-data/canonical-fixtures", System.Text.Json.Nodes.JsonNode.Parse(itemJson)!, ct);
        return error is not null ? (null, error) : (body is { } b && b.TryGetProperty("version", out var v) && v.TryGetInt32(out var n) ? n : null, null);
    }

    public async Task<string?> ApproveAsync(string assetId, CancellationToken ct = default) =>
        (await PostAsync($"api/test-data/assets/{Uri.EscapeDataString(assetId)}/approve", new { }, ct)).Error;

    public async Task<string?> ApproveVersionAsync(string assetId, int version, CancellationToken ct = default) =>
        (await PostAsync($"api/test-data/assets/{Uri.EscapeDataString(assetId)}/approve?version={version}", new { }, ct)).Error;

    public async Task<string?> DeprecateAsync(string assetId, CancellationToken ct = default) =>
        (await PostAsync($"api/test-data/assets/{Uri.EscapeDataString(assetId)}/deprecate", new { }, ct)).Error;

    public async Task<string?> RenameAsync(string assetId, string alias, CancellationToken ct = default) =>
        (await PostAsync($"api/test-data/assets/{Uri.EscapeDataString(assetId)}/rename", new { alias }, ct)).Error;

    public async Task<(ConsumerTestDataRequirement? Requirement, string? Error)> AddRequirementAsync(ConsumerTestDataRequirement requirement, CancellationToken ct = default)
    {
        var (body, error) = await PostAsync("api/test-data/requirements", requirement, ct);
        return (body?.Deserialize<ConsumerTestDataRequirement>(Json), error);
    }

    public async Task<(List<TestDataMatch>? Matches, string? Error)> MatchesAsync(ConsumerTestDataRequirement requirement, CancellationToken ct = default)
    {
        var (body, error) = await PostAsync("api/test-data/matches", requirement, ct);
        return (body?.Deserialize<List<TestDataMatch>>(Json), error);
    }

    public async Task<(TestDataUsageReference? Usage, string? Error)> BindAsync(TestDataUsageReference usage, CancellationToken ct = default)
    {
        var (body, error) = await PostAsync("api/test-data/usages", usage, ct);
        return (body?.Deserialize<TestDataUsageReference>(Json), error);
    }

    public Task<string?> UnbindAsync(string usageId, CancellationToken ct = default) => DeleteByIdAsync($"api/test-data/usages/{Uri.EscapeDataString(usageId)}", "The usage reference", ct);

    public Task<string?> RemoveRequirementAsync(string requirementId, CancellationToken ct = default) => DeleteByIdAsync($"api/test-data/requirements/{Uri.EscapeDataString(requirementId)}", "The requirement", ct);

    private async Task<string?> DeleteByIdAsync(string url, string what, CancellationToken ct)
    {
        try
        {
            using var response = await http.DeleteAsync(url, ct);
            return response.IsSuccessStatusCode ? null : response.StatusCode == System.Net.HttpStatusCode.NotFound ? $"{what} no longer exists." : $"{what} was not removed ({(int)response.StatusCode}).";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return $"{what} was not removed: the backend could not be reached."; }
    }

    public async Task<(ObservedValueMatchResult? Result, string? Error)> MatchObservedValueAsync(ObservedValueMatchRequest request, CancellationToken ct = default)
    {
        var (body, error) = await PostAsync("api/test-data/observed-value/match", request, ct);
        return (body?.Deserialize<ObservedValueMatchResult>(Json), error);
    }

    public Task<(IReadOnlyList<TestDataAssetUsage>? References, string? Error)> ReferencesAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<TestDataAssetUsage>>(HttpMethod.Get, "api/test-data/references", null, ct);

    public Task<(TestDataEditView? View, string? Error)> EditViewAsync(string assetId, CancellationToken ct = default) =>
        SendAsync<TestDataEditView>(HttpMethod.Get, $"api/test-data/assets/{Uri.EscapeDataString(assetId)}/edit", null, ct);

    public Task<(TestDataEditResult? Result, string? Error)> EditAsync(string assetId, TestDataEditRequest request, CancellationToken ct = default) =>
        SendAsync<TestDataEditResult>(HttpMethod.Put, $"api/test-data/assets/{Uri.EscapeDataString(assetId)}", request, ct);

    public Task<(TestDataEditResult? Result, string? Error)> RestoreDefaultAsync(string assetId, CancellationToken ct = default) =>
        SendAsync<TestDataEditResult>(HttpMethod.Post, $"api/test-data/assets/{Uri.EscapeDataString(assetId)}/restore-default", new { }, ct);

    public Task<(TestDataDeleteResult? Result, string? Error)> DeleteAsync(string assetId, bool leaveReferencesUnresolved, CancellationToken ct = default) =>
        SendAsync<TestDataDeleteResult>(HttpMethod.Delete, $"api/test-data/assets/{Uri.EscapeDataString(assetId)}?leaveReferencesUnresolved={(leaveReferencesUnresolved ? "true" : "false")}", null, ct);

    public Task<(IReadOnlyList<TestDataAssetSummary>? Replacements, string? Error)> ReplacementsAsync(string assetId, CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<TestDataAssetSummary>>(HttpMethod.Get, $"api/test-data/assets/{Uri.EscapeDataString(assetId)}/replacements", null, ct);

    public Task<(TestDataReplaceResult? Result, string? Error)> ReplaceAsync(string assetId, string replacementAssetId, CancellationToken ct = default) =>
        SendAsync<TestDataReplaceResult>(HttpMethod.Post, $"api/test-data/assets/{Uri.EscapeDataString(assetId)}/replace", new TestDataReplaceRequest(replacementAssetId), ct);

    public Task<(TestDataResetPreview? Preview, string? Error)> ResetPreviewAsync(CancellationToken ct = default) =>
        SendAsync<TestDataResetPreview>(HttpMethod.Get, "api/test-data/reset/preview", null, ct);

    public Task<(TestDataResetResult? Result, string? Error)> ResetAsync(int generatedFixturesRemoved, CancellationToken ct = default) =>
        SendAsync<TestDataResetResult>(HttpMethod.Post, $"api/test-data/reset?generatedFixturesRemoved={generatedFixturesRemoved}", new { }, ct);

    private sealed record BuiltInDefaultsRestored(List<string> Restored);

    public Task<(TestDataTestPlanUsages? Usages, string? Error)> TestPlanUsagesAsync(string projectKey, CancellationToken ct = default) =>
        SendAsync<TestDataTestPlanUsages>(HttpMethod.Get, $"api/test-data/testplan-usages?project={Uri.EscapeDataString(projectKey)}", null, ct);

    public async Task<TestDataBuiltInDefaults?> BuiltInDefaultsAsync(CancellationToken ct = default) =>
        (await SendAsync<TestDataBuiltInDefaults>(HttpMethod.Get, "api/test-data/built-in-defaults", null, ct)).Body;

    public async Task<(IReadOnlyList<string>? Restored, string? Error)> RestoreBuiltInDefaultsAsync(string? set = null, CancellationToken ct = default)
    {
        var path = set is { Length: > 0 } ? $"api/test-data/built-in-defaults/restore?set={Uri.EscapeDataString(set)}" : "api/test-data/built-in-defaults/restore";
        var (body, error) = await SendAsync<BuiltInDefaultsRestored>(HttpMethod.Post, path, new { }, ct);
        return (body?.Restored, error);
    }

    public async Task<(IReadOnlyList<string>? Restored, string? Error)> ResetBuiltInDefaultsAsync(string? set = null, CancellationToken ct = default)
    {
        var path = set is { Length: > 0 } ? $"api/test-data/built-in-defaults/reset?set={Uri.EscapeDataString(set)}" : "api/test-data/built-in-defaults/reset";
        var (body, error) = await SendAsync<BuiltInDefaultsRestored>(HttpMethod.Post, path, new { }, ct);
        return (body?.Restored, error);
    }

    public Task<(IReadOnlyList<TestDataResourceView>? Resources, string? Error)> ResourcesAsync(CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<TestDataResourceView>>(HttpMethod.Get, "api/test-data/resources", null, ct);

    public Task<(TestDataResourceView? Resource, string? Error)> ResourceAsync(string alias, CancellationToken ct = default) =>
        SendAsync<TestDataResourceView>(HttpMethod.Get, $"api/test-data/resources/{Uri.EscapeDataString(alias)}", null, ct);

    public Task<(TestDataResourceValidation? Validation, string? Error)> ValidateResourceAsync(TestDataResourceDraft draft, CancellationToken ct = default) =>
        SendAsync<TestDataResourceValidation>(HttpMethod.Post, "api/test-data/resources/validate", draft, ct);

    public Task<(TestDataResourceSaveResult? Result, string? Error)> SaveResourceAsync(string? alias, TestDataResourceDraft draft, CancellationToken ct = default) =>
        alias is null ? SendAsync<TestDataResourceSaveResult>(HttpMethod.Post, "api/test-data/resources", draft, ct)
            : SendAsync<TestDataResourceSaveResult>(HttpMethod.Put, $"api/test-data/resources/{Uri.EscapeDataString(alias)}", draft, ct);

    public Task<(TestDataResourceView? Resource, string? Error)> ResourceVersionAsync(string alias, int version, CancellationToken ct = default) =>
        SendAsync<TestDataResourceView>(HttpMethod.Get, $"api/test-data/resources/{Uri.EscapeDataString(alias)}/versions/{version}", null, ct);

    public Task<(TestDataResourceSaveResult? Result, string? Error)> RestoreResourceVersionAsync(string alias, int version, int expectedVersion, CancellationToken ct = default) =>
        SendAsync<TestDataResourceSaveResult>(HttpMethod.Post, $"api/test-data/resources/{Uri.EscapeDataString(alias)}/versions/{version}/restore", new { expectedVersion }, ct);

    public Task<(TestDataResourceSaveResult? Result, string? Error)> DuplicateResourceAsync(string alias, string newAlias, CancellationToken ct = default) =>
        SendAsync<TestDataResourceSaveResult>(HttpMethod.Post, $"api/test-data/resources/{Uri.EscapeDataString(alias)}/duplicate", new { alias = newAlias }, ct);

    public Task<(IReadOnlyList<TestDataOperationOption>? Operations, string? Error)> ResourceOperationsAsync(string kind, CancellationToken ct = default) =>
        SendAsync<IReadOnlyList<TestDataOperationOption>>(HttpMethod.Get, $"api/test-data/resources/operations?kind={Uri.EscapeDataString(kind)}", null, ct);

    public Task<(TestDataResourceReadiness? Readiness, string? Error)> ResourceReadinessAsync(string alias, TestDataOperationRef operation, CancellationToken ct = default) =>
        SendAsync<TestDataResourceReadiness>(HttpMethod.Post, $"api/test-data/resources/{Uri.EscapeDataString(alias)}/readiness", operation, ct);

    /// <summary>A typed call whose body is returned also on a refusal (409/422 carry the outcome); the error is the outcome's message or the status.</summary>
    private async Task<(T? Body, string? Error)> SendAsync<T>(HttpMethod method, string path, object? payload, CancellationToken ct) where T : class
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            if (payload is not null) request.Content = JsonContent.Create(payload, options: Json);
            using var response = await http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            T? body = null;
            if (text.Length > 0) { try { body = JsonSerializer.Deserialize<T>(text, Json); } catch (JsonException) { } }
            if (response.IsSuccessStatusCode) return (body, null);
            string? message = null;
            if (text.Length > 0) { try { message = JsonSerializer.Deserialize<JsonElement>(text, Json) is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty("message", out var m) ? m.GetString() : null; } catch (JsonException) { } }
            return (body, message ?? $"The request failed ({(int)response.StatusCode}).");
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        { return (null, BackendRequestClassifier.FromException(Title, e, $"{method} {path}", ct).UserMessage); }
    }

    /// <summary>POST with the backend's own refusal text (400/409 "message") surfaced as the error.</summary>
    private async Task<(JsonElement? Body, string? Error)> PostAsync(string path, object payload, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, payload, Json, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            JsonElement? body = text.Length == 0 ? null : JsonSerializer.Deserialize<JsonElement>(text, Json);
            if (response.IsSuccessStatusCode) return (body, null);
            return (null, body is { ValueKind: JsonValueKind.Object } b && b.TryGetProperty("message", out var m) ? m.GetString() : $"The request failed ({(int)response.StatusCode}).");
        }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        { return (null, BackendRequestClassifier.FromException(Title, e, $"POST {path}", ct).UserMessage); }
    }

    public async Task<(TestDataAssetDetail? Detail, string? Error)> AssetAsync(string id, CancellationToken ct = default)
    {
        try { return (await http.GetFromJsonAsync<TestDataAssetDetail>($"api/test-data/assets/{Uri.EscapeDataString(id)}", Json, ct), null); }
        catch (Exception e) when (BackendRequestClassifier.IsRequestFailure(e))
        { return (null, BackendRequestClassifier.FromException(Title, e, "GET api/test-data/assets", ct).UserMessage); }
    }
}
