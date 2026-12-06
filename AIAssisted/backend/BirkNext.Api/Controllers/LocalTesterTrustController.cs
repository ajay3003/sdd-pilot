using BirkNext.Api.Services.ActiveEventTesting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-06: Local Tester trust — System Settings switch (on/off, which environment types) and the registration a test page makes for the selected
/// Target Environment. Everything is refused unless Local Tester Mode is active on a loopback-only BirkNext (see <see cref="LocalTesterTrust"/>).
/// </summary>
[ApiController]
[Authorize(Policy = BirkNextPermissions.ActiveEventExecutePolicy)]
[Route("api/local-tester-trust")]
public sealed class LocalTesterTrustController(LocalTesterTrust trust, LocalTrustedExecution local) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("settings")]
    public ActionResult<LocalTesterTrust.Settings> Settings() => Ok(trust.Current());

    [HttpPut("settings")]
    public ActionResult<LocalTesterTrust.Settings> Update([FromBody] LocalTesterTrust.SettingsRequest request)
    {
        if (!local.ModeActive) return StatusCode(StatusCodes.Status403Forbidden, new { message = "Local Tester trust can be changed only in Local Tester Mode on a loopback-only BirkNext." });
        return Ok(trust.Update(request));
    }

    [HttpPost("environments")]
    public ActionResult<LocalTesterTrust.RegisterResult> Register([FromBody] LocalTesterTrust.RegisterRequest request) => Ok(trust.Register(request));
}
