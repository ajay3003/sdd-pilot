using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>2026-12-11: Frontend Quality Review → Automated testplans → «Record in testplan» — the review's only write: results on testplan
/// cases, never anything on the reviewed site.</summary>
[ApiController]
[Route("api/frontend-quality/testplans")]
public sealed class FrontendQualityTestplansController : ControllerBase
{
    [HttpPost("record")]
    public async Task<ActionResult<List<ReviewCaseWrite>>> Record([FromBody] FrontendQualityRecordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest("Choose a project first.");
        if (request.Cases is not { Count: > 0 }) return BadRequest("No case result to record.");
        if (request.Cases.Count > 500) return BadRequest("Too many cases in one request.");
        if (HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService))
            is not BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService plans) return Ok(new List<ReviewCaseWrite>());
        return Ok(await plans.RecordFrontendQualityAsync(request, ct));
    }
}
