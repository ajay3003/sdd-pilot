using BirkNext.Api.Services.TechnicalHistory;
using BirkNext.ApiReview;
using BirkNext.TechnicalHistory;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>Stored technical runs (API Quality Review) and the follow-up of their findings. Runs are append-only; nothing here sends a request to a target.</summary>
[ApiController]
[Route("api/technical-history")]
public sealed class TechnicalHistoryController(TechnicalHistoryService history) : ControllerBase
{
    [HttpPost("api-review-runs")]
    [RequestSizeLimit(16 * 1024 * 1024)]
    public async Task<ActionResult<StoredApiReviewRun>> StoreRun([FromBody] StoreApiReviewRunRequest request, CancellationToken ct)
    {
        var stored = await history.StoreApiReviewRunAsync(request, ct);
        // 2026-12-10 (user: «updates status automatically»): the run's verdicts on the project's testplan cases that name its checks
        // («Sjekk i API review»). Idempotent per run; a failure here never loses the stored run.
        if (stored.Value is { } run && request.Report is { } report && Plans() is { } plans)
            try { await plans.RecordApiReviewRunAsync(run.Id, request.ProjectKey, report, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { }
        return Result(stored);
    }

    /// <summary>2026-12-10: «Testplans checked by API review» — the project's plans with cases proved by review checks, judged against the latest
    /// stored run of the environment (and the project).</summary>
    [HttpGet("api-review-checked")]
    public async Task<ActionResult<BirkNext.TestPlanning.ApiReviewCheckedView>> ApiReviewChecked([FromQuery] string? environmentId, [FromQuery] string? projectKey, CancellationToken ct)
    {
        if (Plans() is not { } plans) return Ok(new BirkNext.TestPlanning.ApiReviewCheckedView([], null, null, null));
        StoredApiReviewRun? latest = null;
        ApiReviewReport? report = null;
        if (!string.IsNullOrWhiteSpace(environmentId))
        {
            latest = (await history.ApiReviewRunsAsync(environmentId, projectKey, 1, ct)).FirstOrDefault();
            if (latest is not null) report = await history.ApiReviewReportAsync(latest.Id, ct, projectKey);
        }
        return Ok(new BirkNext.TestPlanning.ApiReviewCheckedView(await plans.ApiReviewCheckedPlansAsync(projectKey, report, ct), latest?.Id, latest?.GeneratedAt,
            latest?.EnvironmentName));
    }

    /// <summary>2026-12-11: the project's testplans a tool runs automatically (Performance Test Review → Automated testplans; tool = a «Verktøy»
    /// name such as «Performance»). Read-only.</summary>
    [HttpGet("tool-testplans")]
    public async Task<ActionResult<List<BirkNext.TestPlanning.ToolTestPlanView>>> ToolTestPlans([FromQuery] string tool, [FromQuery] string? projectKey, CancellationToken ct)
    {
        if (!BirkNext.TestPlanning.CaseTools.All.Contains(tool ?? "", StringComparer.OrdinalIgnoreCase)) return BadRequest("Unknown tool.");
        if (Plans() is not { } plans) return Ok(new List<BirkNext.TestPlanning.ToolTestPlanView>());
        var name = BirkNext.TestPlanning.CaseTools.All.First(t => string.Equals(t, tool, StringComparison.OrdinalIgnoreCase));
        return Ok(await plans.ToolTestPlansAsync(projectKey, name, ct));
    }

    private BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService? Plans() =>
        HttpContext?.RequestServices.GetService(typeof(BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService)) as BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService;

    [HttpGet("api-review-runs")]
    public async Task<ActionResult<IReadOnlyList<StoredApiReviewRun>>> Runs([FromQuery] string? environmentId, [FromQuery] string? projectKey, [FromQuery] int take = 50, CancellationToken ct = default) =>
        Ok(await history.ApiReviewRunsAsync(environmentId, projectKey, take, ct));

    [HttpGet("api-review-runs/{id:guid}")]
    public async Task<ActionResult<ApiReviewReport>> Report(Guid id, [FromQuery] string? projectKey, CancellationToken ct) =>
        await history.ApiReviewReportAsync(id, ct, projectKey) is { } report ? Ok(report) : NotFound(new { message = "No such stored run." });

    /// <summary>Stores a finished Frontend Quality Review, safe fuzzing or authorization run (append-only; a report holding a credential is refused).</summary>
    [HttpPost("review-runs")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<ActionResult<StoredTechnicalReviewRun>> StoreReviewRun([FromBody] StoreTechnicalReviewRunRequest request, CancellationToken ct) =>
        Result(await history.StoreReviewRunAsync(request, ct));

    [HttpGet("review-runs")]
    public async Task<ActionResult<IReadOnlyList<StoredTechnicalReviewRun>>> ReviewRuns([FromQuery] string? kind, [FromQuery] string? environmentId, [FromQuery] string? projectKey,
        [FromQuery] int take = 50, CancellationToken ct = default) =>
        Ok(await history.ReviewRunsAsync(kind, environmentId, projectKey, take, ct));

    [HttpGet("review-runs/{id:guid}/report")]
    public async Task<IActionResult> ReviewRunReport(Guid id, [FromQuery] string? projectKey, CancellationToken ct) =>
        await history.ReviewRunReportAsync(id, projectKey, ct) is { } json ? Content(json, "application/json") : NotFound(new { message = "No such stored run." });

    /// <summary>Follow up a failed stage of a composite integration suite run.</summary>
    [HttpPost("findings/stage")]
    public async Task<ActionResult<TechnicalFinding>> TrackStage([FromBody] TrackStageFindingRequest request, CancellationToken ct) =>
        Result(await history.TrackStageAsync(request, "local-user", ct));

    [HttpGet("findings")]
    public async Task<ActionResult<IReadOnlyList<TechnicalFinding>>> Findings([FromQuery] string? projectKey, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(projectKey) ? BadRequest(new { message = "A project key is required." }) : Ok(await history.FindingsAsync(projectKey, ct));

    [HttpPost("findings")]
    public async Task<ActionResult<TechnicalFinding>> Track([FromBody] TrackTechnicalFindingRequest request, CancellationToken ct) =>
        Result(await history.TrackAsync(request, "local-user", ct));

    [HttpPost("findings/{id:guid}")]
    public async Task<ActionResult<TechnicalFinding>> Update(Guid id, [FromQuery] string projectKey, [FromBody] UpdateTechnicalFindingRequest request, CancellationToken ct) =>
        Result(await history.UpdateAsync(projectKey ?? "", id, request, "local-user", ct));

    private ActionResult<T> Result<T>(TechnicalHistoryService.Result<T> r) => r switch
    {
        { Value: { } v } => Ok(v),
        { Status: 404 } => NotFound(new { message = r.Error }),
        { Status: 409 } => Conflict(new { message = r.Error }),
        { Status: 413 } => StatusCode(413, new { message = r.Error }),
        _ => BadRequest(new { message = r.Error }),
    };
}
