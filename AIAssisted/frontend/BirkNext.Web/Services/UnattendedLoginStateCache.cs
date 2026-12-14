using BirkNext.BrowserAuthentication;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-10: the unattended login's state for notes on several panes, read at most once a minute (reading never starts a login). Null when the
/// service is not available or the backend could not be reached: then no note is shown.
/// </summary>
public static class UnattendedLoginStateCache
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(1);
    private static (Task<UnattendedLoginView?> View, DateTimeOffset At)? _cached;

    public static Task<UnattendedLoginView?> GetAsync(IServiceProvider services)
    {
        if (services.GetService(typeof(IBrowserAuthenticationApiService)) is not IBrowserAuthenticationApiService api) return Task.FromResult<UnattendedLoginView?>(null);
        if (_cached is { } c && DateTimeOffset.UtcNow - c.At < KeepFor) return c.View;
        var read = ReadAsync(api);
        _cached = (read, DateTimeOffset.UtcNow);
        return read;
    }

    /// <summary>Forget the cached state (after the unattended login was saved, enabled or disabled).</summary>
    public static void Forget()
    {
        _cached = null;
        ApiSignInRows.ForgetUnattended(); // known gaps 2026-12-14: an older per-API answer no longer describes the changed login
    }

    private static async Task<UnattendedLoginView?> ReadAsync(IBrowserAuthenticationApiService api)
    {
        try { return (await api.GetAsync()).View; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { return null; }
    }
}
