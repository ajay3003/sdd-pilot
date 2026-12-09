using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.IntegrationJourneys;
using BirkNext.Integrations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Integration journeys (IQR → journey packs). Readiness, journey definitions, architecture rules and the journey catalog are configuration
/// metadata and stay readable (like the integration catalog and Active Event readiness) so the review explains what is missing. Starting a run,
/// run detail and history require the ActiveEventExecute capability (an authenticated principal with the permission, or local trusted
/// execution) — the same execution permission as Active Event Testing, not a second one. No endpoint accepts an endpoint URL, namespace, topic, payload, credential or environment type.
/// </summary>
[ApiController]
[Authorize(Policy = BirkNextPermissions.ActiveEventExecutePolicy)]
[Route("api/integration-journeys")]
public sealed class IntegrationJourneysController(IIntegrationJourneyService journeys, LocalTrustedExecution local) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("packs")]
    public async Task<ActionResult<IReadOnlyList<IntegrationJourneyPackView>>> Packs([FromQuery] string environmentId, CancellationToken ct)
    {
        try { return Ok(await journeys.PacksAsync(environmentId, ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [AllowAnonymous]
    [HttpGet("packs/{packId}/architecture-rules")]
    public async Task<ActionResult<ArchitectureRuleReport>> Rules(string packId, [FromQuery] string environmentId, [FromQuery] Guid? snapshotId, CancellationToken ct)
    {
        try { return Ok(await journeys.RulesAsync(environmentId ?? "", packId, snapshotId, ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Every registered test pack, described generically from its own metadata (journeys, verification views, rules, required
    /// capabilities, history, navigation). Configuration metadata only; no environment is needed.</summary>
    /// <summary>The pack's source guidance: configuration values its IQR-bound source declares. Read-only; nothing is applied.</summary>
    [AllowAnonymous]
    /// <summary>2026-12-06: the Skolenærvær default setup for this environment (empty fields and a missing record only; never Production; applied
    /// once per item, so a tester's change or deletion stays). Called when the Skolenærvær page opens.</summary>
    [HttpPost("packs/skolenaervaer/default-setup")]
    public async Task<ActionResult<SkoleNaervaerDefaultSetupResult>> SkoleNaervaerDefaultSetup(
        [FromQuery] string environmentId, [FromQuery] string? environmentType, [FromQuery] bool again,
        [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerDefaultSetup setup,
        [FromServices] IIntegrationJourneyPackRegistry registry, [FromServices] BirkNext.Api.Services.Integrations.IIntegrationCatalogService catalog, CancellationToken ct)
    {
        if (registry.Find(BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerJourneyPack.Id) is not { } pack) return NotFound();
        if (again && !string.IsNullOrWhiteSpace(environmentId)) setup.Forget(environmentId);
        return Ok(await setup.EnsureAsync(environmentId ?? "", environmentType, pack, catalog, ct));
    }

    /// <summary>2026-12-06: Periodeavslutning against a LOCAL M2LB only — locks one period through SkoleService's local lock-now endpoint and
    /// records the attempt. Refused for every environment that is not Local with a SkoleService address on this computer.</summary>
    [HttpPost("packs/skolenaervaer/local-period-lock")]
    public async Task<ActionResult<LocalPeriodLockRun>> SkoleNaervaerLocalPeriodLock([FromBody] LocalPeriodLockRequest request,
        [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerLocalPeriodLock locker, CancellationToken ct) => Ok(await locker.LockAsync(request, ct));

    [HttpGet("packs/skolenaervaer/local-period-lock")]
    public ActionResult<IReadOnlyList<LocalPeriodLockRun>> SkoleNaervaerLocalPeriodLocks([FromQuery] string environmentId, [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerLocalPeriodLock locker) =>
        Ok(locker.History(environmentId ?? ""));

    /// <summary>2026-12-06: «Kjør alle tester» — a STORED dry run of every runnable Skolenærvær scenario (validation + generated payload; nothing is sent).</summary>
    [HttpPost("packs/skolenaervaer/dry-run")]
    public async Task<ActionResult<SkoleNaervaerDryRunResult>> SkoleNaervaerDryRun([FromQuery] string environmentId, [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerDryRunner runner,
        [FromServices] IIntegrationJourneyPackRegistry registry, CancellationToken ct)
    {
        if (registry.Find(BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerJourneyPack.Id) is not { } pack) return NotFound();
        return Ok(await runner.RunAsync(environmentId ?? "", pack, journeys, ct));
    }

    [HttpGet("packs/skolenaervaer/dry-run")]
    public ActionResult<IReadOnlyList<SkoleNaervaerDryRun>> SkoleNaervaerDryRuns([FromQuery] string environmentId, [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerDryRunner runner) =>
        Ok(runner.History(environmentId ?? ""));

    /// <summary>«Rydd opp etter kjøring»: removes BirkNext's own Skolenærvær records for the environment (dry runs and period-lock attempts) so the next run
    /// starts clean. A period locked in SkoleService stays locked (irreversible); the next test uses another period or a fresh local M2LB.</summary>
    [HttpDelete("packs/skolenaervaer/runs")]
    public ActionResult<SkoleNaervaerCleanupResult> SkoleNaervaerCleanup([FromQuery] string environmentId, [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerDryRunner runner,
        [FromServices] BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer.SkoleNaervaerLocalPeriodLock locker)
    {
        if (string.IsNullOrWhiteSpace(environmentId)) return BadRequest(new { message = "Velg et målmiljø." });
        return Ok(new SkoleNaervaerCleanupResult(environmentId, runner.Forget(environmentId), locker.Forget(environmentId),
            "BirkNext sine egne kjøringer er fjernet. En periode som er låst i SkoleService forblir låst – bruk en ny periode neste gang."));
    }

    [HttpGet("packs/{packId}/source-guidance")]
    public async Task<ActionResult<TestPackSourceGuidance>> SourceGuidance(string packId, [FromQuery] string environmentId, CancellationToken ct)
    {
        try { return Ok(await journeys.SourceGuidanceAsync(environmentId ?? "", packId, ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Source setup for Project Sources: each pack's logical sources (required / optional / conditional) with their state, and the stored
    /// snapshots they were matched against. Read-only; works without a target environment (then nothing reads as bound).</summary>
    [AllowAnonymous]
    [HttpGet("source-setup")]
    public async Task<ActionResult<SourceSetupView>> SourceSetup([FromQuery] string? environmentId, CancellationToken ct)
    {
        try { return Ok(await journeys.SourceSetupAsync(environmentId, ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Add-integration templates resolved for an environment: safe prefill values with provenance, fields left to configure, and the
    /// evidence source state. Read-only; never creates, binds or trusts anything.</summary>
    [AllowAnonymous]
    [HttpGet("integration-templates")]
    public async Task<ActionResult<IReadOnlyList<IntegrationTemplateView>>> IntegrationTemplates([FromQuery] string? environmentId, [FromQuery] string? environmentType, CancellationToken ct)
    {
        try { return Ok(await journeys.IntegrationTemplatesAsync(environmentId, environmentType, ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [AllowAnonymous]
    [HttpGet("test-packs")]
    public ActionResult<IReadOnlyList<TestPackDescriptor>> TestPacks([FromServices] IIntegrationJourneyPackRegistry registry) =>
        Ok(registry.Packs.Select(TestPackDescriber.Describe).ToList());

    /// <summary>Journey ids and design-level edges for Test Coverage, Traceability and Impact Analysis (suggested relations, never confirmed).</summary>
    [AllowAnonymous]
    [HttpGet("catalog")]
    public ActionResult<IReadOnlyList<IntegrationJourneyCatalogEntry>> Catalog() => Ok(journeys.Catalog());

    [HttpPost("runs")]
    public async Task<ActionResult<IntegrationJourneyRun>> Start([FromBody] IntegrationJourneyRunRequest request, CancellationToken ct)
    {
        try { return Ok(await journeys.StartAsync(request, Actor(User, local, HttpContext), ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Validates a run without executing it (no external call, no token, no history). Same execution capability as starting a run.</summary>
    [HttpPost("runs/validate")]
    public async Task<ActionResult<JourneyRunValidation>> Validate([FromBody] IntegrationJourneyRunRequest request, CancellationToken ct)
    {
        try { return Ok(await journeys.ValidateAsync(request, ct)); }
        catch (IntegrationJourneyRequestException ex) { return BadRequest(new { message = ex.Message }); }
    }

    [HttpGet("runs")]
    public async Task<ActionResult<IReadOnlyList<IntegrationJourneyRunSummary>>> History([FromQuery] string environmentId, [FromQuery] string? packId, [FromQuery] string? journeyId,
        [FromQuery] string? scenarioId, [FromQuery] JourneyRunState? state, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(environmentId) ? BadRequest(new { message = "environmentId is required." })
            : Ok(await journeys.HistoryAsync(new IntegrationJourneyHistoryQuery(environmentId, packId, journeyId, scenarioId, state, from, to), ct));

    /// <summary>The derived, safe BirkNext execution actor of this request (authenticated-user:&lt;hash&gt; or local-session:loopback): run
    /// initiator, history and per-context execution state. Never a raw claim, e-mail, IP address or the Altinn reporter.</summary>
    internal static string? Actor(System.Security.Claims.ClaimsPrincipal user, LocalTrustedExecution local, HttpContext context) =>
        ExecutionActor.Resolve(user, local.Applies(context));

    [HttpGet("runs/{runId:guid}")]
    public async Task<ActionResult<IntegrationJourneyRun>> Get(Guid runId, CancellationToken ct) =>
        await journeys.GetAsync(runId, ct) is { } run ? Ok(run) : NotFound();

    /// <summary>A recorded run's Payload &amp; Mapping Flow, built from its stored (redacted) evidence; no external call is made.</summary>
    [HttpGet("runs/{runId:guid}/payload-flow")]
    public async Task<ActionResult<PayloadFlowView>> PayloadFlow(Guid runId, CancellationToken ct) =>
        await journeys.PayloadFlowAsync(runId, ct) is { } flow ? Ok(flow) : NotFound();
}
