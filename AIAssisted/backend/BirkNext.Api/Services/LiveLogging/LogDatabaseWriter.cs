using BirkNext.Api.Data.ApplicationLog;
using BirkNext.Logging;

namespace BirkNext.Api.Services.LiveLogging;

/// <summary>
/// 2026-12-11: writes queued log entries to the database every <see cref="FlushInterval"/> (at most <see cref="BatchSize"/> per save) and deletes
/// entries older than the retention period at startup and every hour. A database that cannot be reached never stops BirkNext: the batch is kept
/// and tried again; beyond the queue's capacity the oldest entries are dropped and counted. Its own work is never logged into the store.
/// </summary>
public sealed class LogDatabaseWriter(LogWriteQueue queue, LogLevelControl control, IServiceScopeFactory scopes, TimeProvider? clock = null) : BackgroundService
{
    public static readonly TimeSpan FlushInterval = TimeSpan.FromMilliseconds(1_500);
    public static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);
    public const int BatchSize = 1_000;

    private readonly List<LogEntryView> _pending = [];
    private DateTimeOffset _nextCleanup = DateTimeOffset.MinValue;

    /// <summary>The last reason a save or cleanup failed (shown on the page), or null.</summary>
    public string? LastProblem { get; private set; }

    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var _ = LogWriteQueue.Suppress();
        while (!stoppingToken.IsCancellationRequested)
        {
            await FlushAsync(stoppingToken);
            if (Now >= _nextCleanup)
            {
                await CleanupAsync(stoppingToken);
                _nextCleanup = Now + CleanupInterval;
            }
            try { await Task.Delay(FlushInterval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
        await FlushAsync(CancellationToken.None);
    }

    /// <summary>Saves what is queued (and what failed before). Returns the entries saved; never throws.</summary>
    public async Task<int> FlushAsync(CancellationToken ct)
    {
        using var _ = LogWriteQueue.Suppress();
        var saved = 0;
        while (true)
        {
            if (_pending.Count == 0) _pending.AddRange(queue.Take(BatchSize));
            if (_pending.Count == 0) return saved;
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>();
                db.Entries.AddRange(_pending.Select(LogStore.ToRecord));
                await db.SaveChangesAsync(ct);
                saved += _pending.Count;
                _pending.Clear();
                LastProblem = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                LastProblem = $"The log entries could not be saved to the database: {ex.GetBaseException().Message.Split('\n')[0].Trim()}";
                // Keep the batch for the next try; beyond the queue's capacity, the oldest waiting entries go.
                var over = _pending.Count + queue.Count - queue.Capacity;
                if (over > 0)
                {
                    var drop = Math.Min(over, _pending.Count);
                    _pending.RemoveRange(0, drop);
                    queue.CountDropped(drop);
                }
                return saved;
            }
        }
    }

    /// <summary>Deletes the stored entries older than the retention period in force. Returns how many; never throws.</summary>
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        using var _ = LogWriteQueue.Suppress();
        try
        {
            using var scope = scopes.CreateScope();
            return await LogStore.DeleteExpiredAsync(scope.ServiceProvider.GetRequiredService<ApplicationLogDbContext>(), control.Current.RetentionDays, Now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LastProblem = $"Old log entries could not be deleted: {ex.GetBaseException().Message.Split('\n')[0].Trim()}";
            return 0;
        }
    }
}
