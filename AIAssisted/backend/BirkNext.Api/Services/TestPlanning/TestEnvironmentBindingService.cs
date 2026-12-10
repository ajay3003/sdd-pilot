using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Integrations;
using BirkNext.TestPlanning;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.TestPlanning;

/// <summary>
/// V4 round 9 (2026-11-29) — SERVER-SIDE execution validation (P1 from round 8: the block existed only in the browser). A test environment's
/// binding is the application version a person has explicitly CONFIGURED for it (<see cref="TestEnvironmentBindingRecord"/>), set only through the
/// binding API — never as a side effect of executing a test. The application and snapshot are derived HERE from the import's own Source Analysis
/// snapshot, never taken from the client. BirkNext does not verify what is physically installed in the environment: the binding is what the
/// tester has stated it runs. Every execution write — start a run, save or complete its results, record a scenario result — is checked against it:
/// <list type="bullet">
/// <item>a plan of an imported source version needs an environment whose binding is exactly that import (same application, same version);</item>
/// <item>no environment named, an environment without a binding, or a binding to another version is refused (409) and nothing is created or changed;</item>
/// <item>the check and the write happen in ONE transaction that holds the binding row (<c>FOR SHARE</c>): a binding change waits until the write
/// has committed, so a result is never recorded against a binding that changed between the check and the write;</item>
/// <item>a run started before environments were validated (no recorded environment) may still be saved and completed — existing history is kept;</item>
/// <item>a plan without an imported source version (Sample Project, manual workspace) has no version to be incompatible with: not checked.</item>
/// </list>
/// The plan is always the server's (loaded by id), never the project key a client sends.
/// </summary>
public sealed class TestEnvironmentBindingService(AppDbContext db, SourceBaselineService baselines, TimeProvider? clock = null)
{
    private const string ImportPrefix = "import:";

    public async Task<TestEnvironmentBinding?> GetAsync(string environmentId, CancellationToken ct) =>
        await db.TestEnvironmentBindings.AsNoTracking().FirstOrDefaultAsync(r => r.EnvironmentId == environmentId, ct) is { } row ? View(row) : null;

    /// <summary>
    /// Binds the environment to the import a person states it runs (an explicit configuration change). The import must have a Source Analysis
    /// snapshot (its application is derived from it). <see cref="BindTestEnvironmentRequest.ExpectedRevision"/>: the revision the person saw
    /// (0 = no binding yet); when the binding changed meanwhile the change is refused (409), never silently overwritten.
    /// </summary>
    public async Task<TestEnvironmentBinding> BindAsync(string environmentId, BindTestEnvironmentRequest request, string actor, CancellationToken ct)
    {
        var id = Required(environmentId, 100, "environment-id-required", "Testmiljøet mangler id.");
        var importId = Required(request.ImportId, 100, "import-required", "Velg kildeversjonen testmiljøet skal knyttes til.");
        var snapshot = await SnapshotOfAsync(importId, ct)
            ?? throw new TestPlanException(400, "import-without-source",
                "Kildeversjonen har ingen kildeanalyse, så applikasjonen kan ikke fastslås. Et testmiljø kan bare knyttes til en importert versjon med kildekode.");
        var row = await db.TestEnvironmentBindings.FirstOrDefaultAsync(r => r.EnvironmentId == id, ct);
        if (request.ExpectedRevision is { } expected && expected != (row?.Revision ?? 0))
            throw Changed(row);
        var application = SourceBaselineService.KeyOf(snapshot);
        var name = string.IsNullOrWhiteSpace(request.EnvironmentName) ? id : request.EnvironmentName.Trim()[..Math.Min(request.EnvironmentName.Trim().Length, 200)];
        if (row is not null && row.ImportId == importId && row.ApplicationKey == application && row.SnapshotId == snapshot.Id && row.EnvironmentName == name) return View(row);
        if (row is null) db.TestEnvironmentBindings.Add(row = new TestEnvironmentBindingRecord { EnvironmentId = id });
        row.EnvironmentName = name;
        row.ApplicationKey = application;
        row.ImportId = importId;
        row.SnapshotId = snapshot.Id;
        row.BoundAt = (clock ?? TimeProvider.System).GetUtcNow();
        row.BoundBy = string.IsNullOrWhiteSpace(actor) ? "unknown" : actor.Trim()[..Math.Min(actor.Trim().Length, 200)];
        row.Revision++;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Another person bound the environment at the same moment (the revision is a concurrency token): refused, never overwritten.
            db.ChangeTracker.Clear();
            throw Changed(await db.TestEnvironmentBindings.AsNoTracking().FirstOrDefaultAsync(r => r.EnvironmentId == id, ct));
        }
        return View(row);
    }

    /// <summary>Removes the environment's binding (an explicit configuration change). Execution in it is refused until it is bound again.</summary>
    public async Task<bool> UnbindAsync(string environmentId, CancellationToken ct)
    {
        var row = await db.TestEnvironmentBindings.FirstOrDefaultAsync(r => r.EnvironmentId == environmentId, ct);
        if (row is null) return false;
        db.TestEnvironmentBindings.Remove(row);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The import id of a plan's project key (<c>import:import-…</c>); null for a plan without an imported source version.</summary>
    public static string? ImportOf(string? projectKey) =>
        projectKey is { } key && key.StartsWith(ImportPrefix, StringComparison.Ordinal) && key.Length > ImportPrefix.Length ? key[ImportPrefix.Length..] : null;

    /// <summary>
    /// Runs an execution <paramref name="write"/> for <paramref name="plan"/> in <paramref name="environmentId"/> only when that environment's
    /// binding is the plan's source version — the check and the write in one transaction that holds the binding row, so the binding cannot change
    /// in between. Refused (409) before anything is written otherwise. A plan without an imported source version is written without a check.
    /// </summary>
    public async Task<T> ExecuteCheckedAsync<T>(string? environmentId, TestPlanDraft plan, Func<TestEnvironmentBinding?, Task<T>> write, CancellationToken ct)
    {
        if (ImportOf(plan.ProjectKey) is null) return await write(null);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var binding = await EnsureCompatibleAsync(environmentId, plan, ct, holdRow: true);
        var result = await write(binding);
        await transaction.CommitAsync(ct);
        return result;
    }

    /// <summary>
    /// Refuses (409, nothing written) an execution write for <paramref name="plan"/> in <paramref name="environmentId"/> unless that environment's
    /// binding is exactly the plan's source version. <paramref name="holdRow"/>: read the binding <c>FOR SHARE</c> (inside the caller's
    /// transaction), so a binding change waits until the write commits. Returns the checked binding (null for a plan without an imported source version).
    /// </summary>
    public async Task<TestEnvironmentBinding?> EnsureCompatibleAsync(string? environmentId, TestPlanDraft plan, CancellationToken ct, bool holdRow = false)
    {
        if (ImportOf(plan.ProjectKey) is not { } planImport) return null;
        // 2026-12-09: a documents-only version (no Source Analysis) can never be bound (BindAsync refuses «import-without-source»), so requiring a
        // binding would block every result for it. There is no deployed application version to check: written without a check, like a plan
        // without an imported version.
        if (await SnapshotOfAsync(planImport, ct) is null) return null;
        if (string.IsNullOrWhiteSpace(environmentId))
            throw new TestPlanException(409, "execution-environment-required",
                "Velg testmiljøet du tester i før du kjører testen eller registrerer et resultat (Systeminnstillinger → Testmiljøer → «Set as Active»). " +
                "Testplanen gjelder en bestemt kildeversjon, og BirkNext må kunne kontrollere at testmiljøet er knyttet til den.");
        var id = environmentId.Trim();
        var row = holdRow
            ? await db.TestEnvironmentBindings.FromSqlInterpolated($"SELECT * FROM test_environment_bindings WHERE \"EnvironmentId\" = {id} FOR SHARE").AsNoTracking().FirstOrDefaultAsync(ct)
            : await db.TestEnvironmentBindings.AsNoTracking().FirstOrDefaultAsync(r => r.EnvironmentId == id, ct);
        if (row is null)
            throw new TestPlanException(409, "execution-environment-not-bound",
                "Det aktive testmiljøet er ikke knyttet til noen kildeversjon. Åpne Systeminnstillinger → Testmiljøer → Target Application og velg " +
                "«Knytt testmiljøet til denne versjonen» for versjonen som er installert i testmiljøet. Deretter kan testen kjøres.");
        var binding = View(row);
        if (!string.Equals(binding.ImportId, planImport, StringComparison.Ordinal)
            || plan.ApplicationKey is { Length: > 0 } planApplication && !string.Equals(binding.ApplicationKey, planApplication, StringComparison.Ordinal))
            throw new TestPlanException(409, "execution-environment-version-mismatch",
                $"Testmiljøet «{binding.EnvironmentName}» er knyttet til kildeversjonen {await LabelAsync(binding.ImportId, ct)}, men testplanen gjelder " +
                $"{await LabelAsync(planImport, ct)}. Testen kan ikke kjøres eller registreres her før versjonene stemmer. Vis testmiljøets versjon i " +
                "Prosjektimport og bruk testplanen for den — eller, hvis testmiljøet faktisk har fått den nye versjonen installert, knytt testmiljøet til den " +
                "(Systeminnstillinger → Testmiljøer → Target Application).");
        return binding;
    }

    private async Task<IqrSourceSnapshot?> SnapshotOfAsync(string importId, CancellationToken ct) =>
        (await baselines.SnapshotsAsync(ct)).Where(s => string.Equals(s.ProjectImport?.ImportId, importId, StringComparison.Ordinal))
            .OrderByDescending(s => s.AnalyzedAt).FirstOrDefault();

    /// <summary>A version as a tester recognizes it: the archive and when it was imported, with the import id (names repeat across versions).</summary>
    private async Task<string> LabelAsync(string importId, CancellationToken ct) =>
        await SnapshotOfAsync(importId, ct) is { } s
            ? $"«{s.ProjectImport?.ArchiveFileName ?? s.Archive.FileName}», importert {(s.ProjectImport?.ImportedAt ?? s.AnalyzedAt).ToLocalTime():dd.MM.yyyy HH:mm} ({importId})"
            : $"({importId})";

    private static TestPlanException Changed(TestEnvironmentBindingRecord? now) => new(409, "environment-binding-changed",
        now is null
            ? "Testmiljøets kobling ble fjernet av en annen person i mellomtiden. Last siden på nytt og se om testmiljøet skal knyttes på nytt."
            : $"Testmiljøets kobling ble endret av {now.BoundBy} i mellomtiden (nå: {now.ImportId}). Last siden på nytt og kontroller koblingen før du endrer den.");

    private static TestEnvironmentBinding View(TestEnvironmentBindingRecord r) => new(r.EnvironmentId, r.EnvironmentName, r.ApplicationKey, r.ImportId, r.SnapshotId, r.BoundAt, r.BoundBy, r.Revision);

    private static string Required(string? value, int max, string code, string message) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().Length > max ? throw new TestPlanException(400, code, message) : value.Trim();
}
