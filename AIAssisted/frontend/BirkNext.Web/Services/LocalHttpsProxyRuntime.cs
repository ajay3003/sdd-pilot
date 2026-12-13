using System.Net.Http.Json;
using BirkNext.LocalHttpsProxy;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

public interface ILocalHttpsProxyApiService
{
    Task<LocalHttpsProxyStatus> GetRuntimeAsync();
    /// <summary>2026-12-13: whether runs in one Target Environment would use the proxy sign-in, as the server decides it (null = not available).</summary>
    Task<LocalHttpsProxyBinding?> BindingAsync(LocalHttpsProxyBindingRequest request) => Task.FromResult<LocalHttpsProxyBinding?>(null);
    Task<LocalHttpsProxyStatus> LaunchEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request);
    /// <summary>Closes only the browser this runtime launched, then opens it again on the current proxy port.</summary>
    Task<LocalHttpsProxyStatus> RestartEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request);
    Task<LocalHttpsProxyStatus> CheckCompatibilityAsync(LocalHttpsProxyScopeRequest request);
    Task<LocalHttpsProxyStatus> StartAsync(LocalHttpsProxyScopeRequest request);
    Task<LocalHttpsProxyStatus> StatusAsync(LocalHttpsProxySessionRequest request);
    Task<LocalHttpsProxyStatus> StopAsync(LocalHttpsProxySessionRequest request);
    Task<ProxyCertificateStatus> InstallCertificateAsync();
    Task<ProxyCertificateStatus> RemoveCertificateAsync();
    Task<AuthenticatedApiExecutionResult> ExecuteRestAsync(AuthenticatedRestRequest request);
    Task<AuthenticatedApiExecutionResult> ExecuteGraphQlAsync(AuthenticatedGraphQlRequest request);
    /// <summary>Cookie attributes observed in the running proxy session (never values).</summary>
    Task<IReadOnlyList<BirkNext.RuntimeSecurity.CookieObservation>> ObservedCookieAttributesAsync(LocalHttpsProxySessionRequest request) =>
        Task.FromResult<IReadOnlyList<BirkNext.RuntimeSecurity.CookieObservation>>([]);
    /// <summary>The attended session of an environment (metadata only: generation, expiry, identity reference). Never the credential.</summary>
    Task<AttendedSessionView> AttendedSessionAsync(LocalHttpsProxySessionRequest request) =>
        Task.FromResult(new AttendedSessionView(false, null, null, null, 0, null, "Attended sessions are not available in this host."));
    /// <summary>Ends the attended session (wipes the in-memory credential); the proxy keeps running and a new sign-in starts the next generation.</summary>
    Task<AttendedSessionView> EndAttendedSessionAsync(LocalHttpsProxySessionRequest request) => AttendedSessionAsync(request);
    /// <summary>2026-12-10: which APIs the dedicated browser has signed in to (Target Environments → Authentication → Sign-in per API).</summary>
    Task<IReadOnlyList<ApiSignInArea>> SignInAreasAsync(LocalHttpsProxySessionRequest request) => Task.FromResult<IReadOnlyList<ApiSignInArea>>([]);
    /// <summary>2026-12-13: Sign-in per API → «Open in dedicated browser»: the API's page (and its search) in the dedicated browser, through the Browser Companion.</summary>
    Task<ApiSignInOpenResult> OpenSignInAreaAsync(ApiSignInOpenRequest request) =>
        Task.FromResult(new ApiSignInOpenResult(false, "Opening pages in the dedicated browser is not available in this host."));
    /// <summary>The newest captured calls (at most 10) of one endpoint in the running proxy session. Memory only; masked.</summary>
    Task<IReadOnlyList<ObservedCall>> ObservedCallsAsync(ObservedCallQuery query) => Task.FromResult<IReadOnlyList<ObservedCall>>([]);
    /// <summary>Turns "Show real values" on or off for the session. Off wipes every captured value at once.</summary>
    Task<ObservedCallValuesState> SetObservedCallValuesAsync(ObservedCallValuesRequest request) =>
        Task.FromResult(new ObservedCallValuesState(false, "Captured calls are not available in this host."));
    /// <summary>Sends an edited copy of a read-only call (GET/HEAD or a GraphQL query) with the tester's own signed-in session.</summary>
    Task<ObservedCallResendResult> ResendObservedCallAsync(ObservedCallResendRequest request) =>
        Task.FromResult(new ObservedCallResendResult(false, "Resend is not available in this host."));
    /// <summary>Every captured call of the environment's running session, without bodies: the evidence for "Seen in real use".</summary>
    /// <summary>2026-12-11: forgets every captured call of the running session; null on success, else the reason.</summary>
    Task<string?> ClearObservedCallsAsync(LocalHttpsProxySessionRequest request) => Task.FromResult<string?>("Not available.");
    Task<ObservedCallsSnapshot> AllObservedCallsAsync(LocalHttpsProxySessionRequest request) => Task.FromResult(new ObservedCallsSnapshot());
    /// <summary>2026-12-06: «Run» on a testplan's API case (API Quality Review → Testplaner), through the backend.</summary>
    Task<BirkNext.TestPlanning.ApiCaseRunResult?> RunApiCaseAsync(BirkNext.TestPlanning.ApiCaseRunRequest request) => Task.FromResult<BirkNext.TestPlanning.ApiCaseRunResult?>(null);
    Task<IReadOnlyList<BirkNext.TestPlanning.ApiCaseRunResult>> ApiCaseRunsAsync(string profileId, IReadOnlyList<string>? planIds) =>
        Task.FromResult<IReadOnlyList<BirkNext.TestPlanning.ApiCaseRunResult>>([]);
    /// <summary>2026-12-10: «Kjør» on an API case sent from the case itself (no captured call, no proxy).</summary>
    Task<BirkNext.TestPlanning.ApiCaseRunResult?> RunApiCaseDirectAsync(BirkNext.TestPlanning.ApiCaseDirectRunRequest request) => Task.FromResult<BirkNext.TestPlanning.ApiCaseRunResult?>(null);
    /// <summary>2026-12-11 («Kjør som»): per person, whether a run as that person can sign in now (names and reasons only).</summary>
    Task<IReadOnlyList<BirkNext.TestPlanning.ApiCaseRunAsStatus>> RunAsStatusAsync(BirkNext.TestPlanning.ApiCaseRunAsStatusRequest request) =>
        Task.FromResult<IReadOnlyList<BirkNext.TestPlanning.ApiCaseRunAsStatus>>([]);
    /// <summary>2026-12-10: the request and response of such a run (memory only in the backend), or null.</summary>
    Task<ObservedCall?> ApiCaseExchangeAsync(string profileId, string callId) => Task.FromResult<ObservedCall?>(null);
    // 2026-12-10 (user: «use review real calls to manipulate the calls and save … delete and delete all»): saved real calls (this PC only).
    Task<IReadOnlyList<SavedCall>> SavedCallsAsync(string profileId) => Task.FromResult<IReadOnlyList<SavedCall>>([]);
    Task<SaveCallsResult> SaveCallsAsync(SaveCallsRequest request) => Task.FromResult(new SaveCallsResult(0, "Saving calls is not available in this host.", []));
    Task<SavedCall?> UpdateSavedCallAsync(string profileId, string id, SavedCallUpdate update) => Task.FromResult<SavedCall?>(null);
    Task DeleteSavedCallAsync(string profileId, string id) => Task.CompletedTask;
    Task<int> DeleteAllSavedCallsAsync(string profileId) => Task.FromResult(0);
    Task<ObservedCallResendResult> RunSavedCallAsync(string id, SavedCallRunRequest request) =>
        Task.FromResult(new ObservedCallResendResult(false, "Run again is not available in this host."));
}

public sealed class LocalHttpsProxyApiService(HttpClient http) : ILocalHttpsProxyApiService
{
    public async Task<LocalHttpsProxyStatus> GetRuntimeAsync() => (await http.GetFromJsonAsync<LocalHttpsProxyStatus>("api/local-https-proxy/runtime"))!;
    public async Task<LocalHttpsProxyBinding?> BindingAsync(LocalHttpsProxyBindingRequest request) => await PostAsync<LocalHttpsProxyBinding>("api/local-https-proxy/binding", request);
    public Task<LocalHttpsProxyStatus> LaunchEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request) => PostAsync<LocalHttpsProxyStatus>("api/local-https-proxy/launch-edge", request);
    public Task<LocalHttpsProxyStatus> RestartEdgeAsync(LocalHttpsProxyEdgeLaunchRequest request) => PostAsync<LocalHttpsProxyStatus>("api/local-https-proxy/edge/restart", request);
    /// <summary>2026-12-10: a case run the backend refuses because its plan was archived or deleted in Testplaner (409) says so.</summary>
    private async Task<BirkNext.TestPlanning.ApiCaseRunResult> PostRunAsync(string path, object body)
    {
        using var response = await http.PostAsJsonAsync(path, body);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            string? message = null;
            try { message = (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("message").GetString(); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or NotSupportedException) { }
            throw new HttpRequestException(message ?? "The testplan cannot be run any more.", null, System.Net.HttpStatusCode.Conflict);
        }
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<BirkNext.TestPlanning.ApiCaseRunResult>())!;
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        using var response = await http.PostAsJsonAsync(path, body);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public Task<LocalHttpsProxyStatus> CheckCompatibilityAsync(LocalHttpsProxyScopeRequest request) => PostAsync<LocalHttpsProxyStatus>("api/local-https-proxy/compatibility", request);
    public Task<LocalHttpsProxyStatus> StartAsync(LocalHttpsProxyScopeRequest request) => PostAsync<LocalHttpsProxyStatus>("api/local-https-proxy/start", request);
    public Task<LocalHttpsProxyStatus> StatusAsync(LocalHttpsProxySessionRequest request) => PostAsync<LocalHttpsProxyStatus>("api/local-https-proxy/status", request);
    public Task<LocalHttpsProxyStatus> StopAsync(LocalHttpsProxySessionRequest request) => PostAsync<LocalHttpsProxyStatus>("api/local-https-proxy/stop", request);
    public Task<ProxyCertificateStatus> InstallCertificateAsync() => PostAsync<ProxyCertificateStatus>("api/local-https-proxy/certificate/install", new LocalHttpsProxyCertificateRequest(true));
    public Task<ProxyCertificateStatus> RemoveCertificateAsync() => PostAsync<ProxyCertificateStatus>("api/local-https-proxy/certificate/remove", new LocalHttpsProxyCertificateRequest(true));
    public Task<AuthenticatedApiExecutionResult> ExecuteRestAsync(AuthenticatedRestRequest request) => PostAsync<AuthenticatedApiExecutionResult>("api/local-https-proxy/execute/rest", request);
    public Task<AuthenticatedApiExecutionResult> ExecuteGraphQlAsync(AuthenticatedGraphQlRequest request) => PostAsync<AuthenticatedApiExecutionResult>("api/local-https-proxy/execute/graphql", request);
    public async Task<IReadOnlyList<BirkNext.RuntimeSecurity.CookieObservation>> ObservedCookieAttributesAsync(LocalHttpsProxySessionRequest request) =>
        await PostAsync<List<BirkNext.RuntimeSecurity.CookieObservation>>("api/local-https-proxy/observed-cookie-attributes", request);
    public Task<AttendedSessionView> AttendedSessionAsync(LocalHttpsProxySessionRequest request) => PostAsync<AttendedSessionView>("api/local-https-proxy/attended-session", request);
    public async Task<IReadOnlyList<ApiSignInArea>> SignInAreasAsync(LocalHttpsProxySessionRequest request) =>
        await PostAsync<List<ApiSignInArea>>("api/local-https-proxy/sign-in-areas", request);
    public Task<ApiSignInOpenResult> OpenSignInAreaAsync(ApiSignInOpenRequest request) => PostAsync<ApiSignInOpenResult>("api/local-https-proxy/sign-in-areas/open", request);
    public Task<AttendedSessionView> EndAttendedSessionAsync(LocalHttpsProxySessionRequest request) => PostAsync<AttendedSessionView>("api/local-https-proxy/attended-session/end", request);
    public async Task<IReadOnlyList<ObservedCall>> ObservedCallsAsync(ObservedCallQuery query) =>
        await PostAsync<List<ObservedCall>>("api/local-https-proxy/observed-calls", query);
    public Task<ObservedCallValuesState> SetObservedCallValuesAsync(ObservedCallValuesRequest request) =>
        PostAsync<ObservedCallValuesState>("api/local-https-proxy/observed-calls/values", request);
    public Task<ObservedCallResendResult> ResendObservedCallAsync(ObservedCallResendRequest request) =>
        PostAsync<ObservedCallResendResult>("api/local-https-proxy/observed-calls/resend", request);
    public async Task<string?> ClearObservedCallsAsync(LocalHttpsProxySessionRequest request)
    {
        try { await PostAsync<System.Text.Json.JsonElement>("api/local-https-proxy/observed-calls/clear", request); return null; }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException) { return e.Message; }
    }
    public Task<ObservedCallsSnapshot> AllObservedCallsAsync(LocalHttpsProxySessionRequest request) =>
        PostAsync<ObservedCallsSnapshot>("api/local-https-proxy/observed-calls/all", request);
    public async Task<BirkNext.TestPlanning.ApiCaseRunResult?> RunApiCaseAsync(BirkNext.TestPlanning.ApiCaseRunRequest request) =>
        await PostRunAsync("api/local-https-proxy/observed-calls/run-case", request);
    public async Task<IReadOnlyList<BirkNext.TestPlanning.ApiCaseRunResult>> ApiCaseRunsAsync(string profileId, IReadOnlyList<string>? planIds) =>
        await PostAsync<List<BirkNext.TestPlanning.ApiCaseRunResult>>("api/local-https-proxy/observed-calls/case-runs", new { profileId, planIds });
    public async Task<BirkNext.TestPlanning.ApiCaseRunResult?> RunApiCaseDirectAsync(BirkNext.TestPlanning.ApiCaseDirectRunRequest request) =>
        await PostRunAsync("api/local-https-proxy/observed-calls/run-case-direct", request);
    public async Task<IReadOnlyList<BirkNext.TestPlanning.ApiCaseRunAsStatus>> RunAsStatusAsync(BirkNext.TestPlanning.ApiCaseRunAsStatusRequest request)
    {
        using var response = await http.PostAsJsonAsync("api/local-https-proxy/observed-calls/run-as-status", request);
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<List<BirkNext.TestPlanning.ApiCaseRunAsStatus>>() ?? [];
    }
    public async Task<ObservedCall?> ApiCaseExchangeAsync(string profileId, string callId)
    {
        using var response = await http.PostAsJsonAsync("api/local-https-proxy/observed-calls/case-exchange", new BirkNext.TestPlanning.ApiCaseExchangeQuery(profileId, callId));
        return response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ObservedCall>();
    }

    private static string Q(string v) => Uri.EscapeDataString(v);
    public async Task<IReadOnlyList<SavedCall>> SavedCallsAsync(string profileId) =>
        await http.GetFromJsonAsync<List<SavedCall>>($"api/local-https-proxy/saved-calls?profileId={Q(profileId)}") ?? [];
    public Task<SaveCallsResult> SaveCallsAsync(SaveCallsRequest request) => PostAsync<SaveCallsResult>("api/local-https-proxy/saved-calls", request);
    public async Task<SavedCall?> UpdateSavedCallAsync(string profileId, string id, SavedCallUpdate update)
    {
        using var response = await http.PutAsJsonAsync($"api/local-https-proxy/saved-calls/{Q(id)}?profileId={Q(profileId)}", update);
        return response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SavedCall>();
    }
    public async Task DeleteSavedCallAsync(string profileId, string id)
    {
        using var response = await http.DeleteAsync($"api/local-https-proxy/saved-calls/{Q(id)}?profileId={Q(profileId)}");
        if (response.StatusCode != System.Net.HttpStatusCode.NotFound) response.EnsureSuccessStatusCode();
    }
    public async Task<int> DeleteAllSavedCallsAsync(string profileId)
    {
        using var response = await http.DeleteAsync($"api/local-https-proxy/saved-calls?profileId={Q(profileId)}");
        var body = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        return body.TryGetProperty("deleted", out var n) ? n.GetInt32() : 0;
    }
    public Task<ObservedCallResendResult> RunSavedCallAsync(string id, SavedCallRunRequest request) =>
        PostAsync<ObservedCallResendResult>($"api/local-https-proxy/saved-calls/{Q(id)}/run", request);
}

/// <summary>
/// In-memory runtime state of the Local HTTPS proxy for the selected Target Environment. Independent of saved profiles: starting,
/// stopping, certificate actions and authenticated checks never touch a profile, never enter edit mode and are never persisted.
/// The status never contains a credential; the backend keeps it memory-only and exposes availability only.
/// </summary>
public sealed class LocalHttpsProxyRuntime(ILocalHttpsProxyApiService api) : IAsyncDisposable
{
    private LocalHttpsProxySessionRequest? _owner;
    private string? _identity;
    private long _generation;
    private long _operation;
    private CancellationTokenSource? _poll;
    private Task? _pollTask;
    private string? _selectedIdentity;
    private bool _disposed;

    public LocalHttpsProxyStatus Status { get; private set; } = new();

    /// <summary>
    /// Whether a browser has actually been routed through this proxy since it was started. BirkNext does not
    /// and cannot read Edge proxy settings, so observed traffic is the only proof that a browser was pointed
    /// at this port — and that fact has to outlive the proxy. The status is replaced when the proxy stops, but
    /// the browser is still pointed at the port, which is now closed. Runtime-only, never persisted.
    /// </summary>
    public bool BrowserWasRouted { get; private set; }

    /// <summary>Traffic reaching the proxy proves a browser was configured for it; nothing else does.</summary>
    private static bool Routed(LocalHttpsProxyStatus status) =>
        status.AuthenticatedRequestsObserved > 0 || status.AuthenticatedCredentialAvailable || status.ObservedNetworkEndpoints.Count > 0;
    public AuthenticatedApiExecutionResult? LastRestResult { get; private set; }
    public AuthenticatedApiExecutionResult? LastGraphQlResult { get; private set; }
    public string? LastExecutionError { get; private set; }
    public bool Busy { get; private set; }
    /// <summary>
    /// The backend has answered at least once for the selected environment. Until then the page says "Checking…"
    /// rather than rendering a default status as though it were a measurement.
    /// </summary>
    public bool Loaded { get; private set; }
    public event Action? Changed;

    /// <summary>Status is only valid for the environment configuration it was produced for; any relevant change reads as Stale.</summary>
    public LocalHttpsProxyStatus For(FrontendAnalysisProfile? profile) =>
        ForFingerprint(profile is null ? null : LocalHttpsProxyScope.Fingerprint(profile));

    /// <summary>
    /// Status for a precomputed proxy context fingerprint (e.g. <see cref="FrontendAnalysisContext.ReviewIdentity"/>); Stale when it does not
    /// match the running session. A stale status keeps every fact that is not bound to the session — the certificate (machine state), port
    /// and capability flags, and the session's own identity so the page can name it — and drops only what the session captured: the
    /// credential, observed traffic and endpoints. It used to be a blank record, which turned a trusted certificate into "Unknown" and a
    /// running proxy into "Not running" the moment the authentication configuration was saved.
    /// </summary>
    public LocalHttpsProxyStatus ForFingerprint(string? fingerprint) => _identity is null ||
        (fingerprint is not null && _identity == fingerprint)
        ? Status : Status with
        {
            State = LocalHttpsProxyState.Stale, AuthenticatedCredentialAvailable = false, AuthenticatedRequestsObserved = 0, ObservedNetworkEndpoints = [],
            Evidence = "This proxy session was started for another environment configuration. Its runtime is unchanged; restart or stop it explicitly.",
        };

    /// <summary>True when a proxy session is running for a configuration other than <paramref name="profile"/>'s current one.</summary>
    public bool RunningForOtherConfiguration(FrontendAnalysisProfile? profile) =>
        profile is not null && _owner is not null && _identity is not null && _identity != LocalHttpsProxyScope.Fingerprint(profile);

    public bool SessionActive => _owner is not null;

    /// <summary>Marks the first backend answer for this environment. Called by every path that sets Status from the backend.</summary>
    private void MarkLoaded() => Loaded = true;

    public async Task SynchronizeAsync(FrontendAnalysisProfile? profile)
    {
        if (_disposed || profile is null || Busy) return;
        var identity = LocalHttpsProxyScope.Fingerprint(profile);
        if (_selectedIdentity == identity) return;
        _selectedIdentity = identity;
        await CheckCompatibilityAsync(profile);
    }

    public async Task CheckCompatibilityAsync(FrontendAnalysisProfile profile)
    {
        if (Busy || _disposed) return;
        var generation = _generation;
        var identity = LocalHttpsProxyScope.Fingerprint(profile);
        Busy = true;
        Changed?.Invoke();
        try
        {
            // A live session is adopted as it is (it may belong to another configuration and is then named, never taken over). A runtime
            // that only remembers its last, stopped session is not a session: checking compatibility for THIS profile re-probes the
            // certificate and capability. Adopting the remembered one left the page bound to a configuration that no longer exists.
            var current = await api.GetRuntimeAsync();
            var result = current is { SessionId: not null } ? current : await api.CheckCompatibilityAsync(LocalHttpsProxyScope.Request(profile));
            if (generation != _generation || _disposed) return;
            Apply(result, profile.Id, identity);
            EnsurePolling();
        }
        catch { if (generation == _generation) { MarkLoaded(); Status = Status with { AuthenticatedCredentialAvailable = false, FailureReason = "Proxy status unavailable. Check that the local BirkNext backend is running, then retry." }; EnsurePolling(); } }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    public async Task StartAsync(FrontendAnalysisProfile profile)
    {
        if (Busy || _disposed) return;
        var generation = ++_generation;
        _identity = LocalHttpsProxyScope.Fingerprint(profile);
        var request = LocalHttpsProxyScope.Request(profile);
        Busy = true;
        Status = new() { State = LocalHttpsProxyState.Starting, Evidence = "Starting the loopback HTTPS proxy…" };
        Changed?.Invoke();
        try
        {
            var result = await api.StartAsync(request);
            if (generation != _generation || _disposed) return;
            Apply(result, request.ProfileId, request.ContextFingerprint);
            // A new session starts with no browser routed through it; the flag is not carried over from the last one.
            BrowserWasRouted = Routed(result);
            EnsurePolling();
        }
        catch { if (generation == _generation) Status = new() { State = LocalHttpsProxyState.Failed, FailureReason = "The local HTTPS proxy could not be started. Check that the local BirkNext backend is running in the local workstation mode." }; }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    /// <summary>
    /// Restarts the proxy for the profile's current configuration: stops the running session (which closes the dedicated browser it launched
    /// and wipes its in-memory credential), then starts a new one. Explicit only — saving a configuration never restarts anything.
    /// </summary>
    public async Task RestartAsync(FrontendAnalysisProfile profile)
    {
        if (Busy || _disposed) return;
        if (_owner is not null) await StopAsync();
        if (_owner is null) await StartAsync(profile);
    }

    /// <summary>
    /// Local data reset: forgets the session this observer was bound to (the backend stops the project-bound session itself), so the next
    /// synchronization checks compatibility for the then-selected profile and re-probes the certificate.
    /// </summary>
    public void ResetForLocalDataReset()
    {
        ++_generation;
        _owner = null; _identity = null; _selectedIdentity = null;
        Status = new(); Loaded = false; BrowserWasRouted = false; Busy = false;
        LastRestResult = null; LastGraphQlResult = null; LastExecutionError = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// "Recheck": with a live session, its status; without one, a compatibility check for the profile, which re-probes the certificate in
    /// the Windows user store. The plain runtime read only repeats what the backend last said.
    /// </summary>
    public Task RecheckAsync(FrontendAnalysisProfile profile) => _owner is not null ? RefreshAsync() : CheckCompatibilityAsync(profile);

    public async Task RefreshAsync()
    {
        if (_disposed || Busy) return;
        var generation = _generation;
        var operation = ++_operation;
        var before = (RuntimeSnapshot.Of(Status), BrowserWasRouted);
        try
        {
            var result = await api.GetRuntimeAsync();
            // Without a live session the backend answers with its last (possibly stopped, possibly another configuration's) description;
            // the profile-specific facts from this profile's compatibility check stay authoritative.
            // 2026-12-13 (stillness journeys): with no session before or after, the poll has nothing new to say about THIS profile — the
            // compatibility check's answer stays. Applying the runtime's generic description made the Authentication and Validation tabs
            // change (state, runtime id, target, evidence) 3 s after they had loaded, with nothing touched.
            if (result is { SessionId: null } && Status.SessionId is null && Loaded && result.State is not (LocalHttpsProxyState.Failed or LocalHttpsProxyState.Starting))
                result = Status;
            else if (result is { SessionId: null })
                result = result with { LocalIntegrationAvailable = Status.LocalIntegrationAvailable, EnvironmentAllowed = Status.EnvironmentAllowed,
                    PortAvailable = Status.PortAvailable, Certificate = Status.Certificate, ApprovedHosts = Status.ApprovedHosts,
                    CanStart = Status.CanStart, FailureReason = result.FailureReason ?? Status.FailureReason };
            if (generation == _generation && operation == _operation)
            {
                Apply(result, _owner?.ProfileId, _identity);
                if (Routed(result)) BrowserWasRouted = true;
            }
        }
        catch { if (generation == _generation && operation == _operation) Status = Status with { AuthenticatedCredentialAvailable = false, FailureReason = "Proxy status unavailable. Reconnecting to the backend; no stop was requested." }; }
        // 2026-12-13 (flicker audit): the 3 s poll raises Changed only when the status changed; every subscriber used to re-render every 3 s.
        if (generation == _generation && (RuntimeSnapshot.Of(Status), BrowserWasRouted) != before) Changed?.Invoke();
    }

    private async Task PollAsync(CancellationToken ct)
    {
        try { while (!ct.IsCancellationRequested) { await Task.Delay(3000, ct); await RefreshAsync(); } }
        catch (OperationCanceledException) { }
    }

    private void Apply(LocalHttpsProxyStatus result, string? profileId, string? fingerprint)
    {
        MarkLoaded();
        ArgumentNullException.ThrowIfNull(result);
        Status = result;
        // Only a live session is bound to a configuration. A stopped or never-started runtime describes this machine (certificate,
        // port, capability) and applies to whichever profile is selected; binding it made every later configuration read as Stale.
        _identity = result.SessionId is null ? null : result.ContextFingerprint ?? fingerprint;
        _owner = result.SessionId is { } id ? new(id, result.ProfileId ?? profileId!, _identity!) : null;
        BrowserWasRouted |= Routed(result);
    }

    private void EnsurePolling()
    {
        if (_poll is not null || _disposed) return;
        _poll = new();
        _pollTask = PollAsync(_poll.Token);
    }

    /// <summary>
    /// Closes the dedicated browser this runtime launched and opens it again on the current proxy port. For a browser
    /// left over from an earlier runtime: it is running, and pointed at a port that no longer exists.
    /// </summary>
    public Task RestartBrowserAsync() => OpenBrowserAsync(restart: true);

    public async Task OpenBrowserAsync(bool restart = false)
    {
        if (_owner is not { } owner || Busy || _disposed) return;
        Busy = true;
        var generation = _generation;
        try
        {
            var request = new LocalHttpsProxyEdgeLaunchRequest(owner.SessionId, owner.ProfileId, owner.ContextFingerprint);
            var result = restart ? await api.RestartEdgeAsync(request) : await api.LaunchEdgeAsync(request);
            if (generation == _generation) Apply(result, owner.ProfileId, owner.ContextFingerprint);
        }
        catch { if (generation == _generation) Status = Status with { FailureReason = "The dedicated proxy browser could not be opened." }; }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    public async Task StopAsync(LocalHttpsProxyState state = LocalHttpsProxyState.Stopped)
    {
        if (Busy || _disposed) return;
        var generation = ++_generation;
        var owner = _owner;
        if (owner is null) return;
        Busy = true;
        LastRestResult = null; LastGraphQlResult = null; LastExecutionError = null;
        Status = Status with { RuntimeStatus = LocalHttpsProxyRuntimePhase.Stopping };
        Changed?.Invoke();
        try
        {
            var result = await api.StopAsync(owner);
            if (generation == _generation) Apply(result, owner.ProfileId, owner.ContextFingerprint);
        }
        catch { if (generation == _generation) Status = Status with { FailureReason = "Stop could not be confirmed. Refresh status and retry." }; }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    public Task InstallCertificateAsync() => CertificateAsync(api.InstallCertificateAsync);
    public Task RemoveCertificateAsync() => CertificateAsync(api.RemoveCertificateAsync);

    private async Task CertificateAsync(Func<Task<ProxyCertificateStatus>> action)
    {
        if (Busy) return;
        var generation = _generation;
        Busy = true;
        Changed?.Invoke();
        try { var certificate = await action(); if (generation == _generation) Status = Status with { Certificate = certificate }; }
        catch { if (generation == _generation) Status = Status with { FailureReason = "The certificate action did not complete. Trust state is unchanged." }; }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    public async Task ExecuteRestCheckAsync(string url, string method = "GET")
    {
        if (_owner is not { } owner || Busy) return;
        var generation = _generation;
        Busy = true; LastExecutionError = null;
        Changed?.Invoke();
        try { var result = await api.ExecuteRestAsync(new(owner.SessionId, owner.ProfileId, owner.ContextFingerprint, method, url)); if (generation == _generation) LastRestResult = result; }
        catch { if (generation == _generation) LastExecutionError = "The authenticated REST check was rejected or did not complete. Only HTTPS GET/HEAD/OPTIONS on approved hosts with an available authenticated API context are allowed."; }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    public async Task ExecuteGraphQlCheckAsync(string endpointUrl, string query)
    {
        if (_owner is not { } owner || Busy) return;
        var generation = _generation;
        Busy = true; LastExecutionError = null;
        Changed?.Invoke();
        try { var result = await api.ExecuteGraphQlAsync(new(owner.SessionId, owner.ProfileId, owner.ContextFingerprint, endpointUrl, query)); if (generation == _generation) LastGraphQlResult = result; }
        catch { if (generation == _generation) LastExecutionError = "The authenticated GraphQL check was rejected or did not complete. Only a single query operation (no mutations or subscriptions) on approved HTTPS hosts is allowed."; }
        finally { if (generation == _generation) { Busy = false; Changed?.Invoke(); } }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        ++_generation;
        _poll?.Cancel();
        if (_pollTask is not null) await _pollTask;
        _poll?.Dispose();
        Changed = null;
        // This is a frontend observer. Only explicit user commands may stop the backend runtime.
    }
}
