using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

/// <summary>
/// The captured calls of one proxy session, for the call inspector and API Quality Review. Memory only, bounded three ways: the newest
/// <c>callsPerEndpoint</c> calls per endpoint, at most <c>maxEndpoints</c> endpoints, and a total size budget (oldest calls go first).
/// Each call is kept as its structure view and, when values were on at capture time, also its values view. Turning values off
/// (<see cref="WipeValues"/>) drops every values view at once. Cleared with the session.
/// </summary>
internal sealed class ObservedCallRegistry(int callsPerEndpoint = 10, int maxEndpoints = 400, long byteBudget = 32L * 1024 * 1024)
{
    private sealed record Stored(string Key, ObservedCall Structure, ObservedCall? Values)
    {
        public long Bytes => Size(Structure) + (Values is null ? 0 : Size(Values));
        private static long Size(ObservedCall call) =>
            2048 + 2L * ((call.RequestBody?.Text?.Length ?? 0) + (call.ResponseBody?.Text?.Length ?? 0) + (call.GraphQlQuery?.Length ?? 0) + (call.GraphQlVariables?.Text?.Length ?? 0));
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, List<Stored>> _byEndpoint = new(StringComparer.Ordinal);
    private readonly LinkedList<Stored> _oldestFirst = new();
    private long _bytes;

    public static string Key(string host, int port, string method, string path, string? operationName) =>
        $"{host.ToLowerInvariant()}|{port}|{method.ToUpperInvariant()}|{ObservedCallBuilder.NormalizedPath(path)}|{operationName}";

    public static string Key(ObservedCall call) => Key(call.Host, call.Port, call.Method, call.Path, call.GraphQlOperationName);

    public int Count { get { lock (_lock) return _oldestFirst.Count; } }

    public void Add(ObservedCall structure, ObservedCall? values)
    {
        var stored = new Stored(Key(structure), structure, values);
        lock (_lock)
        {
            if (!_byEndpoint.TryGetValue(stored.Key, out var calls))
            {
                if (_byEndpoint.Count >= maxEndpoints) return;
                _byEndpoint[stored.Key] = calls = [];
            }
            calls.Insert(0, stored);
            _oldestFirst.AddLast(stored);
            _bytes += stored.Bytes;
            while (calls.Count > callsPerEndpoint) Remove(calls[^1]);
            while (_bytes > byteBudget && _oldestFirst.First is { } oldest && !ReferenceEquals(oldest.Value, stored)) Remove(oldest.Value);
        }
    }

    /// <summary>The endpoint's calls, newest first, as the current switch allows (values views only while values are on).</summary>
    public List<ObservedCall> For(string key, bool showValues)
    {
        lock (_lock)
            return _byEndpoint.TryGetValue(key, out var calls) ? calls.Select(c => showValues && c.Values is not null ? c.Values : c.Structure).ToList() : [];
    }

    /// <summary>Every call, newest first. Without bodies the views are light enough for a whole-session review.</summary>
    public List<ObservedCall> All(bool showValues, bool includeBodies)
    {
        lock (_lock)
            return _oldestFirst.Reverse().Select(c => showValues && c.Values is not null ? c.Values : c.Structure)
                .Select(c => includeBodies ? c : c with
                {
                    RequestBody = c.RequestBody is null ? null : c.RequestBody with { Text = null },
                    ResponseBody = c.ResponseBody is null ? null : c.ResponseBody with { Text = null },
                    GraphQlVariables = c.GraphQlVariables is null ? null : c.GraphQlVariables with { Text = null },
                }).ToList();
    }

    /// <summary>2026-12-11 (user: «I dont see an Clear all»): forgets every captured call of the session; returns how many there were.</summary>
    public int Clear()
    {
        lock (_lock)
        {
            var count = _oldestFirst.Count;
            _byEndpoint.Clear();
            _oldestFirst.Clear();
            _bytes = 0;
            return count;
        }
    }

    /// <summary>Drops every values view (bodies, query values, GraphQL variables and messages): only structure views remain.</summary>
    public void WipeValues()
    {
        lock (_lock)
        {
            var node = _oldestFirst.First;
            while (node is not null)
            {
                var stored = node.Value;
                if (stored.Values is not null)
                {
                    var wiped = stored with { Values = null };
                    _bytes -= stored.Bytes - wiped.Bytes;
                    node.Value = wiped;
                    var list = _byEndpoint[stored.Key];
                    list[list.IndexOf(stored)] = wiped;
                }
                node = node.Next;
            }
        }
    }

    private void Remove(Stored stored)
    {
        if (_byEndpoint.TryGetValue(stored.Key, out var calls))
        {
            calls.Remove(stored);
            if (calls.Count == 0) _byEndpoint.Remove(stored.Key);
        }
        _oldestFirst.Remove(stored);
        _bytes -= stored.Bytes;
    }
}
