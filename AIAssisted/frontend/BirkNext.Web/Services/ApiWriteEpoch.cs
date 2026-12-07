namespace BirkNext.Web.Services;

/// <summary>
/// A counter of the writes this browser has sent (2026-12-07): every request that is not a GET, HEAD or OPTIONS, through any HttpClient of the app.
/// A read kept for reuse (<see cref="TestPlanSuggestionsApiService.OverviewAsync"/>) is reused only while the counter is unchanged, so a page
/// never shows a figure from before a save the tester made.
/// </summary>
public static class ApiWriteEpoch
{
    private static int _current;
    /// <summary>Set by the app's startup, where every client counts its writes; elsewhere (unit tests with their own handlers) nothing is reused.</summary>
    public static bool Tracking { get; set; }
    public static int Current => Volatile.Read(ref _current);
    public static void Bump() => Interlocked.Increment(ref _current);
    public static bool IsWrite(HttpMethod m) => m != HttpMethod.Get && m != HttpMethod.Head && m != HttpMethod.Options;
}

/// <summary>Counts each write (<see cref="ApiWriteEpoch"/>) before it is sent and again when it has completed (a reuse that began while the write
/// was under way is not kept either).</summary>
public sealed class ApiWriteEpochHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!ApiWriteEpoch.IsWrite(request.Method)) return await base.SendAsync(request, cancellationToken);
        ApiWriteEpoch.Bump();
        try { return await base.SendAsync(request, cancellationToken); }
        finally { ApiWriteEpoch.Bump(); }
    }
}
