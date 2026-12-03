using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Screenshots and files on a test plan (2026-12-03): on a test case (kind «case») or on a scenario occurrence in Testgjennomføring (kind
/// «execution»). Adding and withdrawing need the same write permission as editing the plan. Downloads are never rendered as a page; an image may be
/// fetched for display (the page shows it from the bytes it read, never from a link to the file).
/// </summary>
[ApiController]
[Route("api/test-plan-suggestions/drafts/{id:guid}/attachments")]
public sealed class PlanAttachmentsController(PlanAttachmentService attachments) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    [HttpGet]
    public Task<ActionResult> List(Guid id, [FromQuery] string? kind, [FromQuery] string? target, CancellationToken ct) =>
        Run(async () => Ok(await attachments.ListAsync(id, kind, target, ct)));

    /// <summary>Adds a file (multipart field "file"; fields "kind", "target" and optional "label").</summary>
    [HttpPost]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    [RequestSizeLimit(ManualTestRunService.MaxAttachmentBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = ManualTestRunService.MaxAttachmentBytes + 64 * 1024)]
    public Task<ActionResult> Attach(Guid id, [FromForm] IFormFile? file, [FromForm] string? kind, [FromForm] string? target, [FromForm] string? label, CancellationToken ct) =>
        Run(async () =>
        {
            if (file is null) return BadRequest(new { code = "attachment-missing", message = "Velg en fil." });
            if (file.Length > ManualTestRunService.MaxAttachmentBytes)
                return StatusCode(413, new { code = "attachment-too-large", message = $"En fil kan være høyst {ManualTestRunService.MaxAttachmentBytes / (1024 * 1024)} MB." });
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            return Ok(await attachments.AttachAsync(id, kind ?? "", target ?? "", label, file.FileName, buffer.ToArray(), Actor, ct));
        });

    /// <summary>The file's content (as a download: never rendered or executed by the browser).</summary>
    [HttpGet("{attachmentId:guid}")]
    public Task<ActionResult> Content(Guid id, Guid attachmentId, CancellationToken ct) =>
        Run(async () =>
        {
            var a = await attachments.ContentAsync(id, attachmentId, ct);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            Response.Headers["Cache-Control"] = "no-store";
            return File(a.Content, a.ContentType, a.FileName);
        });

    [HttpPost("{attachmentId:guid}/withdraw")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Withdraw(Guid id, Guid attachmentId, [FromBody] WithdrawAttachmentRequest request, CancellationToken ct) =>
        Run(async () => Ok(await attachments.WithdrawAsync(id, attachmentId, request.Reason, Actor, ct)));

    private static async Task<ActionResult> Run(Func<Task<ActionResult>> action)
    {
        try { return await action(); }
        catch (TestPlanException e) { return new ObjectResult(new { code = e.Code, message = e.Message }) { StatusCode = e.Status }; }
    }
}
