using BirkNext.Api.Services.LocalHttpsProxy;
using BirkNext.LocalHttpsProxy;
using BirkNext.PerformanceTests;

namespace BirkNext.Api.Services.PerformanceTests;

/// <summary>A leased API credential for exactly one run. Its text form never shows the value (logs, records, exceptions).</summary>
public sealed class LeasedApiCredential(string token, DateTimeOffset expiresAt)
{
    internal string Token { get; } = token;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
    public override string ToString() => "[leased API credential]";
}

/// <summary>
/// The Target Environment API credential for performance runs. Attended (the default): the one the Local HTTPS proxy captured from the person's
/// own browser session (memory only, bound to the environment's approved HTTPS hosts). 2026-12-14 (common sign-in engine): Unattended (the
/// validated unattended login's per-API token, as the test identity) or Service credential (OAuth2 client credentials), signed in headless by
/// <see cref="BirkNext.Api.Services.SignIn.RuntimeSignInEngine"/>. Checked in Readiness and before a run starts; leased when its container starts;
/// memory only — never written to the k6 script, the run record or a report.
/// </summary>
internal static class PerformanceApiCredential
{
    /// <summary>Why the scenario cannot run with its credential (null = it can, or the scenario does not use it).</summary>
    public static string? Problem(TransientAuthenticatedApiContextStore? store, PerformanceTestDefinition d, string environmentId, AuthenticatedReviewIdentity? identity,
        DateTimeOffset now, BirkNext.Api.Services.SignIn.RuntimeSignInEngine? engine = null)
    {
        if (!PerformanceScenarioRuntime.UsesApiCredential(d)) return null;
        if (identity is { Headless: true })
        {
            if (HeadlessIdentityProblem(environmentId, identity) is { } who) return who;
            if (engine is null) return "The sign-in engine is not available in this BirkNext instance.";
            if (!Uri.TryCreate(d.TargetOrigin, UriKind.Absolute, out var api)) return "The scenario's target is not an absolute URL.";
            var check = engine.Check(BirkNext.Api.Services.SignIn.RuntimeSignInEngine.RequestFor(identity), api);
            return check.Ready ? null : check.Reason;
        }
        if (store is null) return "The Local HTTPS proxy credential store is not available in this BirkNext instance.";
        if (IdentityProblem(environmentId, identity) is { } problem) return problem;
        var descriptor = store.Describe(identity!.ProfileId!, identity.ContextFingerprint!);
        var inScope = descriptor is not null && Uri.TryCreate(d.TargetOrigin, UriKind.Absolute, out var target)
            && BirkNext.Api.Services.SignIn.AttendedProxyCredential.Scope(store, identity.ProfileId!, identity.ContextFingerprint!)?.ContainsUri(target) == true;
        return PerformanceScenarioRuntime.ApiCredentialProblem(descriptor is not null, inScope, descriptor?.ExpiresAt, now, d.Workload.TotalSeconds);
    }

    /// <summary>The credential for this run, or null with the reason (it may have expired or been replaced since the run was accepted).</summary>
    public static async Task<(LeasedApiCredential? Credential, string? Problem)> LeaseAsync(TransientAuthenticatedApiContextStore? store, PerformanceTestDefinition d, string environmentId,
        AuthenticatedReviewIdentity? identity, DateTimeOffset now, BirkNext.Api.Services.SignIn.RuntimeSignInEngine? engine = null, CancellationToken ct = default)
    {
        if (Problem(store, d, environmentId, identity, now, engine) is { } problem) return (null, problem);
        if (identity is { Headless: true })
        {
            var (leased, leaseProblem, _) = await engine!.LeaseBearerAsync(BirkNext.Api.Services.SignIn.RuntimeSignInEngine.RequestFor(identity), new Uri(d.TargetOrigin),
                TimeSpan.FromSeconds(d.Workload.TotalSeconds + PerformanceScenarioRuntime.ApiCredentialMarginSeconds), now, ct);
            return (leased, leaseProblem);
        }
        return BirkNext.Api.Services.SignIn.AttendedProxyCredential.TryLease(store!, identity!.ProfileId!, identity.ContextFingerprint!, new Uri(d.TargetOrigin), out var token, out var expiresAt)
            ? (new LeasedApiCredential(token, expiresAt), null)
            : (null, PerformanceScenarioRuntime.ApiCredentialProblem(false, false, null, now, 0));
    }

    /// <summary>Applies the run's credential to one validation request (in-process; the value never leaves the request).</summary>
    public static async Task<string?> ApplyAsync(TransientAuthenticatedApiContextStore? store, string environmentId, AuthenticatedReviewIdentity? identity, HttpRequestMessage request,
        BirkNext.Api.Services.SignIn.RuntimeSignInEngine? engine = null, CancellationToken ct = default)
    {
        if (identity is { Headless: true })
        {
            if (HeadlessIdentityProblem(environmentId, identity) is { } who) return who;
            if (engine is null) return "The sign-in engine is not available in this BirkNext instance.";
            var applied = await engine.ApplyAsync(BirkNext.Api.Services.SignIn.RuntimeSignInEngine.RequestFor(identity), request, ct);
            return applied.Problem;
        }
        if (store is null) return "The Local HTTPS proxy credential store is not available in this BirkNext instance.";
        if (IdentityProblem(environmentId, identity) is { } problem) return problem;
        return BirkNext.Api.Services.SignIn.AttendedProxyCredential.TryApply(store, identity!.ProfileId!, identity.ContextFingerprint!, request) ? null
            : PerformanceScenarioRuntime.ApiCredentialProblem(store.Describe(identity.ProfileId!, identity.ContextFingerprint!) is not null, false, null, DateTimeOffset.UtcNow, 0);
    }

    /// <summary>A headless credential is for this environment's own application only.</summary>
    private static string? HeadlessIdentityProblem(string environmentId, AuthenticatedReviewIdentity identity) =>
        !string.Equals(identity.ProfileId, environmentId, StringComparison.Ordinal) ? "The API credential belongs to another Target Environment than this performance test."
            : string.IsNullOrWhiteSpace(identity.TargetUrl) ? "The Target Environment's application URL was not sent with the request: open Performance Test Review from the Target Environment and try again."
            : null;

    /// <summary>The credential belongs to one Target Environment: the request must come from that environment's own proxy identity.</summary>
    private static string? IdentityProblem(string environmentId, AuthenticatedReviewIdentity? identity) =>
        identity is not { ProfileId.Length: > 0, ContextFingerprint.Length: > 0 }
            ? "The Target Environment's proxy identity was not sent with the request: open Performance Test Review from the Target Environment and try again."
            : !string.Equals(identity.ProfileId, environmentId, StringComparison.Ordinal)
                ? "The API credential belongs to another Target Environment than this performance test."
                : null;
}
