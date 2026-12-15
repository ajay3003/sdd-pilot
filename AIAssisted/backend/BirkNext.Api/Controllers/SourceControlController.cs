using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.SourceControl;
using BirkNext.SourceControl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// System Settings › Azure DevOps › Connection › «Work items and code» (2026-12-15): what the shared source-control/work-item connection resolves to
/// and its defaults (connection, project, default repository, default branch). Local only — reading or saving never contacts Azure DevOps, and no
/// token is accepted or returned here (tokens are added with the connection).
/// </summary>
[ApiController]
[Route("api/source-control")]
public sealed class SourceControlController(ISourceControlConnections connections, SourceControlDefaultsStore defaults) : ControllerBase
{
    [HttpGet("status")]
    public ActionResult<SourceControlStatus> Status() => Ok(connections.Status());

    [HttpPut("defaults")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult<SourceControlStatus> SaveDefaults([FromBody] SourceControlDefaults request)
    {
        if (request.ConnectionId is { } id && connections.Status().Connections.All(c => c.Id != id))
            return BadRequest(new { message = "The connection does not exist." });
        var (saved, error) = defaults.Save(request);
        return saved is null ? BadRequest(new { message = error }) : Ok(connections.Status());
    }

    public sealed record CodeProviderRequest(SourceControlProvider Provider);

    /// <summary>2026-12-15: where this project's code lives (Azure DevOps or GitHub). GitHub needs a saved GitHub connection. Changes nothing else.</summary>
    [HttpPut("code-provider")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult<SourceControlStatus> SetCodeProvider([FromBody] CodeProviderRequest request,
        [FromServices] BirkNext.Api.Services.SourceControl.GitHub.GitHubConnectionStore gitHub)
    {
        if (request.Provider == SourceControlProvider.GitHub && gitHub.Get() is null)
            return BadRequest(new { message = "Add the GitHub connection first (System Settings › Source control & work items › GitHub)." });
        defaults.SetCodeProvider(request.Provider);
        return Ok(connections.Status());
    }
}
