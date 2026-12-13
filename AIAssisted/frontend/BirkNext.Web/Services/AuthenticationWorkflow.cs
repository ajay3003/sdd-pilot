using BirkNext.LocalHttpsProxy;
using BirkNext.Readiness;
using BirkNext.Web.Models;

namespace BirkNext.Web.Services;

/// <summary>Attended: a real person signs in (MFA possible) in a browser BirkNext can observe. Unattended: a separately authorized,
/// non-interactive identity configured under Unattended authentication on the same tab. Never interchangeable.</summary>
public enum AuthenticationMode { Attended, Unattended }

public enum AuthConfigurationDimension { Missing, Detected, Validated, Configured, Conflict }
public enum AuthSessionDimension { NotStarted, InProgress, Authenticated, Expired, Failed }
public enum AuthTestingDimension { NotConnected, Connected, Verified, Blocked }
public enum AuthWorkflowStepState { Done, Current, Waiting, Blocked, NotApplicable }

/// <summary>One step of the guided flow: its state, one sentence, and at most one action (an existing prerequisite action id, or one of
/// the workflow's own: verify, discovery, check, review).</summary>
public sealed record AuthWorkflowStep(string Id, string Title, AuthWorkflowStepState State, string StatusLabel, string Explanation,
    string? ActionLabel = null, string? ActionId = null, string? DisabledReason = null, int Pending = 0);

/// <summary>The unattended identity as the Authentication tab can see it (System Settings owns it). Never a secret.</summary>
public sealed record UnattendedIdentityStatus(bool Configured, string IdentityType, string? CredentialReference, string? LastVerification, bool? LastVerificationPassed);

public sealed record AuthenticationWorkflowState(
    AuthenticationMode Mode,
    AuthConfigurationDimension Configuration,
    AuthSessionDimension Session,
    AuthTestingDimension Testing,
    string PrimaryStatus,
    string PrimaryDetail,
    IReadOnlyList<AuthWorkflowStep> Steps)
{
    /// <summary>The single next action: the first current step that has one.</summary>
    public AuthWorkflowStep? Next => Steps.FirstOrDefault(s => s.State == AuthWorkflowStepState.Current && s.ActionId is not null);
    public bool CanContinueToDiscovery => Session == AuthSessionDimension.Authenticated || Testing is AuthTestingDimension.Connected or AuthTestingDimension.Verified;
}

/// <summary>
/// Configuration → (certificate → proxy → dedicated browser) → sign-in with MFA → verify session → continue to Endpoint Discovery, derived
/// from the existing pane state and prerequisite cards — never a second readiness model. Configuration readiness, session readiness and
/// testing readiness stay three answers: a configured provider is not a session, and a launched browser is not a sign-in.
/// </summary>
public static class AuthenticationWorkflow
{
    public const string VerifyAction = "workflow-verify", DiscoveryAction = "workflow-discovery", ReviewAction = "workflow-review",
        UnattendedSettingsAction = "workflow-unattended-settings", ApiSignInsAction = "workflow-api-sign-ins";

    public static AuthConfigurationDimension ConfigurationOf(AuthenticationPaneState pane, IReadOnlyList<AuthenticationAdoptionItem> adoption)
    {
        if (adoption.Any(a => a.Outcome == AuthenticationAdoptionOutcome.Conflict)) return AuthConfigurationDimension.Conflict;
        var agrees = adoption.Any(a => a.Outcome is AuthenticationAdoptionOutcome.Equal && a.Setting is AuthenticationAdoption.Authority or AuthenticationAdoption.ClientId);
        return pane.Configuration switch
        {
            AuthConfigurationState.Configured => agrees ? AuthConfigurationDimension.Validated : AuthConfigurationDimension.Configured,
            _ when pane.Detection is AuthDetectionState.Detected or AuthDetectionState.PartiallyDetected => AuthConfigurationDimension.Detected,
            AuthConfigurationState.Partial => AuthConfigurationDimension.Detected,
            _ => AuthConfigurationDimension.Missing,
        };
    }

    public static AuthSessionDimension SessionOf(AuthenticationPaneState pane, LocalHttpsProxyStatus? proxy, bool browserRouted, AuthenticatedTestingMethod method)
    {
        if (pane.TestingContext == AuthenticatedTestingState.Expired || proxy?.CredentialExpired == true) return AuthSessionDimension.Expired;
        if (pane.AuthenticatedApiAvailable || pane.AuthenticatedDomAvailable) return AuthSessionDimension.Authenticated;
        if (pane.Verification == AuthVerificationState.Failed) return AuthSessionDimension.Failed;
        if (method == AuthenticatedTestingMethod.LocalHttpsProxy && proxy?.State is LocalHttpsProxyState.Listening or LocalHttpsProxyState.WaitingForAuthenticatedTraffic && browserRouted) return AuthSessionDimension.InProgress;
        if (pane.TestingContext == AuthenticatedTestingState.WaitingForTraffic) return AuthSessionDimension.InProgress;
        return AuthSessionDimension.NotStarted;
    }

    public static AuthTestingDimension TestingOf(AuthenticationPaneState pane, bool authenticatedRequestObserved) => pane.TestingContext switch
    {
        AuthenticatedTestingState.ManualOnly or AuthenticatedTestingState.Expired => AuthTestingDimension.Blocked,
        AuthenticatedTestingState.Ready or AuthenticatedTestingState.Partial => authenticatedRequestObserved ? AuthTestingDimension.Verified : AuthTestingDimension.Connected,
        _ => AuthTestingDimension.NotConnected,
    };

    public static AuthenticationWorkflowState Derive(AuthenticationMode mode, AuthenticationPaneState pane, IReadOnlyList<AuthenticationAdoptionItem> adoption,
        AuthenticatedTestingMethod method, LocalHttpsProxyStatus? proxy, bool browserRouted, bool authenticatedRequestObserved, bool detectionRun,
        UnattendedIdentityStatus? unattended = null, IReadOnlyList<ApiSignInArea>? apiSignIns = null)
    {
        var configuration = ConfigurationOf(pane, adoption);
        var session = SessionOf(pane, proxy, browserRouted, method);
        var testing = TestingOf(pane, authenticatedRequestObserved);
        var steps = new List<AuthWorkflowStep>();
        var conflicts = adoption.Count(a => a.NeedsReview);

        var configOk = configuration is AuthConfigurationDimension.Validated or AuthConfigurationDimension.Configured;
        steps.Add(configuration switch
        {
            AuthConfigurationDimension.Conflict => new("configuration", "Configuration", AuthWorkflowStepState.Current, "Needs review",
                $"{conflicts} detected value{(conflicts == 1 ? "" : "s")} differ{(conflicts == 1 ? "s" : "")} from the saved configuration. Nothing was changed.", "Review configuration", ReviewAction),
            _ when configOk && !detectionRun => new("configuration", "Configuration", AuthWorkflowStepState.Current, "Saved — not checked against the target",
                "Compare the saved configuration with the target's public sign-in configuration. Saved values are never overwritten.", "Check against the target", AuthenticationSettingsChecks.CheckActionId),
            _ when configOk => new("configuration", "Configuration", AuthWorkflowStepState.Done, configuration == AuthConfigurationDimension.Validated ? "Detected and validated" : "Configured",
                "The authentication configuration this environment expects is saved."),
            _ when !detectionRun => new("configuration", "Configuration", AuthWorkflowStepState.Current, "Not checked",
                "Read the target's public sign-in configuration. Safe missing values are filled in; nothing that is saved is overwritten.", "Detect authentication", AuthenticationSettingsChecks.CheckActionId),
            _ when conflicts > 0 => new("configuration", "Configuration", AuthWorkflowStepState.Current, "Needs review",
                $"{conflicts} detected value{(conflicts == 1 ? "" : "s")} could not be validated automatically and need{(conflicts == 1 ? "s" : "")} a decision.", "Review configuration", ReviewAction),
            _ => new("configuration", "Configuration", AuthWorkflowStepState.Current, configuration == AuthConfigurationDimension.Detected ? "Partially detected" : "Missing",
                "The target did not expose enough to configure authentication automatically. Enter the expected values under Advanced.", "Check again", AuthenticationSettingsChecks.CheckActionId),
        });

        if (mode == AuthenticationMode.Unattended)
        {
            var u = unattended;
            steps.Add(u is { Configured: true }
                ? new("identity", "Unattended identity", AuthWorkflowStepState.Done, $"{u.IdentityType} configured",
                    $"Credential reference: {u.CredentialReference ?? "configured"} (the secret itself is never shown). Its permissions are granted separately from the browser application.")
                : new("identity", "Unattended identity", configOk ? AuthWorkflowStepState.Current : AuthWorkflowStepState.Waiting, "Not configured",
                    "An unattended run needs its own authorized identity: set it up in «Unattended login» below. The browser application's client ID is not a service identity.",
                    "Set up unattended login", UnattendedSettingsAction));
            steps.Add(u is { LastVerificationPassed: true }
                ? new("verify", "Verify access", AuthWorkflowStepState.Done, "Verified", u.LastVerification ?? "The target accepted the identity.")
                : u is { LastVerificationPassed: false }
                    ? new("verify", "Verify access", AuthWorkflowStepState.Blocked, "Failed", u.LastVerification ?? "The target did not accept the identity.")
                    : new("verify", "Verify access", u is { Configured: true } ? AuthWorkflowStepState.Current : AuthWorkflowStepState.Waiting, "Not verified",
                        "Verified only when the target accepts the identity with the required authorization (a safe, read-only request)."));
            steps.Add(new("discovery", "Endpoint Discovery", AuthWorkflowStepState.Waiting, "Source-only available",
                "Source-derived endpoints never need a sign-in. Authenticated runtime discovery needs a verified identity.", "Open Endpoint Discovery", DiscoveryAction));
            return Finish(mode, configuration, session, testing, steps);
        }

        var prereqs = pane.Readiness.Prerequisites.ToDictionary(p => p.Id, StringComparer.Ordinal);
        AuthWorkflowStep FromPrereq(string id, string title, string? blockedBy, string waitingText)
        {
            if (!prereqs.TryGetValue(id, out var p)) return new(id, title, AuthWorkflowStepState.NotApplicable, "Not needed", "Not part of the selected method.");
            // A step is never complete while the step it depends on is not (a browser "ready" without a running proxy cannot be observed).
            if (blockedBy is not null) return new(id, title, AuthWorkflowStepState.Waiting, "Waiting", waitingText, p.ActionLabel, null, blockedBy);
            if (p.State is AuthPrerequisiteState.Ok or AuthPrerequisiteState.NotRequired) return new(id, title, AuthWorkflowStepState.Done, p.StatusLabel, p.Explanation);
            return new(id, title, p.State == AuthPrerequisiteState.Failed ? AuthWorkflowStepState.Blocked : AuthWorkflowStepState.Current, p.StatusLabel, p.Explanation, p.ActionLabel, p.ActionId);
        }

        if (method == AuthenticatedTestingMethod.LocalHttpsProxy)
        {
            var cert = FromPrereq(AuthenticationReadinessPresentation.CertificateId, "HTTPS inspection certificate", null, "");
            steps.Add(cert);
            var proxyStep = FromPrereq(AuthenticationReadinessPresentation.ProxyId, "Local HTTPS proxy",
                cert.State is AuthWorkflowStepState.Done or AuthWorkflowStepState.NotApplicable ? null : "Trust the HTTPS inspection certificate first.", "Starts after the certificate is trusted.");
            steps.Add(proxyStep);
            steps.Add(FromPrereq(AuthenticationReadinessPresentation.BrowserId, "Dedicated browser",
                proxyStep.State is AuthWorkflowStepState.Done or AuthWorkflowStepState.NotApplicable ? null : "Start the proxy first — a browser without it cannot be observed.", "Opens once the proxy is listening."));
        }
        else if (method == AuthenticatedTestingMethod.ManagedEdgeCdp && prereqs.ContainsKey(AuthenticationReadinessPresentation.BrowserId))
            steps.Add(FromPrereq(AuthenticationReadinessPresentation.BrowserId, "Managed browser", null, ""));

        var setupDone = steps.Skip(1).All(s => s.State is AuthWorkflowStepState.Done or AuthWorkflowStepState.NotApplicable);
        if (method == AuthenticatedTestingMethod.ManualOnly)
        {
            steps.Add(new("sign-in", "Manual sign-in check", pane.Verification == AuthVerificationState.Verified ? AuthWorkflowStepState.Done : AuthWorkflowStepState.Current,
                pane.Verification == AuthVerificationState.Verified ? "Recorded" : "Not recorded",
                "A person signs in and records what they observed. This method gives no automated authenticated access."));
            steps.Add(new("discovery", "Endpoint Discovery", AuthWorkflowStepState.Waiting, "Source-only and unauthenticated",
                "Authenticated runtime discovery needs an automated method (local HTTPS proxy or managed browser).", "Open Endpoint Discovery", DiscoveryAction));
            return Finish(mode, configuration, session, testing, steps);
        }

        steps.Add(session switch
        {
            AuthSessionDimension.Authenticated => new("sign-in", "Sign in with MFA", AuthWorkflowStepState.Done, "Authentication session detected", "An authenticated session was observed through the dedicated browser."),
            AuthSessionDimension.Expired => new("sign-in", "Sign in with MFA", AuthWorkflowStepState.Current, "Session expired", "Sign in again in the dedicated browser."),
            AuthSessionDimension.InProgress => new("sign-in", "Sign in with MFA", AuthWorkflowStepState.Current, "Waiting for sign-in",
                "Complete the Microsoft sign-in (and MFA) in the dedicated browser. BirkNext never asks for your password or MFA code."),
            AuthSessionDimension.Failed => new("sign-in", "Sign in with MFA", AuthWorkflowStepState.Blocked, "Sign-in failed", "The recorded sign-in check failed. Sign in again."),
            _ => new("sign-in", "Sign in with MFA", setupDone ? AuthWorkflowStepState.Current : AuthWorkflowStepState.Waiting, "Sign-in not started",
                setupDone ? "Sign in in the dedicated browser. A browser launch alone is not a sign-in." : "Available once the steps above are done."),
        });
        steps.Add(testing switch
        {
            AuthTestingDimension.Verified => new("verify", "Verify session", AuthWorkflowStepState.Done, "Session verified", "An authenticated request succeeded with the captured context."),
            AuthTestingDimension.Connected => new("verify", "Verify session", AuthWorkflowStepState.Current, "Session detected — not verified",
                "Verify with an authorized, non-destructive request. A redirect or a cookie alone is not proof of authorization.", "Verify session", VerifyAction),
            AuthTestingDimension.Blocked => new("verify", "Verify session", AuthWorkflowStepState.Blocked, "Blocked", session == AuthSessionDimension.Expired ? "The session expired." : "This method gives no automated authenticated access."),
            _ => new("verify", "Verify session", AuthWorkflowStepState.Waiting, "Not verified", "Available after sign-in."),
        });
        var canContinue = session == AuthSessionDimension.Authenticated || testing is AuthTestingDimension.Connected or AuthTestingDimension.Verified;
        if (apiSignIns is not null) steps.Add(ApiSignInsStep(apiSignIns, session));
        steps.Add(new("discovery", "Continue to Endpoint Discovery", canContinue ? (testing == AuthTestingDimension.Verified ? AuthWorkflowStepState.Current : AuthWorkflowStepState.Waiting) : AuthWorkflowStepState.Waiting,
            canContinue ? "Authenticated discovery available" : "Source-only available",
            canContinue ? "Authenticated runtime discovery can use this session." : "Source-derived endpoints never need a sign-in; authenticated discovery waits for a session.",
            "Open Endpoint Discovery", DiscoveryAction));
        return Finish(mode, configuration, session, testing, steps);
    }

    /// <summary>
    /// 2026-12-10 (user: «cant we add these to this flow?»): one sign-in per API. The dedicated browser only signs in to an API when the
    /// application calls it, so a verified session can still be missing the sign-in for the API a testplan needs (HTTP 401 in the run).
    /// </summary>
    public static AuthWorkflowStep ApiSignInsStep(IReadOnlyList<ApiSignInArea> areas, AuthSessionDimension session)
    {
        const string title = "Sign-in per API";
        if (session != AuthSessionDimension.Authenticated && areas.All(a => a.State != ApiSignInState.SignedIn))
            return new("api-sign-ins", title, AuthWorkflowStepState.Waiting, "After sign-in", "Each API the application uses gets its own sign-in when the application calls it.");
        var needed = areas.Where(a => a.State != ApiSignInState.NoSignInNeeded).ToList();
        if (needed.Count == 0)
            return new("api-sign-ins", title, AuthWorkflowStepState.Current, "No API calls seen yet",
                "Use the application in the dedicated browser; every API it calls is listed here with its sign-in.");
        var signedIn = needed.Count(a => a.State == ApiSignInState.SignedIn);
        var label = $"{signedIn} of {needed.Count} API{(needed.Count == 1 ? "" : "s")} signed in";
        if (signedIn == needed.Count)
            return new("api-sign-ins", title, AuthWorkflowStepState.Done, label, "Every API the application has called has a sign-in in the dedicated browser.");
        var refused = needed.Any(a => a.State == ApiSignInState.Refused);
        return new("api-sign-ins", title, refused ? AuthWorkflowStepState.Blocked : AuthWorkflowStepState.Current, label,
            "BirkNext signs in each API for you: «Open in dedicated browser» on a line (or «Sign in to all remaining») opens the API's page in the dedicated browser, " +
            "in the tab you signed in with, and searches there (Person: /person, search «Anand»). You only sign in (with MFA) if the application asks. " +
            "Sign-ins are then checked automatically; «Check sign-ins» is only a fallback. Until an API is signed in, its runs are refused (HTTP 401) and not judged.",
            Pending: needed.Count - signedIn);
    }

    /// <summary>
    /// 2026-12-10 (user: «Cant we have list of all apis in Authentication flow pane?»): every API of the environment — the ones the dedicated
    /// browser's session has seen (with their sign-in) and the ones Endpoint Discovery knows that it has not called yet.
    /// </summary>
    public static IReadOnlyList<ApiSignInArea> AllApis(IReadOnlyList<ApiSignInArea> seen, IEnumerable<BirkNext.ApiReview.ApiReviewTarget> known, string? targetUrl)
    {
        var all = seen.ToList();
        var host = Uri.TryCreate(targetUrl, UriKind.Absolute, out var t) ? t.Host : null;
        foreach (var target in known)
        {
            if (host is null || !string.Equals(target.Host, host, StringComparison.OrdinalIgnoreCase)) continue;
            var segments = target.BasePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length < 2 || !string.Equals(segments[0], "api", StringComparison.OrdinalIgnoreCase)) continue;
            var path = $"/{segments[0]}/{segments[1]}".ToLowerInvariant();
            var knownOps = target.Operations.Select(o => o.OperationName is { Length: > 0 } n ? n : $"{o.Method} {o.Path}").Distinct(StringComparer.Ordinal).ToList();
            var index = all.FindIndex(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                // Seen in the session: add the operations Endpoint Discovery knows that the session has not called (Calls = 0).
                var have = all[index].Operations.Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
                all[index] = all[index] with { Operations = [.. all[index].Operations, .. knownOps.Where(n => !have.Contains(n)).Select(n => new ApiSignInOperation(n, null, 0))] };
                continue;
            }
            var name = char.ToUpperInvariant(segments[1][0]) + segments[1][1..];
            var page = $"{t!.Scheme}://{t.Authority}/{segments[1]}";
            var ops = knownOps.Select(n => new ApiSignInOperation(n, null, 0)).ToList();
            var action = ApiSignInActions.Text(ops, page);
            all.Add((target.AuthRequired || target.Source != BirkNext.ApiReview.ApiReviewTargetSource.DiscoveredTraffic
                ? new ApiSignInArea(name, path, ApiSignInState.NotSignedIn, null, null, page,
                    $"Not signed in yet. In the dedicated browser, in the tab you signed in with: {action ?? $"open {page} and use the page once"}. The sign-in is then checked automatically (or press Check sign-ins).")
                : new ApiSignInArea(name, path, ApiSignInState.NoSignInNeeded, null, null, page, "Known from Endpoint Discovery; no sign-in required.")) with { Operations = ops, Action = action });
        }
        return [.. all.OrderBy(a => a.State switch { ApiSignInState.Refused => 0, ApiSignInState.Expired => 1, ApiSignInState.NotSignedIn => 2, ApiSignInState.SignedIn => 3, _ => 4 }).ThenBy(a => a.Name)];
    }

    private static AuthenticationWorkflowState Finish(AuthenticationMode mode, AuthConfigurationDimension configuration, AuthSessionDimension session, AuthTestingDimension testing,
        List<AuthWorkflowStep> steps)
    {
        var next = steps.FirstOrDefault(s => s.State is AuthWorkflowStepState.Current or AuthWorkflowStepState.Blocked);
        var (status, detail) = (configuration, session, testing) switch
        {
            (AuthConfigurationDimension.Conflict, _, _) => ("Configuration needs review", "A detected value differs from the saved configuration. Nothing was changed."),
            // 2026-12-13 (status honesty): a verified session with APIs still not signed in says so in the title; the box is not green (Readiness).
            (_, AuthSessionDimension.Authenticated, AuthTestingDimension.Verified) when PendingApis(steps) is > 0 and var n =>
                ($"Signed in — Session verified · {n} API{(n == 1 ? "" : "s")} not signed in", "Runs for the APIs that are not signed in are refused (HTTP 401): see «Sign-in per API»."),
            (_, AuthSessionDimension.Authenticated, AuthTestingDimension.Verified) => ("Signed in — Session verified", "Authenticated testing can use this session."),
            (_, AuthSessionDimension.Authenticated, _) => ("Signed in — Verify the session", "A session was observed; verify it before relying on it."),
            (_, AuthSessionDimension.Expired, _) => ("Session expired — Sign in again", "The captured session is no longer valid."),
            (_, AuthSessionDimension.InProgress, _) => ("Waiting for sign-in", "Complete the sign-in in the dedicated browser."),
            (AuthConfigurationDimension.Missing, _, _) => ("Authentication not configured", next?.Explanation ?? ""),
            _ when mode == AuthenticationMode.Unattended => ("Unattended authentication", next?.Explanation ?? "Unattended identity verified."),
            _ when next is { } n => ($"{ConfigLabel(configuration)} — {n.Title}: {n.StatusLabel}", n.Explanation),
            _ => ($"{ConfigLabel(configuration)} — Sign-in not started", ""),
        };
        return new(mode, configuration, session, testing, status, detail, steps);
    }

    private static int PendingApis(IEnumerable<AuthWorkflowStep> steps) => steps.FirstOrDefault(s => s.Id == "api-sign-ins")?.Pending ?? 0;

    /// <summary>
    /// 2026-12-13 (status honesty: the status box was green «Signed in — Session verified» above «1 of 3 APIs signed in»): whether the attended
    /// sign-in is fully ready, decided by the readiness engine from the steps the tab lists. A configuration conflict or a blocked step blocks;
    /// a session that is not verified blocks the green state; APIs not signed in are a limit (their runs are refused). Green only when Ready.
    /// </summary>
    public static ReadinessEvaluation Readiness(AuthenticationWorkflowState state)
    {
        var facts = new List<ReadinessFact>();
        if (state.Configuration == AuthConfigurationDimension.Conflict)
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.SignIn, "Configuration needs review", "a detected value differs from the saved configuration"));
        foreach (var blocked in state.Steps.Where(s => s.State == AuthWorkflowStepState.Blocked))
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.SignIn, blocked.Title, blocked.StatusLabel));
        var verified = state.Mode == AuthenticationMode.Unattended
            ? state.Steps.Any(s => s.Id == "verify" && s.State == AuthWorkflowStepState.Done)
            : state.Testing == AuthTestingDimension.Verified;
        facts.Add(verified ? ReadinessFact.Ok(ReadinessAreas.SignIn, "Session verified")
            : ReadinessFact.Blocker(ReadinessAreas.SignIn, "Session not verified", state.PrimaryStatus));
        if (PendingApis(state.Steps) is > 0 and var n)
            facts.Add(ReadinessFact.Limit(ReadinessAreas.SignIn, $"{n} API{(n == 1 ? "" : "s")} not signed in", "runs for those APIs are refused (HTTP 401)",
                new ReadinessFix("Sign in per API", ActionId: ApiSignInsAction)));
        return ReadinessEngine.Evaluate(facts, new ReadinessLines(Ready: "Authenticated testing can use this session"));
    }

    public static string ConfigLabel(AuthConfigurationDimension c) => c switch
    {
        AuthConfigurationDimension.Validated => "Configuration validated",
        AuthConfigurationDimension.Configured => "Configuration saved",
        AuthConfigurationDimension.Detected => "Configuration detected",
        AuthConfigurationDimension.Conflict => "Configuration conflict",
        _ => "Configuration missing",
    };

    public static string SessionLabel(AuthSessionDimension s) => s switch
    {
        AuthSessionDimension.InProgress => "Sign-in in progress",
        AuthSessionDimension.Authenticated => "Authenticated",
        AuthSessionDimension.Expired => "Expired",
        AuthSessionDimension.Failed => "Failed",
        _ => "Not started",
    };

    public static string TestingLabel(AuthTestingDimension t) => t switch
    {
        AuthTestingDimension.Connected => "Connected",
        AuthTestingDimension.Verified => "Verified",
        AuthTestingDimension.Blocked => "Blocked",
        _ => "Not connected",
    };

    public static SemanticStatus StepStatus(AuthWorkflowStepState s) => s switch
    {
        AuthWorkflowStepState.Done => SemanticStatus.Completed,
        AuthWorkflowStepState.Current => SemanticStatus.NeedsReview,
        AuthWorkflowStepState.Blocked => SemanticStatus.Blocked,
        AuthWorkflowStepState.NotApplicable => SemanticStatus.NotApplicable,
        _ => SemanticStatus.NotRun,
    };
}
