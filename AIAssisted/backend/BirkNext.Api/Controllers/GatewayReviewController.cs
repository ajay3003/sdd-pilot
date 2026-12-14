using BirkNext.Api.Services.GatewayReview;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.GatewayReview;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-14: Gateway Review. GET reads the gateway from the stored source snapshot (no network). POST checks/run is the only call that reaches
/// a Target Environment: tester-started, safe GET requests to the gateway host only, never production (refused here whatever the page sends).
/// POST testplans/record writes results of a stored run onto testplan cases. GET contract-facts is the hook for the Story closure check.
/// </summary>
[ApiController]
[Route("api/gateway-review")]
public sealed class GatewayReviewController(IGatewayReviewService service) : ControllerBase
{
    [HttpGet("sources")]
    public async Task<ActionResult<GatewayReviewSources>> Sources(CancellationToken ct) => Ok(await service.SourcesAsync(ct));

    [HttpGet]
    public async Task<ActionResult<GatewayReviewResult>> Review([FromQuery] string? environmentId, [FromQuery] Guid? snapshotId, CancellationToken ct) =>
        Ok(await service.ReviewAsync(environmentId ?? "", snapshotId, ct));

    [HttpPost("checks/run")]
    public async Task<ActionResult<GatewayCheckRun>> Run([FromBody] GatewayCheckRunRequest request, CancellationToken ct)
    {
        var (run, refusal) = await service.RunAsync(request, ct);
        return run is null ? UnprocessableEntity(new { message = refusal ?? "The checks could not start." }) : Ok(run);
    }

    [HttpGet("checks/latest")]
    public ActionResult<GatewayCheckRun> Latest([FromQuery] string? environmentId) =>
        service.Latest(string.IsNullOrWhiteSpace(environmentId) ? null : environmentId) is { } run ? Ok(run) : NoContent();

    [HttpGet("checks/{runId}")]
    public ActionResult<GatewayCheckRun> Run(string runId) => service.Run(runId) is { } run ? Ok(run) : NotFound();

    /// <summary>The project's testplans with cases naming Gateway Review checks, judged against a run (the given one, else the latest of the
    /// environment). Reading it seeds the smoke testplan when the import has a reviewed gateway (add-missing only).</summary>
    [HttpGet("testplans")]
    public async Task<ActionResult<GatewayCheckedView>> Testplans([FromQuery] string? projectKey, [FromQuery] string? environmentId, [FromQuery] string? runId, CancellationToken ct)
    {
        var run = runId is { Length: > 0 } ? service.Run(runId) : service.Latest(string.IsNullOrWhiteSpace(environmentId) ? null : environmentId);
        var review = await service.ReviewAsync(environmentId ?? "", null, ct);
        var name = GatewayNames.SmokePlanName(review.Gateway?.Kind ?? GatewayKind.Yarp);
        if (Plans() is not { } plans) return Ok(new GatewayCheckedView([], run, name));
        return Ok(new GatewayCheckedView(await plans.GatewayCheckedPlansAsync(projectKey, run, ct), run, name));
    }

    [HttpPost("testplans/record")]
    public async Task<ActionResult<List<ReviewCaseWrite>>> Record([FromBody] GatewayRecordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest("Choose a project first.");
        if (service.Run(request.RunId) is not { } run) return NotFound(new { message = "The run is no longer stored: run the checks again, then record." });
        if (Plans() is not { } plans) return Ok(new List<ReviewCaseWrite>());
        return Ok(await plans.RecordGatewayReviewAsync(request.ProjectKey, run, ct));
    }

    /// <summary>Story closure hook: the gateway's paths and packages, its smoke testplan and the latest check. 204 when the source has no reviewed gateway.</summary>
    [HttpGet("contract-facts")]
    public async Task<ActionResult<GatewayContractFacts>> ContractFacts([FromQuery] Guid? snapshotId, CancellationToken ct) =>
        await service.ContractFactsAsync(snapshotId, ct) is { } facts ? Ok(facts) : NoContent();

    /// <summary>Story closure hook: does a story that changes these paths / packages touch the gateway, and what to run.</summary>
    [HttpPost("story-impact")]
    public async Task<ActionResult<GatewayStoryImpactResult>> StoryImpact([FromBody] GatewayStoryImpactRequest request, CancellationToken ct) =>
        Ok(GatewayStoryImpact.For(await service.ContractFactsAsync(request.SnapshotId, ct), request.Paths, request.Packages));

    private TestPlanSuggestionService? Plans() => HttpContext?.RequestServices.GetService(typeof(TestPlanSuggestionService)) as TestPlanSuggestionService;
}
