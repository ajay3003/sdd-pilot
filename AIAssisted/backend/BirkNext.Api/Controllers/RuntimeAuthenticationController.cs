using BirkNext.Api.Services.RuntimeAuthentication;
using BirkNext.RuntimeAuthentication;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Read-only authentication capability for runtime operations: the catalog of what each operation supports, and the resolved mode/state
/// for an environment. Never starts a browser, login or proxy; never returns a credential.
/// </summary>
[ApiController]
[Route("api/runtime-authentication")]
public sealed class RuntimeAuthenticationController(RuntimeAuthenticationResolver resolver) : ControllerBase
{
    /// <summary>
    /// 2026-12-14 (common sign-in engine): API targets without the proxy — the APIs the application is known to call (API areas, saved real calls,
    /// earlier sessions, pages in the imported source), each with where it is known from, on the Target Environment's own host. Never production.
    /// </summary>
    [HttpPost("known-api-targets")]
    public async Task<ActionResult<IReadOnlyList<KnownApiTarget>>> KnownApiTargets(UnattendedApiSignInRequest request,
        [FromServices] BirkNext.Api.Services.LocalHttpsProxy.ApiSignInKnownApis known, [FromServices] BirkNext.Api.Services.SignIn.ApiSignInSourcePageProvider? pages,
        [FromServices] BirkNext.Api.Services.SignIn.RuntimeSignInEngine engine, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.EnvironmentId) || !Uri.TryCreate(request.TargetUrl, UriKind.Absolute, out var target))
            return BadRequest(new { message = "The environment and its application address are required." });
        if (engine.IsProductionLike(new() { EnvironmentId = request.EnvironmentId, EnvironmentType = request.EnvironmentType, TargetUrl = request.TargetUrl }))
            return Ok(Array.Empty<KnownApiTarget>());
        var list = new Dictionary<string, KnownApiTarget>(StringComparer.OrdinalIgnoreCase);
        foreach (var api in known.For(request.EnvironmentId, request.TargetUrl))
        {
            var path = api.Area[api.Area.IndexOf('/')..];
            list.TryAdd(path, new(BirkNext.Api.Services.LocalHttpsProxy.ApiSignInOverview.Name(path), new Uri(target, path).ToString(), api.Source));
        }
        foreach (var page in pages is null ? [] : await pages.GetAsync(ct))
            foreach (var path in page.Apis)
                list.TryAdd(path, new(BirkNext.Api.Services.LocalHttpsProxy.ApiSignInOverview.Name(path), new Uri(target, path).ToString(), $"the application's source ({page.Route})"));
        return Ok(list.Values.OrderBy(k => k.Name, StringComparer.Ordinal).Take(50).ToList());
    }

    /// <summary>
    /// 2026-12-14 (Sign-in per API, Unattended): asks the sign-in engine for a token for every API the application is known to call, as the
    /// validated unattended login (a fresh isolated browser; no dedicated browser, no page to open). Returns who signed in or why not; never a token.
    /// </summary>
    [HttpPost("unattended-api-sign-ins")]
    public async Task<ActionResult<IReadOnlyList<UnattendedApiSignInResult>>> UnattendedApiSignIns(UnattendedApiSignInRequest request,
        [FromServices] BirkNext.Api.Services.SignIn.RuntimeSignInEngine engine, [FromServices] BirkNext.Api.Services.LocalHttpsProxy.ApiSignInKnownApis known, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.EnvironmentId) || !Uri.TryCreate(request.TargetUrl, UriKind.Absolute, out var target))
            return BadRequest(new { message = "The environment and its application address are required." });
        var signIn = new BirkNext.Api.Services.SignIn.ApiSignInRequest
        {
            EnvironmentId = request.EnvironmentId, EnvironmentType = request.EnvironmentType, TargetUrl = request.TargetUrl, Mode = RuntimeAuthenticationMode.Unattended,
        };
        var results = new List<UnattendedApiSignInResult>();
        foreach (var api in known.For(request.EnvironmentId, request.TargetUrl).Take(30))
        {
            var path = api.Area[(api.Area.IndexOf('/'))..];
            var name = BirkNext.Api.Services.LocalHttpsProxy.ApiSignInOverview.Name(path);
            if (!api.SignInNeeded) { results.Add(new(name, path, false, true, null, null)); continue; }
            using var probe = new HttpRequestMessage(HttpMethod.Get, new Uri(target, path + "/"));
            var applied = await engine.ApplyAsync(signIn, probe, ct); // the token is fetched and set on a request that is never sent
            results.Add(new(name, path, applied.Applied, false, applied.Identity, applied.Problem));
        }
        return Ok(results);
    }

    [HttpGet("catalog")]
    public ActionResult<IReadOnlyList<RuntimeAuthenticationOperation>> Catalog() => Ok(RuntimeAuthenticationCatalog.All);

    [HttpPost("resolve")]
    public ActionResult<IReadOnlyList<RuntimeAuthenticationResolution>> Resolve(RuntimeAuthenticationResolveRequest request) =>
        request.Requests is not { Count: > 0 and <= 20 } ? BadRequest(new { message = "Send between 1 and 20 operations." }) : Ok(resolver.Resolve(request.Requests));
}
