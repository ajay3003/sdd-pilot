using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.FindingDecisions;
using BirkNext.FindingDecisions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-12: accept / dismiss decisions on Dependency Review and Pipeline Review findings. Reading is open like the reviews themselves; deciding
/// and undoing are POSTs with the same write permission as the reviews' other writes (never a DELETE verb). Nothing else is written.
/// </summary>
[ApiController]
[Route("api/finding-decisions")]
public sealed class FindingDecisionsController(FindingDecisionStore store) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    [HttpGet]
    public async Task<ActionResult<List<FindingDecisionRecordView>>> List([FromQuery] string? tool, [FromQuery] string? scope, CancellationToken ct)
    {
        if (!FindingDecisionTools.Known(tool)) return BadRequest(new { message = "Unknown tool." });
        return Ok(await store.ListAsync(tool!, scope ?? "", ct));
    }

    [HttpPost]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<FindingDecisionRecordView>> Decide([FromBody] FindingDecisionRequest request, CancellationToken ct)
    {
        if (FindingDecisionRules.Validate(request) is { } problem) return BadRequest(new { message = problem });
        return Ok(await store.DecideAsync(request, Actor, ct));
    }

    [HttpPost("undo")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult> Undo([FromBody] FindingDecisionUndoRequest request, CancellationToken ct)
    {
        if (!FindingDecisionTools.Known(request.Tool)) return BadRequest(new { message = "Unknown tool." });
        return await store.UndoAsync(request, ct) ? NoContent() : NotFound(new { message = "There is no decision on this finding." });
    }
}
