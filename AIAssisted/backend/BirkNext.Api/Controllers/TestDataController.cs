using BirkNext.Api.Services.TestData;
using BirkNext.TestData;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Test Data catalog: assets, data sets and sources as safe summaries (aliases and metadata), plus what Test Data owns — explicit approval and
/// deprecation, registration of reviewed source candidates, inbound consumer requirements, side-effect-free matching and explicit usage
/// references. A sensitive value is never returned; a non-sensitive scalar may carry its display value, and a non-sensitive payload a bounded
/// preview on request. XML assets that declare a schema are validated with the shared XSD validator on each read; approval is never derived
/// from that result. Consumers are generic (type + stable id + display name).
/// </summary>
[ApiController]
[Route("api/test-data")]
public sealed class TestDataController(TestDataSchemaValidationService catalog, TestDataCatalogService service) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<TestDataCatalogView>> Catalog(CancellationToken ct) => Ok(await service.ViewAsync(ct));

    [HttpGet("assets/{id}")]
    public async Task<ActionResult<TestDataAssetDetail>> Asset(string id, CancellationToken ct) =>
        await catalog.DetailAsync(id, ct) is { } detail ? Ok(detail) : NotFound();

    /// <summary>The built-in Test Data sets (key, label, provider, items with present/edited; counts derived) and whether any item is missing,
    /// whatever the cause (deleted, Reset Test Data only, Reset everything). Test Data shows Restore per set from this, never from alias prefixes.</summary>
    [HttpGet("built-in-defaults")]
    public ActionResult<TestDataBuiltInDefaults> BuiltInDefaults([FromServices] TestDataLifecycleService lifecycle) =>
        Ok(new TestDataBuiltInDefaults(lifecycle.BuiltInDefaultsRemoved, lifecycle.BuiltInSets()));

    /// <summary>Test Data → Restore (explicit action only): the missing built-in items of one set (<paramref name="set"/>), or of every set without
    /// it, exist again with their product values. An existing item — also an edited one — is never overwritten. Unknown set: 404.</summary>
    [HttpPost("built-in-defaults/restore")]
    public ActionResult RestoreBuiltInDefaults([FromServices] TestDataLifecycleService lifecycle, [FromQuery] string? set = null)
    {
        if (set is not { Length: > 0 }) return Ok(new { restored = lifecycle.RestoreBuiltInDefaults() });
        return lifecycle.RestoreBuiltInSet(set) is { } restored ? Ok(new { restored }) : NotFound(new { message = $"There is no built-in Test Data set '{set}'." });
    }

    /// <summary>2026-12-09: Test Data → «Reset to default» (explicit, confirmed in the page): one set (or every set) gets BirkNext's original values,
    /// edited items too; authored data keeps the tester's versions in its history. Unknown set: 404.</summary>
    [HttpPost("built-in-defaults/reset")]
    public ActionResult ResetBuiltInDefaults([FromServices] TestDataLifecycleService lifecycle, [FromQuery] string? set = null) =>
        lifecycle.ResetBuiltInSet(set is { Length: > 0 } ? set : null) is { } reset ? Ok(new { restored = reset }) : NotFound(new { message = $"There is no built-in Test Data set '{set}'." });

    /// <summary>Structural candidates from one exact Source Analysis snapshot (shared contract and data model evidence). Candidates are never
    /// approved, stored or used by being listed; identity fields carry a controlled-reference placeholder, never a generated identity.</summary>
    [HttpGet("candidates")]
    public async Task<ActionResult<IReadOnlyList<TestDataCandidate>>> Candidates([FromServices] TestDataCandidateService candidates, [FromQuery] Guid snapshotId, [FromQuery] string? environmentId, CancellationToken ct) =>
        await candidates.CandidatesAsync(environmentId ?? "", snapshotId, ct) is { } list ? Ok(list) : NotFound();

    /// <summary>Compares a Live Discovery value with approved Test Data in the backend; returns an alias or nothing (never a value). Not stored.</summary>
    [HttpPost("observed-value/match")]
    [RequestSizeLimit(16 * 1024)]
    public ActionResult<ObservedValueMatchResult> MatchObservedValue([FromBody] ObservedValueMatchRequest request) => Ok(service.MatchObservedValue(request));

    /// <summary>Registers asset metadata (a reviewed candidate, re-derived on the server, or a manual entry). Never approves it.</summary>
    [HttpPost("registrations")]
    public async Task<IActionResult> Register([FromBody] TestDataRegistrationRequest request, CancellationToken ct)
    {
        var (asset, existing, error) = await service.RegisterAsync(request, ct);
        return asset is not null ? Ok(new { assetId = asset.Id }) : existing is not null ? Conflict(new { message = error, existingAssetId = existing }) : BadRequest(new { message = error });
    }

    /// <summary>Test Data → Create XML fixture: fills generated XML with Test Data values by alias (resolved here, never sent by the browser).</summary>
    [HttpPost("xml-fixtures/bind")]
    public ActionResult<TestDataXmlBindResult> BindXmlFixture([FromServices] TestDataCatalog testData, [FromBody] TestDataXmlBindRequest request)
    {
        var result = TestDataXmlBinder.Bind(request, testData.Assets());
        return result.Xml is not null ? Ok(result) : BadRequest(result);
    }

    /// <summary>
    /// Test Data → Create (missing) XML fixture / Regenerate for a canonical fixture: stores the validated XML as the next version of the one
    /// canonical asset (same alias, same id) in the backend canonical fixture store — never in a browser workspace. 409 when it is not canonical
    /// or not valid; approval is separate.
    /// </summary>
    [HttpPost("canonical-fixtures")]
    public ActionResult SaveCanonicalFixture([FromBody] System.Text.Json.Nodes.JsonObject item)
    {
        var (version, error) = service.SaveCanonicalFixture(item);
        return version is { } stored ? Ok(new { version = stored }) : Conflict(new { message = error });
    }

    /// <summary>Approves one version (default: the current one). Invalid XML is refused; a draft version becomes current under the same asset id.</summary>
    [HttpPost("assets/{id}/approve")]
    public async Task<IActionResult> Approve(string id, [FromQuery] int? version, CancellationToken ct) =>
        await service.ApproveAsync(id, version, ct) is { } error ? BadRequest(new { message = error }) : Ok(new { assetId = id, version });

    /// <summary>Renames a registered asset's alias; its TestDataAssetId and references are kept, the old alias stays as history.</summary>
    [HttpPost("assets/{id}/rename")]
    public ActionResult<TestDataAssetSummary> Rename([FromServices] TestDataLifecycleService lifecycle, string id, [FromBody] TestDataRenameRequest request)
    {
        var (asset, error) = lifecycle.RenameAlias(id, request.Alias);
        return asset is not null ? Ok(asset) : error == "Unknown asset." ? NotFound(new { message = error }) : Conflict(new { message = error });
    }

    /// <summary>The stable identity of an asset: TestDataAssetId, legacy ids, alias history and persisted validation evidence (no values).</summary>
    [HttpGet("identities/{reference}")]
    public ActionResult<TestDataAssetIdentity> Identity([FromServices] TestDataCatalog testData, string reference) =>
        testData.Identities?.Resolve(reference) is { } identity ? Ok(identity) : NotFound();

    /// <summary>Validates an asset version on the server and records the evidence (trust level, schema identity, engine, timestamp).</summary>
    [HttpPost("assets/{id}/validate")]
    public async Task<ActionResult<TestDataValidationEvidence>> Validate([FromServices] TestDataCatalog testData, [FromServices] TimeProvider clock, string id, [FromQuery] int? version, CancellationToken ct)
    {
        if (testData.ResolveReference(id) is not { } asset || testData.VersionOf(asset, version) is not { } target) return NotFound();
        return await catalog.ValidateAndRecordAsync(target with { AssetId = asset.AssetId }, clock, ct) is { } evidence ? Ok(evidence) : BadRequest(new { message = "The asset declares no XSD." });
    }

    /// <summary>Records stable ids on Performance / Critical E2E references that still hold aliases (idempotent; ambiguous aliases are left for review).</summary>
    [HttpPost("consumer-references/migrate")]
    public Task<Services.TestDataConsumers.TestDataReferenceMigrationResult> MigrateReferences([FromServices] Services.TestDataConsumers.TestDataConsumerReferenceMigration migration, CancellationToken ct) => migration.MigrateAsync(ct);

    [HttpGet("schema-associations")]
    public ActionResult<IReadOnlyList<TestDataSchemaAssociationView>> Associations([FromServices] TestDataSchemaAssociationStore store) =>
        Ok(store.All().Select(TestDataSchemaAssociationStore.View).ToList());

    /// <summary>Explicitly associates an XSD package (text files) with a schema path, stored server-side with fingerprints. Used only when no stored
    /// Source Analysis snapshot retains the schema; results are labelled "explicit schema reference", never "verified schema".</summary>
    [HttpPost("schema-associations")]
    public ActionResult<TestDataSchemaAssociationView> Associate([FromServices] TestDataSchemaAssociationStore store, [FromServices] TimeProvider clock, [FromBody] TestDataSchemaAssociationRequest request)
    {
        var (association, error) = store.Associate(request, User.Identity?.IsAuthenticated == true ? User.Identity.Name ?? "an authenticated user" : "the local tester", clock.GetUtcNow());
        return association is null ? BadRequest(new { message = error }) : Ok(TestDataSchemaAssociationStore.View(association));
    }

    [HttpPost("assets/{id}/deprecate")]
    public IActionResult Deprecate(string id) => service.Deprecate(id) is { } error ? BadRequest(new { message = error }) : Ok(new { assetId = id });

    /// <summary>Consumer requirements and usage references, with the test lead's overview.</summary>
    /// <summary>Assets a stored Source Change Impact run marked for review (newest run per asset). Read-only; never changes an asset.</summary>
    [HttpGet("review-flags")]
    public async Task<ActionResult<IReadOnlyList<TestDataReviewFlag>>> ReviewFlags([FromServices] BirkNext.Api.Services.SourceChangeImpactService impact, CancellationToken ct) =>
        Ok(await impact.TestDataReviewFlagsAsync(ct));

    [HttpGet("consumers")]
    public async Task<ActionResult<TestDataConsumerView>> Consumers(CancellationToken ct) => Ok(await service.ConsumersAsync(ct));

    /// <summary>2026-12-06: the selected project's active testplans (protected and seeded ones included) whose cases name a Test Data alias — exact
    /// alias on word boundaries (<see cref="TestDataTestPlanReferences"/>). Read-only and bounded; a missing or invalid project is a 400.</summary>
    [HttpGet("testplan-usages")]
    public async Task<ActionResult<TestDataTestPlanUsages>> TestPlanUsages([FromServices] BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService plans,
        [FromServices] TestDataCatalog testData, [FromQuery] string? project, CancellationToken ct)
    {
        string key;
        try { key = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryService.Key(project); }
        catch (BirkNext.Api.Services.TestPlanning.TestPlanException) { return BadRequest(new { message = "Select a project to see which testplans use Test Data." }); }
        return Ok(TestDataTestPlanReferences.Find(key, await plans.ProjectDraftsAsync(key, ct), testData.Assets().Select(a => a.Alias)));
    }

    [HttpPost("requirements")]
    public IActionResult AddRequirement([FromBody] ConsumerTestDataRequirement requirement)
    {
        var (stored, error) = service.AddRequirement(requirement);
        return stored is null ? BadRequest(new { message = error }) : Ok(stored);
    }

    [HttpDelete("requirements/{id}")]
    public IActionResult RemoveRequirement(string id) => service.RemoveRequirement(id) ? NoContent() : NotFound();

    /// <summary>Suggestions for a requirement (registered or ad hoc). Side-effect free: nothing is bound.</summary>
    [HttpPost("matches")]
    public async Task<ActionResult<List<TestDataMatch>>> Matches([FromBody] ConsumerTestDataRequirement requirement, [FromQuery] bool includeDeprecated, CancellationToken ct) =>
        Ok(await service.MatchesAsync(requirement, includeDeprecated, ct));

    /// <summary>An explicit binding of an approved asset to a consumer usage (asset id + version). The value is never copied.</summary>
    [HttpPost("usages")]
    public async Task<IActionResult> Bind([FromBody] TestDataUsageReference usage, CancellationToken ct)
    {
        var (stored, error) = await service.BindAsync(usage, ct);
        return stored is null ? BadRequest(new { message = error }) : Ok(stored);
    }

    [HttpDelete("usages/{id}")]
    public IActionResult Unbind(string id) => service.Unbind(id) ? NoContent() : NotFound();

    // ── Asset lifecycle: references, Edit, Restore default value, Delete, Replace references, Reset Test Data ──────────────────────

    /// <summary>Every place an asset alias is referenced (performance scenarios, UI automation flows, explicit bindings), unresolved ones marked.</summary>
    [HttpGet("references")]
    public async Task<ActionResult<IReadOnlyList<TestDataAssetUsage>>> References([FromServices] TestDataLifecycleService lifecycle, CancellationToken ct) =>
        Ok(await lifecycle.UsagesAsync(ct));

    /// <summary>The Edit surface. Carries the actual value only for an asset whose value Test Data may edit (protected default, session entry).</summary>
    [HttpGet("assets/{id}/edit")]
    public async Task<ActionResult<TestDataEditView>> EditView([FromServices] TestDataLifecycleService lifecycle, string id, CancellationToken ct) =>
        await lifecycle.EditViewAsync(id, ct) is { } view ? Ok(view) : NotFound();

    [HttpPut("assets/{id}")]
    [RequestSizeLimit(16 * 1024)]
    public async Task<ActionResult<TestDataEditResult>> Edit([FromServices] TestDataLifecycleService lifecycle, string id, [FromBody] TestDataEditRequest request, CancellationToken ct)
    {
        var (result, notFound) = await lifecycle.EditAsync(id, request, ct);
        return notFound ? NotFound(result) : result.Updated || result.Message == "Nothing changed." ? Ok(result) : UnprocessableEntity(result);
    }

    [HttpPost("assets/{id}/restore-default")]
    public async Task<ActionResult<TestDataEditResult>> RestoreDefault([FromServices] TestDataLifecycleService lifecycle, string id, CancellationToken ct)
    {
        var (result, notFound) = await lifecycle.RestoreDefaultAsync(id, ct);
        return notFound ? NotFound(result) : result.Updated ? Ok(result) : Conflict(result);
    }

    /// <summary>Deletes a local asset. Protected defaults and configuration-owned assets are always refused; an asset in use is refused unless
    /// <paramref name="leaveReferencesUnresolved"/> is set, and then its references stay (unresolved) — consumers are never deleted.</summary>
    [HttpDelete("assets/{id}")]
    public async Task<ActionResult<TestDataDeleteResult>> Delete([FromServices] TestDataLifecycleService lifecycle, string id, [FromQuery] bool leaveReferencesUnresolved, CancellationToken ct)
    {
        var (result, status) = await lifecycle.DeleteAsync(id, leaveReferencesUnresolved, ct);
        return StatusCode(status, result);
    }

    /// <summary>The compatible replacements of an asset (same type, data type and role, compatible scope, approved). Never a "closest" guess.</summary>
    [HttpGet("assets/{id}/replacements")]
    public ActionResult<IReadOnlyList<TestDataAssetSummary>> Replacements([FromServices] TestDataLifecycleService lifecycle, string id) => Ok(lifecycle.Replacements(id));

    /// <summary>Re-points every reference of the asset to a compatible approved replacement (aliases only; no value is copied).</summary>
    [HttpPost("assets/{id}/replace")]
    public async Task<ActionResult<TestDataReplaceResult>> Replace([FromServices] TestDataLifecycleService lifecycle, string id, [FromBody] TestDataReplaceRequest request, CancellationToken ct)
    {
        var (result, status) = await lifecycle.ReplaceAsync(id, request.ReplacementAssetId, ct);
        return StatusCode(status, result);
    }

    [HttpGet("reset/preview")]
    public async Task<ActionResult<TestDataResetPreview>> ResetPreview([FromServices] TestDataLifecycleService lifecycle, CancellationToken ct) =>
        Ok(await lifecycle.PreviewResetAsync(ct));

    /// <summary>Reset Test Data only (Maintenance): protected defaults keep their current values; local assets are removed; consumers stay.</summary>
    [HttpPost("reset")]
    public async Task<ActionResult<TestDataResetResult>> Reset([FromServices] TestDataLifecycleService lifecycle, [FromQuery] int generatedFixturesRemoved, CancellationToken ct) =>
        Ok(await lifecycle.ResetAsync(Math.Max(0, generatedFixturesRemoved), ct));

    // ── Added data (typed resources authored in Test Data): saved as Draft versions; never approved, bound or executed here ─────────

    [HttpGet("resources")]
    public ActionResult<IReadOnlyList<TestDataResourceView>> Resources([FromServices] TestDataResourceService resources) => Ok(resources.List());

    [HttpGet("resources/{alias}")]
    public ActionResult<TestDataResourceView> Resource([FromServices] TestDataResourceService resources, string alias) =>
        resources.Get(alias) is { } view ? Ok(view) : NotFound();

    /// <summary>Validates a draft with the same rules as Save (syntax, type, contract, references, sensitive data) without saving.</summary>
    [HttpPost("resources/validate")]
    [RequestSizeLimit(TestDataResourceRules.MaxPayloadBytes + 64 * 1024)]
    public async Task<ActionResult<TestDataResourceValidation>> ValidateResource([FromServices] TestDataResourceService resources, [FromBody] TestDataResourceDraft draft, CancellationToken ct) =>
        Ok(await resources.ValidateAsync(draft, ct));

    [HttpPost("resources")]
    [RequestSizeLimit(TestDataResourceRules.MaxPayloadBytes + 64 * 1024)]
    public async Task<ActionResult<TestDataResourceSaveResult>> CreateResource([FromServices] TestDataResourceService resources, [FromBody] TestDataResourceDraft draft, CancellationToken ct)
    {
        var result = await resources.CreateAsync(draft, ct);
        return result.Saved ? Ok(result) : UnprocessableEntity(result);
    }

    /// <summary>Saves a new version; <see cref="TestDataResourceDraft.ExpectedVersion"/> must be the current one (409 otherwise).</summary>
    [HttpPut("resources/{alias}")]
    [RequestSizeLimit(TestDataResourceRules.MaxPayloadBytes + 64 * 1024)]
    public async Task<ActionResult<TestDataResourceSaveResult>> UpdateResource([FromServices] TestDataResourceService resources, string alias, [FromBody] TestDataResourceDraft draft, CancellationToken ct)
    {
        var result = await resources.UpdateAsync(alias, draft, ct);
        return result.Saved || result.Message == "Nothing changed." ? Ok(result) : result.Conflict ? Conflict(result) : result.Resource is null && result.Message == "Not found." ? NotFound(result) : UnprocessableEntity(result);
    }

    /// <summary>One earlier version of added data (its values as saved).</summary>
    [HttpGet("resources/{alias}/versions/{version:int}")]
    public ActionResult<TestDataResourceView> ResourceVersion([FromServices] TestDataResourceService resources, string alias, int version) =>
        resources.GetVersion(alias, version) is { } view ? Ok(view) : NotFound();

    public sealed record RestoreVersionRequest(int ExpectedVersion);

    /// <summary>Restores an earlier version as a new version; the history keeps every version.</summary>
    [HttpPost("resources/{alias}/versions/{version:int}/restore")]
    public async Task<ActionResult<TestDataResourceSaveResult>> RestoreResourceVersion([FromServices] TestDataResourceService resources, string alias, int version,
        [FromBody] RestoreVersionRequest request, CancellationToken ct)
    {
        var result = await resources.RestoreVersionAsync(alias, version, request.ExpectedVersion, ct);
        return result.Saved || result.Message?.Contains("nothing was saved") == true ? Ok(result) : result.Conflict ? Conflict(result)
            : result.Message == "Not found." ? NotFound(result) : UnprocessableEntity(result);
    }

    public sealed record DuplicateResourceRequest(string Alias);

    [HttpPost("resources/{alias}/duplicate")]
    public async Task<ActionResult<TestDataResourceSaveResult>> DuplicateResource([FromServices] TestDataResourceService resources, string alias, [FromBody] DuplicateResourceRequest request, CancellationToken ct)
    {
        var result = await resources.DuplicateAsync(alias, request.Alias ?? "", ct);
        return result.Saved ? Ok(result) : result.Message == "Not found." ? NotFound(result) : UnprocessableEntity(result);
    }

    /// <summary>Discovered REST (<c>kind=rest</c>) or GraphQL (<c>kind=graphql</c>) operations with declared parameters, for template editors.</summary>
    [HttpGet("resources/operations")]
    public async Task<ActionResult<IReadOnlyList<TestDataOperationOption>>> ResourceOperations([FromServices] TestDataResourceService resources, [FromQuery] string kind,
        [FromQuery] Guid? snapshotId, CancellationToken ct) => Ok(await resources.OperationsAsync(kind ?? "rest", snapshotId, ct));

    /// <summary>Readiness of a resource for one operation (contract checks of its current version + approval). Nothing is executed.</summary>
    [HttpPost("resources/{alias}/readiness")]
    public async Task<ActionResult<TestDataResourceReadiness>> ResourceReadiness([FromServices] TestDataResourceService resources, string alias, [FromBody] TestDataOperationRef operation, CancellationToken ct) =>
        await resources.ReadinessAsync(alias, operation, ct) is { } readiness ? Ok(readiness) : NotFound();
}
