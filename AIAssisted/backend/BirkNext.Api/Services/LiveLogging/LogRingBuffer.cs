using BirkNext.Logging;
using Serilog.Core;
using Serilog.Events;

namespace BirkNext.Api.Services.LiveLogging;

/// <summary>
/// 2026-12-11 (System Settings → Logging → Live log): the last <see cref="Capacity"/> log entries in memory, as Serilog wrote them (the same
/// messages as the log file — nothing is added, so no password, token or cookie appears here that is not in the file). Each entry gets the next
/// id, so the page polls with «after = the last id it has». Lost on restart; the log files keep everything.
/// </summary>
public sealed class LogRingBuffer : ILogEventSink
{
    public const int DefaultCapacity = 5_000;
    private readonly object _gate = new();
    private readonly LogEntryView[] _entries;
    private int _start;
    private int _count;
    private long _lastId;

    public LogRingBuffer(int capacity = DefaultCapacity) => _entries = new LogEntryView[Math.Max(1, capacity)];

    public int Capacity => _entries.Length;

    /// <summary>2026-12-11: where each entry also goes to be stored in the database (set at startup), or null.</summary>
    public LogWriteQueue? Persist { get; set; }

    public void Emit(LogEvent logEvent)
    {
        var category = logEvent.Properties.TryGetValue("SourceContext", out var source) && source is ScalarValue { Value: string s } ? s : "";
        string message;
        try { message = logEvent.RenderMessage(); }
        catch (FormatException) { message = logEvent.MessageTemplate.Text; }
        Add(logEvent.Timestamp, LogLevelControl.FromSerilog(logEvent.Level), category, message,
            logEvent.Exception is { } ex ? $"{ex.GetType().Name}: {FirstLine(ex.Message)}" : null,
            logEvent.Properties.TryGetValue("EventId", out var eventId) && eventId is StructureValue sv
                && sv.Properties.FirstOrDefault(p => p.Name == "Id")?.Value is ScalarValue { Value: int id } ? id : null);
    }

    public LogEntryView Add(DateTimeOffset time, string level, string category, string message, string? exception = null, int? eventId = null)
    {
        var added = AddToMemory(time, level, category, message, exception, eventId);
        Persist?.Enqueue(added);
        return added;
    }

    private LogEntryView AddToMemory(DateTimeOffset time, string level, string category, string message, string? exception, int? eventId)
    {
        lock (_gate)
        {
            var entry = new LogEntryView(++_lastId, time, level, category, LogAreas.Of(category)?.Id, message, exception, eventId);
            if (_count < _entries.Length) _entries[(_start + _count++) % _entries.Length] = entry;
            else
            {
                _entries[_start] = entry;
                _start = (_start + 1) % _entries.Length;
            }
            return entry;
        }
    }

    /// <summary>Newest first: entries after <paramref name="after"/> at <paramref name="minLevel"/> or above, in <paramref name="area"/>
    /// («other» = no area), containing <paramref name="search"/> (message, category or exception), at most <paramref name="max"/>.</summary>
    public LogEntriesPage Query(string? minLevel = null, string? area = null, string? search = null, long after = 0, int max = 500)
    {
        var rank = Math.Max(0, LogLevelNames.Rank(minLevel));
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var found = new List<LogEntryView>();
        long lastId;
        int held;
        lock (_gate)
        {
            lastId = _lastId;
            held = _count;
            for (var i = _count - 1; i >= 0 && found.Count < Math.Clamp(max, 1, _entries.Length); i--)
            {
                var e = _entries[(_start + i) % _entries.Length];
                if (e.Id <= after) break;
                if (LogLevelNames.Rank(e.Level) < rank) continue;
                if (!string.IsNullOrWhiteSpace(area) && !(area.Equals("other", StringComparison.OrdinalIgnoreCase) ? e.Area is null : string.Equals(e.Area, area, StringComparison.OrdinalIgnoreCase))) continue;
                if (term is not null && !(e.Message.Contains(term, StringComparison.OrdinalIgnoreCase) || e.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (e.Exception?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))) continue;
                found.Add(e);
            }
        }
        return new LogEntriesPage(found, lastId, held, _entries.Length);
    }

    /// <summary>Empties the live log (the log files are not touched). Ids keep growing, so a page polling with an old id sees only new entries.</summary>
    public int Clear()
    {
        lock (_gate)
        {
            var cleared = _count;
            _count = 0;
            _start = 0;
            Array.Clear(_entries);
            return cleared;
        }
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();
}
