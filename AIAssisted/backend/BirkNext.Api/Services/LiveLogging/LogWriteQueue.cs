using System.Collections.Concurrent;
using BirkNext.Logging;

namespace BirkNext.Api.Services.LiveLogging;

/// <summary>
/// 2026-12-11: entries on their way to the database. The Serilog sink only enqueues (never blocks a request); <see cref="LogDatabaseWriter"/>
/// writes them in batches. Bounded: when full, the oldest entry is dropped and counted (<see cref="Dropped"/>). While the writer saves, its own
/// logging is <see cref="Suppressed"/>, so it can never log its own writes into the queue.
/// </summary>
public sealed class LogWriteQueue(int capacity = LogWriteQueue.DefaultCapacity)
{
    public const int DefaultCapacity = 20_000;
    private static readonly AsyncLocal<bool> SuppressedFlow = new();
    private readonly ConcurrentQueue<LogEntryView> _queue = new();
    private long _dropped;

    public int Capacity { get; } = Math.Max(1, capacity);
    public int Count => _queue.Count;
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>True inside the writer's own database work (and everything it awaits): its log events are not queued.</summary>
    public static bool Suppressed => SuppressedFlow.Value;

    /// <summary>Marks the current flow as the writer's; dispose to end it.</summary>
    public static IDisposable Suppress()
    {
        var before = SuppressedFlow.Value;
        SuppressedFlow.Value = true;
        return new Restore(before);
    }

    public void Enqueue(LogEntryView entry)
    {
        if (Suppressed) return;
        _queue.Enqueue(entry);
        while (_queue.Count > Capacity && _queue.TryDequeue(out _)) Interlocked.Increment(ref _dropped);
    }

    public List<LogEntryView> Take(int max)
    {
        var batch = new List<LogEntryView>(Math.Min(max, _queue.Count));
        while (batch.Count < max && _queue.TryDequeue(out var entry)) batch.Add(entry);
        return batch;
    }

    public void CountDropped(int count) => Interlocked.Add(ref _dropped, count);

    private sealed class Restore(bool before) : IDisposable
    {
        public void Dispose() => SuppressedFlow.Value = before;
    }
}
