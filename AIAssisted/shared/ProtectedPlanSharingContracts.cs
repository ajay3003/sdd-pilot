namespace BirkNext.TestPlanning;

// Protected test plans (M03, M2LB Admin) shared between BirkNext installations (2026-12-04). Saving a protected plan writes the whole plan, in the
// same format as BirkNext's own plan definitions (PermanentPlans/*.json), to a folder chosen in System Settings → Test Planning. The file is what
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
public sealed record ProtectedPlanShareFile(string Name, string? PlanKey, string? PlanName, int Cases, long Size, DateTimeOffset Modified, string? Problem)
{
    /// <summary>«protected» (M03/Admin definition file) or «shared» (an ordinary plan someone shares).</summary>
    public string Kind { get; init; } = "protected";
    /// <summary>A shared plan: who shares it, its version, and its state in this BirkNext («new», «imported», «update», «own», «older»).</summary>
    public string? Owner { get; init; }
    public int? Revision { get; init; }
    public string? LocalState { get; init; }
    public Guid? LocalPlanId { get; init; }
    public int? LocalRevision { get; init; }
}

// ── Shared test plans (2026-12-04) ─────────────────────────────────────────────────────────────────────────────────────────────────────────────
// An ordinary plan its owner shares: every save writes the plan to the shared folder; other testers import it as a read-only copy («Delt av …»)
// that they execute, and take newer versions from the folder. Their run results stay theirs and are kept across updates.

/// <summary>The owner's side: the plan is shared, under this key and file name.</summary>
public sealed record PlanSharing(string ShareKey, string FileName, string Owner, DateTimeOffset Since);

/// <summary>The receiver's side: the plan is a shared copy of another tester's plan, at this version.</summary>
public sealed record SharedPlanOrigin(string ShareKey, string FileName, string Owner, int Revision, DateTimeOffset PublishedAt, DateTimeOffset ImportedAt, string ImportedBy,
    string? SourceProjectName);

/// <summary>The shared plan file: the plan as its owner saved it, with who shares it and which version it is.</summary>
public sealed record SharedTestPlanFile
{
    public const string FormatName = "birknext.shared-test-plan";
    public string Format { get; init; } = FormatName;
    public int FormatVersion { get; init; } = 1;
    public string ShareKey { get; init; } = "";
    public string Owner { get; init; } = "";
    public int Revision { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
    public string? ApplicationKey { get; init; }
    public string? ProjectName { get; init; }
    public TestPlanDraft? Plan { get; init; }
    /// <summary>2026-12-09: written by «Eksporter som JSON» (not by sharing): imported only as the tester's own testplan.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool Exported { get; init; }
}

/// <summary>Start or stop sharing a plan (at the revision the tester saw).</summary>
public sealed record ShareTestPlanRequest(int BaseRevision, bool Share);

/// <summary>Import (or update) a shared plan from a file in the folder or uploaded JSON, into <paramref name="ProjectKey"/>. Preview unless Apply.</summary>
/// <param name="AsOwnCopy">2026-12-09 (user: «Testplan json export is necessary-- same with import»): an exported testplan file becomes the tester's OWN,
/// editable testplan (a new plan, not a read-only shared copy that follows the file).</param>
public sealed record ImportSharedPlanRequest(string? Json, string? FolderFile, string? ProjectKey, bool Apply, bool AsOwnCopy = false);

/// <summary>2026-12-09: «Eksporter som JSON» — the testplan as a BirkNext testplan file (the shared-plan format), to download.</summary>
public sealed record TestPlanJsonExport(string FileName, string Json);

/// <summary>One of this BirkNext's projects the shared plan can be put in, and how many of the plan's scenarios it has.</summary>
/// <param name="ScenariosFound">The plan's scenarios found in the project's specification and discovery (null when the project has nothing to compare).</param>
/// <param name="SameApplication">The project is the same application as the owner's.</param>
public sealed record SharedPlanProjectChoice(string ProjectKey, string Name, string? ApplicationKey, DateTimeOffset? ImportedAt, int? ScenariosFound, int ScenariosTotal,
    bool SameApplication, bool Recommended);

/// <summary>One case of the update, with what differs (empty for an added or removed case).</summary>
public sealed record SharedPlanCaseChange(string CaseId, string Title, List<string> Fields);

/// <summary>What importing (or updating) a shared plan does, before anything changes — and, when applied, what it did.</summary>
public sealed record SharedPlanImportPreview
{
    public string ShareKey { get; init; } = "";
    public string PlanName { get; init; } = "";
    public string Owner { get; init; } = "";
    public int Revision { get; init; }
    public DateTimeOffset PublishedAt { get; init; }
    public string? SourceProjectName { get; init; }
    public int Cases { get; init; }
    public int Scenarios { get; init; }
    public List<SharedPlanProjectChoice> Projects { get; init; } = [];
    /// <summary>The shared copy already in this BirkNext (null = a first import).</summary>
    public Guid? ExistingPlanId { get; init; }
    public int? ExistingRevision { get; init; }
    public string? ExistingProjectKey { get; init; }
    public bool ExistingArchived { get; init; }
    public List<SharedPlanCaseChange> Added { get; init; } = [];
    public List<SharedPlanCaseChange> Changed { get; init; } = [];
    public List<SharedPlanCaseChange> Removed { get; init; } = [];
    public int Unchanged { get; init; }
    /// <summary>Plan-level differences (name, description, groups …).</summary>
    public List<string> PlanChanges { get; init; } = [];
    /// <summary>What comes with the plan, what does not, what an update replaces and what it keeps — in plain words.</summary>
    public List<string> Imported { get; init; } = [];
    public List<string> NotImported { get; init; } = [];
    public List<string> Overwritten { get; init; } = [];
    public List<string> Kept { get; init; } = [];
    /// <summary>Why the file cannot be imported here (nothing can be applied then).</summary>
    public string? Problem { get; init; }
    public bool Applied { get; init; }
    public Guid? PlanId { get; init; }
}

/// <param name="Folder">The folder ("" turns sharing off; null restores the default).</param>
public sealed record SaveProtectedPlanSharingRequest(string? Folder);

/// <summary>Import cases from a plan file: its JSON (uploaded) or the name of a file in the sharing folder. <paramref name="Apply"/> false = preview.</summary>
public sealed record ImportProtectedPlanRequest(string? Json, string? FolderFile, bool Apply);

/// <summary>One case of an import, with why it is skipped (null when it is added).</summary>
public sealed record ProtectedPlanImportCase(string Id, string Title, string? Reason);

/// <summary>What an import adds (or would add) to the protected plan, and what it leaves out and why.</summary>
public sealed record ProtectedPlanImportResult(string PlanKey, string PlanName, Guid? PlanId, bool Applied, List<ProtectedPlanImportCase> Added,
    List<ProtectedPlanImportCase> Skipped, int? Revision);
