using System.Security.Cryptography;
using System.Text;
using BirkNext.DataQuality;
using BirkNext.TestPlanning;
using R = BirkNext.Api.Services.DataQuality.ReferenceCalculator;

namespace BirkNext.Api.Services.DataQuality;

/// <summary>
/// Runs one read-only data-quality audit (System Settings → Data Quality, 2026-11-27). The stages are kept apart:
/// <list type="number">
/// <item>Source → stored: stored document text, read again by <see cref="ReferenceSpecParser"/>, against the stored parse.</item>
/// <item>Stored → API: <see cref="ReferenceCalculator"/> (independent) against the production overview API.</item>
/// <item>API → UI: expected figures for the browser, which computes the production values from the same API response.</item>
/// </list>
/// Nothing in the business domain is written. A change of the data during the run makes it INCONCLUSIVE (never PASS).
/// </summary>
public sealed class DataQualityEngine(Func<string, bool, CancellationToken, Task<DataQualitySnapshot>> read, Func<string, CancellationToken, Task<string>> marker,
    Func<string, CancellationToken, Task<ManualTestingOverview>> overview,
    Func<string, CancellationToken, Task<BirkNext.Specifications.OpenSpecReconciliationReport?>>? openSpec = null)
{
    public const int MaxRecordsPerCheck = 200;
    /// <summary>Testoversikt's key for scenarios without a priority (a production key, kept as is; the figure's name says «not prioritized»).</summary>
    private const string NotPrioritized = "Ikke prioritert";

    public DataQualityEngine(DataQualitySnapshotReader reader, Func<string, CancellationToken, Task<ManualTestingOverview>> overview,
        Func<string, CancellationToken, Task<BirkNext.Specifications.OpenSpecReconciliationReport?>>? openSpec = null)
        : this(reader.ReadAsync, reader.MarkerAsync, overview, openSpec) { }

    public async Task<DataQualityReport> RunAsync(string runId, string projectKey, IReadOnlyCollection<DataQualityCategory> categories, Action<DataQualityProgress> progress, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        var checks = new List<DataQualityCheck>(); var phases = new List<string>(); var skipped = new List<string>(); var followUps = new List<string>();
        void Phase(string name) => progress(new DataQualityProgress { Phase = name, ChecksCompleted = checks.Count, ChecksFailed = checks.Count(c => c.Status == DataQualityStatus.Fail), PhasesDone = [.. phases] });
        void Done(string name) { phases.Add(name); Phase(name); }

        Phase("Reading a consistent snapshot (read-only)");
        var snapshot = await read(projectKey, categories.Contains(DataQualityCategory.SourceImport), ct);
        var expected = R.Calculate(snapshot);
        var baseline = Baseline(snapshot, expected);
        Done("Snapshot read");
        checks.Add(BaselineCheck(snapshot, expected, baseline));

        // OpenSpec (2026-11-27): the reference rules below are Spec Kit's (stories + numbers, FR ids, <module>/specs). For a catalog the OpenSpec route
        // produced they would report false differences, so the OpenSpec reconciliation (its own independent reference scan) replaces them — said in
        // the report, never silently. A Spec Kit catalog (or no OpenSpec reader) runs exactly as before.
        BirkNext.Specifications.OpenSpecReconciliationReport? os = null;
        if (openSpec is not null)
        {
            try { os = await openSpec(projectKey, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                checks.Add(Check("openspec.format", DataQualityCategory.SourceImport, DataQualityStage.SourceToStored, "Specification format", projectKey, "", null, null,
                    DataQualityStatus.NotVerified, DataQualityCause.SourceUnavailable, $"The specification format could not be read ({ex.GetType().Name}); the checks below use the Spec Kit rules."));
            }
        }
        var openSpecCatalog = os is { CatalogFormat: BirkNext.Specifications.SpecificationFormat.OpenSpec or BirkNext.Specifications.SpecificationFormat.Mixed };
        if (openSpecCatalog)
        {
            Phase("OpenSpec reconciliation");
            checks.AddRange(OpenSpecChecks(os!, projectKey));
            skipped.Add("The Spec Kit reference checks (source and import, requirement identities, dashboard figures) do not apply to an OpenSpec catalog; the OpenSpec reconciliation replaces them.");
            Done("OpenSpec reconciliation");
        }

        List<IdentityDryRunRow> identities = [];
        if (!openSpecCatalog && categories.Contains(DataQualityCategory.SourceImport))
        {
            ct.ThrowIfCancellationRequested();
            Phase("Source and import");
            checks.AddRange(SourceChecks(snapshot, expected));
            Done("Source and import");
        }
        if (!openSpecCatalog && categories.Contains(DataQualityCategory.RequirementIdentity))
        {
            ct.ThrowIfCancellationRequested();
            Phase("Requirement identities (dry run, writes nothing)");
            var dry = IdentityDryRun.Run(snapshot, expected);
            identities = dry.Rows;
            checks.AddRange(IdentityChecks(dry, expected));
            Done("Requirement identities");
        }
        List<DataQualityKpiExpectation> kpis = [];
        if (!openSpecCatalog && categories.Contains(DataQualityCategory.Dashboard))
        {
            ct.ThrowIfCancellationRequested();
            Phase("Dashboard: stored data → API");
            ManualTestingOverview? api = null;
            try { api = await overview(projectKey, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                checks.Add(Check("dashboard.api", DataQualityCategory.Dashboard, DataQualityStage.StoredToApi, "Overview API", "Project", "", null, null, DataQualityStatus.NotVerified,
                    DataQualityCause.None, $"The overview API could not be read ({ex.GetType().Name}); the dashboard figures were not checked."));
            }
            if (api is not null)
            {
                checks.AddRange(DashboardChecks(expected, api));
                kpis = Kpis(expected, api);
            }
            else skipped.Add("Dashboard: API → display was not checked because the overview API did not respond.");
            Done("Dashboard");
        }

        var after = await marker(projectKey, ct);
        var consistent = after == snapshot.Marker;
        if (!consistent)
        {
            checks = [.. checks.Select(c => c.Status == DataQualityStatus.Pass ? c with { Status = DataQualityStatus.Inconclusive, Cause = DataQualityCause.ConcurrentChange,
                Explanation = c.Explanation + " The data changed while the check was running; the result cannot count as passed." } : c)];
            followUps.Add("Run the check again when nobody is changing the project.");
        }
        if (!categories.Contains(DataQualityCategory.RequirementIdentity)) skipped.Add("Requirement identities were not selected.");
        if (!categories.Contains(DataQualityCategory.SourceImport)) skipped.Add("Source and import was not selected.");
        if (!categories.Contains(DataQualityCategory.Dashboard)) skipped.Add("Dashboard figures were not selected.");
        followUps.AddRange(FollowUps(checks));
        return new DataQualityReport
        {
            RunId = runId, ProjectKey = projectKey, Baseline = baseline, SnapshotMarker = Sha(snapshot.Marker), Consistent = consistent, StartedAt = started, FinishedAt = DateTimeOffset.UtcNow,
            Categories = [.. categories], Checks = checks, Identities = identities, Kpis = kpis, Skipped = skipped, FollowUps = followUps,
        };
    }

    // ---- OpenSpec ----

    /// <summary>The OpenSpec reconciliation's checks as Data Quality checks (status mapped one to one; NOT VERIFIED stays NOT VERIFIED).</summary>
    internal static IEnumerable<DataQualityCheck> OpenSpecChecks(BirkNext.Specifications.OpenSpecReconciliationReport report, string projectKey)
    {
        yield return Check("openspec.format", DataQualityCategory.SourceImport, DataQualityStage.SourceToStored, "Specification format", projectKey,
            "The catalog was produced by the OpenSpec route (fingerprint «os1-…»); current baseline = openspec/specs.", "OpenSpec", "OpenSpec",
            DataQualityStatus.Pass, DataQualityCause.None, $"OpenSpec catalog, revision {report.CatalogRevision?.ToString() ?? "–"}. Proposals and archive are counted separately.");
        foreach (var c in report.Checks)
        {
            var (category, stage) = c.Id switch
            {
                var id when id.StartsWith("D04") => (DataQualityCategory.RequirementIdentity, DataQualityStage.Identity),
                var id when id.StartsWith("D07") || id.StartsWith("D08") => (DataQualityCategory.Dashboard, DataQualityStage.StoredToApi),
                _ => (DataQualityCategory.SourceImport, DataQualityStage.SourceToStored),
            };
            var status = c.Status switch
            {
                BirkNext.Specifications.ReconciliationStatus.Pass => DataQualityStatus.Pass,
                BirkNext.Specifications.ReconciliationStatus.Fail => DataQualityStatus.Fail,
                _ => DataQualityStatus.NotVerified,
            };
            var cause = status switch
            {
                DataQualityStatus.Pass => DataQualityCause.None,
                DataQualityStatus.Fail => category == DataQualityCategory.RequirementIdentity ? DataQualityCause.AmbiguousIdentity
                    : category == DataQualityCategory.Dashboard ? DataQualityCause.IncorrectAggregation : DataQualityCause.IncorrectImport,
                _ => c.Id == "S00" ? DataQualityCause.UnsupportedSource : DataQualityCause.SourceUnavailable,
            };
            yield return Check("openspec." + c.Id, category, stage, c.Title, projectKey, c.Detail, c.Expected, c.Observed, status, cause, c.Detail);
        }
    }

    // ---- baseline ----

    private static DataQualityBaseline Baseline(DataQualitySnapshot s, R.Expected e) => e.Baseline is { } b
        ? new DataQualityBaseline
        {
            CatalogId = b.Id, CatalogProjectKey = b.ProjectKey, Revision = b.Revision, ArchiveSha256 = b.ArchiveSha256, CapturedAt = b.CapturedAt,
            Documents = DataQualitySnapshotReader.Documents(b.DocumentsJson).Count, Application = s.Application,
            Label = $"{b.ProjectKey} · revision {b.Revision} · {b.CapturedAt:yyyy-MM-dd HH:mm}{(b.ArchiveSha256 is { Length: >= 12 } sha ? $" · archive {sha[..12]}" : "")}",
        }
        : new DataQualityBaseline { Application = s.Application, Label = "No specification catalog" };

    private static DataQualityCheck BaselineCheck(DataQualitySnapshot s, R.Expected e, DataQualityBaseline b)
    {
        if (e.Baseline is null)
            return Check("baseline", DataQualityCategory.Dashboard, DataQualityStage.SourceToStored, "Source baseline", s.ProjectKey, R.Contracts["baseline"], null, null,
                DataQualityStatus.NotVerified, DataQualityCause.SourceUnavailable, "The project has no specification catalog with a stored parse. Scenarios cannot be checked.");
        var newer = s.ApplicationCatalogs.Where(c => c.CapturedAt > e.Baseline.CapturedAt && c.EvidenceJson is not null).OrderByDescending(c => c.CapturedAt).ToList();
        return newer.Count == 0
            ? Check("baseline", DataQualityCategory.Dashboard, DataQualityStage.SourceToStored, "Source baseline", s.ProjectKey, R.Contracts["baseline"], b.Label, b.Label,
                DataQualityStatus.Pass, DataQualityCause.None, s.Application is null ? "No application is registered; newer imports cannot be compared." : "No newer import of the same application.")
            : Check("baseline", DataQualityCategory.Dashboard, DataQualityStage.SourceToStored, "Source baseline", s.ProjectKey, R.Contracts["baseline"], newer[0].ProjectKey, b.Label,
                DataQualityStatus.Warning, DataQualityCause.StaleData,
                $"This project's dashboard is built on the catalog from {e.Baseline.CapturedAt:yyyy-MM-dd HH:mm}, but {newer.Count} newer import(s) of the same application exist. Choose the newest import as the project to see the current source.",
                [.. newer.Select(n => new DataQualityRecord("Newer baseline", n.ProjectKey, null, $"revision {n.Revision} · {n.CapturedAt:yyyy-MM-dd HH:mm}"))]);
    }

    // ---- source → stored ----

    private static IEnumerable<DataQualityCheck> SourceChecks(DataQualitySnapshot s, R.Expected e)
    {
        const DataQualityCategory C = DataQualityCategory.SourceImport; const DataQualityStage St = DataQualityStage.SourceToStored;
        yield return Check("source.archive", C, St, "Original archive", s.ProjectKey, "The archive's bytes compared with the import.", null, null, DataQualityStatus.NotVerified,
            DataQualityCause.SourceUnavailable, "SOURCE UNAVAILABLE: BirkNext does not keep the uploaded archive after the import (only the document text per content hash). The archive level was not checked.");
        if (e.Baseline is null) yield break;
        var docs = DataQualitySnapshotReader.Documents(e.Baseline.DocumentsJson);
        var missing = new List<DataQualityRecord>(); var tampered = new List<DataQualityRecord>();
        var scen = new List<DataQualityRecord>(); var req = new List<DataQualityRecord>(); var reqOnly = new List<DataQualityRecord>(); var outside = new List<DataQualityRecord>(); var withdrawn = new List<DataQualityRecord>();
        int compared = 0, refScenarios = 0, storedScenarios = 0;
        foreach (var (path, sha) in docs)
        {
            var spec = e.Specs.FirstOrDefault(x => x.Path == path.Replace('\\', '/'));
            if (spec is null) continue; // a supporting document without a stored parse (plan.md, research.md …)
            if (!s.Bodies.TryGetValue(sha, out var text)) { missing.Add(new("Source text missing", path, path, $"sha256 {Short(sha)} is not in the document store")); continue; }
            if (!string.Equals(Sha(text), sha, StringComparison.OrdinalIgnoreCase)) { tampered.Add(new("Hash differs", path, path, $"stored {Short(sha)}, content {Short(Sha(text))}")); continue; }
            compared++;
            var reading = ReferenceSpecParser.Read(text);
            refScenarios += reading.Scenarios.Count; storedScenarios += spec.Acceptance.Count;
            if (reading.Scenarios.Count != spec.Acceptance.Count)
                scen.Add(new("Difference", path, path, $"reference {reading.Scenarios.Count}, stored {spec.Acceptance.Count}"));
            var storedReq = e.Specs.First(x => x.Path == spec.Path);
            var refIds = reading.Requirements.ToHashSet(StringComparer.Ordinal);
            var storedIds = StoredRequirementIds(e.Baseline.EvidenceJson!, spec.Path).Select(ReferenceSpecParser.NormalizeRequirementId).ToHashSet(StringComparer.Ordinal);
            foreach (var id in refIds.Except(storedIds)) req.Add(new("Missing in stored parse", $"{path}#{id}", path, id));
            foreach (var id in storedIds.Except(refIds)) req.Add(new("Only in stored parse", $"{path}#{id}", path, id));
            var storedOnly = storedReq.RequirementOnly.Select(ReferenceSpecParser.NormalizeRequirementId).ToHashSet(StringComparer.Ordinal);
            if (!storedOnly.SetEquals(reading.RequirementsWithoutScenario))
                reqOnly.Add(new("Difference", path, path, $"reference {reading.RequirementsWithoutScenario.Count}, stored {storedOnly.Count}"));
            if (reading.GivenOutsideAcceptance > 0) outside.Add(new("Given outside acceptance scenarios", path, path, $"{reading.GivenOutsideAcceptance} line(s) — not counted as scenarios"));
            if (reading.WithdrawnScenarios > 0) withdrawn.Add(new("Withdrawn", path, path, $"{reading.WithdrawnScenarios} scenario(s) under a removed user story"));
        }
        var specDocs = docs.Count(d => e.Specs.Any(x => x.Path == d.Path.Replace('\\', '/')));
        yield return missing.Count == 0
            ? Check("source.text", C, St, "Source text available", s.ProjectKey, "Every specification in the baseline has stored text with the SHA-256 the catalog states.", specDocs.ToString(), compared.ToString(),
                tampered.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, tampered.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectImport,
                tampered.Count == 0 ? "All source text exists and matches the catalog's hash." : "Stored text does not match the catalog's hash.", tampered)
            : Check("source.text", C, St, "Source text available", s.ProjectKey, "Every specification in the baseline has stored text with the SHA-256 the catalog states.", specDocs.ToString(), compared.ToString(),
                DataQualityStatus.NotVerified, DataQualityCause.SourceUnavailable, $"SOURCE UNAVAILABLE for {missing.Count} document(s): they were not checked against the import.", [.. missing, .. tampered]);
        if (compared == 0) yield break;
        const string ruleNote = " The reference reader has its own, simpler rules; a difference is shown with both figures and is not in itself proof of an incorrect import.";
        yield return Check("source.scenarios", C, St, "Acceptance scenarios in the source", $"{compared} document(s)", "Numbered items with Given in an «Acceptance Scenarios» block under a user story (reference rule).",
            refScenarios.ToString(), storedScenarios.ToString(), scen.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning,
            scen.Count == 0 ? DataQualityCause.None : DataQualityCause.ParserRuleDifference, (scen.Count == 0 ? "The reference reader finds as many scenarios as the import." : $"{scen.Count} document(s) differ.") + ruleNote, scen);
        yield return Check("source.requirements", C, St, "Requirement IDs in the source", $"{compared} document(s)", "List items that start with a bold requirement ID (- **FR-001**), normalized.", null, null,
            req.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, req.Count == 0 ? DataQualityCause.None : DataQualityCause.ParserRuleDifference,
            (req.Count == 0 ? "The same requirement IDs in the source and in the stored parse." : $"{req.Count} requirement IDs are in only one of the readings.") + ruleNote, req);
        yield return Check("source.requirementOnly", C, St, "Requirements without a scenario", $"{compared} document(s)", R.Contracts["spec.requirementOnly"], null, null,
            reqOnly.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, reqOnly.Count == 0 ? DataQualityCause.None : DataQualityCause.ParserRuleDifference,
            (reqOnly.Count == 0 ? "The same requirements without a scenario in both readings." : $"{reqOnly.Count} document(s) differ.") + ruleNote, reqOnly);
        yield return Check("source.givenOutside", C, St, "Given markers outside acceptance scenarios", $"{compared} document(s)", "Given lines in Edge Cases, notes and similar are not scenarios.",
            outside.Count.ToString(), null, DataQualityStatus.Pass, DataQualityCause.None,
            outside.Count == 0 ? "No Given markers outside acceptance blocks." : "These lines are not counted as scenarios (information, not a difference).", [.. outside, .. withdrawn]);
    }

    private static List<string> StoredRequirementIds(string evidenceJson, string path)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(evidenceJson);
        foreach (var item in doc.RootElement.EnumerateArray())
            if ((DataQualitySnapshotReader.Str(item, "path") ?? "").Replace('\\', '/') == path && item.TryGetProperty("evidence", out var ev))
                return [.. R.Array(ev, "requirements").Select(r => DataQualitySnapshotReader.Str(r, "id")).OfType<string>().Distinct(StringComparer.Ordinal)];
        return [];
    }

    // ---- identity ----

    private static IEnumerable<DataQualityCheck> IdentityChecks(IdentityDryRun.Result dry, R.Expected e)
    {
        const DataQualityCategory C = DataQualityCategory.RequirementIdentity; const DataQualityStage St = DataQualityStage.Identity;
        yield return Check("identity.displayIds", C, St, "Same display ID in several specifications", "The baseline", "A display ID (FR-001 …) is never an identity; a requirement is identified by specification + ID.",
            dry.RepeatedDisplayIds.Count.ToString(), null, DataQualityStatus.Pass, DataQualityCause.None,
            dry.RepeatedDisplayIds.Count == 0 ? "No requirement ID is repeated." : $"{dry.RepeatedDisplayIds.Count} requirement IDs appear in several specifications (information; the path keeps them apart).",
            [.. dry.RepeatedDisplayIds.Select(kv => new DataQualityRecord("Repeated ID", kv.Key, null, string.Join(", ", kv.Value)))]);
        yield return Check("identity.sharedV1", C, St, "Shared v1 source identities", "The baseline", "v1 = hash(«requirement:{module}|{id}») without a file path: requirements with the same ID in several documents of the same module get one identity.",
            dry.SharedV1.Count.ToString(), "0", dry.SharedV1.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, dry.SharedV1.Count == 0 ? DataQualityCause.None : DataQualityCause.AmbiguousIdentity,
            dry.SharedV1.Count == 0 ? "No v1 identity is shared by several documents." : $"{dry.SharedV1.Count} v1 identities are shared by several documents (up to {dry.SharedV1.Values.Max(v => v.Count)}). v2 would tell them apart.",
            [.. dry.SharedV1.Select(kv => new DataQualityRecord("Shared v1", kv.Key, null, string.Join(", ", kv.Value)))]);
        var ambiguous = dry.Rows.Where(r => r.Resolution == IdentityResolution.Ambiguous).ToList();
        yield return Check("identity.ambiguous", C, St, "Ambiguous relations", "Stored test cases, test plan items, readiness decisions, executions",
            "A relation to a shared v1 identity is decided only by the relation's own specification path; without a path it is ambiguous and is never resolved automatically.",
            "0", ambiguous.Count.ToString(), ambiguous.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, ambiguous.Count == 0 ? DataQualityCause.None : DataQualityCause.AmbiguousIdentity,
            ambiguous.Count == 0 ? "No stored relation is ambiguous." : $"{ambiguous.Count} requirement(s) have relations that cannot be decided without a person. They are not shown as verified coverage.",
            [.. ambiguous.Select(r => new DataQualityRecord("Needs review", r.V1, r.SpecificationPath, $"{r.RequirementId}: {r.TestCases.Count} test case(s), {r.PlanItems.Count} test plan item(s), {r.Executions.Count} execution(s)"))]);
        var unresolved = dry.Rows.Where(r => r.Resolution == IdentityResolution.Unresolved).ToList();
        yield return Check("identity.unresolved", C, St, "Relations without a requirement in the baseline", "Stored relations", "A stored relation to a requirement identity that no specification in the baseline has.",
            "0", unresolved.Count.ToString(), unresolved.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, unresolved.Count == 0 ? DataQualityCause.None : DataQualityCause.AmbiguousIdentity,
            unresolved.Count == 0 ? "Every stored requirement relation finds its requirement in the baseline." : $"{unresolved.Count} v1 identity(ies) are not in the baseline.",
            [.. unresolved.Select(r => new DataQualityRecord("Unresolved", r.V1, r.SpecificationPath, string.Join("; ", r.TestCases.Concat(r.PlanItems).Take(5))))]);
        yield return Check("identity.v1Variants", C, St, "Same requirement with several v1 identities", "The baseline and stored discoveries",
            "v1 contains the module selection at the time the requirement was read: the same requirement can get a different identity in the import and in the browser.", null, dry.V1Variants.Count.ToString(),
            dry.V1Variants.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, dry.V1Variants.Count == 0 ? DataQualityCause.None : DataQualityCause.AmbiguousIdentity,
            dry.V1Variants.Count == 0 ? "No requirement has been seen under more than one v1 identity." : $"{dry.V1Variants.Count} requirement(s) have been seen under several v1 identities.",
            [.. dry.V1Variants.Select(v => new DataQualityRecord("v1 variant", v))]);
        yield return Check("identity.relocations", C, St, "Possibly moved requirements", "Previous and current catalog revision", "Same ID and same requirement text under another path. Never relinked automatically.",
            null, dry.Relocations.Count.ToString(), dry.Relocations.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, dry.Relocations.Count == 0 ? DataQualityCause.None : DataQualityCause.AmbiguousIdentity,
            dry.Relocations.Count == 0 ? "No requirement appears to have moved between the revisions." : "These requirements appear to have moved; v2 would give them a new identity, so a person must confirm them.",
            [.. dry.Relocations.Select(v => new DataQualityRecord("Moved?", v))]);
        var pathless = e.Cases.Where(c => c.Identity is not null && string.IsNullOrWhiteSpace(c.SpecificationPath)).ToList();
        yield return Check("identity.coveredKeys", C, St, "Coverage keys without a specification", "Active test cases", R.Contracts["metric.covered"], "0", pathless.Count.ToString(),
            pathless.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, pathless.Count == 0 ? DataQualityCause.None : DataQualityCause.AmbiguousIdentity,
            pathless.Count == 0 ? "Every test case with a source identity has a specification path." : $"{pathless.Count} test case(s) have no specification path: they cover no row (undercounts, never overcounts).",
            [.. pathless.Select(c => new DataQualityRecord("No path", c.CaseId, null, $"{c.PlanName} · {c.Identity}"))]);
        yield return Check("identity.identity1", C, St, "identity/1 confirmations (canonical interpretation)", "The project", "A confirmed identity/1 applies to one project-wide requirement ID and so to every document with that ID.",
            null, null, DataQualityStatus.NotVerified, DataQualityCause.None, "Not checked in this version: identity/1 decisions are kept in the canonical interpretation's store and are not read here.");
    }

    // ---- stored → API ----

    private static IEnumerable<DataQualityCheck> DashboardChecks(R.Expected e, ManualTestingOverview api)
    {
        const DataQualityCategory C = DataQualityCategory.Dashboard; const DataQualityStage St = DataQualityStage.StoredToApi;
        var apiSpecs = api.Specifications.Where(x => !x.Scenarios.All(sc => sc.Standalone) || x.Scenarios.Count == 0).ToDictionary(x => x.Path.Replace('\\', '/'), x => x, StringComparer.Ordinal);
        var missingSpecs = e.Specs.Where(x => !apiSpecs.ContainsKey(x.Path)).Select(x => new DataQualityRecord("Missing in API", x.Path, x.Path)).ToList();
        var extraSpecs = apiSpecs.Keys.Where(p => e.Specs.All(x => x.Path != p)).Select(p => new DataQualityRecord("Only in API", p, p)).ToList();
        yield return Check("dashboard.specifications", C, St, "Specifications", "Project", R.Contracts["baseline"], e.Specs.Count.ToString(), apiSpecs.Count.ToString(),
            missingSpecs.Count + extraSpecs.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, missingSpecs.Count + extraSpecs.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            missingSpecs.Count + extraSpecs.Count == 0 ? "The same specifications in the reference and the API." : "The specifications in the API differ from the catalog.", [.. missingSpecs, .. extraSpecs]);

        var acc = new List<DataQualityRecord>(); var reqs = new List<DataQualityRecord>(); var dup = new List<DataQualityRecord>(); var modules = new List<DataQualityRecord>();
        int refAcc = 0, apiAcc = 0, refReq = 0, apiReq = 0;
        foreach (var spec in e.Specs)
        {
            refAcc += spec.Acceptance.Count; refReq += spec.RequirementOnly.Count;
            foreach (var d in spec.DuplicateKeys) dup.Add(new("Duplicate identity", $"{spec.Path}#{d}", spec.Path, "two stored scenarios have the same story and number"));
            if (!apiSpecs.TryGetValue(spec.Path, out var a)) continue;
            // Scenarios under a user story are compared by story + number; scenarios without one (e.g. «Scenario N:» headings) have no shared key
            // between the stored parse and the API, so they are compared by count only.
            var apiAccAll = a.Scenarios.Where(sc => !sc.RequirementOnly && !sc.Standalone).ToList();
            apiAcc += apiAccAll.Count;
            var apiAccKeys = apiAccAll.Where(sc => sc.StoryKey is not null && sc.Number is not null).Select(sc => $"{sc.StoryKey}#{sc.Number}").ToList();
            var refKeys = spec.Acceptance.Where(x => x.StoryKey is not null && x.Number is not null).Select(x => x.Key).ToList();
            var refLoose = spec.Acceptance.Count - refKeys.Count; var apiLoose = apiAccAll.Count - apiAccKeys.Count;
            if (refLoose != apiLoose) acc.Add(new("Count without a user story", spec.Path, spec.Path, $"reference {refLoose}, API {apiLoose}"));
            foreach (var k in refKeys.Except(apiAccKeys, StringComparer.Ordinal)) acc.Add(new("Missing in API", $"{spec.Path}#{k}", spec.Path, spec.Acceptance.First(x => x.Key == k).Title));
            foreach (var k in apiAccKeys.Except(refKeys, StringComparer.Ordinal)) acc.Add(new("Only in API", $"{spec.Path}#{k}", spec.Path));
            if (refKeys.Count != apiAccKeys.Count && refKeys.ToHashSet().SetEquals(apiAccKeys)) acc.Add(new("Count differs", spec.Path, spec.Path, $"reference {refKeys.Count}, API {apiAccKeys.Count} (same keys)"));
            var apiReqIds = a.Scenarios.Where(sc => sc.RequirementOnly).Select(sc => sc.Title.Split(':')[0].Trim()).ToList();
            apiReq += apiReqIds.Count;
            foreach (var id in spec.RequirementOnly.Except(apiReqIds, StringComparer.Ordinal)) reqs.Add(new("Missing in API", $"{spec.Path}#{id}", spec.Path, id));
            foreach (var id in apiReqIds.Except(spec.RequirementOnly, StringComparer.Ordinal)) reqs.Add(new("Only in API", $"{spec.Path}#{id}", spec.Path, id));
            if (!string.Equals(a.Module, spec.Module, StringComparison.Ordinal)) modules.Add(new("Different module", spec.Path, spec.Path, $"reference «{spec.Module}», API «{a.Module}»"));
        }
        var accStatus = acc.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail;
        yield return Check("dashboard.acceptance", C, St, "Acceptance scenarios", "Project", R.Contracts["spec.acceptance"], refAcc.ToString(), apiAcc.ToString(), accStatus,
            acc.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            acc.Count == 0 ? "Every stored acceptance scenario is in the API, and no others." : $"{acc.Count} difference(s) between stored scenarios and the API.", [.. acc, .. dup]);
        yield return Check("dashboard.requirementOnly", C, St, "Requirements without a scenario", "Project", R.Contracts["spec.requirementOnly"], refReq.ToString(), apiReq.ToString(),
            reqs.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, reqs.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            reqs.Count == 0 ? "The same requirements without a scenario in the reference and the API." : $"{reqs.Count} difference(s).", reqs);
        yield return Check("dashboard.modules", C, St, "Module assignment", "Project", R.Contracts["module.rule"], null, null,
            modules.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Warning, modules.Count == 0 ? DataQualityCause.None : DataQualityCause.ParserRuleDifference,
            modules.Count == 0 ? "The reference's module rule gives the same module for every specification." : $"{modules.Count} specification(s) get a different module. The reference's rule is simpler (no nested modules); check the path.", modules);

        var apiDocumented = api.Specifications.SelectMany(x => x.Scenarios.Where(sc => sc.Standalone).Select(sc => sc.Identity)).ToHashSet(StringComparer.Ordinal);
        var refDocumented = e.DocumentedTests.Select(d => d.Identity).ToHashSet(StringComparer.Ordinal);
        var docDiff = refDocumented.Except(apiDocumented).Select(i => new DataQualityRecord("Missing in API", i, e.DocumentedTests.First(d => d.Identity == i).Path, e.DocumentedTests.First(d => d.Identity == i).Title))
            .Concat(apiDocumented.Except(refDocumented).Select(i => new DataQualityRecord("Only in API", i))).ToList();
        yield return Check("dashboard.documented", C, St, "Documented tests", "Project", R.Contracts["documented"], refDocumented.Count.ToString(), apiDocumented.Count.ToString(),
            docDiff.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, docDiff.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            docDiff.Count == 0 ? "The same documented tests." : $"{docDiff.Count} difference(s).", docDiff);

        var apiCases = api.Cases.Select(c => (c.PlanId, c.CaseId)).ToHashSet();
        var refCases = e.Cases.Select(c => (c.PlanId, c.CaseId)).ToHashSet();
        var caseDiff = refCases.Except(apiCases).Select(c => new DataQualityRecord("Missing in API", c.CaseId, null, e.Cases.First(x => (x.PlanId, x.CaseId) == c).PlanName))
            .Concat(apiCases.Except(refCases).Select(c => new DataQualityRecord("Only in API", c.CaseId, null, api.Cases.First(x => (x.PlanId, x.CaseId) == c).PlanName))).ToList();
        yield return Count("dashboard.cases", "Test cases", R.Contracts["metric.testCases"], refCases.Count, apiCases.Count, caseDiff);
        yield return Count("dashboard.approved", "Approved", R.Contracts["metric.approved"], e.Cases.Count(c => c.Review == "Accepted"), api.Cases.Count(c => c.Review == TestCaseReviewState.Accepted),
            Diff(e.Cases.Where(c => c.Review == "Accepted").Select(c => c.CaseId), api.Cases.Where(c => c.Review == TestCaseReviewState.Accepted).Select(c => c.CaseId)));
        yield return Count("dashboard.ready", "Ready for testing", R.Contracts["metric.ready"], e.Cases.Count(c => c.Ready), api.Cases.Count(c => c.Ready),
            Diff(e.Cases.Where(c => c.Ready).Select(c => c.CaseId), api.Cases.Where(c => c.Ready).Select(c => c.CaseId)));
        var linkDiff = e.Cases.Where(c => c.Identity is not null).Select(c => (c, a: api.Cases.FirstOrDefault(x => x.PlanId == c.PlanId && x.CaseId == c.CaseId)))
            .Where(t => t.a is not null && (t.a.ScenarioIdentity != t.c.Identity || !SamePath(t.a.SpecificationPath, t.c.SpecificationPath)))
            .Select(t => new DataQualityRecord("Different link", t.c.CaseId, t.c.SpecificationPath, $"reference {t.c.SpecificationPath}|{t.c.Identity}, API {t.a!.SpecificationPath}|{t.a.ScenarioIdentity}")).ToList();
        yield return Check("dashboard.caseLinks", C, St, "Test case scenario links", "Active test cases", R.Contracts["metric.covered"], "0", linkDiff.Count.ToString(),
            linkDiff.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, linkDiff.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            linkDiff.Count == 0 ? "Every test case has the same specification and source identity in the reference and the API." : $"{linkDiff.Count} test case(s) are linked differently.", linkDiff);

        var planDiff = new List<DataQualityRecord>();
        var apiPlans = api.Plans.ToDictionary(p => p.Id);
        foreach (var p in e.Plans)
        {
            if (!apiPlans.TryGetValue(p.Id, out var a)) { planDiff.Add(new("Missing in API", p.Id.ToString(), null, p.Name)); continue; }
            if (a.Suites is { } suites && suites != p.Suites) planDiff.Add(new("Test suites", p.Name, null, $"reference {p.Suites}, API {suites}"));
            if (a.Execution is { } x)
            {
                if (x.Scenarios != p.Occurrences.Count) planDiff.Add(new("Occurrences", p.Name, null, $"reference {p.Occurrences.Count}, API {x.Scenarios}"));
                if ((x.Passed, x.Failed, x.Blocked, x.NotRun) != (p.Passed, p.Failed, p.Blocked, p.NotRun))
                    planDiff.Add(new("Execution", p.Name, null, $"reference {p.Passed}/{p.Failed}/{p.Blocked}/{p.NotRun}, API {x.Passed}/{x.Failed}/{x.Blocked}/{x.NotRun} (passed/failed/blocked/not run)"));
            }
            if (a.PlannedOnly is { } po && po != p.PlannedOnly) planDiff.Add(new("Planned without a test case", p.Name, null, $"reference {p.PlannedOnly}, API {po}"));
        }
        foreach (var a in api.Plans.Where(a => e.Plans.All(p => p.Id != a.Id))) planDiff.Add(new("Only in API", a.Id.ToString(), null, a.Name));
        yield return Check("dashboard.plans", C, St, "Test plans, test suites, occurrences and execution", "Active test plans",
            $"{R.Contracts["plans"]} {R.Contracts["plan.occurrences"]} {R.Contracts["plan.execution"]}", e.Plans.Count.ToString(), api.Plans.Count.ToString(),
            planDiff.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, planDiff.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            planDiff.Count == 0 ? "The test plans, test suites, occurrences and results match." : $"{planDiff.Count} difference(s).", planDiff);
    }

    private static bool SamePath(string? a, string? b) => (a ?? "").Replace('\\', '/').Trim('/').Equals((b ?? "").Replace('\\', '/').Trim('/'), StringComparison.OrdinalIgnoreCase);

    private static List<DataQualityRecord> Diff(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var e = expected.ToList(); var a = actual.ToList();
        return [.. e.Except(a, StringComparer.Ordinal).Select(x => new DataQualityRecord("Missing in API", x)), .. a.Except(e, StringComparer.Ordinal).Select(x => new DataQualityRecord("Only in API", x))];
    }

    private static DataQualityCheck Count(string id, string metric, string contract, int expected, int actual, List<DataQualityRecord> records) =>
        Check(id, DataQualityCategory.Dashboard, DataQualityStage.StoredToApi, metric, "Project", contract, expected.ToString(), actual.ToString(),
            expected == actual && records.Count == 0 ? DataQualityStatus.Pass : DataQualityStatus.Fail, expected == actual && records.Count == 0 ? DataQualityCause.None : DataQualityCause.IncorrectAggregation,
            expected == actual && records.Count == 0 ? "The reference and the API have the same records." : $"Difference {actual - expected}; {records.Count} record(s) differ.", records);

    // ---- API → UI (expected figures for the browser) ----

    /// <summary>Expected dashboard figures for the browser stage. Scenario rows come from the API (verified separately in stage 2, by path and key);
    /// coverage, cases, plans and modules come from the reference calculation.</summary>
    public static List<DataQualityKpiExpectation> Kpis(R.Expected e, ManualTestingOverview api)
    {
        // 2026-12-06 (user: «fix … so that it gives correct count»): the figures Manual Testing's Testoversikt SHOWS — its manual population
        // (contract «manual.population»), with this code's own rule. Before, every case and every documented test was expected, while the board
        // removes technical work: both stages agreed with each other and PASS could stand next to a different figure on the board.
        var technical = api.MethodDecisions.Where(d => d.Kind == ScenarioTestKind.Technical && d.SourceIdentity is { Length: > 0 })
            .Select(d => R.Key(d.SpecificationPath, d.SourceIdentity!)).ToHashSet(StringComparer.Ordinal);
        var decided = new Dictionary<string, ScenarioTestKind>(StringComparer.Ordinal);
        foreach (var d in api.MethodDecisions)
            if (d.SourceIdentity is { Length: > 0 } id) decided.TryAdd(R.Key(d.SpecificationPath, id), d.Kind);
        bool TechnicalRow(OverviewSpecification spec, OverviewScenario sc) => technical.Contains(R.Key(spec.Path, sc.Identity)) || sc.Standalone && sc.Level != ScenarioTestLevel.EndToEnd;
        var hidden = api.Specifications.SelectMany(x => x.Scenarios.Where(sc => TechnicalRow(x, sc)).Select(sc => R.Key(x.Path, sc.Identity))).ToHashSet(StringComparer.Ordinal);
        string? KindOf(R.Case c) => c.TestKind ?? (c.Identity is { } id && decided.TryGetValue(R.Key(c.SpecificationPath, id), out var k) && k is ScenarioTestKind.Manual or ScenarioTestKind.Technical ? k.ToString() : null);
        var manualCases = e.Cases.Where(c => KindOf(c) != nameof(ScenarioTestKind.Technical)
            && !(KindOf(c) is null && c.Identity is { } id && hidden.Contains(R.Key(c.SpecificationPath, id)))).ToList();
        var covered = R.Covered(manualCases);
        var rows = api.Specifications.SelectMany(x => x.Scenarios.Where(sc => !TechnicalRow(x, sc)).Select(sc => (Spec: x, Sc: sc))).ToList();
        bool Covered((OverviewSpecification Spec, OverviewScenario Sc) r) => covered.Contains(R.Key(r.Spec.Path, r.Sc.Identity));
        var documentedE2E = e.DocumentedTests.Where(d => d.DeclaredEndToEnd && !technical.Contains(R.Key(d.Path, d.Identity))).ToList();
        var planIds = manualCases.Select(c => c.PlanId).ToHashSet();
        var technicalCases = e.Cases.Where(c => KindOf(c) is nameof(ScenarioTestKind.Technical) or nameof(ScenarioTestKind.Both)).ToList();
        var list = new List<DataQualityKpiExpectation>
        {
            new("metric.scenarios", "Scenario suggestions", "Project", rows.Count, R.Contracts["metric.scenarios"] + " " + R.Contracts["manual.population"], []),
            new("metric.testCases", "Test cases", "Project", manualCases.Count, R.Contracts["metric.testCases"] + " " + R.Contracts["manual.population"], []),
            new("metric.approved", "Approved", "Project", manualCases.Count(c => c.Review == "Accepted"), R.Contracts["metric.approved"], []),
            new("metric.ready", "Ready for testing", "Project", manualCases.Count(c => c.Ready), R.Contracts["metric.ready"], []),
            new("metric.covered", "With test cases", "Project", rows.Count(Covered), R.Contracts["metric.covered"], [.. rows.Where(Covered).Select(r => r.Sc.Identity).Take(MaxRecordsPerCheck)]),
            new("e2e.documented", "Documented E2E", "Project", documentedE2E.Count, R.Contracts["e2e.documented"], [.. documentedE2E.Select(d => d.Identity)]),
            new("e2e.candidates", "E2E candidates", "Project", e.E2ECandidates.Count, R.Contracts["e2eCandidates"], [.. e.E2ECandidates.Select(c => c.Identity).Take(MaxRecordsPerCheck)]),
            new("plans", "Test plans", "Project", e.Plans.Count(p => planIds.Contains(p.Id)), R.Contracts["plans"], [.. e.Plans.Where(p => planIds.Contains(p.Id)).Select(p => p.Name)]),
            // 2026-12-06: Technical Testing's board — the cases tagged technical (own type, or the scenario's decision). Cases only the source
            // classification makes technical depend on the discovery and are checked in Finn og analyser.
            new("technical.cases", "Technical test cases (tagged)", "Project", technicalCases.Count, R.Contracts["technical.cases"], []),
        };
        foreach (var p in rows.Where(r => !Covered(r)).GroupBy(r => r.Sc.Priority ?? NotPrioritized).OrderBy(g => g.Key, StringComparer.Ordinal))
            list.Add(new($"gaps.{p.Key}", $"Without test cases – {(p.Key == NotPrioritized ? "not prioritized" : p.Key)}", "Project", p.Count(), R.Contracts["gaps.priority"], [.. p.Select(r => r.Sc.Identity).Take(MaxRecordsPerCheck)]));
        // Per module (the reference's module rule over the manual rows): scenarios = acceptance scenarios and documented tests; requirements apart.
        foreach (var m in rows.GroupBy(r => R.ModuleOf(e, r.Spec.Path) is var mod && mod != R.Unassigned ? mod : ModuleOfPath(e, r.Spec.Path)).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            list.Add(new($"module.scenarios.{m.Key}", $"Scenarios – {m.Key}", m.Key, m.Count(r => !r.Sc.RequirementOnly), R.Contracts["module.scenarios"], []));
            list.Add(new($"module.requirements.{m.Key}", $"Requirements without a scenario – {m.Key}", m.Key, m.Count(r => r.Sc.RequirementOnly), R.Contracts["module.requirements"], []));
        }
        return list;
    }

    private static string ModuleOfPath(R.Expected e, string path)
    {
        var seg = path.Replace('\\', '/').Trim('/').Split('/');
        if (seg.Length > 1 && e.Specs.Any(x => x.Module == seg[0])) return seg[0];
        return seg[0].Equals("specs", StringComparison.OrdinalIgnoreCase) ? R.ProjectWide : R.Unassigned;
    }

    // ---- helpers ----

    private static IEnumerable<string> FollowUps(List<DataQualityCheck> checks)
    {
        if (checks.Any(c => c.Cause == DataQualityCause.StaleData)) yield return "Open the newest import of the application as the project in Manual Testing and check the dashboard there.";
        if (checks.Any(c => c.Cause == DataQualityCause.IncorrectAggregation)) yield return "Differences between stored data and the API: report the bug with this report (JSON) attached.";
        if (checks.Any(c => c.Cause == DataQualityCause.AmbiguousIdentity)) yield return "Ambiguous requirement relations: go through the «Requirement identities» list before any identity migration is decided. Nothing has been changed.";
        if (checks.Any(c => c.Cause == DataQualityCause.SourceUnavailable)) yield return "Source text is not available for every document: import the project again in an isolated environment for a full source check.";
        if (checks.Any(c => c.Cause == DataQualityCause.ParserRuleDifference)) yield return "The reference reader and the import read some documents differently: check the listed documents by hand.";
    }

    internal static DataQualityCheck Check(string id, DataQualityCategory category, DataQualityStage stage, string metric, string scope, string contract, string? expected, string? actual,
        DataQualityStatus status, DataQualityCause cause, string explanation, List<DataQualityRecord>? records = null)
    {
        records ??= [];
        string? difference = int.TryParse(expected, out var x) && int.TryParse(actual, out var y) ? (y - x).ToString("+0;-0;0") : null;
        return new DataQualityCheck
        {
            Id = id, Category = category, Stage = stage, Metric = metric, Scope = scope, Contract = contract, Expected = expected, Actual = actual, Difference = difference, Status = status,
            Cause = cause, Explanation = explanation, Records = [.. records.Take(MaxRecordsPerCheck)], RecordsOmitted = Math.Max(0, records.Count - MaxRecordsPerCheck),
        };
    }

    private static string Sha(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static string Short(string sha) => sha.Length >= 12 ? sha[..12] : sha;
}
