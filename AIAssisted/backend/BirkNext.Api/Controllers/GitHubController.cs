using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.SourceControl.GitHub;
using BirkNext.DeliveryReporting;
using BirkNext.SourceControl;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// GitHub (2026-12-15), read-only against GitHub: the connection (System Settings › Source control & work items › GitHub; a PAT is accepted on save
/// only, stored encrypted and never returned — Git Credential Manager stores nothing in BirkNext), explicit validation, owner/repository/branch
/// discovery, Delivery Reporting import from a resolved commit, Change Traceability over commits ↔ pull requests ↔ issues, and Actions run
/// history. Opening a page never contacts GitHub; every call here is a GET to GitHub.
/// </summary>
[ApiController]
public sealed class GitHubController(GitHubConnectionStore store, GitHubApiClient client, TimeProvider clock) : ControllerBase
{
    [HttpGet("api/github/connection")]
    public ActionResult<GitHubConnectionView?> Connection() => store.Get() is { } c ? Ok(c) : NoContent();

    [HttpPut("api/github/connection")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public IActionResult Save([FromBody] GitHubConnectionRequest request)
    {
        var (connection, error) = store.Save(request);
        return connection is null ? BadRequest(new { message = error }) : Ok(connection);
    }

    /// <summary>Removes the connection (and a stored token). Imported snapshots keep their provenance.</summary>
    [HttpDelete("api/github/connection")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public IActionResult Delete() => store.Delete() ? NoContent() : NotFound(new { message = "No GitHub connection is saved." });

    [HttpPost("api/github/connection/validate")]
    public async Task<ActionResult<GitHubValidationResult>> Validate(CancellationToken ct)
    {
        var result = await client.ValidateAsync(ct);
        store.RecordValidation(result.Status, clock.GetUtcNow(), result.SignedInAs);
        return Ok(result);
    }

    [HttpGet("api/github/owners")]
    public Task<ActionResult<GitHubList<GitHubOwnerItem>>> Owners(CancellationToken ct) => List(() => client.OwnersAsync(ct));

    [HttpGet("api/github/repositories")]
    public Task<ActionResult<GitHubList<GitHubRepositoryItem>>> Repositories([FromQuery] string owner, CancellationToken ct) => List(() => client.RepositoriesAsync(owner, ct));

    [HttpGet("api/github/branches")]
    public Task<ActionResult<GitHubList<GitHubBranchItem>>> Branches([FromQuery] string owner, [FromQuery] string repository, CancellationToken ct) =>
        List(() => client.BranchesAsync(owner, repository, ct));

    [HttpGet("api/github/actions/runs")]
    public async Task<ActionResult<GitHubActionsRunsResult>> Runs([FromServices] GitHubActionsRunsService runs, [FromQuery] string? repository, [FromQuery] string? branch,
        [FromQuery] int max, CancellationToken ct) => Ok(await runs.RunsAsync(repository, branch, max, ct));

    [HttpPost("api/delivery-reporting/github/resolve")]
    public async Task<ActionResult<AzureDevOpsResolveResult>> Resolve([FromServices] DeliveryGitHubImportService imports, [FromBody] GitHubResolveRequest request, CancellationToken ct) =>
        Ok(await imports.ResolveAsync(request, ct));

    [HttpPost("api/delivery-reporting/github/preview")]
    public async Task<IActionResult> Preview([FromServices] DeliveryGitHubImportService imports, [FromBody] GitHubResolveRequest request, CancellationToken ct)
    {
        var (preview, note, error) = await imports.PreviewAsync(request, ct);
        return preview is null ? UnprocessableEntity(new { message = error }) : Ok(new { preview, note });
    }

    [HttpPost("api/implementation-traceability/github/fetch")]
    public async Task<ActionResult<GitHubTraceabilityReport>> Trace([FromServices] GitHubTraceabilityService traceability, [FromBody] GitHubTraceabilityRequest request, CancellationToken ct) =>
        Ok(await traceability.FetchAsync(request with { MaxCommits = Math.Clamp(request.MaxCommits, 1, 300) }, ct));

    private static async Task<ActionResult<GitHubList<T>>> List<T>(Func<Task<GitHubList<T>>> load)
    {
        try { return await load(); }
        catch (GitHubException ex) { return new GitHubList<T>([], ex.Message); }
    }
}
