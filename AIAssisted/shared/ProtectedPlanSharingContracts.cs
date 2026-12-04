namespace BirkNext.TestPlanning;

// Protected test plans (M03, M2LB Admin) shared between BirkNext installations (2026-12-04). Saving a protected plan writes the whole plan, in the
// same format as BirkNext's own plan definitions (PermanentPlans/*.json), to a folder chosen in System Settings → Manual Testing. The file is what
// a reviewer commits to the repository (the next release then adds the new cases to every installation), and what another tester can import as a
// fallback until then. An import only ADDS cases the plan has never had: nothing a tester wrote is overwritten, and a removed case stays removed.

/// <summary>What one save of a protected plan wrote to the shared folder.</summary>
/// <param name="Written">The file was written.</param>
/// <param name="Path">The file written (or that would have been written).</param>
/// <param name="Problem">Why nothing was written (no folder chosen, the folder cannot be reached …); null when written.</param>
/// <param name="NewIds">Stable case ids given to new cases by this save («MT-10»).</param>
/// <param name="Warnings">Cases a reviewer must complete before the file can go into BirkNext's repository (missing test data, evidence …).</param>
public sealed record ProtectedPlanShareStatus(bool Written, string? Path, string? Problem, List<string> NewIds, List<string> Warnings);

/// <summary>The sharing folder and what it holds.</summary>
/// <param name="Folder">The folder in force ("" = sharing is off).</param>
/// <param name="Origin">«saved» (System Settings) or «default».</param>
/// <param name="DefaultFolder">The installation's default folder.</param>
/// <param name="FolderState">«ok», «off» or «unavailable».</param>
/// <param name="FolderProblem">Why the folder cannot be used, in plain words (null when ok or off).</param>
public sealed record ProtectedPlanSharingView(string Folder, string Origin, string DefaultFolder, string? UpdatedBy, DateTimeOffset? UpdatedAt, string FolderState,
    string? FolderProblem, List<ProtectedPlanShareFile> Files);

/// <summary>One plan file in the sharing folder.</summary>
/// <param name="PlanKey">The protected plan the file is for (null when the file is not a plan file).</param>
/// <param name="Problem">Why the file cannot be imported (null when it can).</param>
public sealed record ProtectedPlanShareFile(string Name, string? PlanKey, string? PlanName, int Cases, long Size, DateTimeOffset Modified, string? Problem);

/// <param name="Folder">The folder ("" turns sharing off; null restores the default).</param>
public sealed record SaveProtectedPlanSharingRequest(string? Folder);

/// <summary>Import cases from a plan file: its JSON (uploaded) or the name of a file in the sharing folder. <paramref name="Apply"/> false = preview.</summary>
public sealed record ImportProtectedPlanRequest(string? Json, string? FolderFile, bool Apply);

/// <summary>One case of an import, with why it is skipped (null when it is added).</summary>
public sealed record ProtectedPlanImportCase(string Id, string Title, string? Reason);

/// <summary>What an import adds (or would add) to the protected plan, and what it leaves out and why.</summary>
public sealed record ProtectedPlanImportResult(string PlanKey, string PlanName, Guid? PlanId, bool Applied, List<ProtectedPlanImportCase> Added,
    List<ProtectedPlanImportCase> Skipped, int? Revision);
