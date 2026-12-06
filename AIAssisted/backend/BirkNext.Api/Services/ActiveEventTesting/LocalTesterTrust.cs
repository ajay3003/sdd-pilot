using System.Text.Json;
using BirkNext.Api.Services.IntegrationJourneys;
using BirkNext.Integrations;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.ActiveEventTesting;

/// <summary>
/// 2026-12-06 (user: «I dont want any blocker to run tests» … «Do it and it should be configurable»): Local Tester trust. On a loopback-only BirkNext in
/// Local Tester Mode (<see cref="LocalTrustedExecution.ModeActive"/>), a Target Environment of an allowed type (default Local, Development and QA — user 2026-12-06: «QA should also be trusted») is trusted
/// for active runs without a <c>TargetEnvironments:Trusted</c> entry in the backend configuration — every integration of it is enabled for active runs.
/// The tester's page registers the environment (id, name, type, address); the backend accepts it only while all of these hold:
/// Local Tester Mode active (no non-loopback listener) · the switch on (System Settings → Local Tester trust, default on) · an allowed type ·
/// never Production or RC · an address without a production marker. Configuration entries always win (they are the operator's).
/// Turning the switch off ends the trust at once; registrations are kept so turning it on again needs no new registration.
/// </summary>
public sealed class LocalTesterTrust
{
    public static readonly IReadOnlyList<string> DefaultTypes = ["Local", "Development", "QA"];
    /// <summary>Types the switch may ever allow: non-production test environments. Production and RC are never trusted this way.</summary>
    public static readonly IReadOnlyList<string> AllowedTypes = ["Local", "Development", "Test", "QA"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly object _gate = new();
    private readonly LocalTrustedExecution _local;
    private readonly string _path;
    private State _state;

    public sealed record Settings(bool Enabled, IReadOnlyList<string> EnvironmentTypes, bool ModeActive, string ModeDescription, IReadOnlyList<Registration> Environments);
    public sealed record Registration(string EnvironmentId, string DisplayName, string EnvironmentType, string? TargetUrl, DateTimeOffset At);
    public sealed record RegisterRequest(string EnvironmentId, string? DisplayName, string? EnvironmentType, string? TargetUrl);
    public sealed record RegisterResult(bool Trusted, string Detail);
    public sealed record SettingsRequest(bool Enabled, IReadOnlyList<string>? EnvironmentTypes);
    private sealed record State(bool Enabled, List<string> Types, Dictionary<string, Registration> Environments);

    public LocalTesterTrust(LocalTrustedExecution local, IHostEnvironment environment) : this(local, Path.Combine(AppDataLocation.Root(environment), "settings")) { }

    public LocalTesterTrust(LocalTrustedExecution local, string directory)
    {
        _local = local;
        _path = Path.Combine(directory, "local-tester-trust.json");
        _state = Read() ?? new State(true, [.. DefaultTypes], new(StringComparer.Ordinal));
    }

    public Settings Current()
    {
        lock (_gate) return new(_state.Enabled, [.. _state.Types], _local.ModeActive, _local.ModeDescription, [.. _state.Environments.Values.OrderBy(r => r.DisplayName)]);
    }

    public Settings Update(SettingsRequest request)
    {
        lock (_gate)
        {
            var types = (request.EnvironmentTypes ?? _state.Types).Select(t => t.Trim())
                .Where(t => AllowedTypes.Contains(t, StringComparer.OrdinalIgnoreCase))
                .Select(t => AllowedTypes.First(a => string.Equals(a, t, StringComparison.OrdinalIgnoreCase))).Distinct().ToList();
            _state = _state with { Enabled = request.Enabled, Types = types };
            Write();
        }
        return Current();
    }

    /// <summary>Why this environment may not be trusted by Local Tester trust, or null.</summary>
    public string? Refusal(string? environmentType, string? targetUrl)
    {
        if (!_local.ModeActive) return "Local Tester trust needs Local Tester Mode on a loopback-only BirkNext. " + _local.ModeDescription;
        bool enabled; List<string> types;
        lock (_gate) { enabled = _state.Enabled; types = _state.Types; }
        if (!enabled) return "Local Tester trust is off (System Settings → Local Tester trust).";
        var type = environmentType?.Trim() ?? "";
        if (IntegrationTemplates.IsProduction(type) || string.Equals(type, "RC", StringComparison.OrdinalIgnoreCase))
            return "Production and RC environments are never trusted by Local Tester trust.";
        if (!types.Contains(type, StringComparer.OrdinalIgnoreCase))
            return $"Local Tester trust covers {string.Join(", ", types)} environments; this one is {(type.Length == 0 ? "of unknown type" : type)} (System Settings → Local Tester trust).";
        if (Uri.TryCreate(targetUrl?.Trim(), UriKind.Absolute, out var url) && ActiveEventPolicy.LooksLikeProduction(url.Host))
            return "The environment's address carries a production marker.";
        return null;
    }

    public RegisterResult Register(RegisterRequest request)
    {
        var id = request.EnvironmentId?.Trim() ?? "";
        if (id.Length == 0 || id.Length > 200) return new(false, "A Target Environment id is required.");
        var registration = new Registration(id, string.IsNullOrWhiteSpace(request.DisplayName) ? id : request.DisplayName.Trim(),
            request.EnvironmentType?.Trim() ?? "", string.IsNullOrWhiteSpace(request.TargetUrl) ? null : request.TargetUrl.Trim(), DateTimeOffset.UtcNow);
        lock (_gate)
        {
            if (!_state.Environments.TryGetValue(id, out var existing) || existing with { At = registration.At } != registration)
            {
                _state.Environments[id] = registration;
                Write();
            }
        }
        return Refusal(registration.EnvironmentType, registration.TargetUrl) is { } refusal ? new(false, refusal)
            : new(true, $"Trusted for active runs by Local Tester trust ({registration.EnvironmentType}, every integration enabled).");
    }

    /// <summary>The trusted environment for this id, when it is registered and every condition holds now; otherwise null.</summary>
    public TrustedExecutionEnvironment? Resolve(string environmentId)
    {
        Registration? registration;
        lock (_gate) _state.Environments.TryGetValue(environmentId, out registration);
        if (registration is null || Refusal(registration.EnvironmentType, registration.TargetUrl) is not null) return null;
        return new TrustedExecutionEnvironment(registration.EnvironmentId, registration.DisplayName, registration.EnvironmentType, true, registration.TargetUrl, [],
            new Dictionary<string, string>()) { AllIntegrations = true, TrustedBy = "Local Tester trust" };
    }

    /// <summary>Why a registered environment is not trusted now (or that it is not registered).</summary>
    public string Reason(string environmentId)
    {
        Registration? registration;
        lock (_gate) _state.Environments.TryGetValue(environmentId, out registration);
        return registration is null ? "Not registered for Local Tester trust (open a test page with this Target Environment selected)."
            : Refusal(registration.EnvironmentType, registration.TargetUrl) ?? "Trusted by Local Tester trust.";
    }

    private State? Read()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var state = JsonSerializer.Deserialize<State>(File.ReadAllText(_path), Json);
            return state is null ? null : state with { Environments = new(state.Environments ?? [], StringComparer.Ordinal), Types = state.Types ?? [.. DefaultTypes] };
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return null; }
    }

    private void Write()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(_path)!); File.WriteAllText(_path, JsonSerializer.Serialize(_state, Json)); }
        catch (IOException) { }
    }
}

/// <summary>The configured registry first (the operator's), then Local Tester trust.</summary>
public sealed class CompositeTrustedExecutionEnvironmentRegistry(ITrustedExecutionEnvironmentRegistry configured, LocalTesterTrust local) : ITrustedExecutionEnvironmentRegistry
{
    public TrustedExecutionEnvironment? Resolve(string environmentId, out string reason)
    {
        if (configured.Resolve(environmentId, out reason) is { } trusted) return trusted;
        if (local.Resolve(environmentId) is { } tester)
        {
            reason = $"Trusted by Local Tester trust: {tester.DisplayName} ({tester.EnvironmentType}), every integration enabled for active runs.";
            return tester;
        }
        reason = $"{reason} Local Tester trust: {local.Reason(environmentId)}";
        return null;
    }

    public ActiveEventEnvironmentTrust Describe(string environmentId)
    {
        var described = configured.Describe(environmentId);
        if (described.Trusted || local.Resolve(environmentId) is not { } tester)
            return described.Trusted ? described : described with { Detail = $"{described.Detail} Local Tester trust: {local.Reason(environmentId)}" };
        return new ActiveEventEnvironmentTrust
        {
            EnvironmentId = environmentId, Trusted = true, DisplayName = tester.DisplayName, EnvironmentType = tester.EnvironmentType, ExecutionAllowed = true,
            IntegrationIds = [], Detail = ActiveEventPolicy.EnvironmentBlock(tester.EnvironmentType) ?? "Trusted by Local Tester trust (every integration enabled).",
        };
    }
}
