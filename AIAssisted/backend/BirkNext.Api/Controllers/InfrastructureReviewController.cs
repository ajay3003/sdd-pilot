using BirkNext.Api.Filters;
using BirkNext.Api.Services.InfrastructureReview;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.InfrastructureReview;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-14: Infrastructure Review. Everything here reads the stored Source Analysis snapshot (no network): the review is a POST only because
/// the page sends its Target Environments (they live in the browser). Production is removed before the rules run and again by
/// [ProductionNotShown] on what is read. GET testplans seeds «Infrastruktur røyktest i QA» (add-missing only) and lists it.
/// POST story-impact is the Story closure hook.
/// </summary>
[ApiController]
[Route("api/infrastructure-review")]
public sealed class InfrastructureReviewController(IInfrastructureReviewService service) : ControllerBase
{
    [HttpGet("sources")]
    [ProductionNotShown]
    public async Task<ActionResult<InfraReviewSources>> Sources(CancellationToken ct) => Ok(await service.SourcesAsync(ct));

    [HttpPost]
    [ProductionNotShown]
    public async Task<ActionResult<InfraReviewResult>> Review([FromBody] InfraReviewRequest request, CancellationToken ct) =>
        Ok(await service.ReviewAsync(request ?? new(null, []), ct));

    [HttpGet("testplans")]
    public async Task<ActionResult<InfraTestplansView>> Testplans([FromQuery] string? projectKey, [FromQuery] Guid? snapshotId, CancellationToken ct)
    {
        if (HttpContext?.RequestServices.GetService(typeof(TestPlanSuggestionService)) is not TestPlanSuggestionService plans)
            return Ok(new InfraTestplansView([], InfrastructureReviewNames.SmokePlanName));
        // 2026-12-15: the snapshot the page reviews (its Terraform is often a separate import) seeds the plan too.
        return Ok(new InfraTestplansView(await plans.InfrastructurePlansAsync(projectKey, ct, snapshotId), InfrastructureReviewNames.SmokePlanName));
    }

    /// <summary>Story closure hook: does a story that changes these paths touch the infrastructure, and what to run.</summary>
    [HttpPost("story-impact")]
    [ProductionNotShown]
    public async Task<ActionResult<InfraStoryImpactResult>> StoryImpact([FromBody] InfraStoryImpactRequest request, CancellationToken ct) =>
        Ok(InfrastructureReviewRules.StoryImpact(await service.EvidenceAsync(request.SnapshotId, ct), request.Paths));
}
