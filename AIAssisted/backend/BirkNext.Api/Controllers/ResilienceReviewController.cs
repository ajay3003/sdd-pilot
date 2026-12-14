using BirkNext.Api.Services.Resilience;
using BirkNext.Resilience;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-14 (Resilience overview): «what happens when service X is slow or down?» — the HTTP, gateway and messaging layers' retries, timeouts
/// and fallbacks of one Source Analysis snapshot. Read-only (GET only); no service is called; production is never sent.
/// </summary>
[ApiController]
[Route("api/resilience-review")]
public sealed class ResilienceReviewController(IResilienceReviewService service) : ControllerBase
{
    [HttpGet("sources")]
    public async Task<ActionResult<ResilienceReviewSources>> Sources([FromQuery] string? environmentId, CancellationToken ct) =>
        Ok(await service.SourcesAsync(environmentId ?? "", ct));

    [HttpGet]
    public async Task<ActionResult<ResilienceReviewResult>> Review([FromQuery] string? environmentId, [FromQuery] Guid? snapshotId, CancellationToken ct) =>
        await service.ReviewAsync(environmentId ?? "", snapshotId, ct) is { } result ? Ok(result)
            : NotFound(new { message = snapshotId is null ? "Source Analysis is turned off." : "The selected source snapshot is unavailable; nothing is substituted." });
}
