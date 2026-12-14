using BirkNext.Api.Data.ApplicationLog;
using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.LiveLogging;
using BirkNext.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-11 (System Settings → Logging): the log levels and retention in force (changed without a restart), the stored log (database, polled
/// with <c>after</c>; the last entries in memory when the database cannot be read), the store's size and oldest entry, deleting old or all
/// entries, and the last unattended login run's trace and screenshots (read-only, from the unattended login's diagnostics folder).
/// </summary>
[ApiController]
[Route("api/logging")]
public sealed class LoggingController(LogLevelControl control, LoggingSettingsStore store, LogRingBuffer buffer, LogWriteQueue queue,
    IServiceScopeFactory scopes, IConfiguration configuration, IHostEnvironment environment, ILogger<LoggingController> logger,
    LogDatabaseWriter? writer = null) : ControllerBase
{
    [HttpGet("settings")]
    public ActionResult<LoggingSettings> Settings() => Ok(control.Current);

    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    [HttpPut("settings")]
    public ActionResult<LoggingSettings> Save([FromBody] LoggingSettings settings)
    {
        var normalized = settings with
        {
            DefaultLevel = LogLevelNames.Normalize(settings.DefaultLevel) ?? settings.DefaultLevel,
            AreaLevels = new(settings.AreaLevels.Where(kv => !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key, kv => LogLevelNames.Normalize(kv.Value) ?? kv.Value), StringComparer.OrdinalIgnoreCase),
            SeededAt = store.Load()?.SeededAt ?? settings.SeededAt,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        if (control.Apply(normalized) is { } problem) return BadRequest(new { message = problem });
        store.Save(normalized);
        logger.LogInformation("Log settings changed: default {Default}; retention {Days} days; {Areas}", normalized.DefaultLevel, normalized.RetentionDays,
            string.Join(", ", normalized.AreaLevels.Select(kv => $"{kv.Key}={kv.Value}")));
        return Ok(control.Current);
    }

    [HttpGet("entries")]
    public async Task<ActionResult<LogEntriesPage>> Entries([FromQuery] string? minLevel, [FromQuery] string? area, [FromQuery] string? search,
        [FromQuery] long after = 0, [FromQuery] int max = 500, CancellationToken ct = default)
    {
        try
        {
            using var scope = scopes.CreateScope();
            return Ok(await LogStore.QueryAsync(scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>(), minLevel, area, search, after, max, ct));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Ok(buffer.Query(minLevel, area, search, after, max) with { Source = "memory" });
        }
    }

    [HttpGet("stats")]
    public async Task<ActionResult<LogStoreStats>> Stats(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var (stored, oldest) = await LogStore.StatsAsync(scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>(), ct);
            return Ok(new LogStoreStats(stored, oldest, control.Current.RetentionDays, queue.Dropped, queue.Count, true, writer?.LastProblem));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Ok(new LogStoreStats(0, null, control.Current.RetentionDays, queue.Dropped, queue.Count, false,
                $"The stored log could not be read: {ex.GetBaseException().Message.Split('\n')[0].Trim()}"));
        }
    }

    /// <summary>Deletes the stored entries older than the retention period now (the hourly job does the same).</summary>
    [HttpPost("entries/delete-expired")]
    public async Task<ActionResult> DeleteExpired(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var deleted = await LogStore.DeleteExpiredAsync(scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>(), control.Current.RetentionDays, DateTimeOffset.UtcNow, ct);
        return Ok(new { deleted });
    }

    /// <summary>«Delete all logs»: every stored entry and the entries in memory (the log files on disk are not touched).</summary>
    [HttpPost("entries/clear")]
    public async Task<ActionResult> Clear(CancellationToken ct)
    {
        var memory = buffer.Clear();
        var deleted = 0;
        try
        {
            using var scope = scopes.CreateScope();
            deleted = await LogStore.DeleteAllAsync(scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Ok(new { deleted, cleared = memory, message = $"The entries in memory were cleared; the stored log could not be deleted: {ex.GetBaseException().Message.Split('\n')[0].Trim()}" });
        }
        return Ok(new { deleted, cleared = memory });
    }

    [HttpGet("unattended-trace")]
    public ActionResult<UnattendedLoginTraceView> UnattendedTrace() => Ok(ReadTrace(DiagnosticsDirectory(configuration, environment)));

    [HttpGet("unattended-trace/image/{name}")]
    public ActionResult Image(string name)
    {
        if (!UnattendedTraceFiles.IsImageName(name)) return NotFound();
        var path = System.IO.Path.Combine(DiagnosticsDirectory(configuration, environment), name);
        return System.IO.File.Exists(path) ? PhysicalFile(path, "image/png") : NotFound();
    }

    /// <summary>The folder the unattended login writes its trace to (the same rule as its registration in Program.cs).</summary>
    public static string DiagnosticsDirectory(IConfiguration configuration, IHostEnvironment environment) =>
        System.IO.Path.Combine(configuration["BrowserAuthentication:StorageDirectory"] is { Length: > 0 } dir ? dir
            : BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginStore.DefaultDirectory(environment), "unattended-login-diagnostics");

    public static UnattendedLoginTraceView ReadTrace(string directory)
    {
        // 2026-12-14 (read-only shared App_Data): this BirkNext's last run could not write its trace here — said plainly, with the folder.
        var saveProblem = BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginTrace.SaveProblem(directory) is { } problem
            ? $"The trace could not be saved: {problem.Reason} (folder: {directory})" : null;
        if (!Directory.Exists(directory)) return new(false, null, [], [], []) { SaveProblem = saveProblem, Folder = directory };
        var trace = System.IO.Path.Combine(directory, UnattendedTraceFiles.TraceFile);
        var failure = System.IO.Path.Combine(directory, UnattendedTraceFiles.FailureFile);
        var images = Directory.GetFiles(directory, "*.png").Select(System.IO.Path.GetFileName).OfType<string>().Where(UnattendedTraceFiles.IsImageName)
            .OrderBy(n => n.StartsWith("last-failure", StringComparison.Ordinal)).ThenBy(n => n, StringComparer.Ordinal).ToList();
        var lines = System.IO.File.Exists(trace) ? ReadLines(trace) : [];
        var failureLines = System.IO.File.Exists(failure) ? ReadLines(failure) : [];
        DateTimeOffset? written = System.IO.File.Exists(trace) ? System.IO.File.GetLastWriteTimeUtc(trace)
            : System.IO.File.Exists(failure) ? System.IO.File.GetLastWriteTimeUtc(failure) : null;
        // 2026-12-14: how BirkNext signed in, from the structured facts written with the trace (an older trace has none: «not recorded»).
        var facts = System.IO.File.Exists(trace) ? BirkNext.Api.Services.BrowserAuthentication.UnattendedLoginTrace.ReadFacts(directory) : null;
        return new(lines.Count > 0 || failureLines.Count > 0 || images.Count > 0, written, lines, images, failureLines)
        {
            Run = facts?.Run, Outcome = facts?.Outcome, Comparison = facts?.Comparison ?? false, SaveProblem = saveProblem, Folder = directory,
        };
    }

    private static IReadOnlyList<string> ReadLines(string path)
    {
        try { return System.IO.File.ReadAllLines(path).Take(2_000).ToList(); }
        catch (IOException) { return []; }
    }
}
