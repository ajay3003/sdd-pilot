using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// The single entry point the quality reviews (API, Integration, Front-end) use for anything authenticated. It resolves, from the
/// active Target Environment's saved <see cref="AuthenticatedTestingMethod"/> and the memory-only proxy context, a capability matrix and
/// executes approved authenticated API checks. Reviews never see a token, an Authorization header, cookies or a session id: they pass an
/// <see cref="AuthenticatedReviewIdentity"/> and receive sanitized results or a typed "unavailable/expired" outcome (never a silent
/// downgrade to a public request reported as authenticated).
/// </summary>
public interface IAuthenticatedReviewGateway
{
    AuthenticatedReviewCapabilities Resolve(AuthenticatedReviewIdentity identity);
    Task<AuthenticatedReviewExecutionOutcome> ExecuteRestAsync(AuthenticatedReviewIdentity identity, string httpMethod, string url, CancellationToken cancellationToken = default);
    Task<AuthenticatedReviewExecutionOutcome> ExecuteGraphQlQueryAsync(AuthenticatedReviewIdentity identity, string endpointUrl, string query, CancellationToken cancellationToken = default);
    /// <summary>Authenticated GraphQL introspection (schema metadata only). Same identity/scope/read-only rules as a query; never a mutation.</summary>
    Task<AuthenticatedGraphQlSchemaOutcome> FetchGraphQlSchemaAsync(AuthenticatedReviewIdentity identity, string endpointUrl, CancellationToken cancellationToken = default);

    /// <summary>
    /// Parameter-capable read-only request for safe fuzzing (query parameters, declared non-sensitive headers, one GraphQL query). The same
    /// identity/scope/read-only rules apply and the execution service re-validates method, host scope, headers and the query before the
    /// credential is applied. Implementations without this capability report it as rejected — never a silent public fallback.
    /// </summary>
    Task<AuthenticatedReviewExecutionOutcome> ExecuteSafeRequestAsync(AuthenticatedReviewIdentity identity, ApiQuality.Fuzzing.ApiSafeRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AuthenticatedReviewExecutionOutcome { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "Parameter-capable authenticated requests are not supported by this gateway." });
}

/// <remarks>2026-12-14 (common sign-in engine): an identity with Unattended or Service credential is signed in by
/// <see cref="BirkNext.Api.Services.SignIn.RuntimeSignInEngine"/> — no proxy, no browser — with the same read-only and approved-host rules.</remarks>
public sealed class AuthenticatedReviewGateway(IAuthenticatedApiExecutionService execution, ILocalHttpsProxyStatusQuery status, ILogger<AuthenticatedReviewGateway>? logger = null,
    BirkNext.Api.Services.SignIn.RuntimeSignInEngine? signIn = null) : IAuthenticatedReviewGateway
{
    private const string ProxyDomReason = "The Local HTTPS proxy provides authenticated API access only; authenticated DOM and browser-runtime inspection require a CDP browser context, which is unavailable.";
    private const string StartProxyReason = "Start the local proxy, sign in to the target application in the proxy-configured browser, and perform an authenticated action.";
    private const string ExpiredReason = "Authenticated API session expired. Continue using the target application in the proxy-configured browser to refresh the session.";
    private const string CdpReason = "This environment uses the Managed Edge (CDP) browser context. Authenticated API execution for reviews is available only with the Local HTTPS proxy method.";
    private const string ManualReason = "Manual verification only. No authenticated automation is available for this environment.";

    public AuthenticatedReviewCapabilities Resolve(AuthenticatedReviewIdentity identity)
    {
        if (identity.Headless)
        {
            var check = signIn?.CheckMode(BirkNext.Api.Services.SignIn.RuntimeSignInEngine.RequestFor(identity));
            var ready = check is { Ready: true };
            return new AuthenticatedReviewCapabilities
            {
                Method = identity.Method, ContextStatus = ready ? AuthenticatedApiContextStatus.Available : AuthenticatedApiContextStatus.WaitingForAuthenticatedTraffic,
                PublicApi = true, AuthenticatedApi = ready, AuthenticatedRest = ready, AuthenticatedGraphQlQuery = ready,
                AuthenticatedBrowserDom = false, AuthenticatedBrowserRuntime = false,
                Reason = check?.Reason ?? "The sign-in engine is not available in this BirkNext instance.",
            };
        }
        switch (identity.Method)
        {
            case AuthenticatedTestingMethod.LocalHttpsProxy:
            {
                var proxy = HasIdentity(identity) ? status.StatusForProfile(identity.ProfileId!, identity.ContextFingerprint!) : null;
                if (proxy is { AuthenticatedCredentialAvailable: true })
                    return new AuthenticatedReviewCapabilities
                    {
                        Method = identity.Method, ContextStatus = AuthenticatedApiContextStatus.Available,
                        PublicApi = true, AuthenticatedApi = true, AuthenticatedRest = true, AuthenticatedGraphQlQuery = true,
                        AuthenticatedBrowserDom = false, AuthenticatedBrowserRuntime = false,
                        ObservedHost = proxy.CredentialObservedHost, ExpiresAt = proxy.CredentialExpiresAt,
                        Reason = $"Authenticated via Local HTTPS Proxy (memory only). {ProxyDomReason}"
                    };
                var expired = proxy is { CredentialExpired: true };
                return new AuthenticatedReviewCapabilities
                {
                    Method = identity.Method,
                    ContextStatus = expired ? AuthenticatedApiContextStatus.Expired : AuthenticatedApiContextStatus.WaitingForAuthenticatedTraffic,
                    PublicApi = true, AuthenticatedApi = false, AuthenticatedRest = false, AuthenticatedGraphQlQuery = false,
                    AuthenticatedBrowserDom = false, AuthenticatedBrowserRuntime = false,
                    Reason = expired ? ExpiredReason : StartProxyReason
                };
            }
            case AuthenticatedTestingMethod.ManualOnly:
                return new AuthenticatedReviewCapabilities
                {
                    Method = identity.Method, ContextStatus = AuthenticatedApiContextStatus.NotApplicable,
                    PublicApi = true, AuthenticatedApi = false, AuthenticatedRest = false, AuthenticatedGraphQlQuery = false,
                    AuthenticatedBrowserDom = false, AuthenticatedBrowserRuntime = false, Reason = ManualReason
                };
            default: // ManagedEdgeCdp
                return new AuthenticatedReviewCapabilities
                {
                    Method = identity.Method, ContextStatus = AuthenticatedApiContextStatus.NotApplicable,
                    PublicApi = true, AuthenticatedApi = false, AuthenticatedRest = false, AuthenticatedGraphQlQuery = false,
                    AuthenticatedBrowserDom = false, AuthenticatedBrowserRuntime = false, Reason = CdpReason
                };
        }
    }

    public Task<AuthenticatedReviewExecutionOutcome> ExecuteRestAsync(AuthenticatedReviewIdentity identity, string httpMethod, string url, CancellationToken cancellationToken = default) =>
        identity.Headless ? HeadlessAsync(identity, s => execution.ExecuteRestWithSignInAsync(s, httpMethod, url, cancellationToken))
            : ExecuteAsync(identity, (p, f) => execution.ExecuteRestForProfileAsync(p, f, httpMethod, url, cancellationToken));

    public Task<AuthenticatedReviewExecutionOutcome> ExecuteGraphQlQueryAsync(AuthenticatedReviewIdentity identity, string endpointUrl, string query, CancellationToken cancellationToken = default) =>
        identity.Headless ? HeadlessAsync(identity, s => execution.ExecuteGraphQlQueryWithSignInAsync(s, endpointUrl, query, cancellationToken))
            : ExecuteAsync(identity, (p, f) => execution.ExecuteGraphQlQueryForProfileAsync(p, f, endpointUrl, query, cancellationToken));

    public Task<AuthenticatedReviewExecutionOutcome> ExecuteSafeRequestAsync(AuthenticatedReviewIdentity identity, ApiQuality.Fuzzing.ApiSafeRequest request, CancellationToken cancellationToken = default) =>
        identity.Headless ? HeadlessAsync(identity, s => execution.ExecuteSafeRequestWithSignInAsync(s, request, cancellationToken))
            : ExecuteAsync(identity, (p, f) => execution.ExecuteSafeRequestForProfileAsync(p, f, request, cancellationToken));

    /// <summary>2026-12-14: Unattended / Service credential — the engine signs each request; a refusal carries its specific reason, never a public fallback.</summary>
    private async Task<AuthenticatedReviewExecutionOutcome> HeadlessAsync(AuthenticatedReviewIdentity identity, Func<ReviewSignIn, Task<AuthenticatedApiExecutionResult>> execute)
    {
        if (signIn is null) return new() { Status = AuthenticatedExecutionStatus.NoContext, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "The sign-in engine is not available in this BirkNext instance." };
        try
        {
            var result = await execute(signIn.HeadlessReviewSignIn(identity));
            return new() { Status = AuthenticatedExecutionStatus.Executed, Mode = ReviewExecutionMode.AuthenticatedViaSignInEngine, Result = result, Message = result.Outcome };
        }
        catch (AuthenticatedContextUnavailableException ex) { return new() { Status = ex.Status, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Message }; }
        catch (ArgumentException ex) { return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Message }; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger?.LogWarning("Engine-signed review execution failed with {ExceptionType}.", ex.GetType().Name);
            return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "The authenticated request did not complete." };
        }
    }

    public async Task<AuthenticatedGraphQlSchemaOutcome> FetchGraphQlSchemaAsync(AuthenticatedReviewIdentity identity, string endpointUrl, CancellationToken cancellationToken = default)
    {
        if (identity.Headless)
        {
            if (signIn is null) return new() { Status = AuthenticatedExecutionStatus.NoContext, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "The sign-in engine is not available in this BirkNext instance." };
            try { return await execution.ExecuteGraphQlIntrospectionWithSignInAsync(signIn.HeadlessReviewSignIn(identity), endpointUrl, cancellationToken); }
            catch (AuthenticatedContextUnavailableException ex) { return new() { Status = ex.Status, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Message }; }
            catch (ArgumentException ex) { return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Message }; }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            { return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "The authenticated introspection request did not complete." }; }
        }
        if (identity.Method == AuthenticatedTestingMethod.ManualOnly)
            return new() { Status = AuthenticatedExecutionStatus.MethodNotProxy, Mode = ReviewExecutionMode.ManualNotExecuted, Message = ManualReason };
        if (identity.Method != AuthenticatedTestingMethod.LocalHttpsProxy)
            return new() { Status = AuthenticatedExecutionStatus.MethodNotProxy, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = CdpReason };
        if (!HasIdentity(identity))
            return new() { Status = AuthenticatedExecutionStatus.NoContext, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = StartProxyReason };
        try { return await execution.ExecuteGraphQlIntrospectionForProfileAsync(identity.ProfileId!, identity.ContextFingerprint!, endpointUrl, cancellationToken); }
        catch (AuthenticatedContextUnavailableException ex)
        {
            return new() { Status = ex.Status, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Status == AuthenticatedExecutionStatus.Expired ? ExpiredReason : ex.Message };
        }
        catch (ArgumentException ex)
        {
            return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Message };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger?.LogWarning("Authenticated GraphQL introspection failed with {ExceptionType}.", ex.GetType().Name);
            return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "The authenticated introspection request did not complete." };
        }
    }

    private async Task<AuthenticatedReviewExecutionOutcome> ExecuteAsync(AuthenticatedReviewIdentity identity, Func<string, string, Task<AuthenticatedApiExecutionResult>> execute)
    {
        if (identity.Method == AuthenticatedTestingMethod.ManualOnly)
            return new() { Status = AuthenticatedExecutionStatus.MethodNotProxy, Mode = ReviewExecutionMode.ManualNotExecuted, Message = ManualReason };
        if (identity.Method != AuthenticatedTestingMethod.LocalHttpsProxy)
            return new() { Status = AuthenticatedExecutionStatus.MethodNotProxy, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = CdpReason };
        if (!HasIdentity(identity))
            return new() { Status = AuthenticatedExecutionStatus.NoContext, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = StartProxyReason };
        try
        {
            var result = await execute(identity.ProfileId!, identity.ContextFingerprint!);
            return new() { Status = AuthenticatedExecutionStatus.Executed, Mode = ReviewExecutionMode.AuthenticatedViaLocalHttpsProxy, Result = result, Message = result.Outcome };
        }
        catch (AuthenticatedContextUnavailableException ex)
        {
            return new() { Status = ex.Status, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Status == AuthenticatedExecutionStatus.Expired ? ExpiredReason : ex.Message };
        }
        catch (ArgumentException ex)
        {
            // Unsafe method / non-approved query / bad URL: never falls back to an unauthenticated request.
            return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = ex.Message };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger?.LogWarning("Authenticated review execution failed with {ExceptionType}.", ex.GetType().Name);
            return new() { Status = AuthenticatedExecutionStatus.Rejected, Mode = ReviewExecutionMode.AuthenticatedUnavailable, Message = "The authenticated request did not complete." };
        }
    }

    private static bool HasIdentity(AuthenticatedReviewIdentity identity) =>
        !string.IsNullOrWhiteSpace(identity.ProfileId) && !string.IsNullOrWhiteSpace(identity.ContextFingerprint);
}
