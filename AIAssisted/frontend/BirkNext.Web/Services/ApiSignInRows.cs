using BirkNext.LocalHttpsProxy;
using BirkNext.RuntimeAuthentication;
using Microsoft.Extensions.DependencyInjection;

namespace BirkNext.Web.Services;

/// <summary>
/// Known gaps 2026-12-14 (header pill onto the engine): the rows of Target Environments › Authentication › «Sign-in per API», built ONCE here for
/// both the Authentication tab and the header pill, so the pill's count is the rows' count (status never greener than the details).
/// <list type="bullet">
/// <item>Attended: the server's per-API sign-ins of the bound proxy context (seen and known APIs) plus the APIs Endpoint Discovery knows
/// (<see cref="AuthenticationWorkflow.AllApis"/>); pending = <see cref="Pending"/>.</item>
/// <item>Unattended: the last «Get tokens for all APIs» answer of the engine per environment, kept in memory for this app load (never a token),
/// so a page change does not lose it and the pill counts the same blocked rows the list shows.</item>
/// </list>
/// </summary>
public static class ApiSignInRows
{
    /// <summary>APIs that still need a sign-in: neither signed in nor «no sign-in needed». The Sign-in per API step and the header use this one count.</summary>
    public static int Pending(IReadOnlyList<ApiSignInArea>? rows) =>
        rows?.Count(a => a.State is not (ApiSignInState.SignedIn or ApiSignInState.NoSignInNeeded)) ?? 0;

    /// <summary>The attended rows for a proxy context: the server's list and, for the active environment, Endpoint Discovery's API targets.
    /// Null when the server could not be read («not judged», never «all signed in»).</summary>
    public static async Task<IReadOnlyList<ApiSignInArea>?> LoadAttendedAsync(IServiceProvider services, Microsoft.JSInterop.IJSRuntime js, ILocalHttpsProxyApiService api,
        LocalHttpsProxySessionRequest session, bool active, string? targetUrl)
    {
        IReadOnlyList<ApiSignInArea> seen;
        try { seen = await api.SignInAreasAsync(session); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException) { return null; }
        IReadOnlyList<BirkNext.ApiReview.ApiReviewTarget> known = [];
        if (active)
        {
            try { known = await KnownTargetsAsync(services, js); }
            catch (Exception) { /* Endpoint Discovery is optional: the seen APIs are still listed */ }
        }
        return AuthenticationWorkflow.AllApis(seen, known, targetUrl);
    }

    /// <summary>Endpoint Discovery's API targets of the active Target Environment (the same resolution API Quality Review uses). No source evidence.</summary>
    private static async Task<IReadOnlyList<BirkNext.ApiReview.ApiReviewTarget>> KnownTargetsAsync(IServiceProvider services, Microsoft.JSInterop.IJSRuntime js)
    {
        if (services.GetService<IFrontendAnalysisContextFactory>() is not { } factory || services.GetService<IEndpointDiscoveryService>() is not { } discovery) return [];
        var context = await factory.GetActiveContextAsync();
        if (context.ActiveTargetError is not null) return [];
        await discovery.LoadAsync(js);
        return ApiReviewTargetResolver.Resolve(context, discovery.GetSnapshot(context.ActiveProfile.Id));
    }

    // ── Unattended: the engine's last per-API answer per environment ──

    private static readonly object Gate = new();
    private static readonly Dictionary<string, (string TargetUrl, IReadOnlyList<UnattendedApiSignInResult> Results)> Unattended = new(StringComparer.Ordinal);

    /// <summary>Raised when an environment's unattended per-API answer was stored or forgotten (the header reads it again).</summary>
    public static event Action? UnattendedChanged;

    public static void RememberUnattended(string environmentId, string targetUrl, IReadOnlyList<UnattendedApiSignInResult> results)
    {
        lock (Gate) Unattended[environmentId] = (targetUrl, results);
        UnattendedChanged?.Invoke();
    }

    /// <summary>The last answer for this environment and application address (null = not asked in this app load).</summary>
    public static IReadOnlyList<UnattendedApiSignInResult>? UnattendedFor(string? environmentId, string? targetUrl)
    {
        if (environmentId is null) return null;
        lock (Gate)
            return Unattended.TryGetValue(environmentId, out var r) && string.Equals(r.TargetUrl, targetUrl, StringComparison.OrdinalIgnoreCase) ? r.Results : null;
    }

    /// <summary>After the unattended login changed (saved, validated, switched): an older answer no longer describes it.</summary>
    public static void ForgetUnattended()
    {
        bool had;
        lock (Gate) { had = Unattended.Count > 0; Unattended.Clear(); }
        if (had) UnattendedChanged?.Invoke();
    }

    /// <summary>Rows of the unattended list that are blocked (the kit list's «not signed in» count).</summary>
    public static int Blocked(IReadOnlyList<UnattendedApiSignInResult>? results) => results?.Count(r => !r.SignedIn && !r.NoSignInNeeded) ?? 0;
}
