using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// V4 round 9 (2026-11-29): the authoritative server-side binding of a test environment to the application and exact source version it runs.
/// Only the import is named; the server derives application and snapshot from the import's own Source Analysis snapshot. Execution writes (manual
/// runs and recorded scenario results) are validated against this binding, whatever client sends them. Writing needs the same permission as
/// editing a test plan.
/// </summary>
[ApiController]
[Route("api/test-environment-bindings")]
public sealed class TestEnvironmentBindingsController(TestEnvironmentBindingService bindings) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    [HttpGet("{environmentId}")]
    public Task<ActionResult> Get(string environmentId, CancellationToken ct) =>
        Run(async () => await bindings.GetAsync(environmentId, ct) is { } binding ? Ok(binding) : NoContent()); // round 10: "not bound" is a normal state, not a missing resource (a 404 logged a console error)

    [HttpPut("{environmentId}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Bind(string environmentId, [FromBody] BindTestEnvironmentRequest request, CancellationToken ct) =>
        Run(async () => Ok(await bindings.BindAsync(environmentId, request, Actor, ct)));

    [HttpDelete("{environmentId}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Unbind(string environmentId, CancellationToken ct) =>
        Run(async () => await bindings.UnbindAsync(environmentId, ct) ? NoContent() : NotFound());

    private static async Task<ActionResult> Run(Func<Task<ActionResult>> action)
    {
        try { return await action(); }
        catch (TestPlanException e) { return new ObjectResult(new { code = e.Code, message = e.Message }) { StatusCode = e.Status }; }
    }
}
