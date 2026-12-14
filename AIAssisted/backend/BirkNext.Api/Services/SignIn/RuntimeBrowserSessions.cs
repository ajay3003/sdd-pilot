using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.BrowserAuthentication;
using Microsoft.Playwright;

namespace BirkNext.Api.Services.SignIn;

/// <summary>Why the engine could not give a tool an unattended browser session (None = it ran).</summary>
public enum BrowserSessionProblem { None, NotAvailable, NotApplicable, BrowserUnavailable, TargetUnavailable, SignInFailed }

/// <summary>An unattended browser session's run: the consumer's result, or the problem and the engine's shared reason text.</summary>
public sealed record BrowserSessionRun<T>(T? Result, BrowserSessionProblem Problem, string? Reason)
{
    public bool Succeeded => Problem == BrowserSessionProblem.None && Result is not null;
}

/// <summary>
/// Known gaps 2026-12-14 (FQR onto the engine): the browser-session part of the common sign-in engine. Frontend Quality Review's Browser Runtime and
/// Accessibility engines get their unattended browser session here — a fresh isolated login as the automation identity, only for the application
/// it is configured for, then the tool's own work on the signed-in page — instead of calling <see cref="UnattendedLoginService"/> themselves.
/// Behaviour is the login service's (no fallback to attended or anonymous); the reasons are the engine's shared texts. Outside Services/SignIn,
/// only the BrowserAuthentication folder itself and its settings controller use <see cref="UnattendedLoginService"/> (RuntimeSignInEngineGuardTests).
/// </summary>
public sealed class RuntimeBrowserSessions(UnattendedLoginService? unattended = null)
{
    public const string NotAvailableReason = "Unattended browser login is not available.";

    /// <summary>Whether this BirkNext instance has an unattended browser login at all.</summary>
    public bool UnattendedAvailable => unattended is not null;

    /// <summary>Why the unattended session cannot be used for <paramref name="targetUrl"/> before any login (null = it can be tried).</summary>
    public (BrowserSessionProblem Problem, string Reason)? UnattendedRefusal(string? targetUrl)
    {
        if (unattended is null) return (BrowserSessionProblem.NotAvailable, NotAvailableReason);
        return unattended.NotApplicableReason(targetUrl) is { } notApplicable ? (BrowserSessionProblem.NotApplicable, notApplicable) : null;
    }

    /// <summary>A fresh unattended login, then <paramref name="consumer"/> on the authenticated page. Requires the login to be Ready.</summary>
    public async Task<BrowserSessionRun<T>> RunUnattendedAsync<T>(Func<IPage, CancellationToken, Task<T>> consumer, CancellationToken ct)
    {
        if (unattended is null) return new(default, BrowserSessionProblem.NotAvailable, NotAvailableReason);
        var run = await unattended.RunAuthenticatedAsync(consumer, ct);
        if (run.Outcome == UnattendedLoginOutcome.Succeeded && run.Result is not null) return new(run.Result, BrowserSessionProblem.None, null);
        var problem = run.Outcome switch
        {
            UnattendedLoginOutcome.BrowserUnavailable => BrowserSessionProblem.BrowserUnavailable,
            UnattendedLoginOutcome.TargetUnavailable => BrowserSessionProblem.TargetUnavailable,
            _ => BrowserSessionProblem.SignInFailed,
        };
        return new(run.Result, problem, FailureReason(run.Outcome, run.Message));
    }

    /// <summary>The shared text for a failed unattended browser login.</summary>
    public static string FailureReason(UnattendedLoginOutcome outcome, string message) => $"Unattended login: {BrowserAuthenticationText.Outcome(outcome)}. {message}";
}
