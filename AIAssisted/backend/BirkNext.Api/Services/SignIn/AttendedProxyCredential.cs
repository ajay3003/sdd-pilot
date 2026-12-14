using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.SignIn;

/// <summary>
/// 2026-12-14 (common sign-in engine): the only door to the attended credential the Local HTTPS proxy captured from the tester's dedicated
/// browser. The proxy session hands what it observed in (<see cref="Capture"/>); the proxy's authenticated executor and the engine take it out
/// (<see cref="TryApply(TransientAuthenticatedApiContextStore, string, string, HttpRequestMessage)"/>, <see cref="TryLease"/>, <see cref="Scope"/>).
/// No service outside Services/SignIn touches the store's write/apply surface (RuntimeSignInEngineGuardTests).
/// </summary>
public static class AttendedProxyCredential
{
    private static ITransientCredentialSink Sink(TransientAuthenticatedApiContextStore store) => store;

    /// <summary>Keeps a bearer the proxy observed for one environment (memory only, bound to its approved hosts and API area).</summary>
    public static void Capture(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint, string observedHost, ApprovedHostSet scope,
        string bearerToken, DateTimeOffset expiresAt, string format, string? identity = null, string? observedPath = null) =>
        Sink(store).Store(profileId, contextFingerprint, observedHost, scope, bearerToken, expiresAt, format, identity, observedPath);

    /// <summary>The approved hosts of the environment's current attended context; null when none.</summary>
    public static ApprovedHostSet? Scope(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint) =>
        Sink(store).ScopeOf(profileId, contextFingerprint);

    public static bool TryApply(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint, HttpRequestMessage request) =>
        Sink(store).TryApply(profileId, contextFingerprint, request);

    public static bool TryApply(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint, HttpRequestMessage request, out AttendedSessionStamp? stamp) =>
        Sink(store).TryApply(profileId, contextFingerprint, request, out stamp);

    /// <summary>The environment's proxy session as a review sign-in for the read-only executor; re-validated at execution time (it may have
    /// expired or been invalidated since the review was planned). Throws <see cref="AuthenticatedContextUnavailableException"/> when unusable.</summary>
    public static ReviewSignIn ReviewSignIn(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint) =>
        new(Scope(store, profileId, contextFingerprint) ?? throw new AuthenticatedContextUnavailableException(AuthenticatedExecutionStatus.NoContext,
                "Authenticated API context unavailable. Perform an authenticated action in the browser through the proxy first."),
            (message, _) =>
            {
                if (!store.IsAuthenticatedApiContextAvailable(profileId, contextFingerprint))
                    throw new AuthenticatedContextUnavailableException(AuthenticatedExecutionStatus.Expired,
                        "Authenticated API session expired or was invalidated. Continue using the target application in the proxy-configured browser to refresh the session.");
                if (!TryApply(store, profileId, contextFingerprint, message))
                    throw new AuthenticatedContextUnavailableException(AuthenticatedExecutionStatus.OutOfScope, "The authenticated API context does not cover this request.");
                return Task.CompletedTask;
            },
            ReviewExecutionMode.AuthenticatedViaLocalHttpsProxy);

    /// <summary>Signs one request of a running proxy session (the legacy session-addressed executor); throws when the context is gone.</summary>
    public static void ApplyForSession(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint, HttpRequestMessage message)
    {
        if (!store.IsAuthenticatedApiContextAvailable(profileId, contextFingerprint))
            throw new InvalidOperationException("Authenticated API context unavailable. Perform an authenticated action in the browser through the proxy first.");
        if (!TryApply(store, profileId, contextFingerprint, message))
            throw new InvalidOperationException("The authenticated API context does not cover this request.");
    }

    public static bool TryLease(TransientAuthenticatedApiContextStore store, string profileId, string contextFingerprint, Uri target, out string bearerToken, out DateTimeOffset expiresAt) =>
        Sink(store).TryLease(profileId, contextFingerprint, target, out bearerToken, out expiresAt);
}
