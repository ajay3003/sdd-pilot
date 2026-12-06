using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.SystemUnderstanding;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Change Review (2026-12-06): what changed in the project's documents since the version last reviewed. Reading needs only the local session;
/// accepting a version as reviewed needs the configuration-write permission, like changing a testplan. Nothing here changes a document or a
/// testplan: a testplan case keeps its own source-change flow, and this page links to it.
/// </summary>
[ApiController]
[Route("api/change-review")]
public sealed class ChangeReviewController(ChangeReviewStore store, DpiaSourceStore dpia, TestPlanSuggestionService plans, IAuthorizationService authorization) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    private async Task<bool> CanWriteAsync() =>
        (await authorization.AuthorizeAsync(User, null, BirkNextPermissions.IntegrationConfigurationWritePolicy)).Succeeded;

    private static string Key(string projectKey) => TestScenarioDiscoveryService.Key(projectKey);

    private ActionResult Forbidden() => StatusCode(403, new { code = "change-review-forbidden", message = "You do not have permission to accept reviewed versions." });

    /// <summary>The reviewed version of every document a reader has accepted.</summary>
    [HttpGet("baselines")]
    public async Task<ActionResult> Baselines([FromQuery] string projectKey) =>
        Ok(store.Read(Key(projectKey)) with { CanWrite = await CanWriteAsync() });

    /// <summary>Accepts a document version as reviewed: it becomes the baseline the next change is detected from.</summary>
    [HttpPost("accept")]
    public async Task<ActionResult> Accept([FromBody] AcceptDocumentRequest request)
    {
        if (!await CanWriteAsync()) return Forbidden();
        try { return Ok(store.Accept(Key(request.ProjectKey), request.Key, request.Fingerprint, Actor) with { CanWrite = true }); }
        catch (ArgumentException e) { return BadRequest(new { code = "change-review-invalid", message = e.Message }); }
    }

    /// <summary>The testplan cases that use a document: a source passage in it, or a scenario read from it.</summary>
    [HttpGet("cases")]
    public async Task<ActionResult> Cases([FromQuery] string projectKey, [FromQuery] string path, CancellationToken ct)
    {
        var wanted = Normal(path);
        if (wanted.Length == 0) return BadRequest(new { code = "change-review-invalid", message = "A document is required." });
        var result = new List<ChangeReviewCase>();
        foreach (var draft in await plans.ProjectDraftsAsync(projectKey, ct))
        {
            var plan = await plans.WithDocumentChecksAsync(draft, ct);
            foreach (var c in plan.Cases)
            {
                var links = (c.DocumentLinks ?? []).Where(l => SamePath(l.Path, wanted)).ToList();
                if (links.Count == 0 && !SamePath(c.Source.Owner, wanted)) continue;
                result.Add(new ChangeReviewCase(plan.Id, plan.PlanName, c.Source.ScenarioId, c.EffectiveTitle,
                    [.. links.Select(l => l.Id).Distinct(StringComparer.Ordinal)], links.Any(l => l.NeedsReview) || c.SourceChanged));
            }
        }
        return Ok(result.OrderByDescending(c => c.NeedsReview).ThenBy(c => c.PlanName, StringComparer.Ordinal).ThenBy(c => c.CaseId, StringComparer.Ordinal).ToList());
    }

    /// <summary>The DPIA documents whose current version differs from the reviewed one.</summary>
    [HttpGet("dpia")]
    public ActionResult DpiaChanges([FromQuery] string projectKey) => Ok(dpia.Changes(Key(projectKey)));

    /// <summary>Accepts the current version of a DPIA document as reviewed.</summary>
    [HttpPost("dpia/accept")]
    public async Task<ActionResult> AcceptDpia([FromBody] AcceptDpiaRequest request)
    {
        if (!await CanWriteAsync()) return Forbidden();
        return dpia.AcceptReviewed(Key(request.ProjectKey), request.Id)
            ? Ok(dpia.Changes(Key(request.ProjectKey)))
            : NotFound(new { code = "dpia-not-found", message = "The document is not in the latest import." });
    }

    private static string Normal(string? p) => (p ?? "").Replace('\\', '/').Trim().Trim('/').ToLowerInvariant();

    private static bool SamePath(string? a, string b)
    {
        var x = Normal(a);
        return x.Length > 0 && (x == b || x.EndsWith("/" + b, StringComparison.Ordinal) || b.EndsWith("/" + x, StringComparison.Ordinal));
    }
}
