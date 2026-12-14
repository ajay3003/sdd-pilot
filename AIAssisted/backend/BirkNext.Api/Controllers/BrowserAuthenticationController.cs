using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.BrowserAuthentication;
using BirkNext.BrowserAuthentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Unattended browser login settings (Target Environments → Authentication → Unattended authentication). Reads return metadata only — never the password, the raw login
/// name, cookies or tokens. Every mutation, credential write and validation uses the integration-configuration write policy, the same
/// protection as other credential-like settings (Altinn session secret). Attended browser login has no endpoint here and is unchanged.
/// </summary>
[ApiController]
[Route("api/browser-authentication")]
public sealed class BrowserAuthenticationController(UnattendedLoginService unattended, IEnumerable<BirkNext.Api.Services.Seeding.ISeedSource> seeds) : ControllerBase
{
    [HttpGet("unattended")]
    public ActionResult<UnattendedLoginView> Get()
    {
        // 2026-12-10 (shared seeding rule): the seed applies on first read too, so the page shows it the first time it opens.
        seeds.OfType<BirkNext.Api.Services.Seeding.UnattendedLoginSeedSource>().FirstOrDefault()?.Ensure();
        return unattended.View();
    }

    [HttpGet("automated-execution")]
    public ActionResult<AutomatedBrowserExecutionReadiness> AutomatedExecution() => unattended.AutomatedReadiness();

    [HttpPut("unattended")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public IActionResult Save(SaveUnattendedLoginRequest request)
    {
        var outcome = unattended.Save(request);
        return outcome.View is null ? BadRequest(new { message = string.Join(" ", outcome.Errors), errors = outcome.Errors }) : Ok(outcome.View);
    }

    [HttpPut("unattended/enabled")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public IActionResult SetEnabled(SetUnattendedLoginEnabledRequest request) =>
        unattended.SetEnabled(request.Enabled) is { } view ? Ok(view) : NotFound(new { message = "Unattended login is not configured." });

    [HttpPost("unattended/validate")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<UnattendedLoginValidationResult>> Validate(CancellationToken ct) => await unattended.ValidateAsync(ct);

    /// <summary>2026-12-14: «Validate with a visible window» — the same validation with the browser window shown, for comparison. It changes no saved
    /// validation, mode or setting.</summary>
    [HttpPost("unattended/validate-visible")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<UnattendedLoginValidationResult>> ValidateVisible(CancellationToken ct) => await unattended.ValidateAsync(visibleWindow: true, ct);

    [HttpDelete("unattended")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public IActionResult Clear()
    {
        unattended.Clear();
        return NoContent();
    }
}
