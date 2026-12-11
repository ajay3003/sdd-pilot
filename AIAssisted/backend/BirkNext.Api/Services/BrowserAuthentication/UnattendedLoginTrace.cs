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
        if (directory is null) return null;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var old in Directory.GetFiles(directory, "step-*.png")) File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        var trace = new UnattendedLoginTrace(directory);
        trace.Note($"run started {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} for {origin} on {Environment.MachineName}");
        CurrentRun.Value = trace;
        return trace;
    }

    public void Note(string text)
    {
        lock (_lines) _lines.Add($"{_clock.ElapsedMilliseconds,7} ms  {text}");
    }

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
            if (_shots < MaxScreenshots && !page.IsClosed)
            {
                shot = $"step-{++_shots:00}.png";
                await page.ScreenshotAsync(new PageScreenshotOptions { Path = System.IO.Path.Combine(_directory, shot), FullPage = true, Timeout = 5_000 });
            }
            Note($"screen [{phase}] {address}  heading «{heading ?? "(none)"}»{(shot is null ? "" : $"  → {shot}")}");
        }
        catch (Exception ex) when (ex is PlaywrightException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            Note($"screen [{phase}] could not be captured: {UnattendedLoginRunner.FirstLine(ex.Message)}");
        }
    }

    public async Task SaveAsync(string outcome, string message)
    {
        Note($"outcome {outcome}: {message}");
        try
        {
            string[] copy;
            lock (_lines) copy = [.. _lines];
            await File.WriteAllLinesAsync(System.IO.Path.Combine(_directory, "last-run-trace.txt"), copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { CurrentRun.Value = null; }
    }

    /// <summary>Scheme, host and path only: the query and fragment can carry codes and tokens.</summary>
    public static string Address(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}{u.AbsolutePath}" : "(no address)";
}
