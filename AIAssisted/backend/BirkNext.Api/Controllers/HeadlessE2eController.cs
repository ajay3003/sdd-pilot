using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.HeadlessE2E;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-14 Headless E2E (phase 1; phase 2 adds flows from saved real calls: propose, edit, approve, delete). Nothing here calls M2LB, Entra or Azure DevOps' API: generation writes a branch with the machine's own
/// git (the tester's Git Credential Manager), and results come only from a TRX file the tester uploads.
/// </summary>
[ApiController]
[Route("api/headless-e2e")]
public sealed class HeadlessE2eController(HeadlessE2eService service) : ControllerBase
{
    public const int MaxTrxBytes = 20 * 1024 * 1024;

    [HttpGet("overview")]
    public ActionResult<HeadlessE2eOverview> Overview() => Ok(service.Overview());

    [HttpGet("settings")]
    public ActionResult<HeadlessE2eSettingsView> Settings() => Ok(service.Settings());

    [HttpPut("settings")]
    public ActionResult<HeadlessE2eSettingsView> SaveSettings([FromBody] HeadlessE2eSettingsUpdate update)
    {
        var (settings, errors) = service.SaveSettings(update);
        return settings is null ? BadRequest(new { errors }) : Ok(settings);
    }

    [HttpGet("flows")]
    public ActionResult<IReadOnlyList<HeadlessE2eFlowView>> Flows() => Ok(service.FlowViews());

    [HttpGet("flows/{flowId}")]
    public ActionResult<HeadlessE2eFlowView> Flow(string flowId) => service.FlowView(flowId) is { } flow ? Ok(flow) : NotFound();

    /// <summary>Phase 2: the saved real calls (AQR › Real calls) of the QA environment chosen on Oppsett, to make a flow from.</summary>
    [HttpGet("saved-calls")]
    public ActionResult<HeadlessE2eSavedCallsView> SavedCalls() => Ok(service.SavedCalls());

    [HttpPost("flows/propose")]
    public ActionResult<HeadlessE2eProposeResult> Propose([FromBody] HeadlessE2eProposeRequest request) => Ok(service.Propose(request));

    [HttpPut("flows/{flowId}")]
    public ActionResult<HeadlessE2eFlowActionResult> Edit(string flowId, [FromBody] HeadlessE2eFlowEdit edit) => Ok(service.Edit(flowId, edit));

    [HttpPost("flows/{flowId}/approve")]
    public ActionResult<HeadlessE2eFlowActionResult> Approve(string flowId, [FromBody] HeadlessE2eApproveRequest request) => Ok(service.Approve(flowId, request));

    [HttpDelete("flows/{flowId}")]
    public IActionResult Delete(string flowId) => service.Delete(flowId) ? NoContent() : NotFound();

    [HttpGet("test-data-options")]
    public ActionResult<IReadOnlyList<HeadlessE2eTestDataOption>> TestDataOptions() => Ok(service.TestDataOptions());

    [HttpPost("prepare")]
    public async Task<ActionResult<HeadlessE2ePrepareResult>> Prepare(CancellationToken ct) => Ok(await service.PrepareAsync(ct));

    [HttpPost("send")]
    public async Task<ActionResult<HeadlessE2eSendResult>> Send([FromBody] HeadlessE2eSendRequest request, CancellationToken ct) => Ok(await service.SendAsync(request, ct));

    // ── Proof of concept (2026-12-14): flows from code, refresh, checks, pipeline confirmation ─────────────────────────────────

    /// <summary>The operations and pages of the imported source (Source Analysis) a flow can be made from.</summary>
    [HttpGet("source")]
    public async Task<ActionResult<HeadlessE2eSourceView>> Source(CancellationToken ct) => Ok(await service.SourceAsync(ct));

    [HttpPost("flows/from-code")]
    public async Task<ActionResult<HeadlessE2eProposeResult>> FromCode([FromBody] HeadlessE2eCodeProposeRequest request, CancellationToken ct) => Ok(await service.ProposeFromCodeAsync(request, ct));

    [HttpGet("flows/{flowId}/refresh")]
    public ActionResult<HeadlessE2eRefreshPreview> RefreshPreview(string flowId) => Ok(service.RefreshPreview(flowId));

    [HttpPost("flows/{flowId}/refresh")]
    public ActionResult<HeadlessE2eFlowActionResult> Refresh(string flowId) => Ok(service.Refresh(flowId));

    [HttpPost("setup-check")]
    public ActionResult<HeadlessE2eSetupCheck> SetupCheck() => Ok(service.SetupCheck());

    [HttpPost("send-check/{previewId}")]
    public async Task<ActionResult<HeadlessE2eSendCheck>> SendCheck(string previewId, CancellationToken ct) => Ok(await service.SendCheckAsync(previewId, ct));

    [HttpPut("pipeline-created")]
    public IActionResult PipelineCreated([FromQuery] bool created = true) { service.ConfirmPipeline(created); return NoContent(); }

    [HttpGet("runs")]
    public ActionResult<IReadOnlyList<HeadlessE2eRunView>> Runs() => Ok(service.Runs());

    [HttpPost("runs")]
    [RequestSizeLimit(MaxTrxBytes * 2)]
    public async Task<ActionResult<HeadlessE2eImportResult>> Import([FromBody] HeadlessE2eImportRequest request, [FromServices] TestExecutionImportService import, CancellationToken ct)
    {
        if ((request.ContentBase64?.Length ?? 0) > MaxTrxBytes * 4 / 3 + 4) return Ok(new HeadlessE2eImportResult(false, "Filen er for stor (over 20 MB).", null));
        return Ok(await service.ImportAsync(request, import, ct));
    }
}
