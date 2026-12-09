using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.Seeding;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Seeding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// 2026-12-09 (shared seed engine): everything BirkNext seeds, with the same two actions for each set — «Restore missing» (adds back what was
/// deleted, never changes an edit) and «Reset to default» (BirkNext's values again for what BirkNext seeded; what a person added is kept).
/// </summary>
[ApiController]
[Route("api/seeds")]
public sealed class SeedsController(SeedEngine engine) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SeedSet>>> Sets([FromQuery] string? projectKey, [FromQuery] string? environmentId, [FromQuery] string? environmentType,
        [FromServices] ITrustedExecutionEnvironmentRegistry? trusted, CancellationToken ct) =>
        Ok(await engine.SetsAsync(Scope(projectKey, environmentId, environmentType, trusted), ct));

    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    [HttpPost("{source}/{key}/restore-missing")]
    public Task<ActionResult<SeedActionResult>> RestoreMissing(string source, string key, [FromQuery] string? projectKey, [FromQuery] string? environmentId,
        [FromQuery] string? environmentType, [FromServices] ITrustedExecutionEnvironmentRegistry? trusted, CancellationToken ct) =>
        RunAsync(source, key, SeedAction.RestoreMissing, Scope(projectKey, environmentId, environmentType, trusted), ct);

    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    [HttpPost("{source}/{key}/reset-to-default")]
    public Task<ActionResult<SeedActionResult>> ResetToDefault(string source, string key, [FromQuery] string? projectKey, [FromQuery] string? environmentId,
        [FromQuery] string? environmentType, [FromServices] ITrustedExecutionEnvironmentRegistry? trusted, CancellationToken ct) =>
        RunAsync(source, key, SeedAction.ResetToDefault, Scope(projectKey, environmentId, environmentType, trusted), ct);

    /// <summary>The browser's open project and active Target Environment: each application seed whose import is recognised is applied (once).</summary>
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    [HttpPost("ensure")]
    public async Task<ActionResult<IReadOnlyDictionary<string, int>>> Ensure([FromQuery] string? projectKey, [FromQuery] string? environmentId, [FromQuery] string? environmentType,
        [FromServices] ITrustedExecutionEnvironmentRegistry? trusted, CancellationToken ct) =>
        Ok(await engine.EnsureAsync(Scope(projectKey, environmentId, environmentType, trusted), ct));

    private async Task<ActionResult<SeedActionResult>> RunAsync(string source, string key, SeedAction action, SeedScope scope, CancellationToken ct)
    {
        try
        {
            return await engine.RunAsync(source, key, action, scope, Actor, ct) is { } result ? Ok(result) : NotFound(new { message = "BirkNext has no such seeded set here." });
        }
        catch (TestPlanException e) { return StatusCode(e.Status, new { message = e.Message }); }
    }

    /// <summary>A trusted Target Environment's own type wins over the one the browser sends (the Production guard depends on it).</summary>
    private static SeedScope Scope(string? projectKey, string? environmentId, string? environmentType, ITrustedExecutionEnvironmentRegistry? trusted)
    {
        if (!string.IsNullOrWhiteSpace(environmentId) && trusted?.Resolve(environmentId, out _) is { } record) environmentType = record.EnvironmentType;
        return new SeedScope(string.IsNullOrWhiteSpace(projectKey) ? null : projectKey, string.IsNullOrWhiteSpace(environmentId) ? null : environmentId, environmentType);
    }
}
