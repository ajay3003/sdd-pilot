using BirkNext.Api.Services;
using BirkNext.MarkdownDiagnostics;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

[ApiController]
[Route("api/system-diagnostics/markdown")]
public sealed class MarkdownDiagnosticsController(MarkdownDiagnosticsService diagnostics) : ControllerBase
{
    [HttpPost("content-integrity/run")]
    public ActionResult<ContentIntegrityRun> ContentIntegrity(CancellationToken cancellationToken) => Ok(diagnostics.RunContentIntegrity(cancellationToken));

    /// <summary>
    /// 2026-12-14 (Content Integrity overhaul): the same run, plus the Markdown documents of the project imported into the caller's browser
    /// session (at most one per Explorer role, each within <see cref="ExplorerCoverageAssessment.MaxCurrentProjectChars"/>): read to the end by
    /// the tokenizer and their Explorer, in memory, never stored. There is no ZIP in the browser, so «ZIP not compared» is a named limit.
    /// Invalid input → 400 with the reason.
    /// </summary>
    [HttpPost("content-integrity/run-current-project")]
    [RequestSizeLimit(16 * 1024 * 1024)]
    public ActionResult<ContentIntegrityRun> ContentIntegrityWithCurrentProject([FromBody] ContentIntegrityRequest? request, CancellationToken cancellationToken)
    {
        if (ExplorerCoverageAssessment.Validate(request?.CurrentProjectDocuments) is { } invalid)
            return BadRequest(new { error = invalid });
        return Ok(diagnostics.RunContentIntegrity(request!.CurrentProjectDocuments, cancellationToken));
    }

    [HttpPost("explorer-coverage/run")]
    public ActionResult<ExplorerCoverageRun> ExplorerCoverage(CancellationToken cancellationToken) => Ok(diagnostics.RunExplorerCoverage(cancellationToken));

    /// <summary>
    /// 2026-12-14 (Explorer Text Coverage overhaul): the same run, plus the Markdown documents of the project imported into the caller's browser
    /// session (at most one per Explorer role, each within <see cref="ExplorerCoverageAssessment.MaxCurrentProjectChars"/>). The documents are
    /// analysed in memory and never stored; nothing in the workspace changes. Invalid input → 400 with the reason.
    /// </summary>
    [HttpPost("explorer-coverage/run-current-project")]
    [RequestSizeLimit(16 * 1024 * 1024)]
    public ActionResult<ExplorerCoverageRun> ExplorerCoverageWithCurrentProject([FromBody] ExplorerCoverageRequest? request, CancellationToken cancellationToken)
    {
        if (ExplorerCoverageAssessment.Validate(request?.CurrentProjectDocuments) is { } invalid)
            return BadRequest(new { error = invalid });
        return Ok(diagnostics.RunExplorerCoverage(request!.CurrentProjectDocuments, cancellationToken));
    }
}
