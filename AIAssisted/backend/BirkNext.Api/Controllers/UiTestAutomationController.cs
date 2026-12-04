using BirkNext.Api.Services.CriticalE2E;
using BirkNext.Api.Services.CriticalE2E.Automation;
using BirkNext.Api.Services.ManagedEdge;
using BirkNext.CriticalE2E;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// UI Test Automation ↔ test plans: which scenarios and test cases of a test plan are chosen for browser automation, and their derived status.
/// Same workstation-local gate as the flows themselves. Never changes a test plan.
/// </summary>
[ApiController]
[Route("api/ui-test-automation")]
[ServiceFilter(typeof(ManagedEdgeLocalCallerFilter))]
public sealed class UiTestAutomationController(UiTestAutomationService service, ICriticalE2EService critical) : ControllerBase
{
    [HttpGet("plans")]
    public Task<IActionResult> Plans([FromQuery] string environmentId, CancellationToken ct) => Run(async () => Ok(await service.PlansAsync(environmentId ?? "", ct)));

    [HttpGet("plans/{planId:guid}")]
    public Task<IActionResult> Plan(Guid planId, [FromQuery] string environmentId, CancellationToken ct) =>
        Run(async () => await service.PlanAsync(planId, environmentId ?? "", ct) is { } view ? Ok(view) : NotFound(new { message = "The test plan was not found." }));

    /// <summary>Manual Testing: the automation status of a plan's linked scenarios and test cases.</summary>
    [HttpGet("plans/{planId:guid}/status")]
    public Task<IActionResult> PlanStatus(Guid planId, CancellationToken ct) => Run(async () => Ok(await service.PlanStatusAsync(planId, ct)));

    [HttpPost("links")]
    public Task<IActionResult> Link(AutomationLinkRequest request, CancellationToken ct) =>
        Run(async () => await service.LinkAsync(request, ct) is { } view ? Ok(view) : NotFound(new { message = "The test plan was not found." }));

    [HttpPost("links/flow")]
    public Task<IActionResult> LinkFlow(AutomationFlowLinkRequest request) =>
        Run(() => Task.FromResult<IActionResult>(service.LinkFlow(request) is { } s ? Ok(s) : NotFound(new { message = "The automation link was not found." })));

    [HttpPost("links/create-flow")]
    public Task<IActionResult> CreateFlow(AutomationCreateFlowRequest request, CancellationToken ct) =>
        Run(async () => await service.CreateFlowAsync(request, critical, ct) is { } s ? Ok(s) : NotFound(new { message = "The automation link was not found." }));

    [HttpPost("links/confirm")]
    public Task<IActionResult> Confirm(AutomationConfirmRequest request) =>
        Run(() => Task.FromResult<IActionResult>(service.Confirm(request) is { } s ? Ok(s) : NotFound(new { message = "The automation link was not found." })));

    [HttpDelete("links/{linkId}")]
    public Task<IActionResult> Unlink(string linkId) => Run(() => Task.FromResult<IActionResult>(service.Unlink(linkId) ? NoContent() : NotFound()));

    [HttpGet("flows/{flowId}/links")]
    public Task<IActionResult> LinksOfFlow(string flowId) => Run(() => Task.FromResult<IActionResult>(Ok(service.LinksOfFlow(flowId))));

    private async Task<IActionResult> Run(Func<Task<IActionResult>> action)
    {
        Response.Headers.CacheControl = "no-store";
        try { return await action(); }
        catch (ArgumentException e) { return BadRequest(new { message = e.Message }); }
        catch (InvalidOperationException e) { return Conflict(new { message = e.Message }); }
    }
}
