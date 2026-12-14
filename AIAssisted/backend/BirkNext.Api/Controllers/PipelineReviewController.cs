using BirkNext.Api.Services.PipelineReview;
using BirkNext.PipelineReview;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Pipeline Review: delivery-flow interpretation of the pipeline definitions in a Source Analysis snapshot. Read-only — nothing is uploaded,
/// parsed again or executed; the optional Azure DevOps metadata is configuration read with GETs only. Source evidence needs no Target
/// Environment, so environmentId is optional (the caller's runtime context, never a scope for source snapshots).
/// </summary>
[ApiController]
[Route("api/pipeline-review")]
public sealed class PipelineReviewController(IPipelineReviewService service) : ControllerBase
{
    [BirkNext.Api.Filters.ProductionNotShown]
    [HttpGet("sources")]
    public async Task<ActionResult<PipelineReviewSources>> Sources([FromQuery] string? environmentId, CancellationToken ct) =>
        Ok(await service.SourcesAsync(environmentId ?? "", ct));

    [BirkNext.Api.Filters.ProductionNotShown]
    [HttpGet]
    public async Task<ActionResult<PipelineReviewResult>> Review([FromQuery] string? environmentId, [FromQuery] Guid? snapshotId, [FromQuery] bool metadata, CancellationToken ct)
    {
        return await service.ReviewAsync(environmentId ?? "", snapshotId, metadata, ct) is { } result ? Ok(result)
            : NotFound(new { message = snapshotId is null ? "No Source Analysis snapshot with pipeline definitions exists yet." : "The selected source snapshot is unavailable; nothing is substituted." });
    }

    /// <summary>"A developer changed this path — which pipelines start, and what validates it before each environment?"</summary>
    [BirkNext.Api.Filters.ProductionNotShown]
    [HttpGet("probe")]
    public async Task<ActionResult<PathProbeResult>> Probe([FromQuery] string? environmentId, [FromQuery] Guid snapshotId, [FromQuery] string path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path)) return BadRequest("path is required.");
        if (path.Length > 400 || path.Contains("..", StringComparison.Ordinal)) return BadRequest("Give a repository-relative path.");
        return await service.ProbeAsync(environmentId ?? "", snapshotId, path, ct) is { } result ? Ok(result) : NotFound();
    }

    /// <summary>2026-12-11: Pipeline Review → Testplans — the project's testplan cases that name Pipeline Review's security checks, judged against
    /// the snapshot's review (read-only). With no snapshot the latest one is used.</summary>
    [HttpGet("testplans")]
    public async Task<ActionResult<BirkNext.TestPlanning.PipelineReviewCheckedView>> Testplans([FromQuery] string? environmentId, [FromQuery] Guid? snapshotId,
        [FromQuery] string? projectKey, CancellationToken ct)
    {
        var review = await service.ReviewAsync(environmentId ?? "", snapshotId, false, ct);
        if (Plans() is not { } plans) return Ok(new BirkNext.TestPlanning.PipelineReviewCheckedView([], review?.SourceSnapshotId, review?.ArchiveName, review?.SecurityChecks ?? []));
        var reviewed = review is { State: "Reviewed" } ? review : null;
        return Ok(new BirkNext.TestPlanning.PipelineReviewCheckedView(await plans.PipelineReviewCheckedPlansAsync(projectKey, reviewed, ct),
            reviewed?.SourceSnapshotId, reviewed?.ArchiveName, reviewed?.SecurityChecks ?? []));
    }

    /// <summary>2026-12-11: «Record in testplans» — Bestått / Feilet on the active plans' cases that name the checks, once per case and snapshot.
    /// Archived plans are never written to; partly checked and not checked are not recorded.</summary>
    [HttpPost("testplans/record")]
    public async Task<ActionResult<List<BirkNext.TestPlanning.ReviewCaseWrite>>> Record([FromBody] BirkNext.TestPlanning.PipelineReviewRecordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest("Choose a project first.");
        if (await service.ReviewAsync(request.EnvironmentId ?? "", request.SnapshotId, false, ct) is not { State: "Reviewed" } review)
            return NotFound(new { message = "The source snapshot is unavailable or has no reviewable pipelines; nothing is recorded." });
        if (Plans() is not { } plans) return Ok(new List<BirkNext.TestPlanning.ReviewCaseWrite>());
        return Ok(await plans.RecordPipelineReviewAsync(request.ProjectKey, review, ct));
    }

    private BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService? Plans() =>
        HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService)) as BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService;

    [BirkNext.Api.Filters.ProductionNotShown]
    [HttpGet("compare")]
    public async Task<ActionResult<PipelineReviewComparison>> Compare([FromQuery] string? environmentId, [FromQuery] Guid previous, [FromQuery] Guid current, CancellationToken ct) =>
        await service.CompareAsync(environmentId ?? "", previous, current, ct) is { } result ? Ok(result) : NotFound();
}
