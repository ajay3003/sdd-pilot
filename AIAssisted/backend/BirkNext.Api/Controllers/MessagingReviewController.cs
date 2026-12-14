using BirkNext.Api.Services.MessagingReview;
using BirkNext.MessagingReview;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Messaging Review (2026-12-14): a project's asynchronous messaging read from a Source Analysis snapshot, and checks of the declared policies on
/// a local in-process stand-in. Nothing here sends a message to QA, TT02 or any real broker, and nothing opens a network connection.
/// </summary>
[ApiController]
[Route("api/messaging-review")]
public sealed class MessagingReviewController(IMessagingReviewService service) : ControllerBase
{
    [HttpGet("sources")]
    public async Task<ActionResult<MessagingReviewSources>> Sources(CancellationToken ct) => Ok(await service.SourcesAsync(ct));

    [HttpGet]
    public async Task<ActionResult<MessagingReviewResult>> Review([FromQuery] Guid? snapshotId, [FromQuery] Guid? infrastructureSnapshotId, CancellationToken ct) =>
        await service.ReviewAsync(snapshotId, infrastructureSnapshotId, ct) is { } result ? Ok(result)
            : NotFound(new { message = snapshotId is null ? "No Source Analysis snapshot exists yet." : "The selected source snapshot is unavailable; nothing is substituted." });

    /// <summary>What changed in messaging since the previous import of the same source (204 when there is no previous import).</summary>
    [HttpGet("changes")]
    public async Task<ActionResult<MessagingReviewComparison>> Changes([FromQuery] Guid snapshotId, CancellationToken ct) =>
        await service.ChangesAsync(snapshotId, ct) is { } result ? Ok(result) : NoContent();

    [HttpGet("compare")]
    public async Task<ActionResult<MessagingReviewComparison>> Compare([FromQuery] Guid previous, [FromQuery] Guid current, CancellationToken ct) =>
        await service.CompareAsync(previous, current, ct) is { } result ? Ok(result) : NotFound();

    /// <summary>The latest stand-in run of the snapshot (204 when it has not run since the backend started).</summary>
    [HttpGet("checks")]
    public ActionResult<MessagingCheckRun> LatestChecks([FromQuery] Guid snapshotId) => service.LatestRun(snapshotId) is { } run ? Ok(run) : NoContent();

    /// <summary>Runs the stand-in checks (in-process only; never QA or a real broker).</summary>
    [HttpPost("checks/run")]
    public async Task<ActionResult<MessagingCheckRun>> RunChecks([FromQuery] Guid snapshotId, CancellationToken ct) =>
        await service.RunChecksAsync(snapshotId, ct) is { } run ? Ok(run) : NotFound(new { message = "The source snapshot is unavailable; nothing ran." });

    /// <summary>Messaging Review → Testplans: «Meldinger røyktest» is seeded when the import uses Wolverine; the cases naming the checks are judged
    /// against the snapshot's latest stand-in run (read-only).</summary>
    [HttpGet("testplans")]
    public async Task<ActionResult<MessagingTestplansView>> Testplans([FromQuery] Guid? snapshotId, [FromQuery] string? projectKey, CancellationToken ct)
    {
        var review = await service.ReviewAsync(snapshotId, null, ct);
        var run = review is { State: MessagingReviewText.Reviewed } ? service.LatestRun(review.SourceSnapshotId) : null;
        if (Plans() is not { } plans) return Ok(new MessagingTestplansView([], review?.SourceSnapshotId, review?.ArchiveName, run, false, null));
        var (applies, note) = await plans.EnsureMessagingPlanAsync(projectKey, ct);
        return Ok(new MessagingTestplansView(await plans.MessagingCheckedPlansAsync(projectKey, run, ct), review?.SourceSnapshotId, review?.ArchiveName, run, applies, note));
    }

    /// <summary>«Record in testplans» — Bestått / Feilet on the active plans' cases that name the checks, once per case and snapshot, from the
    /// snapshot's latest stand-in run (the checks run first when they have not). Partly checked and not checked are not recorded.</summary>
    [HttpPost("testplans/record")]
    public async Task<ActionResult<List<ReviewCaseWrite>>> Record([FromBody] MessagingRecordRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest("Choose a project first.");
        if (await service.ReviewAsync(request.SnapshotId, null, ct) is not { State: MessagingReviewText.Reviewed })
            return NotFound(new { message = "The source snapshot is unavailable or has no reviewed messaging; nothing is recorded." });
        var run = service.LatestRun(request.SnapshotId) ?? await service.RunChecksAsync(request.SnapshotId, ct);
        if (run is null || Plans() is not { } plans) return Ok(new List<ReviewCaseWrite>());
        return Ok(await plans.RecordMessagingReviewAsync(request.ProjectKey, run, ct));
    }

    /// <summary>For the Resilience overview: declared retry, cooldowns, dead-letter, outbox and timeout per service and endpoint, with file:line.</summary>
    [HttpGet("resilience-facts")]
    public async Task<ActionResult<MessagingResilienceFactSet>> ResilienceFacts([FromQuery] Guid? snapshotId, CancellationToken ct) =>
        Ok(await service.ResilienceFactsAsync(snapshotId, ct));

    /// <summary>For the Story closure check: does a story with these changed files and packages need «Meldinger røyktest», and what did it last say.</summary>
    [HttpPost("closure-hook")]
    public async Task<ActionResult<MessagingClosureAdvice>> ClosureHook([FromBody] MessagingClosureRequest request, CancellationToken ct) =>
        Ok(await service.ClosureAdviceAsync(request.ChangedFiles?.Take(2000), request.ChangedPackages?.Take(500), ct));

    private BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService? Plans() =>
        HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService)) as BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService;
}

public sealed record MessagingClosureRequest(List<string>? ChangedFiles, List<string>? ChangedPackages);
