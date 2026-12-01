using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.LocalSecurity;
using BirkNext.Api.Services.ProjectImport;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.Specifications.OpenSpec;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Specifications;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Controllers;

/// <summary>
/// System Settings → Spesifikasjonsformat (2026-11-27): the per-application specification format (default Spec Kit), its impact preview, and the
/// read-only OpenSpec views (source status, source changes, Data Quality reconciliation). Reading is open; changing a format needs the
/// system-configuration permission. Changing a format never reprocesses snapshots and never touches catalogs, plans, cases or executions.
/// </summary>
[ApiController]
[Route("api/specification-format")]
public sealed class SpecificationFormatController(SpecificationFormatSettingsStore settings, ProjectImportService imports, IAuthorizationService authorization,
    LocalTrustedExecution local, AppDbContext db, SourceBaselineService baselines, TimeProvider? clock = null) : ControllerBase
{
    private string Actor => SystemConfigurationPermissions.Actor(User,
        local.EvaluateFor(SystemConfigurationPermissions.LocalSetting, SystemConfigurationPermissions.LocalCapability, HttpContext).Allowed) ?? "not attributed";
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    [HttpGet]
    public async Task<ActionResult<SpecificationFormatSettingsView>> Get(CancellationToken ct)
    {
        SpecificationFormatSettingsStore.Document doc;
        try { doc = settings.Read(); }
        catch (InvalidOperationException e) { return StatusCode(500, new { code = "specification-format-unreadable", message = e.Message }); }
        var known = await imports.ApplicationsAsync(ct);
        var snapshots = await baselines.SnapshotsAsync(ct);
        List<string> ProjectsOf(string key) => [.. snapshots.Where(s => SourceBaselineService.KeyOf(s) == key && s.ProjectImport?.ImportId is not null).OrderByDescending(s => s.AnalyzedAt)
            .Select(s => SpecificationCatalogService.ProjectKeyOf(s.ProjectImport!.ImportId)).Distinct(StringComparer.Ordinal)];
        List<SpecificationFormatHistoryItem> HistoryOf(string key) => [.. doc.History.Where(h => h.ApplicationKey == key).OrderByDescending(h => h.At).Take(10)
            .Select(h => new SpecificationFormatHistoryItem(h.From, h.To, h.At, h.By))];
        return new SpecificationFormatSettingsView
        {
            Applications = [.. known.Select(a => doc.Applications.TryGetValue(a.Key, out var e)
                ? new SpecificationFormatApplication { ApplicationKey = a.Key, ApplicationName = a.Name, Format = e.Format, IsDefault = false, UpdatedAt = e.UpdatedAt, UpdatedBy = e.UpdatedBy, Imports = a.Imports, LatestImportedAt = a.LatestImportedAt, Projects = ProjectsOf(a.Key), History = HistoryOf(a.Key) }
                : new SpecificationFormatApplication { ApplicationKey = a.Key, ApplicationName = a.Name, Format = SpecificationFormat.SpecKit, IsDefault = true, Imports = a.Imports, LatestImportedAt = a.LatestImportedAt, Projects = ProjectsOf(a.Key), History = HistoryOf(a.Key) })],
            CanWrite = (await authorization.AuthorizeAsync(User, null, SystemConfigurationPermissions.Policy)).Succeeded,
        };
    }

    [HttpGet("impact")]
    public async Task<ActionResult<SpecificationFormatImpact>> Impact([FromQuery] string application, [FromQuery] SpecificationFormat format, CancellationToken ct)
    {
        var known = (await imports.ApplicationsAsync(ct)).FirstOrDefault(a => a.Key == application);
        if (known is null) return NotFound(new { code = "application-unknown", message = "Applikasjonen finnes ikke blant de importerte applikasjonene." });
        return await ImpactOfAsync(known, format, ct);
    }

    [HttpPut]
    [Authorize(Policy = SystemConfigurationPermissions.Policy)]
    public async Task<ActionResult<SpecificationFormatSettingsView>> Save([FromBody] SaveSpecificationFormatRequest request, CancellationToken ct)
    {
        if (!Enum.IsDefined(request.Format)) return BadRequest(new { code = "specification-format-unknown", message = "Unknown specification format." });
        var known = (await imports.ApplicationsAsync(ct)).FirstOrDefault(a => a.Key == request.ApplicationKey);
        if (known is null) return BadRequest(new { code = "application-unknown", message = "Choose an application that has been imported." });
        var impact = await ImpactOfAsync(known, request.Format, ct);
        if (impact.RequiresConfirmation && !request.ConfirmImpact)
            return Conflict(new { code = "impact-confirmation-required", message = "The application has imported data. Review the consequences and confirm the change.", impact });
        try { settings.Save(known.Key, request.Format, Actor, Now); }
        catch (ArgumentException e) { return BadRequest(new { code = "specification-format-invalid", message = e.Message }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return StatusCode(500, new { code = "specification-format-not-saved", message = "The specification format could not be saved. Nothing was changed." });
        }
        return await Get(ct);
    }

    /// <summary>Which BirkNext modules are verified for each format (shown in System Settings; nothing is hidden behind an empty result).</summary>
    [HttpGet("consumers")]
    public ActionResult<List<FormatConsumerStatus>> Consumers() => SpecificationFormatConsumers.All;

    [HttpGet("projects/{projectKey}/openspec")]
    public async Task<ActionResult<OpenSpecSourceStatus>> OpenSpecStatus(string projectKey, [FromServices] OpenSpecStatusService status, CancellationToken ct) =>
        await status.StatusAsync(TestScenarioDiscoveryService.Key(projectKey), ct);

    [HttpGet("projects/{projectKey}/openspec/source-changes")]
    public async Task<ActionResult<OpenSpecSourceChangeReport>> OpenSpecSourceChanges(string projectKey, [FromServices] OpenSpecStatusService status, CancellationToken ct) =>
        await status.SourceChangesAsync(TestScenarioDiscoveryService.Key(projectKey), ct);

    [HttpGet("projects/{projectKey}/openspec/reconciliation")]
    public async Task<ActionResult<OpenSpecReconciliationReport>> OpenSpecReconciliation(string projectKey, [FromServices] OpenSpecStatusService status, CancellationToken ct) =>
        await status.ReconcileAsync(TestScenarioDiscoveryService.Key(projectKey), ct);

    /// <summary>The reconciliation as a downloadable Markdown report (read-only).</summary>
    [HttpGet("projects/{projectKey}/openspec/reconciliation/export")]
    public async Task<IActionResult> OpenSpecReconciliationExport(string projectKey, [FromServices] OpenSpecStatusService status, CancellationToken ct)
    {
        var report = await status.ReconcileAsync(TestScenarioDiscoveryService.Key(projectKey), ct);
        var bytes = System.Text.Encoding.UTF8.GetBytes(OpenSpecStatusService.ToMarkdown(report));
        return File(bytes, "text/markdown; charset=utf-8", $"openspec-avstemming-{report.CatalogRevision?.ToString() ?? "x"}.md");
    }

    private async Task<SpecificationFormatImpact> ImpactOfAsync(BirkNext.ProjectImport.KnownApplication app, SpecificationFormat requested, CancellationToken ct)
    {
        var current = settings.FormatOf(app.Key).Format;
        var importIds = (await baselines.SnapshotsAsync(ct)).Where(s => SourceBaselineService.KeyOf(s) == app.Key).Select(s => s.ProjectImport?.ImportId).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToList();
        var projectKeys = importIds.Select(SpecificationCatalogService.ProjectKeyOf).ToList();
        var catalogs = await db.SpecificationCatalogs.AsNoTracking().Where(c => projectKeys.Contains(c.ProjectKey)).Select(c => c.Fingerprint).ToListAsync(ct);
        var owners = projectKeys.Select(k => "project:" + k).ToList();
        var plans = await db.TestPlanDrafts.AsNoTracking().Where(d => owners.Contains(d.GuideKey)).Select(d => d.ContentJson).ToListAsync(ct);
        var cases = 0;
        foreach (var json in plans)
            try { cases += JsonSerializer.Deserialize<TestPlanDraft>(json, TestPlanSuggestionEngine.Json)?.Cases.Count ?? 0; } catch (JsonException) { }
        var openSpecCatalogs = catalogs.Count(SpecificationFormatMarker.IsOpenSpec);
        var hasData = app.Imports > 0 || catalogs.Count > 0 || plans.Count > 0;
        var changes = current != requested;
        var consequences = new List<string>();
        if (!changes) consequences.Add($"{app.Name} already uses {SpecificationFormatMarker.Label(requested)}. Nothing changes.");
        else
        {
            consequences.Add($"The choice applies to future imports and source updates of {app.Name} (an import can still choose otherwise, with a confirmation). Nothing is reprocessed now.");
            consequences.Add($"Existing data is not changed: {app.Imports} source version(s), {catalogs.Count} specification catalog(s) ({catalogs.Count - openSpecCatalogs} Spec Kit, {openSpecCatalogs} OpenSpec), {plans.Count} test plan(s), {cases} test case(s), approvals and run history.");
            if (requested == SpecificationFormat.Mixed)
                consequences.Add("The next import is read per module: Spec Kit modules (specs/<feature>/spec.md) by the Spec Kit route and OpenSpec folders by the OpenSpec route, into one catalog. Each module keeps its own identities.");
            else consequences.Add(requested == SpecificationFormat.OpenSpec
                ? "The next import is read by the OpenSpec route: only openspec/specs/ becomes current requirements and scenarios; active proposals (openspec/changes/) and the archive are shown separately and do not count in coverage. Without an openspec/ folder no specification is stored; Spec Kit is not used as a fallback."
                : "The next import is read by the Spec Kit route as before. OpenSpec catalogs already stored are kept as history.");
            consequences.Add("Saved test cases keep their source identities. Spec Kit and OpenSpec identities are never linked automatically; cases from the old baseline can show as «source not available» against a new baseline and need a manual review.");
            if (hasData) consequences.Add("For a clean switch without mixed history, import the source as a new application (an isolated source basis) instead of changing the format.");
        }
        return new SpecificationFormatImpact
        {
            ApplicationKey = app.Key, ApplicationName = app.Name, Current = current, Requested = requested, Changes = changes, HasImportedData = hasData, Imports = app.Imports,
            SpecificationCatalogs = catalogs.Count, OpenSpecCatalogs = openSpecCatalogs, SpecKitCatalogs = catalogs.Count - openSpecCatalogs, TestPlans = plans.Count, TestCases = cases,
            Consequences = consequences, RequiresConfirmation = changes && hasData,
        };
    }
}

/// <summary>Phase 14 audit result: which modules consume the routed, format-neutral evidence and which still read documents with the Spec Kit parser.</summary>
public static class SpecificationFormatConsumers
{
    public static readonly List<FormatConsumerStatus> All =
    [
        new("Manual Testing – Testoversikt", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Reads stored evidence from the routed catalog; OpenSpec in a root openspec/ is the project level («Prosjektnivå»: the same module rule as Finn og forstå, the test plans, Teknisk testoversikt and the explorers; M/openspec/ is module M); proposals are shown separately."),
        new("Manual Testing – Finn og forstå / Planlegg og klargjør", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Discovery reads the imported, routed evidence. The browser's Spec Kit parsing (working drafts) is refused for OpenSpec. Finn og forstå groups OpenSpec by capability; requirement links are checked against the server catalog's os: keys."),
        new("Manual Testing – Testplaner / Testgjennomføring / Versjoner", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Format-neutral: saved test cases, revisions and runs keep their source identity and source version."),
        new("Manual Testing – Kildeendringer", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Spec Kit: the existing comparison. OpenSpec: its own baseline comparison and separate proposal impact."),
        new("Requirements Traceability (server catalog)", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Requirement references are checked against the catalog; OpenSpec requirements have os: keys (generated by BirkNext, not the source's id)."),
        new("Test Coverage (requirement coverage)", FormatConsumerSupport.Supported, FormatConsumerSupport.NotVerified, "Server coverage reads the catalog; the browser's coverage view parses documents with the Spec Kit parser and is not verified for OpenSpec."),
        new("Specifications Explorer", FormatConsumerSupport.Supported, FormatConsumerSupport.NotSupported, "Parses documents in the browser with the Spec Kit parser. For OpenSpec, use Testoversikt and the OpenSpec status."),
        new("System Understanding", FormatConsumerSupport.Supported, FormatConsumerSupport.NotVerified, "Guide generation reads the catalog's evidence (format-neutral) but is not verified with OpenSpec sources."),
        new("Relationship Review / Test Data / Performance Review", FormatConsumerSupport.Supported, FormatConsumerSupport.NotVerified, "No direct parser dependency found; not verified with OpenSpec identities."),
        new("Release Readiness / Delivery Overview / Delivery Reports", FormatConsumerSupport.Supported, FormatConsumerSupport.NotVerified, "Delivery reports parse specifications with the Spec Kit parser (DeliverySnapshotParser); OpenSpec is not verified."),
        new("Manual Testing – Foreslått testplan", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Format-neutral over the routed discovery. OpenSpec: one preset per capability (openspec/specs/<capability>/spec.md)."),
        new("Technical Testing – Teknisk testoversikt / Finn og analyser / stadier", FormatConsumerSupport.Supported, FormatConsumerSupport.Supported, "Reads the project's stored, complete (routed) discovery. The same module rule as Testoversikt. Without the OpenSpec catalog, the overview says so instead of showing 0."),
        new("Project Import – implementation gaps", FormatConsumerSupport.Supported, FormatConsumerSupport.NotSupported, "Reads Spec Kit documents (tasks.md/spec.md). Documents below openspec/ are left out of the analysis and named in the result; the import shows the OpenSpec route's outcome."),
        new("Implementation Review / Task-to-Spec Alignment / Task & Plan Explorer", FormatConsumerSupport.Supported, FormatConsumerSupport.NotSupported, "Parses tasks.md and plan.md with the Spec Kit parser in the browser. The tasks.md files of OpenSpec changes are not Spec Kit tasks."),
        new("Artifact Traceability / Traceability / Documentation Drift", FormatConsumerSupport.Supported, FormatConsumerSupport.NotVerified, "Builds traceability from the browser's Spec Kit parsing (FR ids). OpenSpec requirements have no source ids; not verified."),
        new("Specification Review / Quality Review / Dashboard", FormatConsumerSupport.Supported, FormatConsumerSupport.NotVerified, "The figures come from the browser's Spec Kit parsing of the documents; not verified for OpenSpec."),
        new("Azure DevOps export", FormatConsumerSupport.Supported, FormatConsumerSupport.PreviewOnly, "For OpenSpec projects, transfer to and reconciliation with Azure DevOps are blocked during the first verification; the preview and the file are available."),
    ];
}
