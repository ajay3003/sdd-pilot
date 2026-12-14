using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.HeadlessE2E;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-14 Headless E2E (phase 1). Nothing here calls M2LB, Entra or Azure DevOps' API: generation writes a branch with the machine's own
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

    [HttpPost("prepare")]
    public async Task<ActionResult<HeadlessE2ePrepareResult>> Prepare(CancellationToken ct) => Ok(await service.PrepareAsync(ct));

    [HttpPost("send")]
    public async Task<ActionResult<HeadlessE2eSendResult>> Send([FromBody] HeadlessE2eSendRequest request, CancellationToken ct) => Ok(await service.SendAsync(request, ct));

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
