namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (request burst in the 14 Dec journey's API log: <c>e2e-plan-counts</c>, <c>availability</c> and <c>discover/last</c> repeated
/// within one second): one request per identical read while it is under way. A caller that asks for exactly the same read (same key) while
/// the first is still running waits for that one instead of sending another. Nothing is kept once the request has answered, so a read
/// started afterwards (Oppdater, a reload after a save or an import) always asks the server again — never a stale figure.
/// A read that began before a write of this browser (<see cref="ApiWriteEpoch"/>) is never joined by a read that starts after it.
/// One instance for the app (singleton): the typed API clients are a new instance per component.
/// </summary>
public sealed class InFlightReads
{
    private sealed record Entry(Task Task, int Epoch, object Token);

    private readonly Dictionary<string, Entry> _running = new(StringComparer.Ordinal);

    /// <summary>The running read for <paramref name="key"/>, or a new one started with <paramref name="start"/>. <paramref name="start"/> gets
    /// no caller's cancellation (another caller may still need the answer); each caller stops waiting with its own token.</summary>
    public Task<T> Share<T>(string key, Func<Task<T>> start)
    {
        lock (_running)
        {
            if (_running.TryGetValue(key, out var entry) && entry.Epoch == ApiWriteEpoch.Current && !entry.Task.IsCompleted && entry.Task is Task<T> running)
                return running;
            var token = new object();
            var epoch = ApiWriteEpoch.Current;
            var task = RunAsync(key, token, start);
            if (!task.IsCompleted) _running[key] = new Entry(task, epoch, token);
            return task;
        }
    }

    /// <summary>How many reads are under way (tests).</summary>
    internal int Running { get { lock (_running) return _running.Count; } }

    private async Task<T> RunAsync<T>(string key, object token, Func<Task<T>> start)
    {
        try { return await start(); }
        finally
        {
            lock (_running)
            {
                if (_running.TryGetValue(key, out var entry) && ReferenceEquals(entry.Token, token)) _running.Remove(key);
            }
        }
    }
}
