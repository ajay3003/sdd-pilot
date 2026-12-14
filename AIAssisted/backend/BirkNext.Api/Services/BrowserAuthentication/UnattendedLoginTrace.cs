using System.Diagnostics;
using Microsoft.Playwright;

namespace BirkNext.Api.Services.BrowserAuthentication;

/// <summary>
/// 2026-12-11 (user: «Add more debugging to see the problem»): a step-by-step record of one unattended login run — which browser started
/// (and why others did not), every screen the browser landed on (address without query, heading, a screenshot), every action BirkNext
/// took, and the identifiers Microsoft Entra ID showed (error code, request id, correlation id, timestamp, IP address, device platform)
/// that IT looks up in the sign-in log. Written for every run, passed or failed, to <c>last-run-trace.txt</c> and <c>step-NN.png</c> in
/// the diagnostics folder (local only; replaced by the next run). The password is never written: only «password typed (hidden)».
/// The current run is reached through <see cref="Current"/> so the launcher and the Entra ID flow can add to it without new parameters.
/// </summary>
internal sealed class UnattendedLoginTrace
{
    private const int MaxScreenshots = 25;
    private static readonly AsyncLocal<UnattendedLoginTrace?> CurrentRun = new();
    private readonly string _directory;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<string> _lines = [];
    private string? _lastScreen;
    private int _shots;

    private UnattendedLoginTrace(string directory) => _directory = directory;

    public static UnattendedLoginTrace? Current => CurrentRun.Value;

    /// <summary>Starts the trace of a run: clears the previous run's trace and screenshots (failure screenshots are kept separately).</summary>
    public static UnattendedLoginTrace? Start(string? directory, string origin)
    {
        UnattendedRunRecorder.Current?.Update(f => f with { Machine = Environment.MachineName, User = Environment.UserName, TraceFolder = directory });
        if (directory is null) return null;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var old in Directory.GetFiles(directory, "step-*.png")) File.Delete(old);
            // The facts belong to one run: an earlier run's are never shown with this one's lines.
            File.Delete(System.IO.Path.Combine(directory, BirkNext.Logging.UnattendedTraceFiles.FactsFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 2026-12-14 (BirkNext run from a read-only shared folder): the run goes on without a trace, and says so (here, in the facts and in «Last run»).
            Failed(directory, ex);
            return null;
        }
        var trace = new UnattendedLoginTrace(directory);
        trace.Note($"run started {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} for {origin} on {Environment.MachineName} by {Environment.UserName}");
        CurrentRun.Value = trace;
        return trace;
    }

    /// <summary>2026-12-14: why the last run's trace could not be saved, per folder (this BirkNext process); cleared by the next save that works.
    /// «Last run» shows it, so an older trace — perhaps another user's, in a shared folder — is not mistaken for the run that just failed.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Reason, DateTimeOffset At)> SaveProblems = new(StringComparer.OrdinalIgnoreCase);

    public static (string Reason, DateTimeOffset At)? SaveProblem(string directory) =>
        SaveProblems.TryGetValue(System.IO.Path.GetFullPath(directory), out var problem) ? problem : null;

    private static void Failed(string directory, Exception ex)
    {
        var reason = UnattendedLoginRunner.FirstLine(ex.Message);
        SaveProblems[System.IO.Path.GetFullPath(directory)] = (reason, DateTimeOffset.UtcNow);
        UnattendedRunRecorder.Current?.Update(f => f with { TraceFolder = directory, TraceProblem = f.TraceProblem ?? reason });
    }

    public void Note(string text)
    {
        lock (_lines) _lines.Add($"{_clock.ElapsedMilliseconds,7} ms  {text}");
    }

    /// <summary>2026-12-14: the test identity, kept as itself in screenshots; any other address is hidden before a screenshot is taken.</summary>
    public string? TestIdentity { get; set; }

    /// <summary>2026-12-14: a screenshot not saved because other accounts could not be hidden — kept in the run's facts, so «Last run» shows why.</summary>
    public static void Withheld(string name) =>
        UnattendedRunRecorder.Current?.Update(f => f with { WithheldScreenshots = [.. f.WithheldScreenshots ?? [], name] });

    /// <summary>Records the screen when it differs from the last one recorded (address or heading), with a screenshot.</summary>
    public async Task ScreenAsync(IPage page, string? heading, string phase)
    {
        try
        {
            var address = Address(page.Url);
            var key = $"{address}|{heading}";
            if (key == _lastScreen) return;
            _lastScreen = key;
            string? shot = null;
            var withheld = false;
            if (_shots < MaxScreenshots && !page.IsClosed)
            {
                shot = $"step-{++_shots:00}.png";
                // 2026-12-14: other accounts are hidden on the page first; when that cannot be done the screenshot is not saved (fail closed).
                withheld = !await UnattendedScreenshotMask.ScreenshotAsync(page, System.IO.Path.Combine(_directory, shot), TestIdentity);
                if (withheld) Withheld(shot);
            }
            Note($"screen [{phase}] {address}  heading «{heading ?? "(none)"}»{(shot is null ? "" : withheld ? $"  → {shot} not saved ({BirkNext.BrowserAuthentication.BrowserAuthenticationText.ScreenshotWithheldNote})" : $"  → {shot}")}");
        }
        catch (Exception ex) when (ex is PlaywrightException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            Note($"screen [{phase}] could not be captured: {UnattendedLoginRunner.FirstLine(ex.Message)}");
            if (ex is IOException or UnauthorizedAccessException) Failed(_directory, ex);
        }
    }

    /// <param name="facts">2026-12-14: how BirkNext signed in — written next to the trace as structured JSON (<see cref="BirkNext.Logging.UnattendedTraceFiles.FactsFile"/>),
    /// so «Last run» reads fields, never text lines.</param>
    public async Task SaveAsync(string outcome, string message, BirkNext.BrowserAuthentication.UnattendedRunFacts? facts = null)
    {
        if (facts is not null)
            Note($"how BirkNext signed in: {BirkNext.BrowserAuthentication.BrowserAuthenticationText.BrowserText(facts)}; window {BirkNext.BrowserAuthentication.BrowserAuthenticationText.WindowText(facts).ToLowerInvariant()}; "
                 + $"{(facts.FreshProfile ? "separate empty profile (not signed in to Windows or a work account)" : "own profile")}"
                 + $"; Windows sign-in (SSO): {BirkNext.BrowserAuthentication.BrowserAuthenticationText.SsoText(facts)}"
                 + (facts.EntraRequestId is { } request ? $"; Entra request id {request}" : "") + (facts.EntraCorrelationId is { } correlation ? $"; correlation id {correlation}" : ""));
        Note($"outcome {outcome}: {message}");
        try
        {
            string[] copy;
            lock (_lines) copy = [.. _lines];
            await File.WriteAllLinesAsync(System.IO.Path.Combine(_directory, BirkNext.Logging.UnattendedTraceFiles.TraceFile), copy);
            if (facts is not null)
                await File.WriteAllTextAsync(System.IO.Path.Combine(_directory, BirkNext.Logging.UnattendedTraceFiles.FactsFile),
                    System.Text.Json.JsonSerializer.Serialize(new BirkNext.Logging.UnattendedTraceFacts(outcome, facts, Comparison: !facts.Hidden), FactsJson));
            if (UnattendedRunRecorder.Current?.Facts.TraceProblem is null) SaveProblems.TryRemove(System.IO.Path.GetFullPath(_directory), out _);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Failed(_directory, ex); }
        finally { CurrentRun.Value = null; }
    }

    internal static readonly System.Text.Json.JsonSerializerOptions FactsJson = new(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>2026-12-14: the facts of the run whose trace is in <paramref name="directory"/>; null when the trace is older than the facts file
    /// or it cannot be read.</summary>
    public static BirkNext.Logging.UnattendedTraceFacts? ReadFacts(string directory)
    {
        var path = System.IO.Path.Combine(directory, BirkNext.Logging.UnattendedTraceFiles.FactsFile);
        try { return File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<BirkNext.Logging.UnattendedTraceFacts>(File.ReadAllText(path), FactsJson) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return null; }
    }

    /// <summary>Scheme, host and path only: the query and fragment can carry codes and tokens.</summary>
    public static string Address(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}{u.AbsolutePath}" : "(no address)";
}
