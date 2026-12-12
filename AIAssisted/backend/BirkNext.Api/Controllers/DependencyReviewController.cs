using BirkNext.Api.Services.DependencyReview;
using BirkNext.Dependencies;
using BirkNext.TestPlanning;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Dependency / supply-chain review. Source review (Renovate policy): uploaded archives and configs are analyzed in memory; nothing is written to
/// a repository, no branch/commit/PR is created and Renovate is never triggered; simulations use synthetic candidate versions only.
/// Dependency health: runs over a stored inventory (source review, SBOM, lock file, deployed evidence) without any source upload, using
/// read-only registry/advisory/provider lookups. Every run is an immutable snapshot; refresh creates a new run.
/// </summary>
[ApiController]
[Route("api/dependency-review")]
public sealed class DependencyReviewController(IDependencyReviewService reviews, IDependencyHealthService health, IDependencyReviewSourceScopeService sourceScope) : ControllerBase
{
    // Source ingestion belongs to Source Analysis: the source review reads its immutable snapshots; there is no archive upload here.

    /// <summary>The workspace's Source Analysis snapshots (per repository) and, for a chosen primary, its related-source candidates. No Target
    /// Environment is needed: environmentId is optional and does not scope source snapshots.</summary>
    [HttpGet("source-scope")]
    public async Task<ActionResult<ReviewSourceOptions>> SourceScope([FromQuery] string? environmentId, [FromQuery] Guid? primary, [FromQuery] Guid[]? related,
        [FromQuery] string[]? excluded, CancellationToken ct) =>
        Ok(await sourceScope.OptionsAsync(environmentId ?? "", primary is { } p ? new ReviewSourceScopeRequest { PrimarySnapshotId = p, RelatedSnapshotIds = [.. related ?? []], ExcludedSuggestions = [.. excluded ?? []] } : null, ct));

    /// <summary>Reviews exactly the selected snapshots (one primary, zero or more related); the run stores the scope with fingerprints.</summary>
    [HttpPost("source-runs")]
    [RequestSizeLimit(4 * 1024 * 1024)]
    public async Task<ActionResult<DependencyReviewResult>> RunSource([FromBody] SourceDependencyReviewRequest request, CancellationToken ct)
    {
        if (request.ConfigOverrides.Any(o => o.Content.Length > 1024 * 1024)) return BadRequest("A Renovate config override is larger than 1 MB.");
        var (result, error) = await sourceScope.RunAsync(request, ct);
        return error is not null ? BadRequest(error) : Ok(result);
    }

    /// <summary>SBOM / lock-file candidates in the given Source Analysis snapshots (by file name; content is validated only on upload).</summary>
    [HttpGet("sbom-candidates")]
    public async Task<ActionResult<SbomCandidateScan>> SbomCandidates([FromQuery] string? environmentId, [FromQuery] Guid[]? snapshot, CancellationToken ct) =>
        Ok(await sourceScope.SbomCandidatesAsync(environmentId ?? "", [.. snapshot ?? []], ct));

    /// <summary>The dependency evidence provider family and its availability here (offline/online, what each proves and cannot prove).</summary>
    [HttpGet("providers")]
    public ActionResult<IReadOnlyList<DependencyEvidenceProviderStatus>> Providers([FromServices] DependencyEvidenceProviderRegistry registry) => Ok(registry.Status());

    /// <summary>Internal package producer → consumer mappings across the given Source Analysis snapshots (all stored ones when none are given),
    /// read from stored evidence — never re-parsed, never merged. Several producer snapshots are all listed; none is picked by date.</summary>
    [HttpGet("internal-packages")]
    public async Task<ActionResult<IReadOnlyList<InternalPackageMapping>>> InternalPackages([FromServices] BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider sources,
        [FromQuery] string? environmentId, [FromQuery] Guid[]? snapshot, CancellationToken ct)
    {
        var all = await sources.ListAsync(environmentId ?? "", ct);
        var chosen = snapshot is { Length: > 0 } ids ? all.Where(s => ids.Contains(s.Id)).ToList() : all.ToList();
        return Ok(new InternalPackageRelationshipProvider().Mappings(chosen));
    }

    [HttpGet("runs")]
    public async Task<ActionResult<IReadOnlyList<DependencyReviewRunSummary>>> History(CancellationToken ct) => Ok(await reviews.HistoryAsync(ct));

    [HttpGet("runs/{runId:guid}")]
    public async Task<ActionResult<DependencyReviewResult>> Get(Guid runId, CancellationToken ct) =>
        await reviews.GetAsync(runId, ct) is { } run ? Ok(run) : NotFound();

    /// <summary>2026-12-08: what an update of one package could affect — modules using it, what they connect to, the test cases to run. Read-only and
    /// files only: the stored review, its primary source snapshot's architecture and the testplans of <paramref name="projectKey"/> (never Azure DevOps).</summary>
    [HttpGet("runs/{runId:guid}/package-impact")]
    public async Task<ActionResult<PackageImpact>> PackageImpact(Guid runId, [FromQuery] string package, [FromQuery] string? projectKey,
        [FromServices] BirkNext.Api.Services.SourceAnalysis.IReviewSourceEvidenceProvider sources,
        [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService testplans, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(package)) return BadRequest("package is required.");
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        var snapshot = run.SourceScope?.Primary is { SnapshotId: var id } && id != Guid.Empty && sources.SourceAnalysisEnabled
            ? await sources.ResolveAsync("", id, ct) : null;
        ManualTestingOverview? overview = null;
        if (!string.IsNullOrWhiteSpace(projectKey))
        {
            try { overview = await testplans.OverviewAsync(projectKey, ct); }
            catch (BirkNext.Api.Services.TestPlanning.TestPlanException) { overview = null; }
        }
        return Ok(DependencyPackageImpact.Build(package, run, snapshot?.Architecture, overview, snapshot?.AnalyzedAt));
    }

    /// <summary>2026-12-08 (user: «Update from nuget, but keep local copy and use local copy»): every stored nuget.org description. No network.</summary>
    [HttpGet("package-info")]
    public async Task<ActionResult<List<PackageInfo>>> PackageInfos([FromServices] PackageInfoService info, CancellationToken ct) => Ok(await info.AllAsync(ct));

    /// <summary>Fetches one public package's description from nuget.org into the local copy. A package the run's sources publish (or one that
    /// looks like theirs) is never sent.</summary>
    [HttpPost("package-info/refresh")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<PackageInfoResult>> RefreshPackageInfo([FromBody] PackageInfoRefreshRequest request, [FromServices] PackageInfoService info, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.PackageId)) return BadRequest("A package is required.");
        var own = request.RunId is { } runId && await reviews.GetAsync(runId, ct) is { } run ? OwnPackages(run) : [];
        return Ok(await info.RefreshAsync(request.PackageId, own, ct));
    }

    /// <summary>Fetches every NuGet package of the run (at most 400, a few at a time) into the local copy; own packages are never sent.</summary>
    [HttpPost("runs/{runId:guid}/package-info/refresh-all")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<PackageInfoRefreshAllResult>> RefreshAllPackageInfo(Guid runId, [FromQuery] bool staleOnly, [FromServices] PackageInfoService info, CancellationToken ct)
    {
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        // «Keep the local copy up to date» (automatic) only runs when that switch is on.
        if (staleOnly && !info.Settings().AutoRefresh) return Ok(new PackageInfoRefreshAllResult(0, 0, 0, 0, []));
        var own = OwnPackages(run);
        var packages = run.Repositories.SelectMany(r => r.Dependencies).Where(d => d.Manager == "nuget" && d.DepType is not "sdk" and not "tool")
            .Select(d => d.PackageName).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Take(info.Settings().MaxPackagesPerUpdate).ToList();
        if (staleOnly)
        {
            var stale = new List<string>();
            foreach (var p in packages) if (info.NotSentBecause(p, own) is null && await info.IsStaleAsync(p, ct)) stale.Add(p);
            packages = stale;
        }
        var results = new List<PackageInfoResult>();
        // 2026-12-08 (real-data check): one package per unknown name family first, so a private family is learned before its siblings go out.
        var (probes, rest) = PackageInfoService.SendOrder(packages);
        foreach (var batch in new[] { probes, rest })
            foreach (var chunk in batch.Chunk(info.Settings().Parallel))
                results.AddRange(await Task.WhenAll(chunk.Select(p => info.RefreshAsync(p, own, ct))));
        return Ok(new PackageInfoRefreshAllResult(results.Count(r => r.State == PackageInfoState.Stored), results.Count(r => r.State == PackageInfoState.Private),
            results.Count(r => r.State == PackageInfoState.NotFound), results.Count(r => r.State == PackageInfoState.Unavailable), results));
    }

    private static List<string> OwnPackages(DependencyReviewResult run) => [.. run.PublishedPackages.Select(p => p.PackageId)];

    /// <summary>System Settings → Package descriptions: the switches and the local copy's state.</summary>
    [HttpGet("package-info/settings")]
    public async Task<ActionResult<PackageInfoOverview>> PackageInfoSettings([FromServices] PackageInfoService info,
        [FromServices] Microsoft.AspNetCore.Authorization.IAuthorizationService authorization, CancellationToken ct)
    {
        var canWrite = (await authorization.AuthorizeAsync(User, null, BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)).Succeeded;
        return Ok(await info.OverviewAsync(canWrite, ct));
    }

    [HttpPut("package-info/settings")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<PackageInfoOverview>> SavePackageInfoSettings([FromBody] PackageInfoSettings settings, [FromServices] PackageInfoService info, CancellationToken ct)
    {
        try { info.SaveSettings(settings); }
        catch (ArgumentException e) { return BadRequest(e.Message); }
        return Ok(await info.OverviewAsync(true, ct));
    }

    [HttpPost("package-info/connection")]
    public async Task<ActionResult<PackageInfoConnection>> PackageInfoConnection([FromServices] PackageInfoService info, CancellationToken ct) => Ok(await info.CheckConnectionAsync(ct));

    /// <summary>Updates every stored description from nuget.org (the packages already in the local copy).</summary>
    [HttpPost("package-info/refresh-stored")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<PackageInfoRefreshAllResult>> RefreshStoredPackageInfo([FromServices] PackageInfoService info, CancellationToken ct)
    {
        var results = new List<PackageInfoResult>();
        var settings = info.Settings();
        foreach (var chunk in (await info.AllAsync(ct)).Select(p => p.PackageId).Take(settings.MaxPackagesPerUpdate).Chunk(settings.Parallel))
            results.AddRange(await Task.WhenAll(chunk.Select(p => info.RefreshAsync(p, [], ct))));
        return Ok(new PackageInfoRefreshAllResult(results.Count(r => r.State == PackageInfoState.Stored), results.Count(r => r.State is PackageInfoState.Private or PackageInfoState.SwitchedOff),
            results.Count(r => r.State == PackageInfoState.NotFound), results.Count(r => r.State == PackageInfoState.Unavailable), results));
    }

    [HttpDelete("package-info")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<int>> ClearPackageInfo([FromServices] PackageInfoService info, CancellationToken ct) => Ok(await info.ClearAsync(ct));

    /// <summary>2026-12-08 (gap #7): the public API change of each package the run's sources publish, since the previous import of that source.
    /// Files only; «possible breaking» — whether a consumer uses a removed member is not analysed.</summary>
    [HttpGet("runs/{runId:guid}/api-changes")]
    public async Task<ActionResult<PublicApiChangeReport>> ApiChanges(Guid runId, CancellationToken ct)
    {
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        return Ok(run.SourceScope is { } scope ? await sourceScope.ApiChangesAsync(scope, ct) : new PublicApiChangeReport());
    }

    /// <summary>2026-12-08 «Rule check»: a short summary of what one repository's Renovate rules do with synthetic updates, and the testplan cases
    /// (repo-held REN plans) it gives evidence for. Files only: the stored review and the project's testplans; never Azure DevOps.</summary>
    [HttpGet("runs/{runId:guid}/rule-check")]
    public async Task<ActionResult<RuleCheckReport>> RuleCheck(Guid runId, [FromQuery] string repository, [FromQuery] string? projectKey,
        [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService testplans,
        [FromServices] BirkNext.Api.Services.TestPlanning.PlanAttachmentService attachments, CancellationToken ct)
    {
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        if (run.Repositories.FirstOrDefault(r => r.Repository == repository) is not { } repo) return NotFound();
        ManualTestingOverview? overview = null;
        List<(Guid PlanId, string PlanName, string? DefinitionKey)>? archived = null;
        if (!string.IsNullOrWhiteSpace(projectKey))
        {
            try { overview = await testplans.OverviewAsync(projectKey, ct); archived = await testplans.ArchivedPlansAsync(projectKey, ct); }
            catch (BirkNext.Api.Services.TestPlanning.TestPlanException) { overview = null; }
        }
        return Ok(await WithEvidenceAsync(RenovateRuleCheck.Build(repo, overview, archived: archived), repo, attachments, ct));
    }

    /// <summary>2026-12-08 (#5): per linked case, the latest rule-check answer attached to it (not withdrawn) and whether it was made from these rules.</summary>
    private static async Task<RuleCheckReport> WithEvidenceAsync(RuleCheckReport report, RepositoryDependencyReview repo,
        BirkNext.Api.Services.TestPlanning.PlanAttachmentService attachments, CancellationToken ct)
    {
        if (report.Cases.Count == 0) return report;
        var current = RenovateRuleCheck.EvidenceLabelFor(repo);
        var cases = new List<RuleCheckCase>();
        foreach (var c in report.Cases)
        {
            List<PlanAttachmentInfo> files;
            try { files = await attachments.ListAsync(c.PlanId, PlanAttachmentKinds.Case, c.CaseId, ct); }
            catch (BirkNext.Api.Services.TestPlanning.TestPlanException) { files = []; }
            var latest = files.Where(f => f.WithdrawnAt is null && f.Label?.StartsWith(RenovateRuleCheck.EvidenceLabel, StringComparison.Ordinal) == true)
                .OrderByDescending(f => f.AddedAt).FirstOrDefault();
            var log = files.Where(f => f.WithdrawnAt is null && f.Label?.StartsWith(RenovateLogReader.EvidenceLabel, StringComparison.Ordinal) == true)
                .OrderByDescending(f => f.AddedAt).FirstOrDefault();
            var withRules = latest is null ? c : c with { EvidenceAt = latest.AddedAt, EvidenceCurrent = latest.Label == current };
            cases.Add(log is null ? withRules : withRules with { LogEvidenceAt = log.AddedAt });
        }
        return report with { Cases = cases };
    }

    /// <summary>
    /// 2026-12-08 (#5 attach as evidence): saves the rule-check answer for one linked case as a text file on that case (plan attachment «case»), with
    /// the review, the rules' configuration hash and who attached it. Evidence only: no result is recorded, nothing is sent anywhere.
    /// </summary>
    [HttpPost("runs/{runId:guid}/rule-check/attach")]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<RuleCheckReport>> AttachRuleCheck(Guid runId, [FromBody] RuleCheckAttachRequest request,
        [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService testplans,
        [FromServices] BirkNext.Api.Services.TestPlanning.PlanAttachmentService attachments, CancellationToken ct)
    {
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        if (run.Repositories.FirstOrDefault(r => r.Repository == request.Repository) is not { } repo) return NotFound();
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest("Choose a project first: the case is found in its testplans.");
        ManualTestingOverview overview;
        try { overview = await testplans.OverviewAsync(request.ProjectKey, ct); }
        catch (BirkNext.Api.Services.TestPlanning.TestPlanException e) { return BadRequest(e.Message); }
        var report = RenovateRuleCheck.Build(repo, overview);
        if (report.Cases.FirstOrDefault(c => c.PlanId == request.PlanId && c.CaseId.Equals(request.CaseId, StringComparison.OrdinalIgnoreCase)) is not { } linked
            || report.Findings.FirstOrDefault(f => f.Topic == linked.Topic) is not { } finding)
            return BadRequest("The rule check gives no answer for this case.");
        var now = DateTimeOffset.UtcNow;
        var text = RenovateRuleCheck.EvidenceText(report, linked, finding, repo, run.RunId, run.CompletedAt, now);
        var actor = User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";
        try
        {
            await attachments.AttachAsync(linked.PlanId, PlanAttachmentKinds.Case, linked.CaseId, RenovateRuleCheck.EvidenceLabelFor(repo),
                $"regelsjekk-{linked.CaseId}-{now.ToLocalTime():yyyyMMdd-HHmm}.txt", System.Text.Encoding.UTF8.GetBytes(text), actor, ct);
        }
        catch (BirkNext.Api.Services.TestPlanning.TestPlanException e) { return StatusCode(e.Status, e.Message); }
        return Ok(await WithEvidenceAsync(report, repo, attachments, ct));
    }

    /// <summary>
    /// 2026-12-08 «files only»: attaches what a Renovate log file says for one linked case (run finished, branches and PRs, updates, post-upgrade
    /// tasks) as a text file on the case, with the log's SHA-256. The log is read here again — the browser's reading is not trusted — and is not
    /// stored itself. Evidence only: no result is recorded, nothing is sent anywhere.
    /// </summary>
    [HttpPost("runs/{runId:guid}/rule-check/attach-log")]
    [RequestSizeLimit(RenovateLogReader.MaxBytes * 2 + 64 * 1024)]
    [Microsoft.AspNetCore.Authorization.Authorize(Policy = BirkNext.Api.Services.ActiveEventTesting.BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public async Task<ActionResult<RuleCheckReport>> AttachRenovateLog(Guid runId, [FromBody] RenovateLogAttachRequest request,
        [FromServices] BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService testplans,
        [FromServices] BirkNext.Api.Services.TestPlanning.PlanAttachmentService attachments, CancellationToken ct)
    {
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        if (run.Repositories.FirstOrDefault(r => r.Repository == request.Repository) is not { } repo) return NotFound();
        if (string.IsNullOrWhiteSpace(request.ProjectKey)) return BadRequest("Choose a project first: the case is found in its testplans.");
        if (string.IsNullOrEmpty(request.Log) || System.Text.Encoding.UTF8.GetByteCount(request.Log) > RenovateLogReader.MaxBytes)
            return BadRequest($"Choose a Renovate log of at most {RenovateLogReader.MaxBytes / (1024 * 1024)} MB.");
        var log = RenovateLogReader.Read(request.Log);
        if (log.Format == RenovateLogFormat.NotRenovate) return BadRequest("This file is not a Renovate log: no Renovate messages were found in it.");
        ManualTestingOverview overview;
        try { overview = await testplans.OverviewAsync(request.ProjectKey, ct); }
        catch (BirkNext.Api.Services.TestPlanning.TestPlanException e) { return BadRequest(e.Message); }
        var report = RenovateRuleCheck.Build(repo, overview);
        if (report.Cases.FirstOrDefault(c => c.PlanId == request.PlanId && c.CaseId.Equals(request.CaseId, StringComparison.OrdinalIgnoreCase)) is not { } linked
            || RenovateLogReader.FactFor(log, linked.Topic) is not { } fact)
            return BadRequest("The log gives no facts for this case.");
        var now = DateTimeOffset.UtcNow;
        var sha = RenovateLogReader.Sha256(request.Log);
        var text = RenovateLogReader.EvidenceText(log, fact, linked, request.FileName, sha, now);
        var actor = User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name } ? name : "Local user (this PC)";
        try
        {
            await attachments.AttachAsync(linked.PlanId, PlanAttachmentKinds.Case, linked.CaseId, RenovateLogReader.EvidenceLabelFor(request.Log),
                $"renovate-logg-{linked.CaseId}-{now.ToLocalTime():yyyyMMdd-HHmm}.txt", System.Text.Encoding.UTF8.GetBytes(text), actor, ct);
        }
        catch (BirkNext.Api.Services.TestPlanning.TestPlanException e) { return StatusCode(e.Status, e.Message); }
        return Ok(await WithEvidenceAsync(report, repo, attachments, ct));
    }

    /// <summary>2026-12-08 «Rule check»: every synthetic scenario (patch, minor, major, prerelease, digest) for ONE declared dependency the tester picks,
    /// against the run's stored config. Nothing is looked up.</summary>
    [HttpGet("runs/{runId:guid}/rule-check/package")]
    public async Task<ActionResult<List<PolicySimulation>>> RuleCheckPackage(Guid runId, [FromQuery] string repository, [FromQuery] string package, [FromQuery] string? file, CancellationToken ct)
    {
        if (await reviews.GetAsync(runId, ct) is not { } run) return NotFound();
        if (run.Repositories.FirstOrDefault(r => r.Repository == repository) is not { } repo) return NotFound();
        if (repo.NormalizedConfig is null) return BadRequest("This repository has no parsed Renovate configuration to check against.");
        var dep = repo.Dependencies.FirstOrDefault(d => string.Equals(d.PackageName, package, StringComparison.OrdinalIgnoreCase) && (file is null || d.OwnerFile == file));
        if (dep is null) return NotFound();
        var config = System.Text.Json.Nodes.JsonNode.Parse(repo.NormalizedConfig) as System.Text.Json.Nodes.JsonObject ?? [];
        return Ok(new RenovatePolicyEvaluator(config, repo.UnresolvedPresets).SimulateAll(dep));
    }

    [HttpPost("simulate")]
    public async Task<ActionResult<PolicySimulation>> Simulate([FromBody] PolicySimulationRequest request, CancellationToken ct)
    {
        var (simulation, error) = await reviews.SimulateAsync(request, ct);
        return error is not null ? BadRequest(error) : Ok(simulation);
    }
    // ── Dependency inventories and source-free health review ─────────────────────────────────────────────────────────

    [HttpGet("inventories")]
    public async Task<ActionResult<IReadOnlyList<InventorySummary>>> Inventories(CancellationToken ct) => Ok(await health.InventoriesAsync(ct));

    /// <summary>Upload an SBOM (CycloneDX JSON/XML, SPDX JSON) or a NuGet packages.lock.json; stored as an inventory only when valid.</summary>
    [HttpPost("inventories/import")]
    [RequestSizeLimit(InventorySources.MaxDocumentBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = InventorySources.MaxDocumentBytes + 1024 * 1024)]
    public async Task<ActionResult<InventoryImportResult>> Import(CancellationToken ct)
    {
        if (!Request.HasFormContentType) return BadRequest("Upload the document as multipart form data.");
        var form = await Request.ReadFormAsync(ct);
        if (form.Files.Count != 1) return BadRequest("Upload exactly one SBOM or lock file.");
        var file = form.Files[0];
        if (file.Length > InventorySources.MaxDocumentBytes) return BadRequest($"{file.FileName} is larger than the upload limit.");
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var role = Enum.TryParse<SbomRole>(form["role"].ToString(), out var r) ? r : SbomRole.BuildArtifact;
        var result = await health.ImportAsync(file.FileName, buffer.ToArray(), role, form["environment"].ToString(), form["name"].ToString(), ct);
        return result.Inventory is null ? UnprocessableEntity(result) : Ok(result);
    }

    [HttpPost("inventories/deployed")]
    public async Task<ActionResult<InventoryImportResult>> CaptureDeployed([FromBody] DeployedCaptureRequest request, CancellationToken ct)
    {
        var result = await health.CaptureDeployedAsync(request, ct);
        return result.Inventory is null ? UnprocessableEntity(result) : Ok(result);
    }

    [HttpPost("health")]
    public async Task<ActionResult<DependencyHealthRun>> RunHealth([FromBody] DependencyHealthRequest request, CancellationToken ct)
    {
        var (run, error) = await health.RunAsync(request, ct);
        return error is not null ? BadRequest(error) : Ok(run);
    }

    [HttpGet("health")]
    public async Task<ActionResult<IReadOnlyList<DependencyHealthRunSummary>>> HealthHistory(CancellationToken ct) => Ok(await health.HistoryAsync(ct));

    /// <summary>A stored run exactly as recorded; no registry or advisory source is queried.</summary>
    [HttpGet("health/{runId:guid}")]
    public async Task<ActionResult<DependencyHealthRun>> GetHealth(Guid runId, CancellationToken ct) =>
        await health.GetAsync(runId, ct) is { } run ? Ok(run) : NotFound();

    /// <summary>Re-collects current evidence for the same inventory and options as a NEW run; the earlier run is not changed.</summary>
    [HttpPost("health/{runId:guid}/refresh")]
    public async Task<ActionResult<DependencyHealthRun>> RefreshHealth(Guid runId, CancellationToken ct)
    {
        var (run, error) = await health.RefreshAsync(runId, ct);
        return error is not null ? BadRequest(error) : Ok(run);
    }
}
