using BirkNext.Api.Services.DeliveryReporting;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.DeliveryReporting;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Delivery Reporting: reporting projects, snapshot import (its own ZIP upload; no Project Sources), snapshots and weekly reports. Every
/// endpoint reads and writes the delivery_reporting schema only. Upload failures use the Source Analysis upload contract
/// ({ code, stage, message, entryPath, actual, limit }) because the same bounded reader validates the archive.
/// </summary>
[ApiController]
[Route("api/delivery-reporting")]
public sealed class DeliveryReportingController(DeliverySnapshotStore store, DeliveryReportingImportService imports, WeeklyReportService reports) : ControllerBase
{
    [HttpGet("projects")]
    public async Task<ActionResult<List<DeliveryProject>>> Projects(CancellationToken ct) => await store.ProjectsAsync(ct);

    [HttpPost("projects")]
    public async Task<IActionResult> CreateProject(CreateDeliveryProjectRequest request, CancellationToken ct)
    {
        var (project, error) = await store.CreateProjectAsync(request, ct);
        return project is null ? BadRequest(new { message = error }) : Ok(project);
    }

    /// <summary>Validates and parses one ZIP and returns what it holds. Nothing is stored until the import is confirmed.</summary>
    [HttpPost("imports/preview")]
    [RequestSizeLimit(SourceArchiveUpload.RequestLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = SourceArchiveUpload.RequestLimit)]
    public async Task<IActionResult> Preview([FromQuery] Guid? projectId, CancellationToken ct)
    {
        var upload = await SourceArchiveUpload.ReadAsync(Request, ct);
        if (!upload.IsRead) return Failure(upload.StatusCode, upload.Failure!);
        var outcome = await imports.PreviewAsync(projectId, upload.FileName!, upload.Bytes!, ct);
        return outcome.Failure is { } failure ? Failure(StatusCodes.Status400BadRequest, failure) : Ok(outcome.Preview);
    }

    [HttpPost("imports/{stagingId:guid}/commit")]
    public async Task<IActionResult> Commit(Guid stagingId, DeliveryImportCommitRequest request, CancellationToken ct)
    {
        var outcome = await imports.CommitAsync(stagingId, request, ct);
        return StatusCode(outcome.StatusCode, outcome.Result);
    }

    [HttpDelete("imports/{stagingId:guid}")]
    public IActionResult Discard(Guid stagingId)
    {
        imports.Discard(stagingId);
        return NoContent();
    }

    [HttpGet("projects/{projectId:guid}/snapshots")]
    public async Task<ActionResult<List<DeliverySnapshotSummary>>> Snapshots(Guid projectId, CancellationToken ct) => await store.SnapshotsAsync(projectId, ct);

    [HttpGet("projects/{projectId:guid}/snapshots/{snapshotId:guid}")]
    public async Task<IActionResult> Snapshot(Guid projectId, Guid snapshotId, CancellationToken ct) =>
        await store.SnapshotAsync(projectId, snapshotId, ct) is { } detail ? Ok(detail) : NotFound();

    [HttpPatch("projects/{projectId:guid}/snapshots/{snapshotId:guid}")]
    public async Task<IActionResult> UpdateSnapshot(Guid projectId, Guid snapshotId, UpdateDeliverySnapshotRequest request, CancellationToken ct) =>
        await store.UpdateSnapshotAsync(projectId, snapshotId, request, ct) is { } summary ? Ok(summary) : NotFound();

    [HttpDelete("projects/{projectId:guid}/snapshots/{snapshotId:guid}")]
    public async Task<IActionResult> DeleteSnapshot(Guid projectId, Guid snapshotId, [FromServices] Services.Snapshots.SnapshotRegistryService? registry, CancellationToken ct)
    {
        // The shared deletion check: a Protected snapshot is refused. Reports that used it keep their frozen content (their live link becomes empty).
        // When the registry itself cannot be read (no registry database, e.g. a test host), Delivery's own rules apply as before.
        BirkNext.Snapshots.SnapshotDeletionCheck? check = null;
        try { if (registry is not null) check = await registry.DeletionCheckAsync(BirkNext.Snapshots.SnapshotType.Delivery, snapshotId.ToString(), null, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException and (InvalidOperationException or System.Data.Common.DbException)) { check = null; }
        if (check is { Allowed: false })
            return Conflict(new { message = "This snapshot cannot be deleted: " + string.Join(" ", check.Blocking) });
        return await store.DeleteSnapshotAsync(projectId, snapshotId, ct) ? NoContent() : NotFound();
    }

    [HttpGet("projects/{projectId:guid}/snapshots/{snapshotId:guid}/baseline-suggestion")]
    public async Task<IActionResult> SuggestBaseline(Guid projectId, Guid snapshotId, CancellationToken ct) =>
        await store.SuggestBaselineAsync(projectId, snapshotId, reports.Zone, ct) is { } suggestion ? Ok(suggestion) : NotFound();

    /// <summary>Baseline → Current preview before generation: inventories, deltas, direction and coverage. Nothing is stored.</summary>
    [HttpGet("projects/{projectId:guid}/comparison-preview")]
    public async Task<IActionResult> ComparisonPreview(Guid projectId, [FromQuery] Guid baselineId, [FromQuery] Guid currentId, CancellationToken ct)
    {
        var (preview, error) = await reports.PreviewAsync(projectId, baselineId, currentId, ct);
        return preview is null ? BadRequest(new { message = error }) : Ok(preview);
    }

    [HttpGet("projects/{projectId:guid}/reports")]
    public async Task<ActionResult<List<DeliveryReportSummaryRow>>> Reports(Guid projectId, CancellationToken ct) => await reports.ListAsync(projectId, ct);

    [HttpPost("reports")]
    public async Task<IActionResult> Generate(GenerateWeeklyReportRequest request, [FromServices] DeliveryScopeService? scopes, CancellationToken ct)
    {
        var filter = new BirkNext.Interpretation.CanonicalScopeFilter(Blank(request.SourceId), Blank(request.FunctionalScopeId));
        var work = new DeliveryWorkFilter(request.WorkType ?? DeliveryWorkType.All, request.Quality);
        var outcome = await reports.GenerateAsync(request, ct, (filter.IsScoped || work.IsActive) && scopes is not null ? async (report, token) =>
        {
            // A scoped report freezes exactly the ids it was generated for; an id unknown in this comparison is refused, never substituted.
            var view = await scopes.ForReportAsync(request.ProjectId, report, filter, await SnapshotIdsAsync(request.ProjectId, token), token, work);
            return view.InvalidFilters.Count > 0 ? (null, string.Join(" ", view.InvalidFilters)) : (view.Report, null);
        } : null);
        return outcome.Report is null ? StatusCode(outcome.StatusCode, new { message = outcome.Error }) : Ok(outcome.Report);
    }

    /// <summary>
    /// Source + Functional scope for Delivery Overview: options with scoped counts, the applied selection with its notices and "why included",
    /// and the scoped projection of the report (or snapshot). Ids only; display names are never matched.
    /// </summary>
    [HttpGet("projects/{projectId:guid}/scope")]
    public async Task<IActionResult> Scope(Guid projectId, [FromServices] DeliveryScopeService scopes, [FromQuery] Guid? report, [FromQuery] Guid? snapshot,
        [FromQuery] string? source, [FromQuery] string? scope, CancellationToken ct, [FromQuery] DeliveryWorkType? work = null, [FromQuery] QualityCategory? quality = null)
    {
        var filter = new BirkNext.Interpretation.CanonicalScopeFilter(Blank(source), Blank(scope));
        var workFilter = new DeliveryWorkFilter(work ?? DeliveryWorkType.All, quality);
        var order = await SnapshotIdsAsync(projectId, ct);
        if (report is { } reportId)
            return await reports.GetAsync(projectId, reportId, ct) is { } frozen ? Ok(await scopes.ForReportAsync(projectId, frozen, filter, order, ct, workFilter)) : NotFound();
        if (snapshot is { } snapshotId)
            return await store.SnapshotAsync(projectId, snapshotId, ct) is { } detail ? Ok(await scopes.ForSnapshotAsync(projectId, detail, filter, order, ct, workFilter)) : NotFound();
        return BadRequest(new { message = "Choose a report or a snapshot." });
    }

    private async Task<List<Guid>> SnapshotIdsAsync(Guid projectId, CancellationToken ct) => [.. (await store.SnapshotsAsync(projectId, ct)).Select(s => s.Id)];

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Compares two frozen reports of the project (percentages only like-for-like; mismatches named). Nothing is regenerated.</summary>
    [HttpGet("projects/{projectId:guid}/reports/compare")]
    public async Task<IActionResult> CompareReports(Guid projectId, [FromQuery] Guid baseline, [FromQuery] Guid current, CancellationToken ct)
    {
        var (comparison, error) = await reports.CompareAsync(projectId, baseline, current, ct);
        return comparison is null ? (baseline == current ? BadRequest(new { message = error }) : NotFound(new { message = error })) : Ok(comparison);
    }

    [HttpGet("projects/{projectId:guid}/reports/{reportId:guid}")]
    public async Task<IActionResult> Report(Guid projectId, Guid reportId, CancellationToken ct) =>
        await reports.GetAsync(projectId, reportId, ct) is { } report ? Ok(report) : NotFound();

    /// <summary>Exports the stored report version (Markdown or HTML). The evidence appendix and unchanged stories are opt-in.</summary>
    [HttpGet("projects/{projectId:guid}/reports/{reportId:guid}/export")]
    public async Task<IActionResult> Export(Guid projectId, Guid reportId, [FromQuery] DeliveryExportFormat format = DeliveryExportFormat.Markdown,
        [FromQuery] bool appendix = false, [FromQuery] bool unchanged = false, CancellationToken ct = default) =>
        await reports.ExportAsync(projectId, reportId, format, new(appendix, unchanged), ct) is { } export ? Ok(export) : NotFound();

    [HttpDelete("projects/{projectId:guid}/reports/{reportId:guid}")]
    public async Task<IActionResult> DeleteReport(Guid projectId, Guid reportId, CancellationToken ct) =>
        await reports.DeleteAsync(projectId, reportId, ct) ? NoContent() : NotFound();

    private ObjectResult Failure(int status, SourceArchiveValidationFailure failure) =>
        StatusCode(status, new { code = failure.Code, stage = failure.Stage, message = failure.Message, entryPath = failure.EntryPath, actual = failure.Actual, limit = failure.Limit });
}
