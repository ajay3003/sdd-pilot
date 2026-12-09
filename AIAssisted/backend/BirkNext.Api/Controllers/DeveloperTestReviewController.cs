using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestEvidence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Developer Test Coverage Review («Utviklertestgjennomgang», 2026-12-02): review groups generated from the developer-test evidence of an imported
/// source version, and review plans that record reviewers' decisions. Reading needs the local session like every API; creating a review, recording
/// a decision and preparing a follow-up test need the configuration-write permission, the same as editing a test plan. Nothing here runs a test,
/// changes an execution result or writes outside BirkNext.
/// </summary>
[ApiController]
[Route("api/developer-test-review")]
public sealed class DeveloperTestReviewController(TestPlanSuggestionService service) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    [HttpGet("preview")]
    public Task<ActionResult> Preview([FromQuery] string projectKey, [FromQuery] Guid snapshotId, [FromQuery] string? modules, CancellationToken ct) =>
        Run(async () => Ok(await service.DeveloperReviewPreviewAsync(projectKey, snapshotId, Split(modules), ct)));

    [HttpGet("group")]
    public Task<ActionResult> Group([FromQuery] string projectKey, [FromQuery] Guid snapshotId, [FromQuery] string groupId, [FromQuery] int skip, [FromQuery] int take, CancellationToken ct) =>
        Run(async () =>
        {
            var (group, tests, total) = await service.DeveloperReviewGroupAsync(projectKey, snapshotId, groupId, skip, take <= 0 ? 25 : take, ct);
            return Ok(new { group, tests, total });
        });

    [HttpGet("plans")]
    public Task<ActionResult> Plans([FromQuery] string projectKey, CancellationToken ct) => Run(async () => Ok(await service.DeveloperReviewsAsync(projectKey, ct)));

    [HttpGet("plans/{id:guid}")]
    public Task<ActionResult> Plan(Guid id, [FromQuery] Guid? currentSnapshotId, CancellationToken ct) => Run(async () => Ok(await service.DeveloperReviewAsync(id, currentSnapshotId, ct)));

    [HttpPost("plans")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Create([FromBody] CreateDevReviewPlanRequest request, CancellationToken ct) => Run(async () => Ok(await service.CreateDeveloperReviewAsync(request, Actor, ct)));

    [HttpPost("plans/{id:guid}/decisions")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Decide(Guid id, [FromBody] DevReviewDecisionRequest request, [FromQuery] Guid? currentSnapshotId, CancellationToken ct) =>
        Run(async () => Ok(await service.DecideDeveloperReviewAsync(id, request, Actor, currentSnapshotId, ct)));

    [HttpPost("plans/{id:guid}/follow-ups")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> FollowUp(Guid id, [FromBody] DevReviewFollowUpRequest request, [FromQuery] Guid? currentSnapshotId, CancellationToken ct) =>
        Run(async () => Ok(await service.DeveloperReviewFollowUpAsync(id, request, Actor, currentSnapshotId, ct)));

    [HttpPost("plans/{id:guid}/groups")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> AddGroups(Guid id, [FromBody] DevReviewAddGroupsRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.AddDeveloperReviewGroupsAsync(id, request, Actor, ct)));

    [HttpPost("plans/{id:guid}/clarifications")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> AddClarification(Guid id, [FromBody] DevReviewClarificationRequest request, [FromQuery] Guid? currentSnapshotId, CancellationToken ct) =>
        Run(async () => Ok(await service.AddDeveloperReviewClarificationAsync(id, request, Actor, currentSnapshotId, ct)));

    [HttpPost("plans/{id:guid}/clarifications/{clarificationId}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> UpdateClarification(Guid id, string clarificationId, [FromBody] DevReviewClarificationUpdate request, [FromQuery] Guid? currentSnapshotId, CancellationToken ct) =>
        Run(async () => Ok(await service.UpdateDeveloperReviewClarificationAsync(id, clarificationId, request, Actor, currentSnapshotId, ct)));

    private static List<string>? Split(string? modules) =>
        string.IsNullOrWhiteSpace(modules) ? null : [.. modules.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private async Task<ActionResult> Run(Func<Task<ActionResult>> action)
    {
        try { return await action(); }
        catch (TestPlanException e) { return StatusCode(e.Status, new { code = e.Code, message = e.Message }); }
    }
}
