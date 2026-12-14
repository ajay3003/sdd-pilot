using System.Diagnostics;
using System.Text.RegularExpressions;
using BirkNext.BrowserAuthentication;
using Microsoft.Playwright;

namespace BirkNext.Api.Services.BrowserAuthentication;

public sealed record UnattendedLoginAttempt(UnattendedLoginOutcome Outcome, string Message, long DurationMs)
{
    /// <summary>Per-step results (Microsoft Entra ID flow); empty for the generic login form.</summary>
    public List<UnattendedLoginStep> Steps { get; init; } = [];
    /// <summary>2026-12-14: how BirkNext signed in (engine, window, profile, user agent, Entra ids), as structured fields.</summary>
    public UnattendedRunFacts? Run { get; init; }
}

/// <summary>
/// 2026-12-14 (user: «we need to know HOW BirkNext signed in»): the facts of the current run, filled in by whoever learns them — the launcher (which
/// engine started, Edge skipped by policy), the runner (window, user agent, version) and the Entra ID flow (request id, correlation id, timestamp) —
/// without new parameters, like <see cref="UnattendedLoginTrace.Current"/>. Structured fields only; nothing secret is ever put here.
/// </summary>
internal sealed class UnattendedRunRecorder
{
    private static readonly AsyncLocal<UnattendedRunRecorder?> CurrentRun = new();
    private readonly object _gate = new();
    private UnattendedRunFacts _facts;

    private UnattendedRunRecorder(UnattendedRunFacts facts) => _facts = facts;

    public static UnattendedRunRecorder? Current => CurrentRun.Value;

    public UnattendedRunFacts Facts { get { lock (_gate) return _facts; } }

    public static UnattendedRunRecorder Start(bool hidden, DateTimeOffset startedAt)
    {
        var recorder = new UnattendedRunRecorder(new UnattendedRunFacts { Hidden = hidden, FreshProfile = true, StartedAt = startedAt });
        CurrentRun.Value = recorder;
        return recorder;
    }

    public void Update(Func<UnattendedRunFacts, UnattendedRunFacts> change) { lock (_gate) _facts = change(_facts); }

    public static void End() => CurrentRun.Value = null;
}

/// <param name="RedirectWaitMs">Microsoft Entra ID: how long the application may take (script start, sign-in button) to redirect to Entra ID.</param>
public sealed record UnattendedLoginTimeouts(int LoginTimeoutMs = 60_000, int NavigationTimeoutMs = 15_000, int FieldWaitMs = 5_000, int RedirectWaitMs = 20_000);

/// <summary>Starts the isolated automation browser. Replaceable in tests; the default launches bundled Chromium headless.</summary>
public interface IUnattendedLoginBrowserLauncher
{
    Task<(IPlaywright Playwright, IBrowser Browser)> LaunchAsync(CancellationToken ct);

    /// <summary>2026-12-11: the configured automation browser, then the fallback. Test launchers keep the one-argument form.</summary>
    Task<(IPlaywright Playwright, IBrowser Browser)> LaunchAsync(UnattendedLoginBrowser automation, UnattendedLoginBrowser fallback, CancellationToken ct) => LaunchAsync(ct);

    /// <summary>2026-12-14: «Validate with a visible window» starts the browser with its window shown (still unattended: nothing waits for a person).</summary>
    Task<(IPlaywright Playwright, IBrowser Browser)> LaunchAsync(UnattendedLoginBrowser automation, UnattendedLoginBrowser fallback, bool visibleWindow, CancellationToken ct) =>
        LaunchAsync(automation, fallback, ct);
}

/// <summary>
/// 2026-12-14: whether a browser window can be shown here. A Windows service runs in session 0 without a desktop; Linux needs a display server.
/// Null = available; otherwise the reason «Validate with a visible window» is disabled.
/// </summary>
public static class UnattendedVisibleWindow
{
    public static string? UnavailableReason()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (Process.GetCurrentProcess().SessionId == 0 || !Environment.UserInteractive)
                    return "BirkNext runs as a service without a desktop here, so no browser window can be shown.";
            }
            catch (InvalidOperationException) { }
            return null;
        }
        if (OperatingSystem.IsLinux() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
            return "BirkNext runs without a display here (no desktop session), so no browser window can be shown.";
        return null;
    }
}

/// <summary>
/// 2026-12-10 (user screenshot: «Validation failed — Browser engine unavailable» on the tester's machine, while the same build started
/// Chromium elsewhere): Playwright's bundled Chromium first, then the installed Microsoft Edge, then the installed Chrome — the other BirkNext
/// browser features already use the installed Edge. Each is headless with a fresh temporary profile; the runner opens a new, empty context.
/// When none starts, the exception names every engine tried and why, so the reason is shown and logged instead of discarded.
/// </summary>
public sealed class PlaywrightUnattendedLoginBrowserLauncher(ILogger<PlaywrightUnattendedLoginBrowserLauncher>? logger = null) : IUnattendedLoginBrowserLauncher
{
    /// <summary>2026-12-11 (user: «cant we use edge instead of chromium»; then «settings instead of hardcoded»): the engines come from the
    /// unattended login settings — the automation browser, then the fallback (seeded: Microsoft Edge, then bundled Chromium). Edge is skipped
    /// at once where the policy RemoteDebuggingAllowed = 0 forbids automation (outside intern sone).</summary>

    internal const float LaunchTimeoutMs = 20_000;

    /// <summary>The machine or user Edge policy <c>RemoteDebuggingAllowed = 0</c> (Bufdir PCs outside intern sone): Edge cannot be automated.</summary>
    internal static bool EdgeAutomationBlockedByPolicy()
    {
        if (!OperatingSystem.IsWindows()) return false;
        foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Edge");
                if (key?.GetValue("RemoteDebuggingAllowed") is int value && value == 0) return true;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        }
        return false;
    }

    public Task<(IPlaywright Playwright, IBrowser Browser)> LaunchAsync(CancellationToken ct) =>
        LaunchAsync(UnattendedLoginBrowsers.DefaultAutomation, UnattendedLoginBrowsers.DefaultFallback, ct);

    internal static (string? Channel, string Name)? Engine(UnattendedLoginBrowser browser) => browser switch
    {
        UnattendedLoginBrowser.Edge => ("msedge", "Microsoft Edge"),
        UnattendedLoginBrowser.Chromium => (null, "bundled Chromium"),
        UnattendedLoginBrowser.Chrome => ("chrome", "Google Chrome"),
        _ => null,
    };

    public Task<(IPlaywright Playwright, IBrowser Browser)> LaunchAsync(UnattendedLoginBrowser automation, UnattendedLoginBrowser fallback, CancellationToken ct) =>
        LaunchAsync(automation, fallback, visibleWindow: false, ct);

    public async Task<(IPlaywright Playwright, IBrowser Browser)> LaunchAsync(UnattendedLoginBrowser automation, UnattendedLoginBrowser fallback, bool visibleWindow, CancellationToken ct)
    {
        var engines = new[] { automation, automation == fallback ? UnattendedLoginBrowser.None : fallback }
            .Select(b => Engine(b) is { } e ? (e.Channel, e.Name, Browser: b) : ((string? Channel, string Name, UnattendedLoginBrowser Browser)?)null)
            .OfType<(string? Channel, string Name, UnattendedLoginBrowser Browser)>().ToList();
        UnattendedLoginTrace.Current?.Note($"browser settings: automation {UnattendedLoginBrowsers.Text(automation)}, fallback {UnattendedLoginBrowsers.Text(fallback)}");
        IPlaywright playwright;
        try { playwright = await Playwright.CreateAsync(); }
        catch (Exception ex) when (ex is PlaywrightException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            throw new InvalidOperationException($"The Playwright driver could not start: {UnattendedLoginRunner.FirstLine(ex.Message)}", ex);
        }
        var problems = new List<string>();
        foreach (var (channel, name, which) in engines)
        {
            ct.ThrowIfCancellationRequested();
            // 2026-12-11 (QA: the validation timed out after 196 s): Edge with RemoteDebuggingAllowed = 0 never answers the automation
            // handshake, and Playwright waits 180 s by default. Skip it when the policy says so, and never wait more than 20 s for it.
            if (channel == "msedge" && EdgeAutomationBlockedByPolicy())
            {
                problems.Add($"{name}: blocked by the Edge policy RemoteDebuggingAllowed = 0");
                UnattendedLoginTrace.Current?.Note($"browser engine: {name} skipped — the Edge policy RemoteDebuggingAllowed = 0 forbids automation on this PC");
                UnattendedRunRecorder.Current?.Update(f => f with { EdgeBlockedByPolicy = true });
                continue;
            }
            UnattendedLoginTrace.Current?.Note($"browser engine: starting {name} ({(visibleWindow ? "visible window" : "hidden window")}) …");
            try
            {
                var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = channel, Headless = !visibleWindow, Timeout = LaunchTimeoutMs, Args = ["--no-sandbox", "--disable-dev-shm-usage"] });
                if (problems.Count > 0) logger?.LogWarning("Unattended login browser: {Engine} started after {Failures}", name, string.Join(" | ", problems));
                else logger?.LogInformation("Unattended login browser: {Engine}", name);
                UnattendedLoginTrace.Current?.Note($"browser engine: {name} started");
                UnattendedRunRecorder.Current?.Update(f => f with { Browser = which, Hidden = !visibleWindow });
                return (playwright, browser);
            }
            catch (Exception ex) when (ex is PlaywrightException or System.ComponentModel.Win32Exception or IOException or TimeoutException)
            {
                problems.Add($"{name}: {UnattendedLoginRunner.FirstLine(ex.Message)}");
                UnattendedLoginTrace.Current?.Note($"browser engine: {name} did not start — {UnattendedLoginRunner.FirstLine(ex.Message)}");
            }
        }
        playwright.Dispose();
        throw new InvalidOperationException(string.Join(" | ", problems));
    }
}

/// <summary>
/// The deterministic unattended login: a fresh browser and a new, empty browser context per run (no profile directory, cookies, storage or
/// session from any attended flow), navigate → recognise the login page → fill login name and password → submit → wait for explicit
/// success evidence. Then, and only then, the consumer runs on the same page; the context and browser are closed afterwards.
/// <para>Safety: one login attempt. Only a failed navigation (transient) is retried once; a rejected credential is never retried, so the
/// test account is not locked. An MFA, one-time-code, authenticator or conditional-access challenge stops the login — it is never automated.
/// The whole login is bounded by <see cref="UnattendedLoginTimeouts.LoginTimeoutMs"/>. Logs carry outcome, duration and target origin only.</para>
/// </summary>
/// <para>Microsoft Entra ID: with that provider, or whenever the generic flow lands on an Entra ID host, <see cref="EntraIdLoginFlow"/> signs in
/// and reports each step. <paramref name="entraHosts"/> is the set of Entra ID sign-in hosts (tests: a loopback fake).</para>
public sealed class UnattendedLoginRunner(IUnattendedLoginBrowserLauncher launcher, ILogger<UnattendedLoginRunner> logger, UnattendedLoginTimeouts? timeouts = null,
    IReadOnlySet<string>? entraHosts = null, string? diagnosticsDirectory = null)
{
    private readonly UnattendedLoginTimeouts _timeouts = timeouts ?? new();
    private readonly EntraIdLoginFlow _entra = new(entraHosts ?? EntraIdLoginFlow.DefaultEntraHosts, timeouts ?? new());

    private const string DefaultUsernameSelector = "input[autocomplete='username'], input[type='email'], input[name='loginfmt'], input[name*='user' i], input[id*='user' i], input[name*='login' i], input[name*='email' i], input[type='text']";
    private const string DefaultPasswordSelector = "input[type='password']";
    private const string DefaultSubmitSelector = "button[type='submit'], input[type='submit'], button:has-text('Sign in'), button:has-text('Log in'), button:has-text('Logg inn'), button:has-text('Next'), button:has-text('Neste')";
    internal const string ChallengeSelector = "input[autocomplete='one-time-code'], input[name*='otp' i], input[id*='otp' i], input[name*='totp' i], #idTxtBx_SAOTCC_OTC, #idDiv_SAOTCAS_Title, #idDiv_SAOTCC_Title, [data-mfa-challenge]";

    private static readonly Regex ChallengeText = new(@"verification code|one-time (pass)?code|one-time password|authenticator|approve (the |this |your )?sign[- ]?in|two-step verification|two-factor|2-step|multi-factor|\bmfa\b|enter (the )?code|security code|engangskode|tofaktor|bekreft (at det er deg|innlogging)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    internal static readonly Regex ConditionalAccessText = new(@"conditional access|you can't get there from here|you cannot access this right now|device (is not|must be) (managed|compliant|registered)|blocked by (your|an?) (organization|admin|policy)|sign-?in (was )?blocked|access (has been |is )?blocked",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RejectionText = new(@"incorrect|invalid (user|login|password|credentials)|wrong (user|password)|not recognized|does not exist|login failed|sign-?in failed|authentication failed|feil (brukernavn|passord)|ugyldig",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>2026-12-11 (QA: «Trenger mer informasjon» before any username was typed, while a manual InPrivate sign-in from intern sone
    /// goes straight in): a failed login keeps a screenshot of every open window and its address (no query: it may carry tokens) in
    /// <c>App_Data/…/unattended-login-diagnostics</c>, overwritten by the next failure. Sensitive inputs are cleared before the screenshot;
    /// the files never leave this machine.
    /// 2026-12-14: other accounts are hidden on each window before its screenshot (and in its title); a window where that cannot be done gets
    /// no screenshot («screenshot withheld: could not hide other accounts»).</summary>
    private async Task SaveFailureScreensAsync(IBrowserContext context, UnattendedLoginOutcome outcome, string? testIdentity)
    {
        if (diagnosticsDirectory is null) return;
        try
        {
            Directory.CreateDirectory(diagnosticsDirectory);
            foreach (var old in Directory.GetFiles(diagnosticsDirectory, "last-failure-*")) File.Delete(old);
            var lines = new List<string> { $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}  outcome {outcome}" };
            lines.Add($"browser {context.Browser?.BrowserType.Name} {context.Browser?.Version}");
            var index = 0;
            foreach (var window in context.Pages.Where(p => !p.IsClosed))
            {
                index++;
                var address = Uri.TryCreate(window.Url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}{u.AbsolutePath}" : "(no address)";
                lines.Add($"window {index}: {address}  title «{BrowserAuthenticationText.MaskAccounts(await window.TitleAsync(), testIdentity)}»");
                if (index == 1) lines.Add($"user agent {await window.EvaluateAsync<string>("() => navigator.userAgent")}");
                var shot = $"last-failure-{index}.png";
                if (!await UnattendedScreenshotMask.ScreenshotAsync(window, System.IO.Path.Combine(diagnosticsDirectory, shot), testIdentity))
                {
                    lines.Add($"window {index}: {shot} not saved ({BrowserAuthenticationText.ScreenshotWithheldNote})");
                    UnattendedLoginTrace.Current?.Note($"failure screen of window {index}: {shot} not saved ({BrowserAuthenticationText.ScreenshotWithheldNote})");
                    UnattendedLoginTrace.Withheld(shot);
                }
            }
            await File.WriteAllLinesAsync(System.IO.Path.Combine(diagnosticsDirectory, "last-failure-windows.txt"), lines);
            logger.LogInformation("Unattended login: failure screens saved to {Directory}", diagnosticsDirectory);
        }
        catch (Exception ex) when (ex is PlaywrightException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            logger.LogWarning("Unattended login: the failure screens could not be saved: {Reason}", ex.Message);
        }
    }

    /// <summary>Signs in and, on success, runs <paramref name="consumer"/> on the authenticated page.</summary>
    public Task<(UnattendedLoginAttempt Attempt, T? Result)> RunAsync<T>(UnattendedLoginSettings settings, UnattendedLoginCredential credential,
        Func<IPage, CancellationToken, Task<T>>? consumer, CancellationToken ct) => RunAsync(settings, credential, consumer, visibleWindow: false, ct);

    /// <param name="visibleWindow">2026-12-14: «Validate with a visible window» — the same unattended run with the browser window shown, for comparison.</param>
    public async Task<(UnattendedLoginAttempt Attempt, T? Result)> RunAsync<T>(UnattendedLoginSettings settings, UnattendedLoginCredential credential,
        Func<IPage, CancellationToken, Task<T>>? consumer, bool visibleWindow, CancellationToken ct)
    {
        var recorder = UnattendedRunRecorder.Start(hidden: !visibleWindow, DateTimeOffset.Now);
        try
        {
            var (attempt, result) = await RunCoreAsync(settings, credential, consumer, visibleWindow, ct);
            return (attempt with { Run = recorder.Facts }, result);
        }
        finally { UnattendedRunRecorder.End(); }
    }

    private async Task<(UnattendedLoginAttempt Attempt, T? Result)> RunCoreAsync<T>(UnattendedLoginSettings settings, UnattendedLoginCredential credential,
        Func<IPage, CancellationToken, Task<T>>? consumer, bool visibleWindow, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var origin = SafeOrigin(settings.LoginUrl);
        IPlaywright? playwright = null; IBrowser? browser = null; IBrowserContext? context = null;
        var trace = UnattendedLoginTrace.Start(diagnosticsDirectory, origin);
        if (trace is not null) trace.TestIdentity = credential.LoginName;
        var traceOutcome = "not finished"; var traceMessage = "";
        try
        {
            try { (playwright, browser) = await launcher.LaunchAsync(settings.AutomationBrowser ?? UnattendedLoginBrowsers.DefaultAutomation, settings.FallbackBrowser ?? UnattendedLoginBrowsers.DefaultFallback, visibleWindow, ct); }
            catch (Exception ex) when (ex is PlaywrightException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
            {
                // 2026-12-10: the reason was discarded, so «Browser engine unavailable» could not be acted on. It is logged and shown (no secret is
                // involved yet: nothing has been typed or sent).
                logger.LogWarning("Unattended login: the automation browser could not start for {Origin}: {Reason}", origin, ex.Message);
                (traceOutcome, traceMessage) = (nameof(UnattendedLoginOutcome.BrowserUnavailable), ex.Message);
                return (Done(UnattendedLoginOutcome.BrowserUnavailable, $"The automation browser could not start. {Shorten(FirstLine(ex.Message))}", clock, origin), default);
            }
            // A new context is empty: nothing from an attended session, profile or earlier run is visible to it.
            context = await browser.NewContextAsync(new BrowserNewContextOptions { IgnoreHTTPSErrors = false, AcceptDownloads = false });
            // 2026-12-14 (AVD: Edge's Windows single sign-on made Entra ask about the Windows account): this context's Entra ID authorize requests
            // ask for a fresh sign-in as the test identity (prompt=login, login_hint). This context only — never an attended sign-in.
            await EntraFreshSignIn.InstallAsync(context, _entra.IsEntraHost, credential.LoginName);
            var page = await context.NewPageAsync();
            string? userAgent = null;
            try { userAgent = await page.EvaluateAsync<string>("() => navigator.userAgent"); } catch (PlaywrightException) { }
            var started = browser;
            // A launcher that does not say which engine it started (a test double) is read from the browser itself: Playwright's own Chromium.
            UnattendedRunRecorder.Current?.Update(f => f with
            {
                Browser = f.Browser ?? (string.Equals(started.BrowserType.Name, "chromium", StringComparison.OrdinalIgnoreCase) ? UnattendedLoginBrowser.Chromium : null),
                BrowserVersion = started.Version, UserAgent = userAgent, FreshProfile = true,
            });
            if (trace is not null)
            {
                trace.Note($"browser {browser.BrowserType.Name} {browser.Version}; fresh empty context (no profile, cookies or storage); {(visibleWindow ? "visible window" : "hidden window (headless)")}");
                if (userAgent is not null) trace.Note($"user agent {userAgent}");
                page.FrameNavigated += (_, frame) => { if (frame.ParentFrame is null) trace.Note($"navigated {UnattendedLoginTrace.Address(frame.Url)}"); };
                context.Page += (_, popup) => trace.Note($"new window opened {UnattendedLoginTrace.Address(popup.Url)}");
                page.Response += (_, response) =>
                {
                    if (response.Status >= 400 && response.Request.ResourceType is "document" or "xhr" or "fetch")
                        trace.Note($"HTTP {response.Status} {response.Request.Method} {UnattendedLoginTrace.Address(response.Url)}");
                };
            }
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(_timeouts.LoginTimeoutMs);
            UnattendedLoginAttempt attempt;
            try { attempt = await LoginAsync(page, settings, credential, clock, deadline.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { attempt = Done(UnattendedLoginOutcome.Timeout, "The login did not finish within the time limit.", clock, origin); }
            catch (TimeoutException) { attempt = Done(UnattendedLoginOutcome.Timeout, "The login did not finish within the time limit.", clock, origin); }
            (traceOutcome, traceMessage) = (attempt.Outcome.ToString(), attempt.Message);
            if (trace is not null)
                foreach (var step in attempt.Steps ?? []) trace.Note($"step {step.Key}: {step.Status} — {step.Detail}");
            if (attempt.Outcome != UnattendedLoginOutcome.Succeeded)
            {
                await ClearSensitiveInputsAsync(page, settings);
                await SaveFailureScreensAsync(context, attempt.Outcome, credential.LoginName);
                return (attempt, default);
            }
            var result = consumer is null ? default : await consumer(page, ct);
            return (attempt, result);
        }
        catch (Exception ex) when (trace is not null && traceOutcome == "not finished")
        {
            (traceOutcome, traceMessage) = ("stopped", $"{ex.GetType().Name}: {FirstLine(ex.Message)}{(ct.IsCancellationRequested ? " (the request was cancelled — the page stopped waiting)" : "")}");
            throw;
        }
        finally
        {
            if (trace is not null) await trace.SaveAsync(traceOutcome, traceMessage, UnattendedRunRecorder.Current?.Facts);
            // 2026-12-14 (a read-only shared App_Data): a trace that could not be saved is said in the Live log, with the folder and the reason.
            if (UnattendedRunRecorder.Current?.Facts is { TraceProblem: { } problem } unsaved)
                logger.LogWarning("Unattended login: the trace could not be saved: {Reason} (folder: {Folder})", problem, unsaved.TraceFolder);
            try { if (context is not null) await context.CloseAsync(); } catch (PlaywrightException) { }
            try { if (browser is not null) await browser.CloseAsync(); } catch (PlaywrightException) { }
            playwright?.Dispose();
        }
    }

    private async Task<UnattendedLoginAttempt> LoginAsync(IPage page, UnattendedLoginSettings settings, UnattendedLoginCredential credential, Stopwatch clock, CancellationToken ct)
    {
        var origin = SafeOrigin(settings.LoginUrl);
        if (settings.Provider == UnattendedLoginProvider.MicrosoftEntraId) return await EntraAsync(page, settings, credential, clock, alreadyNavigated: false, ct);
        if (await NavigateAsync(page, settings.LoginUrl!, ct) is { } navigationFailure) return Done(navigationFailure.Outcome, navigationFailure.Message, clock, origin);

        var usernameSelector = Selector(settings.UsernameSelector, DefaultUsernameSelector);
        var passwordSelector = Selector(settings.PasswordSelector, DefaultPasswordSelector);
        var submitSelector = Selector(settings.SubmitSelector, DefaultSubmitSelector);

        // Recognise the login page: a password field, or a login-name field (two-step login pages ask for the name first).
        var fieldsDeadline = DateTime.UtcNow.AddMilliseconds(_timeouts.FieldWaitMs);
        bool passwordVisible = false, usernameVisible = false;
        while (DateTime.UtcNow < fieldsDeadline)
        {
            ct.ThrowIfCancellationRequested();
            // Redirected to Microsoft Entra ID (the login form there has its own screens): continue with the Entra ID flow.
            if (_entra.IsEntraHost(page.Url)) return await EntraAsync(page, settings, credential, clock, alreadyNavigated: true, ct);
            if (await ChallengeAsync(page) is { } early) return Done(early, ChallengeMessage(early), clock, origin);
            passwordVisible = await VisibleAsync(page, passwordSelector);
            usernameVisible = await VisibleAsync(page, usernameSelector);
            if (passwordVisible || usernameVisible) break;
            await Task.Delay(150, ct);
        }
        if (!passwordVisible && !usernameVisible)
            return Done(UnattendedLoginOutcome.LoginPageNotRecognized, "No login name or password field was found on the login page.", clock, origin);

        if (usernameVisible)
            await page.Locator(usernameSelector).First.FillAsync(credential.LoginName, new LocatorFillOptions { Timeout = _timeouts.FieldWaitMs });

        if (!passwordVisible)
        {
            // Two-step login: submit the name, then wait for the password field (or a challenge/rejection).
            await SubmitAsync(page, submitSelector, usernameSelector);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (await ChallengeAsync(page) is { } challenge) return Done(challenge, ChallengeMessage(challenge), clock, origin);
                if (await VisibleAsync(page, passwordSelector)) break;
                if (await RejectedAsync(page)) return Done(UnattendedLoginOutcome.AuthenticationRejected, "The login page rejected the login name.", clock, origin);
                await Task.Delay(150, ct);
            }
        }

        await page.Locator(passwordSelector).First.FillAsync(credential.Password, new LocatorFillOptions { Timeout = _timeouts.FieldWaitMs });
        await SubmitAsync(page, submitSelector, passwordSelector);
        var submittedAt = DateTime.UtcNow;

        // Exactly one submission. Wait for explicit evidence: a challenge stops, success needs the configured URL/marker.
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            if (await ChallengeAsync(page) is { } challenge) return Done(challenge, ChallengeMessage(challenge), clock, origin);
            var passwordStillVisible = await VisibleAsync(page, passwordSelector);
            if (!passwordStillVisible && await SuccessAsync(page, settings))
                return Done(UnattendedLoginOutcome.Succeeded, "Signed in: the authenticated state was confirmed.", clock, origin);
            if (passwordStillVisible && DateTime.UtcNow - submittedAt > TimeSpan.FromMilliseconds(400) && await RejectedAsync(page))
                return Done(UnattendedLoginOutcome.AuthenticationRejected, "The login page rejected the credential. It was not retried.", clock, origin);
            if (!passwordStillVisible && DateTime.UtcNow - submittedAt > TimeSpan.FromMilliseconds(_timeouts.LoginTimeoutMs / 2.0))
                return Done(UnattendedLoginOutcome.SuccessNotConfirmed, "The login page was left, but the configured success URL or marker did not appear.", clock, origin);
            await Task.Delay(200, ct);
        }
    }

    private async Task<UnattendedLoginAttempt> EntraAsync(IPage page, UnattendedLoginSettings settings, UnattendedLoginCredential credential, Stopwatch clock, bool alreadyNavigated, CancellationToken ct)
    {
        var (outcome, message, steps) = await _entra.LoginAsync(page, settings, credential, NavigateAsync, alreadyNavigated, ct);
        return Done(outcome, message, clock, SafeOrigin(settings.LoginUrl)) with { Steps = steps };
    }

    private async Task<UnattendedLoginAttempt?> NavigateAsync(IPage page, string url, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var response = await page.GotoAsync(url, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = _timeouts.NavigationTimeoutMs });
                if (response is { Status: >= 500 } && attempt == 0) continue;
                if (response is { Status: >= 400 }) return new(UnattendedLoginOutcome.TargetUnavailable, $"The login target answered HTTP {response.Status}.", 0);
                return null;
            }
            catch (TimeoutException) when (attempt == 0) { }
            catch (PlaywrightException) when (attempt == 0) { }
            catch (TimeoutException) { return new(UnattendedLoginOutcome.Timeout, "The login page did not load in time.", 0); }
            catch (PlaywrightException) { return new(UnattendedLoginOutcome.TargetUnavailable, "The login target could not be reached.", 0); }
        }
        return new(UnattendedLoginOutcome.TargetUnavailable, "The login target could not be reached.", 0);
    }

    private static async Task SubmitAsync(IPage page, string submitSelector, string fieldSelector)
    {
        var submit = page.Locator(submitSelector).First;
        if (await VisibleAsync(page, submitSelector)) await submit.ClickAsync(new LocatorClickOptions { Timeout = 5_000, NoWaitAfter = true });
        else await page.Locator(fieldSelector).First.PressAsync("Enter", new LocatorPressOptions { Timeout = 5_000, NoWaitAfter = true });
    }

    internal static async Task<UnattendedLoginOutcome?> ChallengeAsync(IPage page)
    {
        if (await VisibleAsync(page, ChallengeSelector)) return UnattendedLoginOutcome.InteractiveChallengeDetected;
        var text = await BodyTextAsync(page);
        if (ConditionalAccessText.IsMatch(text)) return UnattendedLoginOutcome.ConditionalAccessChallenge;
        if (ChallengeText.IsMatch(text)) return UnattendedLoginOutcome.InteractiveChallengeDetected;
        return null;
    }

    private static async Task<bool> RejectedAsync(IPage page) =>
        RejectionText.IsMatch(await BodyTextAsync(page)) || await VisibleAsync(page, "[role='alert']:not(:empty), .error:not(:empty), .alert-danger:not(:empty)");

    /// <summary>Success needs every configured condition: the URL contains the configured text and/or the authenticated marker is visible.</summary>
    private static async Task<bool> SuccessAsync(IPage page, UnattendedLoginSettings settings)
    {
        var urlOk = string.IsNullOrWhiteSpace(settings.SuccessUrlContains) || page.Url.Contains(settings.SuccessUrlContains, StringComparison.OrdinalIgnoreCase);
        var markerOk = string.IsNullOrWhiteSpace(settings.SuccessSelector) || await VisibleAsync(page, settings.SuccessSelector);
        return urlOk && markerOk;
    }

    internal static async Task<bool> VisibleAsync(IPage page, string selector)
    {
        try { return await page.Locator(selector).First.IsVisibleAsync(); }
        catch (PlaywrightException) { return false; }
    }

    internal static async Task<string> BodyTextAsync(IPage page)
    {
        try
        {
            var text = await page.EvaluateAsync<string>("() => (document.body?.innerText ?? '').slice(0, 6000)");
            return text ?? "";
        }
        catch (PlaywrightException) { return ""; }
    }

    private static async Task ClearSensitiveInputsAsync(IPage page, UnattendedLoginSettings settings)
    {
        try
        {
            var password = page.Locator(Selector(settings.PasswordSelector, DefaultPasswordSelector));
            if (await password.CountAsync() > 0) await password.First.FillAsync("", new LocatorFillOptions { Timeout = 1_000 });
        }
        catch (Exception ex) when (ex is PlaywrightException or TimeoutException) { }
    }

    /// <summary>The first line of a Playwright message (they continue with long call logs and install banners).</summary>
    internal static string FirstLine(string message) =>
        (message ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(l => !l.StartsWith('╔') && !l.StartsWith('║')) ?? "";

    private static string Shorten(string text) => text.Length > 400 ? text[..397] + "…" : text;

    private UnattendedLoginAttempt Done(UnattendedLoginOutcome outcome, string message, Stopwatch clock, string origin)
    {
        // 2026-12-14: the Live log line also says how it signed in («browser Chromium (Edge blocked by policy); hidden; empty profile»).
        // 2026-12-14: …and where its trace is (or «trace not saved» with the reason), for a BirkNext run from a shared folder.
        var facts = UnattendedRunRecorder.Current?.Facts;
        logger.LogInformation("Unattended browser login finished. Mode {Mode}; outcome {Outcome}; duration {DurationMs} ms; target {TargetOrigin}; {HowSignedIn}; {TraceFolder}",
            "UnattendedBrowser", outcome, clock.ElapsedMilliseconds, origin, BrowserAuthenticationText.LogSummary(facts), BrowserAuthenticationText.TraceLogText(facts));
        return new(outcome, message, clock.ElapsedMilliseconds);
    }

    private static string ChallengeMessage(UnattendedLoginOutcome outcome) => outcome == UnattendedLoginOutcome.ConditionalAccessChallenge
        ? "Unattended login blocked: an interactive/conditional access challenge was detected."
        : "Unattended login blocked: MFA or an interactive challenge was detected. Interactive authentication is required.";

    private static string Selector(string? configured, string fallback) => string.IsNullOrWhiteSpace(configured) ? fallback : configured;

    internal static string SafeOrigin(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : "invalid-target";
}
