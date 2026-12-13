using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>2026-12-11: Integration Quality Review → Skolenærvær → «Registrer i testplaner» — results on the testplan cases that name the run,
/// never anything in the systems under test.</summary>
[ApiController]
[Route("api/integration-review/testplans")]
public sealed class IntegrationReviewTestplansController : ControllerBase
{
    [HttpPost("record")]
    public async Task<ActionResult<List<ReviewCaseWrite>>> Record([FromBody] IntegrationReviewRecordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest(new { message = "Velg et prosjekt først." });
        if (request.Results is not { Count: > 0 }) return BadRequest(new { message = "Kjøringen har ikke noe resultat å registrere." });
        if (request.Results.Count > 50) return BadRequest(new { message = "For mange resultater i én forespørsel." });
        if (HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService))
            is not BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService plans) return Ok(new List<ReviewCaseWrite>());
        return Ok(await plans.RecordIntegrationReviewAsync(request, ct));
    }

    /// <summary>2026-12-13 (TEST-REPORT: «the record button state is not restored after reload»): the run ids already registered for the project,
    /// so the page shows «Allerede registrert» from the server after a reload or a reconnect.</summary>
    [HttpGet("recorded")]
    public async Task<ActionResult<List<string>>> Recorded([FromQuery] string? projectKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(projectKey)) return BadRequest(new { message = "Velg et prosjekt først." });
        if (HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService))
            is not BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService plans) return Ok(new List<string>());
        return Ok(await plans.RecordedIntegrationReviewRunsAsync(projectKey, ct));
    }
}
