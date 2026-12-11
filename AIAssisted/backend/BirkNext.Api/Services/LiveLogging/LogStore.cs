using BirkNext.Api.Data.ApplicationLog;
using BirkNext.Logging;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.LiveLogging;

/// <summary>
/// 2026-12-11: the stored log entries (schema app_log): read for the Live log, counted for the page, deleted after the retention period or all at
/// once («Delete all logs», and Local Data Reset when its «Also delete all logs» box is ticked). Every call runs with the writer's suppression,
/// so reading or deleting logs never logs itself into the store.
/// </summary>
public static class LogStore
{
    public static LogEntryRecord ToRecord(LogEntryView e) => new()
    {
        // 2026-12-11 (journey E): entries carry local time (+01:00); PostgreSQL timestamptz accepts only offset 0, so nothing was stored.
        Time = e.Time.ToUniversalTime(),
        Level = e.Level,
        LevelRank = (short)Math.Max(0, LogLevelNames.Rank(e.Level)),
        Category = Cut(e.Category, 300) ?? "",
        Area = e.Area,
        Message = Cut(e.Message, ApplicationLogDbContext.MessageMaxLength) ?? "",
        Exception = Cut(e.Exception, ApplicationLogDbContext.ExceptionMaxLength),
        EventId = e.EventId,
    };

    public static LogEntryView ToView(LogEntryRecord r) => new(r.Id, r.Time, r.Level, r.Category, r.Area, r.Message, r.Exception, r.EventId);

    /// <summary>Newest first, the same filters as the memory buffer (<see cref="LogRingBuffer.Query"/>).</summary>
    public static async Task<LogEntriesPage> QueryAsync(ApplicationLogDbContext db, string? minLevel, string? area, string? search, long after, int max, CancellationToken ct)
    {
        using var _ = LogWriteQueue.Suppress();
        var rank = (short)Math.Max(0, LogLevelNames.Rank(minLevel));
        var query = db.Entries.AsNoTracking().Where(e => e.Id > after && e.LevelRank >= rank);
        if (!string.IsNullOrWhiteSpace(area))
            query = area.Equals("other", StringComparison.OrdinalIgnoreCase) ? query.Where(e => e.Area == null) : query.Where(e => e.Area == area);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = db.Database.IsNpgsql()
                ? query.Where(e => EF.Functions.ILike(e.Message, "%" + term + "%") || EF.Functions.ILike(e.Category, "%" + term + "%")
                    || (e.Exception != null && EF.Functions.ILike(e.Exception, "%" + term + "%")))
                : query.Where(e => e.Message.Contains(term) || e.Category.Contains(term) || (e.Exception != null && e.Exception.Contains(term)));
        }
        var rows = await query.OrderByDescending(e => e.Id).Take(Math.Clamp(max, 1, 2_000)).ToListAsync(ct);
        var lastId = await db.Entries.MaxAsync(e => (long?)e.Id, ct) ?? 0;
        var held = await db.Entries.CountAsync(ct);
        return new LogEntriesPage([.. rows.Select(ToView)], lastId, held, held) { Source = "database" };
    }

    public static async Task<(long Stored, DateTimeOffset? Oldest)> StatsAsync(ApplicationLogDbContext db, CancellationToken ct)
    {
        using var _ = LogWriteQueue.Suppress();
        return (await db.Entries.LongCountAsync(ct), await db.Entries.MinAsync(e => (DateTimeOffset?)e.Time, ct));
    }

    /// <summary>Deletes the entries older than <paramref name="retentionDays"/> days. Returns how many.</summary>
    public static Task<int> DeleteExpiredAsync(ApplicationLogDbContext db, int retentionDays, DateTimeOffset now, CancellationToken ct)
    {
        var cutoff = now.AddDays(-Math.Clamp(retentionDays, LoggingRetention.MinDays, LoggingRetention.MaxDays));
        return DeleteWhereAsync(db, e => e.Time < cutoff, ct);
    }

    public static Task<int> DeleteAllAsync(ApplicationLogDbContext db, CancellationToken ct) => DeleteWhereAsync(db, _ => true, ct);

    private static async Task<int> DeleteWhereAsync(ApplicationLogDbContext db, System.Linq.Expressions.Expression<Func<LogEntryRecord, bool>> where, CancellationToken ct)
    {
        using var _ = LogWriteQueue.Suppress();
        if (db.Database.IsRelational()) return await db.Entries.Where(where).ExecuteDeleteAsync(ct);
        var rows = await db.Entries.Where(where).ToListAsync(ct);
        db.Entries.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    private static string? Cut(string? text, int max) => text is null || text.Length <= max ? text : text[..(max - 1)] + "…";
}
