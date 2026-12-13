using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>
/// Client for IQR → Integration journeys (every journey pack). Readiness, journeys, architecture rules and the journey catalog are open
/// metadata; runs and history need the same ActiveEventExecute permission as Active Event Testing. A run request carries only ids and the
/// confirmation — never an endpoint, namespace, topic, payload, credential or environment type.
/// </summary>
public interface IIntegrationJourneysApiService
{
    Task<ActiveEventApiResult<IReadOnlyList<IntegrationJourneyPackView>>> PacksAsync(string environmentId, CancellationToken ct = default);
    Task<ActiveEventApiResult<ArchitectureRuleReport>> RulesAsync(string environmentId, string packId, CancellationToken ct = default);
    /// <summary>Every registered test pack described from its own metadata (journeys, verification views, rules, capabilities, navigation).</summary>
    Task<ActiveEventApiResult<IReadOnlyList<TestPackDescriptor>>> TestPacksAsync(CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<IReadOnlyList<TestPackDescriptor>>(null, "Test packs are not available.", null));
    /// <summary>The pack's source guidance: per declared configuration requirement, what its IQR-bound source declares (never applied).</summary>
    Task<ActiveEventApiResult<TestPackSourceGuidance>> SourceGuidanceAsync(string environmentId, string packId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<TestPackSourceGuidance>(null, "Source guidance is not available.", null));
    /// <summary>Stores the pack's safe, bound, unambiguous source-derived values into EMPTY fields (an explicit action; needs the configuration permission).</summary>
    Task<ActiveEventApiResult<BirkNext.SourceDomains.SourceConfigurationApplyResult>> ApplySourceGuidanceAsync(string environmentId, string packId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<BirkNext.SourceDomains.SourceConfigurationApplyResult>(null, "Applying source values is not available.", null));
    /// <summary>Every pack's logical sources and the stored snapshots they were matched against (read-only; a blank environment reads no bindings).</summary>
    Task<ActiveEventApiResult<SourceSetupView>> SourceSetupAsync(string? environmentId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<SourceSetupView>(null, "Source setup is not available.", null));
    /// <summary>Every pack's Add-integration templates resolved for one environment (read-only guidance; nothing is created or bound).</summary>
    Task<ActiveEventApiResult<IReadOnlyList<IntegrationTemplateView>>> IntegrationTemplatesAsync(string? environmentId, string? environmentType, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<IReadOnlyList<IntegrationTemplateView>>(null, "Integration templates are not available.", null));
    /// <summary>Validates and previews a setup profile against the current owners (read-only; nothing is changed).</summary>
    Task<ActiveEventApiResult<SetupProfilePreview>> PreviewSetupProfileAsync(string environmentId, string packId, SetupProfileRequest request, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<SetupProfilePreview>(null, "Setup profiles are not available.", null));
    /// <summary>Applies only the selected safe changes of a profile (explicit; needs the configuration permission).</summary>
    Task<ActiveEventApiResult<SetupApplyResult>> ApplySetupProfileAsync(string environmentId, string packId, SetupApplyRequest request, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<SetupApplyResult>(null, "Setup profiles are not available.", null));
    /// <summary>The environment's safe setup as a sanitized profile (or, with no environment, the placeholder example).</summary>
    Task<ActiveEventApiResult<SetupProfileExport>> ExportSetupProfileAsync(string? environmentId, string packId, SetupProfileFormat format, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<SetupProfileExport>(null, "Setup profiles are not available.", null));
    Task<ActiveEventApiResult<IntegrationJourneyRun>> StartAsync(IntegrationJourneyRunRequest request, CancellationToken ct = default);
    /// <summary>Validates a run without executing it (the backend makes no external call and records nothing).</summary>
    Task<ActiveEventApiResult<JourneyRunValidation>> ValidateAsync(IntegrationJourneyRunRequest request, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<JourneyRunValidation>(null, "Run validation is not available.", null));
    Task<ActiveEventApiResult<IntegrationJourneyRun>> GetAsync(Guid runId, CancellationToken ct = default);
    Task<ActiveEventApiResult<IReadOnlyList<IntegrationJourneyRunSummary>>> HistoryAsync(string environmentId, string packId, string? journeyId, JourneyRunState? state, CancellationToken ct = default);
    /// <summary>A recorded run's Payload &amp; Mapping Flow, built by the backend from the run's stored, redacted evidence (Not found when the pack has none).</summary>
    /// <summary>2026-12-06 Skolenærvær one-click: stored dry run, local period lock, cleanup. (2026-12-11: the default setup is a seed of the shared
    /// seed engine; nothing applies it when the Skolenærvær tab opens.)</summary>
    Task<ActiveEventApiResult<SkoleNaervaerDryRunResult>> SkoleNaervaerDryRunAsync(string environmentId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<SkoleNaervaerDryRunResult>(null, "Not available in this build.", System.Net.HttpStatusCode.NotImplemented));
    Task<ActiveEventApiResult<IReadOnlyList<SkoleNaervaerDryRun>>> SkoleNaervaerDryRunsAsync(string environmentId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<IReadOnlyList<SkoleNaervaerDryRun>>([], null, System.Net.HttpStatusCode.OK));
    Task<ActiveEventApiResult<LocalPeriodLockRun>> SkoleNaervaerLocalPeriodLockAsync(LocalPeriodLockRequest request, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<LocalPeriodLockRun>(null, "Not available in this build.", System.Net.HttpStatusCode.NotImplemented));
    Task<ActiveEventApiResult<IReadOnlyList<LocalPeriodLockRun>>> SkoleNaervaerLocalPeriodLocksAsync(string environmentId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<IReadOnlyList<LocalPeriodLockRun>>([], null, System.Net.HttpStatusCode.OK));
    Task<ActiveEventApiResult<SkoleNaervaerCleanupResult>> SkoleNaervaerCleanupAsync(string environmentId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<SkoleNaervaerCleanupResult>(null, "Not available in this build.", System.Net.HttpStatusCode.NotImplemented));
    Task<ActiveEventApiResult<PayloadFlowView>> PayloadFlowAsync(Guid runId, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<PayloadFlowView>(null, "Payload & Mapping Flow is not available.", null));
    /// <summary>2026-12-11: «Registrer i testplaner» after a run on Integration Quality Review → Skolenærvær (shared review write-back).</summary>
    Task<ActiveEventApiResult<IReadOnlyList<BirkNext.TestPlanning.ReviewCaseWrite>>> RecordIntegrationReviewAsync(BirkNext.TestPlanning.IntegrationReviewRecordRequest request, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<IReadOnlyList<BirkNext.TestPlanning.ReviewCaseWrite>>(null, "Ikke tilgjengelig i denne versjonen.", System.Net.HttpStatusCode.NotImplemented));
    /// <summary>2026-12-13: the Skolenærvær runs the server has already registered in testplaner for the project (restores «Allerede registrert»
    /// after a reload).</summary>
    Task<ActiveEventApiResult<IReadOnlyList<string>>> RecordedIntegrationReviewRunsAsync(string projectKey, CancellationToken ct = default) =>
        Task.FromResult(new ActiveEventApiResult<IReadOnlyList<string>>(null, "Ikke tilgjengelig i denne versjonen.", System.Net.HttpStatusCode.NotImplemented));
}

public sealed class IntegrationJourneysApiService(HttpClient http) : IIntegrationJourneysApiService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string E(string value) => Uri.EscapeDataString(value);

    public async Task<ActiveEventApiResult<IReadOnlyList<IntegrationJourneyPackView>>> PacksAsync(string environmentId, CancellationToken ct = default) =>
        List(await GetAsync<List<IntegrationJourneyPackView>>($"api/integration-journeys/packs?environmentId={E(environmentId)}", ct));

    public async Task<ActiveEventApiResult<IReadOnlyList<TestPackDescriptor>>> TestPacksAsync(CancellationToken ct = default) =>
        List(await GetAsync<List<TestPackDescriptor>>("api/integration-journeys/test-packs", ct));

    public Task<ActiveEventApiResult<ArchitectureRuleReport>> RulesAsync(string environmentId, string packId, CancellationToken ct = default) =>
        GetAsync<ArchitectureRuleReport>($"api/integration-journeys/packs/{E(packId)}/architecture-rules?environmentId={E(environmentId)}", ct);

    public Task<ActiveEventApiResult<TestPackSourceGuidance>> SourceGuidanceAsync(string environmentId, string packId, CancellationToken ct = default) =>
        GetAsync<TestPackSourceGuidance>($"api/integration-journeys/packs/{E(packId)}/source-guidance?environmentId={E(environmentId)}", ct);

    public Task<ActiveEventApiResult<SourceSetupView>> SourceSetupAsync(string? environmentId, CancellationToken ct = default) =>
        GetAsync<SourceSetupView>($"api/integration-journeys/source-setup?environmentId={E(environmentId ?? "")}", ct);

    public async Task<ActiveEventApiResult<IReadOnlyList<IntegrationTemplateView>>> IntegrationTemplatesAsync(string? environmentId, string? environmentType, CancellationToken ct = default) =>
        List(await GetAsync<List<IntegrationTemplateView>>($"api/integration-journeys/integration-templates?environmentId={E(environmentId ?? "")}&environmentType={E(environmentType ?? "")}", ct));

    public async Task<ActiveEventApiResult<BirkNext.SourceDomains.SourceConfigurationApplyResult>> ApplySourceGuidanceAsync(string environmentId, string packId, CancellationToken ct = default)
    {
        using var response = await http.SendForEnvironmentAsync(HttpMethod.Post, $"api/integration-journeys/packs/{E(packId)}/source-guidance/apply?environmentId={E(environmentId)}", null, environmentId, ct);
        return await ReadAsync<BirkNext.SourceDomains.SourceConfigurationApplyResult>(response, ct);
    }

    public async Task<ActiveEventApiResult<SetupProfilePreview>> PreviewSetupProfileAsync(string environmentId, string packId, SetupProfileRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/setup-profiles/{E(packId)}/preview?environmentId={E(environmentId)}", request, Json, ct);
        return await ReadAsync<SetupProfilePreview>(response, ct);
    }

    public async Task<ActiveEventApiResult<SetupApplyResult>> ApplySetupProfileAsync(string environmentId, string packId, SetupApplyRequest request, CancellationToken ct = default)
    {
        using var response = await http.SendJsonForEnvironmentAsync(HttpMethod.Post, $"api/setup-profiles/{E(packId)}/apply?environmentId={E(environmentId)}", request, Json, environmentId, ct);
        return await ReadAsync<SetupApplyResult>(response, ct);
    }

    public async Task<ActiveEventApiResult<SetupProfileExport>> ExportSetupProfileAsync(string? environmentId, string packId, SetupProfileFormat format, CancellationToken ct = default)
    {
        using var response = await http.GetAsync(string.IsNullOrWhiteSpace(environmentId) ? $"api/setup-profiles/{E(packId)}/example"
            : $"api/setup-profiles/{E(packId)}/export?environmentId={E(environmentId)}&format={format}", ct);
        return await ReadAsync<SetupProfileExport>(response, ct);
    }

    public async Task<ActiveEventApiResult<IntegrationJourneyRun>> StartAsync(IntegrationJourneyRunRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/integration-journeys/runs", request, Json, ct);
        return await ReadAsync<IntegrationJourneyRun>(response, ct);
    }

    public async Task<ActiveEventApiResult<JourneyRunValidation>> ValidateAsync(IntegrationJourneyRunRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/integration-journeys/runs/validate", request, Json, ct);
        return await ReadAsync<JourneyRunValidation>(response, ct);
    }

    public Task<ActiveEventApiResult<IntegrationJourneyRun>> GetAsync(Guid runId, CancellationToken ct = default) =>
        GetAsync<IntegrationJourneyRun>($"api/integration-journeys/runs/{runId}", ct);

    public Task<ActiveEventApiResult<PayloadFlowView>> PayloadFlowAsync(Guid runId, CancellationToken ct = default) =>
        GetAsync<PayloadFlowView>($"api/integration-journeys/runs/{runId}/payload-flow", ct);

    public async Task<ActiveEventApiResult<IReadOnlyList<IntegrationJourneyRunSummary>>> HistoryAsync(string environmentId, string packId, string? journeyId, JourneyRunState? state,
        CancellationToken ct = default) =>
        List(await GetAsync<List<IntegrationJourneyRunSummary>>($"api/integration-journeys/runs?environmentId={E(environmentId)}&packId={E(packId)}" +
            (journeyId is { Length: > 0 } journey ? $"&journeyId={E(journey)}" : "") + (state is { } s ? $"&state={s}" : ""), ct));

    private const string Skole = "api/integration-journeys/packs/skolenaervaer";

    public async Task<ActiveEventApiResult<SkoleNaervaerDryRunResult>> SkoleNaervaerDryRunAsync(string environmentId, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"{Skole}/dry-run?environmentId={E(environmentId)}", null, ct);
        return await ReadAsync<SkoleNaervaerDryRunResult>(response, ct);
    }

    public async Task<ActiveEventApiResult<IReadOnlyList<SkoleNaervaerDryRun>>> SkoleNaervaerDryRunsAsync(string environmentId, CancellationToken ct = default) =>
        List(await GetAsync<List<SkoleNaervaerDryRun>>($"{Skole}/dry-run?environmentId={E(environmentId)}", ct));

    public async Task<ActiveEventApiResult<LocalPeriodLockRun>> SkoleNaervaerLocalPeriodLockAsync(LocalPeriodLockRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"{Skole}/local-period-lock", request, Json, ct);
        return await ReadAsync<LocalPeriodLockRun>(response, ct);
    }

    public async Task<ActiveEventApiResult<IReadOnlyList<LocalPeriodLockRun>>> SkoleNaervaerLocalPeriodLocksAsync(string environmentId, CancellationToken ct = default) =>
        List(await GetAsync<List<LocalPeriodLockRun>>($"{Skole}/local-period-lock?environmentId={E(environmentId)}", ct));

    public async Task<ActiveEventApiResult<SkoleNaervaerCleanupResult>> SkoleNaervaerCleanupAsync(string environmentId, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"{Skole}/runs?environmentId={E(environmentId)}", ct);
        return await ReadAsync<SkoleNaervaerCleanupResult>(response, ct);
    }

    public async Task<ActiveEventApiResult<IReadOnlyList<BirkNext.TestPlanning.ReviewCaseWrite>>> RecordIntegrationReviewAsync(BirkNext.TestPlanning.IntegrationReviewRecordRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/integration-review/testplans/record", request, Json, ct);
        return List(await ReadAsync<List<BirkNext.TestPlanning.ReviewCaseWrite>>(response, ct));
    }

    public async Task<ActiveEventApiResult<IReadOnlyList<string>>> RecordedIntegrationReviewRunsAsync(string projectKey, CancellationToken ct = default) =>
        List(await GetAsync<List<string>>($"api/integration-review/testplans/recorded?projectKey={E(projectKey)}", ct));

    private async Task<ActiveEventApiResult<T>> GetAsync<T>(string url, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, ct);
        return await ReadAsync<T>(response, ct);
    }

    private static ActiveEventApiResult<IReadOnlyList<T>> List<T>(ActiveEventApiResult<List<T>> result) => new(result.Value, result.Error, result.Status);

    private static async Task<ActiveEventApiResult<T>> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return new(await response.Content.ReadFromJsonAsync<T>(Json, ct), null, response.StatusCode);
        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Sign-in required: journey runs and history need an authenticated BirkNext API token.",
            HttpStatusCode.Forbidden => "Not authorized: your account does not hold the ActiveEventExecute permission.",
            HttpStatusCode.NotFound => "Not found.",
            _ => null,
        };
        if (message is null)
        {
            try { message = (await response.Content.ReadFromJsonAsync<JsonElement>(Json, ct)).GetProperty("message").GetString(); }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or NotSupportedException) { }
        }
        return new(default, message ?? $"The backend refused the request (HTTP {(int)response.StatusCode}).", response.StatusCode);
    }
}

/// <summary>Plain-language labels and tones for journey states. Accepted/observed are never shown as passed.</summary>
public static class IntegrationJourneyPresentation
{
    public static string Readiness(JourneyReadinessState state) => state switch
    {
        JourneyReadinessState.Ready => "Ready",
        JourneyReadinessState.Partial => "Partial",
        JourneyReadinessState.NotReady => "Not ready",
        JourneyReadinessState.NotConfigured => "Not configured",
        _ => "Not available",
    };

    public static string ReadinessTone(JourneyReadinessState state) => state switch
    {
        JourneyReadinessState.Ready => "ready",
        JourneyReadinessState.Partial => "attention",
        _ => "neutral",
    };

    /// <summary>Execution capability only. Runnable means it may be started after confirmation — never that it passed.</summary>
    public static string Capability(JourneyScenarioCapabilityStatus status) => status switch
    {
        JourneyScenarioCapabilityStatus.Runnable => "Runnable",
        JourneyScenarioCapabilityStatus.ConditionallyRunnable => "Conditionally runnable",
        JourneyScenarioCapabilityStatus.OperatorRequired => "Operator required",
        JourneyScenarioCapabilityStatus.NotAssessed => "Not assessed",
        _ => "Blocked",
    };

    public static string CapabilityTone(JourneyScenarioCapabilityStatus status) => status switch
    {
        JourneyScenarioCapabilityStatus.Runnable => "ready",
        JourneyScenarioCapabilityStatus.ConditionallyRunnable or JourneyScenarioCapabilityStatus.OperatorRequired => "attention",
        JourneyScenarioCapabilityStatus.Blocked => "danger",
        _ => "neutral",
    };

    /// <summary>Whether BirkNext itself can start it now, kept apart from whether its result can be verified.</summary>
    public static string Execution(JourneyScenarioCapabilityStatus status) => status switch
    {
        JourneyScenarioCapabilityStatus.Runnable => "Available (after confirmation)",
        JourneyScenarioCapabilityStatus.ConditionallyRunnable => "After configuration",
        JourneyScenarioCapabilityStatus.OperatorRequired => "Not by BirkNext (operator)",
        _ => "Not available",
    };

    public static string Verification(JourneyResultVerification? verification) => verification switch
    {
        JourneyResultVerification.Verifiable => "Verifiable",
        JourneyResultVerification.Partial => "Partial",
        JourneyResultVerification.NotVerifiable => "Not verifiable",
        _ => "Not declared",
    };

    /// <summary>Counts per status in a fixed order (e.g. "3 conditionally runnable · 6 not assessed"); never a pass rate.</summary>
    public static string CapabilitySummary(IEnumerable<JourneyScenarioCapabilityStatus> statuses)
    {
        var counts = statuses.GroupBy(status => status).ToDictionary(group => group.Key, group => group.Count());
        return string.Join(" · ", Enum.GetValues<JourneyScenarioCapabilityStatus>().Where(counts.ContainsKey)
            .Select(status => $"{counts[status]} {Capability(status).ToLowerInvariant()}"));
    }

    public static string Step(JourneyStepState state) => state switch
    {
        JourneyStepState.NotVerified => "Not verified",
        JourneyStepState.UnexpectedResult => "Unexpected result",
        JourneyStepState.NotAssessed => "Not assessed",
        _ => state.ToString(),
    };

    public static string StepTone(JourneyStepState state) => state switch
    {
        JourneyStepState.Verified => "ready",
        JourneyStepState.UnexpectedResult => "danger",
        JourneyStepState.Accepted or JourneyStepState.Observed or JourneyStepState.Sent => "attention",
        _ => "neutral",
    };

    public static string Run(JourneyRunState state) => state switch
    {
        JourneyRunState.Completed => "Completed (all mandatory steps verified)",
        JourneyRunState.Partial => "Partial",
        JourneyRunState.NotVerified => "Not verified",
        _ => state.ToString(),
    };

    public static string Rule(ArchitectureRuleOutcome outcome) => outcome switch
    {
        ArchitectureRuleOutcome.Conforms => "Conforms",
        ArchitectureRuleOutcome.PotentialDeviation => "Potential deviation",
        _ => "Not assessed",
    };

    public static string RuleTone(ArchitectureRuleOutcome outcome) => outcome switch
    {
        ArchitectureRuleOutcome.Conforms => "ready",
        ArchitectureRuleOutcome.PotentialDeviation => "attention",
        _ => "neutral",
    };

    public static string Expectation(ArchitectureRuleExpectation expectation) =>
        expectation == ArchitectureRuleExpectation.MustDependOn ? "Must use" : "Must not use";

    public static string Category(JourneyPrerequisiteCategory category) => category switch
    {
        JourneyPrerequisiteCategory.TrustedEnvironment => "Active execution",
        JourneyPrerequisiteCategory.SourceEvidence => "Source evidence",
        JourneyPrerequisiteCategory.SyntheticData => "Synthetic test data",
        JourneyPrerequisiteCategory.DownstreamVerification => "Downstream verification",
        JourneyPrerequisiteCategory.Executor => "Execution",
        _ => category.ToString(),
    };

    public static string Kind(JourneyStepKind kind) => kind switch
    {
        JourneyStepKind.SourceChange => "Source change",
        JourneyStepKind.ExternalAuthentication => "External authentication",
        JourneyStepKind.ExternalSubmission => "External submission",
        JourneyStepKind.ExternalAcceptance => "External acceptance",
        JourneyStepKind.MessageTransport => "Message transport",
        JourneyStepKind.PayloadRetrieval => "Payload retrieval",
        JourneyStepKind.StructuralValidation => "Structural validation",
        JourneyStepKind.DomainIntake => "Domain intake",
        JourneyStepKind.IdentityLookup => "Identity lookup",
        JourneyStepKind.DomainState => "Domain state",
        JourneyStepKind.BrokerDelivery => "Broker delivery",
        JourneyStepKind.ConsumerProcessing => "Consumer processing",
        JourneyStepKind.DownstreamVerification => "Downstream verification",
        _ => kind.ToString(),
    };

    public static string Source(IntegrationJourneyView view)
    {
        var items = view.Prerequisites.Where(item => item.Category is JourneyPrerequisiteCategory.SourceEvidence or JourneyPrerequisiteCategory.Contract).ToArray();
        if (items.Length == 0) return "Not evaluated";
        var ready = items.Count(item => item.State == JourneyReadinessState.Ready);
        return ready == items.Length ? "Source verified" : ready == 0 ? "Not source verified" : $"{ready} of {items.Length} source checks verified";
    }

    public static string Configuration(IntegrationJourneyView view)
    {
        var items = view.Prerequisites.Where(item => item.Category == JourneyPrerequisiteCategory.Integration && item.Key.StartsWith("integration:", StringComparison.Ordinal)).ToArray();
        return items.Length == 0 ? "No integration required" : items.All(item => item.State == JourneyReadinessState.Ready) ? "Configured" :
            items.Any(item => item.State == JourneyReadinessState.NotConfigured) ? "Not configured" : "Configured · not enabled for active runs";
    }

    public static string Verification(IntegrationJourneyView view) => view.LastRun is { } last
        ? $"{Run(last.State)} · {last.VerifiedSteps} of {last.TotalSteps} steps verified"
        : view.Maturity.RuntimeVerified ? "Runtime verified" : "Not verified (no run)";
}
