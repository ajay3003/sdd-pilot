using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.StoryClosure;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.StoryClosure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Story closure check (Change Traceability › Story closure check, 2026-12-14): one verdict for «can this user story be closed?». Reading never
/// writes to Azure DevOps; the comment is returned to copy, never posted. Writes are local: the «scope limited» confirmation and the Teknisk
/// testing cases (BirkNext test plans).
/// </summary>
[ApiController]
[Route("api/story-closure")]
public sealed class StoryClosureController(StoryClosureService service, ILogger<StoryClosureController> logger) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    [HttpPost("check")]
    [BirkNext.Api.Filters.ProductionNotShown] // a read: file names, package versions and pipeline names from the snapshot go through the production rule
    public async Task<ActionResult<StoryClosureResult>> Check([FromBody] StoryClosureRequest request, CancellationToken ct)
    {
        if (request.WorkItemId <= 0) return BadRequest(new { message = "Enter the user story's work item id." });
        try { return Ok(await service.CheckAsync(request, ct)); }
        catch (OperationCanceledException) { return StatusCode(499); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Story closure check failed for work item {WorkItemId}.", request.WorkItemId);
            return StatusCode(500, new { message = "The story closure check failed. Check the backend log." });
        }
    }

    [HttpPost("scope")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult Scope([FromBody] StoryClosureScopeRequest request)
    {
        if (request.WorkItemId <= 0) return BadRequest(new { message = "Enter the user story's work item id." });
        var decision = service.SetScope(request, Actor);
        return Ok(new { limited = decision.Limited, at = decision.At, by = decision.By });
    }

    [HttpPost("test-cases")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<StoryClosureCreateCasesResult>> CreateCases([FromBody] StoryClosureCreateCasesRequest request, CancellationToken ct)
    {
        try { return Ok(await service.CreateCasesAsync(request, Actor, ct)); }
        catch (TestPlanException e) { return StatusCode(e.Status, new { code = e.Code, message = e.Message }); }
    }
}
