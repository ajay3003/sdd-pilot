using System.Net;
using BirkNext.Api.Services.BrowserCompanion;
using BirkNext.Api.Services.ManagedEdge;
using BirkNext.BrowserCompanion;
using BirkNext.CriticalE2E;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BirkNext.Api.Controllers;

/// <summary>
/// BirkNext UI side of the Browser Companion channel: start pairing, read status, unpair. Same loopback-peer / loopback-host /
/// configured-frontend-Origin gate as the proxy and managed Edge controllers. Responses carry only non-secret status and safe evidence.
/// </summary>
[ApiController]
[Route("api/browser-companion")]
[ServiceFilter(typeof(ManagedEdgeLocalCallerFilter))]
public sealed class BrowserCompanionController(IBrowserCompanionService companion) : ControllerBase
{
    [HttpPost("pairing/start")]
    public IActionResult StartPairing(BrowserCompanionPairingStartRequest request) => Run(() => Ok(companion.StartPairing(request)));

    [HttpPost("status")]
    public IActionResult Status(BrowserCompanionStatusRequest request) => Run(() => Ok(companion.Status(request.ProfileId)));

    [HttpPost("unpair")]
    public IActionResult Unpair(BrowserCompanionStatusRequest request) => Run(() => Ok(companion.Unpair(request.ProfileId)));

    private IActionResult Run(Func<IActionResult> action)
    {
        Response.Headers.CacheControl = "no-store";
        try { return action(); }
        catch (ArgumentException) { return BadRequest(new { message = "Request rejected by the browser companion safety policy." }); }
        catch (Exception) { return Conflict(new { message = "Browser companion operation unavailable." }); }
    }
}

/// <summary>
/// Extension side of the Browser Companion channel. Loopback peer and host only, and the request Origin must be a browser-extension
/// origin (never a web page, never the BirkNext frontend). The session id travels in the JSON body; the extension origin is bound to the
/// session at pairing so a different extension cannot reuse it. Payloads are size-limited.
/// </summary>
[ApiController]
[Route("api/browser-companion/extension")]
[ServiceFilter(typeof(BrowserCompanionExtensionCallerFilter))]
public sealed class BrowserCompanionExtensionController(IBrowserCompanionService companion,
    BirkNext.Api.Services.LocalHttpsProxy.DedicatedCompanionProvisioner? dedicated = null,
    BirkNext.Api.Services.CriticalE2E.Automation.ObservedJourneyRecorder? journeys = null) : ControllerBase
{
    private string ExtensionOrigin => Request.Headers.Origin.ToString().Trim();

    [HttpPost("dedicated")]
    [RequestSizeLimit(8 * 1024)]
    public IActionResult Dedicated(BirkNext.Api.Services.LocalHttpsProxy.DedicatedBootstrapRequest request) =>
        Run(() => Ok(dedicated?.Observe(request, ExtensionOrigin) ?? new BrowserCompanionPairResult { Message = "Dedicated provisioning unavailable." }));

    [HttpPost("pair")]
    [RequestSizeLimit(8 * 1024)]
    public IActionResult Pair(BrowserCompanionPairRequest request) => Run(() => Ok(companion.CompletePairing(request, ExtensionOrigin)));

    [HttpPost("validate")]
    [RequestSizeLimit(8 * 1024)]
    public IActionResult Validate(BrowserCompanionHeartbeat request) => Run(() => Ok(companion.ValidateSession(request.SessionId, request.ProfileId, ExtensionOrigin)));

    [HttpPost("heartbeat")]
    [RequestSizeLimit(8 * 1024)]
    public IActionResult Heartbeat(BrowserCompanionHeartbeat request) => Run(() =>
    {
        var result = companion.Heartbeat(request, ExtensionOrigin);
        // 2026-12-04: tell the companion whether a journey is being recorded here; an ordinary answer is unchanged.
        return Ok(result.Accepted && journeys?.IsRecording(request.ProfileId) == true ? result with { Recording = true } : result);
    });

    /// <summary>
    /// One recorded journey step (2026-12-04). Same loopback + extension-origin gate and same session proof as evidence; kept only while
    /// BirkNext is recording in the environment and only from an origin the session approved. Otherwise dropped, never stored.
    /// </summary>
    [HttpPost("journey-event")]
    [RequestSizeLimit(32 * 1024)]
    public IActionResult JourneyEvent(BirkNext.CriticalE2E.ObservedJourneyEventEnvelope envelope) => Run(() =>
    {
        var session = companion.ValidateSession(envelope.SessionId, envelope.ProfileId, ExtensionOrigin);
        if (!session.Accepted) return StatusCode(StatusCodes.Status403Forbidden, new { accepted = false });
        var kept = journeys?.Accept(envelope.ProfileId, session.ApprovedOrigins, envelope.Event) == true;
        return Ok(new { accepted = true, kept });
    });

    /// <summary>The outcome of one typed browser command. Same loopback + extension-origin gate and same session proof as evidence.</summary>
    [HttpPost("command-result")]
    [RequestSizeLimit(8 * 1024)]
    public IActionResult CommandResult(CompanionAutomationResultEnvelope envelope) => Run(() => Ok(companion.CompleteCommand(envelope, ExtensionOrigin)));

    [HttpPost("evidence")]
    [RequestSizeLimit(BrowserCompanionLimits.MaxEnvelopeBytes)]
    public IActionResult Evidence(BrowserCompanionEvidenceEnvelope envelope) => Run(() =>
    {
        var result = companion.AcceptEvidence(envelope, ExtensionOrigin);
        return result.Accepted ? Ok(result) : StatusCode(StatusCodes.Status403Forbidden, result);
    });

    private IActionResult Run(Func<IActionResult> action)
    {
        Response.Headers.CacheControl = "no-store";
        try { return action(); }
        catch (ArgumentException) { return BadRequest(new { message = "Request rejected by the browser companion safety policy." }); }
        catch (Exception) { return Conflict(new { message = "Browser companion operation unavailable." }); }
    }
}

/// <summary>Loopback peer + loopback host + browser-extension Origin. No credential is involved; a web page can never pass this gate.</summary>
public sealed class BrowserCompanionExtensionCallerFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var http = context.HttpContext;
        if (http.Connection.RemoteIpAddress is not { } peer || !IPAddress.IsLoopback(peer) ||
            !ManagedEdgePolicy.IsLoopbackHost(http.Request.Host.Host) ||
            !BrowserCompanionService.IsExtensionOrigin(http.Request.Headers.Origin.ToString()))
            context.Result = new StatusCodeResult(StatusCodes.Status403Forbidden);
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
