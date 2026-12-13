using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.SystemUnderstanding;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Test Plan Suggestions: reviewable Test Plan / Suite / Case drafts from existing scenario candidates, immutable snapshots, delivery comparison
/// and a safe export. Reading needs only the local session like every API. Creating or changing a draft, recording a review and saving a
/// snapshot need the configuration-write permission (<see cref="BirkNextPermissions.IntegrationConfigurationWritePolicy"/>), the same as
/// editing the system guide the scenarios come from. Nothing here writes to Azure DevOps or executes an imported step.
/// </summary>
[ApiController]
[Route("api/test-plan-suggestions")]
public sealed class TestPlanSuggestionsController(TestPlanSuggestionService service, IAuthorizationService authorization) : ControllerBase
{
    private string Actor => User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";

    private async Task<bool> CanWriteAsync() =>
        (await authorization.AuthorizeAsync(User, null, BirkNextPermissions.IntegrationConfigurationWritePolicy)).Succeeded;

    [HttpGet]
    public Task<ActionResult> Workspace([FromQuery] string? guideKey, CancellationToken ct) => Run(async () => Ok(await service.WorkspaceAsync(guideKey, await CanWriteAsync(), ct)));

    /// <summary>Persisted facts for the Manual Testing focus panel (Dashboard, Recommended Workflow): drafts, snapshots, candidate count.</summary>
    [HttpGet("summary")]
    public Task<ActionResult> Summary([FromQuery] string? guideKey, CancellationToken ct) => Run(async () => Ok(await service.SummaryAsync(guideKey, ct)));

    [HttpGet("drafts/{id:guid}")]
    public Task<ActionResult> Draft(Guid id, CancellationToken ct) => Run(async () => Ok(await service.DraftAsync(id, ct)));

    [HttpPost("drafts")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Create([FromBody] CreateTestPlanDraftRequest request, CancellationToken ct) => Run(async () => Ok(await service.CreateAsync(request, Actor, ct)));

    [HttpPut("drafts/{id:guid}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Save(Guid id, [FromBody] SaveTestPlanDraftRequest request, CancellationToken ct) => Run(async () => Ok(await service.SaveAndShareAsync(id, request, Actor, ct)));

    /// <summary>System Settings → Test Planning → Protected test plans: the sharing folder and the plan files in it.</summary>
    [HttpGet("protected-plans/sharing")]
    public Task<ActionResult> SharingSettings([FromServices] ProtectedPlanSharing sharing, CancellationToken ct) => Run(async () => Ok(await service.SharingViewAsync(sharing, ct)));

    /// <summary>Starts or stops sharing an ordinary plan (2026-12-04): every later save writes it to the shared folder.</summary>
    [HttpPost("drafts/{id:guid}/sharing")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> SetSharing(Guid id, [FromBody] ShareTestPlanRequest request, CancellationToken ct) => Run(async () => Ok(await service.SetSharingAsync(id, request, Actor, ct)));

    /// <summary>2026-12-09: the testplan as a JSON file (the shared-plan format) — the plan's content only: no run results, no Azure DevOps ids.</summary>
    [HttpGet("drafts/{id:guid}/export-json")]
    public Task<ActionResult> ExportJson(Guid id, CancellationToken ct) => Run(async () => Ok(await service.ExportJsonAsync(id, Actor, ct)));

    /// <summary>Imports or updates a shared plan as a read-only copy in one of this BirkNext's projects (preview unless Apply).</summary>
    [HttpPost("shared-plans/import")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ImportSharedPlan([FromBody] ImportSharedPlanRequest request, CancellationToken ct) => Run(async () => Ok(await service.ImportSharedAsync(request, Actor, ct)));

    /// <summary>Saves the sharing folder ("" = off, null = the default). The folder is not created and nothing is written to it here.</summary>
    [HttpPut("protected-plans/sharing")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult> SaveProtectedPlanSharing([FromBody] SaveProtectedPlanSharingRequest request, [FromServices] ProtectedPlanSharing sharing)
    {
        try
        {
            return sharing.Save(request, Actor, DateTimeOffset.UtcNow) is { } problem
                ? BadRequest(new { code = "sharing-folder-invalid", message = problem })
                : Ok(await service.SharingViewAsync(sharing, HttpContext.RequestAborted));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return StatusCode(500, new { code = "sharing-not-saved", message = "The setting could not be saved." }); }
    }

    /// <summary>Imports the cases a shared plan file has and the protected plan here never had (preview unless Apply). Nothing existing is changed.</summary>
    [HttpPost("protected-plans/import")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ImportProtectedPlan([FromBody] ImportProtectedPlanRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ImportProtectedAsync(request, Actor, ct)));

    /// <summary>The plan's saved revisions, newest first (version history).</summary>
    [HttpGet("drafts/{id:guid}/revisions")]
    public Task<ActionResult> Revisions(Guid id, CancellationToken ct) => Run(async () => Ok(await service.RevisionsAsync(id, ct)));

    [HttpGet("drafts/{id:guid}/revisions/{revision:int}")]
    public Task<ActionResult> Revision(Guid id, int revision, CancellationToken ct) => Run(async () => Ok(await service.RevisionAsync(id, revision, ct)));

    /// <summary>Restores an earlier revision as the next revision (history is kept).</summary>
    [HttpPost("drafts/{id:guid}/restore")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Restore(Guid id, [FromBody] RestoreTestPlanRevisionRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.RestoreRevisionAsync(id, request, Actor, ct)));

    // ── Sprint-based scenario execution and plan duplication (2026-11-26) ──

    /// <summary>The plan's scenarios with their execution status and history in THIS plan (read-only).</summary>
    [HttpGet("drafts/{id:guid}/execution")]
    public Task<ActionResult> Execution(Guid id, [FromQuery] int? round, CancellationToken ct) => Run(async () => Ok(await service.ExecutionAsync(id, round, ct)));

    /// <summary>2026-12-08: the plan's cases with a recorded result in any round (they are removed from the plan, never deleted).</summary>
    [HttpGet("drafts/{id:guid}/execution/cases")]
    public Task<ActionResult> CasesWithResults(Guid id, CancellationToken ct) => Run(async () => Ok(await service.CasesWithResultsAsync(id, ct)));

    /// <summary>2026-12-07: starts the plan's next test round (every case «Ikke kjørt» again; earlier rounds keep their results).</summary>
    [HttpPost("drafts/{id:guid}/execution/rounds")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> StartRound(Guid id, [FromBody] StartTestRoundRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.StartRoundAsync(id, request, Actor, ct)));

    /// <summary>Records one scenario result in the plan (a new event; 409 when a newer result was recorded meanwhile).</summary>
    [HttpPost("drafts/{id:guid}/execution")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> RecordResult(Guid id, [FromBody] RecordScenarioResultRequest request, [FromServices] TestEnvironmentBindingService environments, CancellationToken ct) =>
        Run(async () =>
        {
            // V4 round 9: only in an environment whose server-side binding is the plan's source version — checked and recorded in one transaction
            // that holds the binding; a refusal records nothing, and recording never changes the binding.
            var plan = await service.DraftAsync(id, ct);
            // 2026-12-12 (final hardening): the checked binding is stored on the result (was discarded → Testrapport «Miljø: Ikke oppgitt»).
            // 2026-12-13: Actor is the signed-in user; the service makes the result a tool's (By + Origin) only for an allow-listed RunBy.
            return Ok(await environments.ExecuteCheckedAsync(request.EnvironmentId, plan, binding => service.RecordResultAsync(id, request, Actor, ct, binding), ct));
        });

    /// <summary>What «Kopier testplan» would copy (read-only).</summary>
    [HttpGet("drafts/{id:guid}/duplicate-preview")]
    public Task<ActionResult> DuplicatePreview(Guid id, CancellationToken ct) => Run(async () => Ok(await service.DuplicatePreviewAsync(id, ct)));

    /// <summary>Creates a NEW plan from this one (suites and scenarios copied with new ids; no results, approvals or remote mappings).</summary>
    [HttpPost("drafts/{id:guid}/duplicate")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Duplicate(Guid id, [FromBody] DuplicatePlanRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.DuplicateAsync(id, request, Actor, ct)));

    /// <summary>Archives a plan (read-only, listed apart; content, revisions and snapshots kept).</summary>
    [HttpPost("drafts/{id:guid}/archive")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Archive(Guid id, [FromBody] TestPlanLifecycleRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ArchiveAsync(id, request, Actor, ct)));
    /// <summary>Tags a plan Manual, Technical or Both: which workspace's Testplaner lists it.</summary>
    [HttpPost("drafts/{id:guid}/kind")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> SetKind(Guid id, [FromBody] TestPlanKindRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.SetKindAsync(id, request, Actor, ct)));
    /// <summary>2026-12-09: marks a plan «Automatisert» with its tools (or not).</summary>
    [HttpPost("drafts/{id:guid}/automation")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> SetAutomation(Guid id, [FromBody] TestPlanAutomationRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.SetAutomationAsync(id, request, Actor, ct)));
    /// <summary>2026-12-09: «Tilbakestill til BirkNext-standard»: BirkNext's cases get their original content, removed ones come back, the testers'
    /// own cases are kept.</summary>
    [HttpPost("drafts/{id:guid}/reset-to-default")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ResetToDefault(Guid id, [FromBody] TestPlanLifecycleRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ResetToDefaultAsync(id, request, Actor, ct)));
    /// <summary>Restores an archived plan to active work.</summary>
    [HttpPost("drafts/{id:guid}/unarchive")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Unarchive(Guid id, [FromBody] TestPlanLifecycleRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.RestoreFromArchiveAsync(id, request, Actor, ct)));
    /// <summary>Deletes an archived plan logically (hidden everywhere; content, revisions and snapshots kept for audit). Needs the plan's name.</summary>
    [HttpPost("drafts/{id:guid}/delete")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Delete(Guid id, [FromBody] DeleteTestPlanRequest request, CancellationToken ct) =>
        Run(async () => { await service.DeleteAsync(id, request, Actor, ct); return NoContent(); });
    [HttpPost("drafts/{id:guid}/review")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Review(Guid id, [FromBody] ReviewTestCaseRequest request, CancellationToken ct) => Run(async () => Ok(await service.ReviewAsync(id, request, Actor, ct)));

    /// <summary>Confirms a linked source scenario of a hand-written case as it now stands (2026-12-03).</summary>
    [HttpPost("drafts/{id:guid}/source-links/confirm")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ConfirmSourceLink(Guid id, [FromBody] ConfirmSourceLinkRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ConfirmSourceLinkAsync(id, request, Actor, ct)));

    [HttpPost("drafts/{id:guid}/refresh")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Refresh(Guid id, [FromQuery] int baseRevision, CancellationToken ct) => Run(async () => Ok(await service.RefreshAsync(id, baseRevision, Actor, ct)));

    /// <summary>A reviewable comparison of the plan with its application's current source basis (changed, removed, unavailable, new). Read-only.</summary>
    [HttpGet("drafts/{id:guid}/impact")]
    public Task<ActionResult> Impact(Guid id, CancellationToken ct) => Run(async () => Ok(await service.ImpactAsync(id, ct)));

    /// <summary>Records which expected result applies to a case whose sources disagree, with a rationale (the claims stay on the case).</summary>
    [HttpPost("drafts/{id:guid}/resolve-conflict")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ResolveConflict(Guid id, [FromBody] ResolveConflictRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ResolveConflictAsync(id, request, Actor, ct)));

    [HttpPost("drafts/{id:guid}/snapshots")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> SaveSnapshot(Guid id, [FromBody] SaveTestPlanSnapshotRequest request, CancellationToken ct) => Run(async () => Ok(await service.SaveSnapshotAsync(id, request, Actor, ct)));

    [HttpGet("snapshots/{id:guid}")]
    public Task<ActionResult> Snapshot(Guid id, CancellationToken ct) => Run(async () => Ok(await service.SnapshotAsync(id, ct)));

    [HttpGet("compare")]
    public Task<ActionResult> Compare([FromQuery] Guid from, [FromQuery] Guid to, CancellationToken ct) => Run(async () => Ok(await service.CompareAsync(from, to, ct)));

    /// <summary>The structured export of one saved snapshot (BirkNext JSON + copyable text). Read-only; not an Azure DevOps write or import.</summary>
    [HttpGet("snapshots/{id:guid}/export")]
    public Task<ActionResult> Export(Guid id, CancellationToken ct) => Run(async () => Ok(await service.ExportAsync(id, ct)));

    // ── Project-scoped discovery and plans ─────────────────────────────────────────────────────────────────────

    /// <summary>The selected project's plans and snapshots (only this project's), Test Data options and its environment's UI automation flows.</summary>
    [HttpGet("project")]
    public Task<ActionResult> Project([FromQuery] string projectKey, [FromQuery] string? environmentId, CancellationToken ct) =>
        Run(async () => Ok(await service.ProjectWorkspaceAsync(projectKey, environmentId, await CanWriteAsync(), ct)));

    /// <summary>The seeded plans this project's application has, with where each one is (active, archived, deleted or not created yet).</summary>
    [HttpGet("project/seeded-plans")]
    public Task<ActionResult> SeededPlans([FromQuery] string projectKey, CancellationToken ct) =>
        Run(async () => Ok(await service.SeededPlansAsync(projectKey, ct)));

    /// <summary>«Hent på nytt fra BirkNext»: a fresh copy of a deleted seeded plan from its definition (the deleted plan stays deleted).</summary>
    [HttpPost("project/seeded-plans/{definitionKey}/refetch")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> RefetchSeededPlan([FromQuery] string projectKey, string definitionKey, CancellationToken ct) =>
        Run(async () => Ok(await service.RefetchSeededPlanAsync(projectKey, definitionKey, Actor, ct)));

    /// <summary>The project's saved test cases traced to the given specification's requirements (Requirements Traceability). Read-only; counts
    /// a requirement only from the case's own specification evidence; a prepared case is never an executed test.</summary>
    [HttpPost("project/traceability")]
    public Task<ActionResult> ProjectTraceability([FromQuery] string projectKey, [FromBody] PreparedCaseTraceRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.PreparedCaseTraceAsync(projectKey, request.SpecificationPaths ?? [], request.RequirementIds, ct, request.RequirementTitles)));

    /// <summary>Runs the registered discovery capabilities for one project (explicit; never on navigation). Read-only towards the evidence.</summary>
    [HttpPost("discover")]
    public Task<ActionResult> Discover([FromBody] ScenarioDiscoveryRequest request, [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) =>
        Run(async () => Ok(TestScenarioDiscoveryEngine.Window(await discovery.DiscoverAsync(request, ct))));

    /// <summary>
    /// Server-side scenario search (2026-11-26) over the candidates of the project's last discovery (for the selection) that were not sent with it
    /// (beyond the window): a page of matches and their total. 204 when there is no discovery.
    /// </summary>
    [HttpGet("discover/search")]
    public Task<ActionResult> SearchDiscovery([FromQuery] string projectKey, [FromQuery] string? scope, [FromQuery] string? q, [FromQuery] int skip,
        [FromQuery] int take, [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct,
        [FromQuery] string? area = null, [FromQuery] string? type = null, [FromQuery] string? story = null, [FromQuery] string? requirement = null,
        [FromQuery] string? priority = null, [FromQuery] string? level = null, [FromQuery] string? module = null, [FromQuery] bool plannable = false,
        [FromQuery] string? system = null) =>
        Run(async () =>
        {
            if (await discovery.LastAsync(projectKey, null, ct, scope) is not { } result) return NoContent();
            // The page's scenario filters (2026-11-27) apply on the server too, so a filtered search beyond the window means the same as on the page.
            var filter = new ScenarioSearchFilter(Blank(area), Blank(type), Blank(story), Blank(requirement), Blank(priority), Blank(level))
                { Module = Blank(module), System = Blank(system), ClassifiableOnly = plannable };
            return Ok(TestScenarioDiscoveryEngine.Search(result, q, TestScenarioDiscoveryEngine.MaxCandidates, skip, take <= 0 ? 40 : take, filter));
        });

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Named candidates of the project's last discovery (for the selection), also those beyond the window a page holds (2026-11-27): a page asked
    /// for a scenario it did not load (<c>?scenario=</c>, a plan item, a Testoversikt selection) fetches exactly those. At most 200 ids,
    /// candidate ids or source identities; unknown ids are absent from the answer. 204 when there is no discovery.
    /// </summary>
    [HttpGet("discover/candidates")]
    public Task<ActionResult> DiscoveryCandidates([FromQuery] string projectKey, [FromQuery] string? scope, [FromQuery] string[] id,
        [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) =>
        Run(async () =>
        {
            if (await discovery.LastAsync(projectKey, null, ct, scope) is not { } result) return NoContent();
            return Ok(TestScenarioDiscoveryEngine.Pick(result, id));
        });

    /// <summary>Scenario changes of a new import against the application's previous current discovery (runs discovery; only computed counts).</summary>
    [HttpPost("discover/changes")]
    public Task<ActionResult> Changes([FromBody] ScenarioDiscoveryRequest request, [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) =>
        Run(async () => Ok(await discovery.ChangesAsync(request, ct)));
    /// <summary>The last discovery result of the project (and snapshot), also after a restart (stored); 204 when there is none. Runs no analyzer.</summary>
    /// <summary>Finn og forstå's work queues for a discovery result (default: the project's last): queue membership, rank, reasons and saved
    /// test cases per scenario, computed once over every plan of the application. Read-only.</summary>
    [HttpGet("project/work-queues")]
    public Task<ActionResult> WorkQueues([FromQuery] string projectKey, [FromQuery] string? discoveryId, CancellationToken ct) =>
        Run(async () => Ok(await service.WorkQueuesAsync(projectKey, discoveryId, ct)));

    /// <remarks>
    /// The result is large (all candidates with their evidence: 8 MB for 1,752 M2LB scenarios) and every Manual Testing page reads it. Its ETag is
    /// a hash of the exact JSON sent, so a client holding that version gets 304 Not Modified and reuses what it already parsed; any change to the
    /// result changes the bytes and therefore the ETag. Cache-Control no-cache: always revalidated, never served stale.
    /// </remarks>
    /// <summary>2026-12-06 (DPIA explorer): the DPIA and risk documents of the project's latest import, as choices (null list = never read).</summary>
    [HttpGet("dpia")]
    public ActionResult DpiaSources([FromQuery] string projectKey, [FromServices] DpiaSourceStore store)
    {
        var sources = store.Read(TestScenarioDiscoveryService.Key(projectKey));
        return Ok(new DpiaSourceList(sources is not null, sources?.CapturedAt, sources?.Documents.Select(d => d.Summary()).ToList() ?? []));
    }

    /// <summary>2026-12-09 (US 52854 step 3): the GraphQL exposure source checks of the project's latest imports (newest first), and the modules the
    /// seeded GraphQL testplan names (a named module the source lacks is said, not hidden).</summary>
    [HttpGet("graphql-exposure")]
    public ActionResult GraphQlExposure([FromQuery] string projectKey, [FromServices] GraphQlExposureSourceStore store) => Ok(new BirkNext.RuntimeSecurity.GraphQlExposureSourceView
    {
        Results = store.Read(TestScenarioDiscoveryService.Key(projectKey)),
        PlanKey = BirkNext.RuntimeSecurity.GraphQlSourceText.PlanKey,
        ExpectedModules = PermanentTestPlans.All.FirstOrDefault(d => d.Key == BirkNext.RuntimeSecurity.GraphQlSourceText.PlanKey)?.SourceMarkers ?? [],
    });

    /// <summary>2026-12-06: one DPIA or risk document, with the testplan cases that verify its findings.</summary>
    [HttpGet("dpia/document")]
    public ActionResult DpiaDocument([FromQuery] string projectKey, [FromQuery] string id, [FromServices] DpiaSourceStore store)
    {
        var doc = store.Read(TestScenarioDiscoveryService.Key(projectKey))?.Documents.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.Ordinal));
        if (doc is null) return NotFound(new { code = "dpia-not-found", message = "Dokumentet finnes ikke i den siste importen." });
        return Ok(doc with { Cases = DpiaSourceReader.CasesFor(doc, PermanentTestPlans.All) });
    }

    [HttpGet("discover/last")]
    public Task<ActionResult> LastDiscovery([FromQuery] string projectKey, [FromQuery] Guid? snapshotId, [FromQuery] string? scope, [FromQuery] bool compact, [FromServices] TestScenarioDiscoveryService discovery,
        [FromQuery] string? focus,
        [FromServices] Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> json, CancellationToken ct) =>
        Run(async () =>
        {
            // With a scope (module + specification, DiscoveryScope): only a result computed for exactly that selection (2026-11-25).
            // V4 round 5: the project-wide populations (focus=technical, focus=manual-e2e) read the project's COMPLETE discovery, never the newest
            // discovery of one selected document (that made every project figure shrink to one document).
            var population = scope is null && focus is "technical" or "manual-e2e";
            if ((population ? await discovery.ProjectPopulationAsync(projectKey, snapshotId, ct) : await discovery.LastAsync(projectKey, snapshotId, ct, scope)) is not { } result)
                return NoContent();
            // compact=true (2026-11-26): each user story and existing test once (ScenarioDiscoveryWire); the client expands it to the same result.
            // at most MaxCandidates; the rest is searched on the server (discover/search). focus=technical (Technical Testing V3, DEF-V3-01): the
            // COMPLETE technical population instead (a server-side filter with the project's Manuell/Teknisk/Begge choices, no limit, never a cut).
            // focus=manual-e2e (V4): the complete manual E2E population (Testoversikt «Manuell E2E»), the same filter contract.
            var sent = focus switch
            {
                "technical" => TestScenarioDiscoveryEngine.TechnicalPopulation(result, TestScenarioDiscoveryEngine.DecisionsByIdentity(await service.MethodDecisionsAsync(TestScenarioDiscoveryService.Key(projectKey), ct))),
                "manual-e2e" => TestScenarioDiscoveryEngine.ManualE2EPopulation(result, TestScenarioDiscoveryEngine.DecisionsByIdentity(await service.MethodDecisionsAsync(TestScenarioDiscoveryService.Key(projectKey), ct))),
                _ => TestScenarioDiscoveryEngine.Window(result),
            };
            var body = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(compact ? ScenarioDiscoveryWire.Compact(sent) : sent, json.Value.JsonSerializerOptions);
            var etag = $"\"{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(body))}\"";
            Response.Headers.ETag = etag;
            Response.Headers.CacheControl = "no-cache";
            if (Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Any(t => t.Trim() == etag)))
                return StatusCode(StatusCodes.Status304NotModified);
            return File(body, "application/json; charset=utf-8");
        });

    /// <summary>
    /// V4 round 2 (2026-11-28): Finn og forstå's figures over the COMPLETE stored population of the discovery the page shows — the page's own filter,
    /// enrichment and counting (<see cref="BirkNext.Web.Services.ScenarioBrowserPresentation.CountsOf"/>, the same source file), so a 2,000-candidate
    /// page window never makes a figure partial. Only figures are returned, never the candidates. A different discovery than the page's is refused
    /// (409: the page reloads rather than showing figures of another source version).
    /// </summary>
    [HttpPost("discover/counts")]
    public Task<ActionResult> DiscoverCounts([FromBody] BirkNext.Web.Services.ScenarioBrowserPresentation.CountRequest request,
        [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) => Run(async () =>
    {
        if (await discovery.LastAsync(request.ProjectKey, request.SnapshotId, ct, request.Scope) is not { } result) return NoContent();
        if (!string.Equals(result.DiscoveryId, request.DiscoveryId, StringComparison.Ordinal))
            return Conflict(new { code = "discovery-changed", message = "Oppdagelsesresultatet er endret. Last siden på nytt.", discoveryId = result.DiscoveryId });
        var (items, filter) = await PageItemsAsync(request.ProjectKey, result, result.Candidates, request.Filter, request.Enrichment, request.WithWork, ct);
        return Ok(new BirkNext.Web.Services.ScenarioBrowserPresentation.CountResponse(result.DiscoveryId, result.Candidates.Count, request.Filter,
            BirkNext.Web.Services.ScenarioBrowserPresentation.CountsOf(items, filter)));
    });

    /// <summary>
    /// V4 round 8 (2026-11-29): Finn og forstå's COMPLETE filter beyond the 2,000-scenario window. Before, the server search beyond the window
    /// applied only area/type/story/requirement/priority/level; queue, status, Manuell/Teknisk view, scenario type, implementation status, approach,
    /// automatic tests, plan status and Testoversikt's identities reached only the loaded window. Now the page's own engine (Items → Enrich → Apply,
    /// the same source file as the page and discover/counts) runs on the server over every scenario beyond the window; predicates before paging,
    /// the total independent of the page size, only one page of scenarios returned. A different discovery than the page's is refused (409).
    /// </summary>
    [HttpPost("discover/query")]
    public Task<ActionResult> DiscoverQuery([FromBody] BirkNext.Web.Services.ScenarioBrowserPresentation.QueryRequest request,
        [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) => Run(async () =>
    {
        if (await discovery.LastAsync(request.ProjectKey, request.SnapshotId, ct, request.Scope) is not { } result) return NoContent();
        if (!string.Equals(result.DiscoveryId, request.DiscoveryId, StringComparison.Ordinal))
            return Conflict(new { code = "discovery-changed", message = "Oppdagelsesresultatet er endret. Last siden på nytt.", discoveryId = result.DiscoveryId });
        var (items, filter) = await PageItemsAsync(request.ProjectKey, result, TestScenarioDiscoveryEngine.Beyond(result), request.Filter, request.Enrichment, request.WithWork, ct);
        var (total, page) = BirkNext.Web.Services.ScenarioBrowserPresentation.QueryPage(items, filter, (request.Held ?? []).ToHashSet(StringComparer.Ordinal), request.Skip, request.Take);
        return Ok(new BirkNext.Web.Services.ScenarioBrowserPresentation.QueryResponse(result.DiscoveryId, result.Candidates.Count, total, Math.Max(0, request.Skip), page));
    });

    /// <summary>The page's items for <paramref name="candidates"/>: with the work queues when the page holds them (else queue filters are dropped on
    /// both sides), enriched with the page's choices. Shared by discover/counts and discover/query, so both read exactly what the page reads.</summary>
    private async Task<(List<BirkNext.Web.Services.ScenarioBrowserPresentation.Item> Items, BirkNext.Web.Services.ScenarioBrowserPresentation.Filter Filter)> PageItemsAsync(
        string projectKey, ScenarioDiscoveryResult result, IReadOnlyList<DiscoveredScenario> candidates, BirkNext.Web.Services.ScenarioBrowserPresentation.Filter requested,
        BirkNext.Web.Services.ScenarioBrowserPresentation.Enrichment enrichment, bool withWork, CancellationToken ct)
    {
        ScenarioWorkQueueView? work = null;
        if (withWork)
            try { work = await service.WorkQueuesAsync(projectKey, result.DiscoveryId, ct); }
            catch (BirkNext.Api.Services.TestPlanning.TestPlanException) { work = null; }
        var items = work is { } view
            ? BirkNext.Web.Services.ScenarioBrowserPresentation.Items(candidates, view.Items.ToDictionary(w => w.CandidateId, StringComparer.Ordinal))
            : BirkNext.Web.Services.ScenarioBrowserPresentation.Items(candidates, new Dictionary<string, BirkNext.Web.Services.ScenarioBrowserPresentation.Prepared>());
        // 2026-12-07: the project's own choices come from the server (the same list the boards apply), whatever the page sent.
        enrichment = enrichment with { ProjectKindDecisions = await service.ProjectKindDecisionsAsync(projectKey, ct) };
        items = BirkNext.Web.Services.ScenarioBrowserPresentation.Enrich(items, enrichment);
        return (items, work is null && requested.Queue is not null ? requested with { Queue = null } : requested);
    }

    [HttpPost("project-drafts")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> CreateProject([FromBody] CreateProjectTestPlanRequest request, [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanTemplateStore templates,
        CancellationToken ct) => Run(async () =>
    {
        // «Fra mal» (2026-11-26): the template's structure with new ids; an unknown or archived template is refused, never silently ignored.
        if (!string.IsNullOrWhiteSpace(request.TemplateId))
        {
            var template = templates.Find(request.TemplateId);
            if (template is null || template.Archived) throw new BirkNext.Api.Services.TestPlanning.TestPlanException(400, "template-unknown", "Malen finnes ikke (eller er arkivert). Velg en annen mal.");
            request = request with { TemplateSuites = TestPlanTemplateRules.Instantiate(template) };
        }
        return Ok(await service.CreateProjectAsync(request, Actor, ct));
    });

    // ── Test plan templates (2026-11-26): structure only; System Settings → Manuell testing → Testplanmaler ──

    [HttpGet("templates")]
    public ActionResult Templates([FromQuery] bool includeArchived, [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanTemplateStore templates) => Ok(templates.List(includeArchived));

    /// <summary>A new custom template from explicit suites or from a plan's structure («Lagre som mal»); the plan is never changed.</summary>
    [HttpPost("templates")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> CreateTemplate([FromBody] SaveTestPlanTemplateRequest request, [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanTemplateStore templates, CancellationToken ct) =>
        Run(async () =>
        {
            var suites = request.FromPlan is { } planId ? TestPlanTemplateRules.FromPlan(await service.DraftAsync(planId, ct)) : request.Suites ?? [];
            return TemplateResult(() => templates.Save(null, request.Name, request.Description, suites, Actor, DateTimeOffset.UtcNow, request.FromPlan));
        });

    [HttpPut("templates/{id}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult UpdateTemplate(string id, [FromBody] SaveTestPlanTemplateRequest request, [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanTemplateStore templates) =>
        TemplateResult(() => templates.Save(id, request.Name, request.Description, request.Suites ?? [], Actor, DateTimeOffset.UtcNow));

    /// <summary>Archive, restore or duplicate. 2026-12-09 (found by the Seeding workflow test): the route said <c>{action}</c>, a reserved route
    /// parameter in MVC (it names the action method), so every call answered 405 and no template could be archived, restored or duplicated.</summary>
    [HttpPost("templates/{id}/{templateAction}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult TemplateAction(string id, TemplateAction templateAction, [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanTemplateStore templates) =>
        TemplateResult(() => templates.Apply(id, templateAction, Actor, DateTimeOffset.UtcNow));

    private ActionResult TemplateResult(Func<TestPlanTemplate> run)
    {
        try { return Ok(run()); }
        catch (ArgumentException e) { return BadRequest(new { code = "template-invalid", message = e.Message }); }
        catch (InvalidOperationException e) { return Conflict(new { code = "template-built-in", message = e.Message }); }
        catch (System.Collections.Generic.KeyNotFoundException e) { return NotFound(new { code = "template-not-found", message = e.Message }); }
        catch (IOException) { return StatusCode(500, new { code = "template-not-saved", message = "Malen kunne ikke lagres." }); }
    }

    [HttpPost("drafts/{id:guid}/manual-cases")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> AddManualCase(Guid id, [FromBody] AddManualTestCaseRequest request, CancellationToken ct) => Run(async () => Ok(await service.AddManualCaseAsync(id, request, Actor, ct)));

    /// <summary>Test-case variants the evidence of one scenario of the plan supports (proposals only; nothing is added).</summary>
    [HttpGet("drafts/{id:guid}/variants")]
    public Task<ActionResult> Variants(Guid id, [FromQuery] string scenario, CancellationToken ct) => Run(async () => Ok(await service.VariantsAsync(id, scenario ?? "", ct)));

    /// <summary>«Foreslått testplan» (2026-11-30): the presets of the project's complete current discovery and, for the chosen ones, every scenario
    /// they reach — included or excluded with the reason. Read-only; nothing is created.</summary>
    [HttpPost("project/suggest-plan")]
    public Task<ActionResult> SuggestPlan([FromBody] SuggestPlanRequest request, [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) => Run(async () =>
    {
        var key = TestScenarioDiscoveryService.Key(request.ProjectKey);
        var population = await discovery.ProjectPopulationAsync(key, null, ct)
            ?? throw new BirkNext.Api.Services.TestPlanning.TestPlanException(409, "discovery-missing", "Scenarioene for dette prosjektet er ikke lest ennå. Åpne Finn og forstå først.");
        return Ok(await SuggestionAsync(population, request, key, ct));
    });

    /// <summary>The preview over <paramref name="population"/>: the method choices and the active plans each scenario is already in.</summary>
    private async Task<SuggestedPlanPreview> SuggestionAsync(ScenarioDiscoveryResult population, SuggestPlanRequest request, string key, CancellationToken ct)
    {
        var decisions = TestScenarioDiscoveryEngine.DecisionsByIdentity(await service.MethodDecisionsAsync(key, ct));
        // The scenarios already in an ACTIVE plan of the project (by source identity, with the plan names; archived plans are not read). 2026-12-02:
        // always read — included and marked by default, left out only with «Utelat …» (SkipPlanned).
        var planned = (await service.OverviewAsync(request.ProjectKey, ct)).Cases.Where(c => c.ScenarioIdentity is { Length: > 0 })
            .GroupBy(c => c.ScenarioIdentity!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(c => c.PlanName).Distinct(StringComparer.Ordinal).Take(3)), StringComparer.Ordinal);
        return BirkNext.Api.Services.TestPlanning.SuggestedPlanBuilder.Preview(population, request, decisions, BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService.MaxCases, planned);
    }

    /// <summary>
    /// 2026-12-02: «Lag E2E-testplan for hele prosjektet» — the exact counts of Manuell E2E, Teknisk E2E and Begge for the line under the button,
    /// by the same preview the plan is created from. Read with every Testoversikt/Testplaner load, so a project without a current discovery
    /// (straight after an import, an older version shown) answers 200 with the reason instead of an error.
    /// </summary>
    [HttpGet("project/e2e-plan-counts")]
    public Task<ActionResult> E2EPlanCounts([FromQuery] string projectKey, [FromServices] TestScenarioDiscoveryService discovery, CancellationToken ct) => Run(async () =>
    {
        var key = TestScenarioDiscoveryService.Key(projectKey);
        var population = await discovery.ProjectPopulationAsync(key, null, ct);
        if (population is null) return Ok(new E2EPlanCounts(false, "Scenarioene er ikke lest ennå.", []));
        if (!population.IsCurrent) return Ok(new E2EPlanCounts(false, "Et eldre kildegrunnlag vises.", []));
        var request = new SuggestPlanRequest { ProjectKey = projectKey, Options = SuggestedPlanOptions.E2EPlan(SuggestedE2EMethod.Manual) };
        return Ok(new E2EPlanCounts(true, null, (await SuggestionAsync(population, request, key, ct)).E2EMethods));
    });

    /// <summary>Phase 2 / D3: the project's cases prepared from specialist-review findings (origin key → plan and case), read-only.</summary>
    [HttpGet("project/finding-origins")]
    public Task<ActionResult> FindingOrigins([FromQuery] string projectKey, CancellationToken ct) =>
        Run(async () => Ok(await service.FindingOriginsAsync(projectKey, ct)));

    /// <summary>2026-12-06: the project's testplans with API Quality Review cases (API Quality Review → Testplaner). Read-only.</summary>
    [HttpGet("api-test-plans")]
    public Task<ActionResult> ApiTestPlans([FromQuery] string? projectKey, CancellationToken ct) => Run(async () => Ok(await service.ApiTestPlansAsync(projectKey, ct)));

    /// <summary>Testoversikt (2026-11-25): the project's saved test work and its specifications' scenarios, read-only (no discovery, no write).</summary>
    [HttpGet("project/overview")]
    public Task<ActionResult> Overview([FromQuery] string projectKey, [FromServices] BirkNext.Api.Services.TestPlanning.UserStoryStatusService stories,
        [FromServices] BirkNext.Api.Services.TestPlanning.UserStoryStatusHistory history, CancellationToken ct) => Run(async () =>
    {
        var overview = await service.OverviewAsync(projectKey, ct);
        // User story task status from the shared engine (2026-11-26): the same results Finn og forstå shows on its story cards.
        var status = await stories.StatusAsync(projectKey, null, ct);
        // 2026-12-12: the change of each story since the previous import of the same application (stored per import; «Brukerhistorier»).
        var changes = await history.CompareAsync(projectKey, status, ct);
        return Ok(overview with
        {
            StoryStatusAvailable = status.TasksAvailable, StoryChanges = changes,
            Stories = [.. status.Stories.Select(s => new OverviewStoryStatus(s.StoryKey, s.StoryId, s.Title, s.SpecificationPath, s.Module, s.Status, s.Completed, s.Eligible,
                s.Open + s.Partial + s.UnknownState))],
        });
    });

    /// <summary>User story implementation status (2026-11-26): every story of the project, or of one specification, from tasks.md (read-only).</summary>
    [HttpGet("project/story-status")]
    /// 2026-12-07 (perf: «Denne siden svarer ikke»; the full list was 1.6 MB, parsed in one go on the browser's only thread): <paramref name="compact"/>
    /// leaves each story's task lists out (counts stay); <paramref name="storyKey"/> returns that one story with its lists.
    public Task<ActionResult> StoryStatus([FromQuery] string projectKey, [FromQuery] string? specificationPath, [FromServices] BirkNext.Api.Services.TestPlanning.UserStoryStatusService stories,
        CancellationToken ct, [FromQuery] bool compact = false, [FromQuery] string? storyKey = null) => Run(async () =>
    {
        var view = await stories.StatusAsync(projectKey, specificationPath, ct);
        if (!string.IsNullOrWhiteSpace(storyKey))
            return Ok(view with { Stories = view.Stories.Where(s => string.Equals(s.StoryKey, storyKey, StringComparison.Ordinal)).ToList() });
        return Ok(compact ? view with { Stories = view.Stories.Select(s => s with { Tasks = [], SharedOpen = [], TasksOmitted = true }).ToList() } : view);
    });

    /// <summary>The confirmation history of one story (audit, newest first).</summary>
    [HttpGet("project/story-status/history")]
    public Task<ActionResult> StoryStatusHistory([FromQuery] string projectKey, [FromQuery] string storyKey, [FromServices] BirkNext.Api.Services.TestPlanning.UserStoryStatusService stories,
        CancellationToken ct) => Run(async () => Ok(await stories.HistoryAsync(projectKey, storyKey ?? "", ct)));

    /// <summary>A person confirms (or withdraws) a story's implementation for the task evidence shown now (write permission; recorded, never automatic).</summary>
    [HttpPost("project/story-status/confirm")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ConfirmStory([FromBody] ConfirmUserStoryRequest request, [FromServices] BirkNext.Api.Services.TestPlanning.UserStoryStatusService stories,
        CancellationToken ct) => Run(async () => Ok(await stories.ConfirmAsync(request, Actor, ct)));

    /// <summary>System Settings → Manuell testing → Testoversikt: which dashboard parts are shown (readable by everyone who sees the dashboard).</summary>
    [HttpGet("dashboard-settings")]
    public ActionResult DashboardSettings([FromServices] BirkNext.Api.Services.TestPlanning.ManualTestingDashboardSettingsStore store) => Ok(store.Read());

    /// <summary>Saves the dashboard setup (settings write permission; unknown widget ids are refused; plans and cases are never touched).</summary>
    [HttpPut("dashboard-settings")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult SaveDashboardSettings([FromBody] SaveManualTestingDashboardSettingsRequest request,
        [FromServices] BirkNext.Api.Services.TestPlanning.ManualTestingDashboardSettingsStore store)
    {
        try { return Ok(store.Save(request, Actor, DateTimeOffset.UtcNow)); }
        catch (ArgumentException e) { return BadRequest(new { code = "dashboard-widget-unknown", message = e.Message }); }
        catch (IOException) { return StatusCode(500, new { code = "dashboard-settings-not-saved", message = "Kunne ikke lagre oppsettet." }); }
    }

    /// <summary>System Settings → Test Planning → Scenario classification (2026-12-04): the project's settings (saved, or seeded for its
    /// application). Every Manual Testing page reads them; a host without the setting answers 204 (the earlier behaviour).</summary>
    [HttpGet("classification")]
    public Task<ActionResult> Classification([FromQuery] string projectKey, CancellationToken ct) => Run(async () =>
        await service.ClassificationSettingsAsync(projectKey ?? "", ct) is { } settings ? Ok(settings) : NoContent());

    /// <summary>2026-12-07: the people's Manuell/Teknisk/Begge choices of the whole project per source identity (what the boards apply), for
    /// Finn og forstå's «Alle spesifikasjoner». Read-only.</summary>
    [HttpGet("classification/kind-decisions")]
    public Task<ActionResult> ProjectKindDecisions([FromQuery] string projectKey, CancellationToken ct) => Run(async () =>
        Ok(await service.ProjectKindDecisionsAsync(projectKey ?? "", ct)));

    /// <summary>Saves the project's classification settings (settings write permission; invalid settings are refused, nothing is written).</summary>
    [HttpPut("classification")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> SaveClassification([FromBody] SaveScenarioClassificationRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.SaveClassificationAsync(request, Actor, ct)));

    /// <summary>Testoversikt's «Klassifiseringsregler» tile: on/off, technical by the rules, new and deleted modules, rules matching nothing.</summary>
    [HttpGet("classification/status")]
    public Task<ActionResult> ClassificationStatus([FromQuery] string projectKey, CancellationToken ct) =>
        Run(async () => Ok(await service.ClassificationStatusAsync(projectKey ?? "", ct)));

    /// <summary>What unsaved settings would do to the project's current scenarios (read-only).</summary>
    [HttpPost("classification/preview")]
    public Task<ActionResult> ClassificationPreview([FromBody] ScenarioClassificationPreviewRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ClassificationPreviewAsync(request, ct)));

    /// <summary>Which translator the current settings choose and its languages (System Settings → Translation; no call is made to find out).</summary>
    [HttpGet("translation")]
    public ActionResult Translation([FromServices] BirkNext.Api.Services.TestPlanning.TestCaseTranslatorResolver translators)
    {
        var settings = translators.Settings();
        return Ok(translators.Current().Availability with { Source = settings.SourceLanguage, Targets = settings.TargetLanguages });
    }

    /// <summary>Translates the chosen scenario's test cases with the current translator (a person's explicit action).</summary>
    [HttpPost("drafts/{id:guid}/translate")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> Translate(Guid id, [FromBody] TranslateScenarioRequest request, [FromServices] BirkNext.Api.Services.TestPlanning.TestCaseTranslatorResolver translators, CancellationToken ct) =>
        Run(async () => Ok(await service.TranslateScenarioAsync(id, request, translators.Current(), translators.Settings(), Actor, ct)));

    /// <summary>Excludes every test case of a scenario with one reason (nothing is deleted; history kept).</summary>
    [HttpPost("drafts/{id:guid}/exclude-scenario")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> ExcludeScenario(Guid id, [FromBody] ExcludeScenarioRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.ExcludeScenarioAsync(id, request, Actor, ct)));

    /// <summary>Moves a planned scenario to another suite, or removes a scenario-only item (Testplaner, 2026-11-26). Revision-checked.</summary>
    [HttpPost("drafts/{id:guid}/place-scenario")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> PlaceScenario(Guid id, [FromBody] PlaceScenarioRequest request, CancellationToken ct) =>
        Run(async () => Ok(await service.PlaceScenarioAsync(id, request, Actor, ct)));

    /// <summary>Translate all: every scenario of the plan with its user story and linked requirement wording, saved as one revision.</summary>
    [HttpPost("drafts/{id:guid}/translate-all")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public Task<ActionResult> TranslateAll(Guid id, [FromBody] TranslatePlanRequest request, [FromServices] BirkNext.Api.Services.TestPlanning.TestCaseTranslatorResolver translators, CancellationToken ct) =>
        Run(async () => Ok(await service.TranslatePlanAsync(id, request, translators.Current(), translators.Settings(), Actor, ct)));

    /// <summary>
    /// MT-7 reviewed requirement coverage of one project scope: specification requirements of the latest relationship interpretation, the
    /// scenario → requirement associations (decided in Relationship Review) and the tester reviews of those scenarios. Read-only.
    /// </summary>
    [HttpGet("requirement-coverage")]
    public Task<ActionResult> RequirementCoverage([FromQuery] string scope, [FromServices] RequirementCoverageService coverage, CancellationToken ct, [FromQuery] bool rows = true) =>
        Run(async () => Ok(await coverage.CoverageAsync(scope, ct, rows)));

    private async Task<ActionResult> Run(Func<Task<ActionResult>> action)
    {
        try { return await action(); }
        catch (TestPlanException e) { return StatusCode(e.Status, new { code = e.Code, message = e.Message }); }
        catch (SystemGuideException e) { return StatusCode(e.Status, new { code = "guide", message = e.Message }); }
        catch (BirkNext.Api.Services.CanonicalInterpretation.CanonicalRequestException e) { return BadRequest(new { code = "scope", message = e.Message }); }
    }
}
