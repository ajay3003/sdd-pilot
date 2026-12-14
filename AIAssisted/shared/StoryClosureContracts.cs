using System.Text.Json.Serialization;
using BirkNext.Readiness;

namespace BirkNext.StoryClosure;

// ── Story closure check (2026-12-14) ───────────────────────────────────────────────────────────────────────────────────────────────────────
// «Can this user story be closed?» For one Azure DevOps work item the backend gathers facts — implementation in the imported source, linked pull
// requests (merged / approved, the description's claims as «reported by the developer»), pipeline runs after the merge, automated tests, dependency
// and vulnerability facts, whether manual testing is needed — and gives ONE verdict through the shared readiness engine (ReadinessEngine). Every
// check carries its source and when it was checked. Unknown is never green: a fact BirkNext could not read is «Not verified» and a Limit.
// Design and the M2LB example: AIAssisted/docs/testing/story-closure-check-2026-12-14.md.

/// <summary>
/// The state of one closure check. It alone decides the readiness fact kind (<see cref="StoryClosureStatus.Kind"/>), so a row's colour and
/// the verdict can never disagree: Verified → Ok, Reported/Info → Info, NotVerified/Limited → Limit, Failed → Blocker.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClosureCheckStatus
{
    /// <summary>Checked by BirkNext and fine.</summary>
    Verified,
    /// <summary>Claimed by a person (the pull request description): shown, never counted as verified.</summary>
    Reported,
    /// <summary>BirkNext could not check it (not connected, not readable, no evidence). A Limit, never green.</summary>
    NotVerified,
    /// <summary>Checked, and the result covers less than the story (not run since the merge, other modules not covered).</summary>
    Limited,
    /// <summary>Checked and failing: stops the closure.</summary>
    Failed,
    /// <summary>Context; changes nothing.</summary>
    Info,
}

public static class StoryClosureStatus
{
    public static ReadinessFactKind Kind(ClosureCheckStatus status) => status switch
    {
        ClosureCheckStatus.Verified => ReadinessFactKind.Ok,
        ClosureCheckStatus.Failed => ReadinessFactKind.Blocker,
        ClosureCheckStatus.NotVerified or ClosureCheckStatus.Limited => ReadinessFactKind.Limit,
        _ => ReadinessFactKind.Info,
    };

    /// <summary>The status in words (English, as Change Traceability).</summary>
    public static string Text(ClosureCheckStatus status) => status switch
    {
        ClosureCheckStatus.Verified => "Verified",
        ClosureCheckStatus.Reported => "Reported",
        ClosureCheckStatus.NotVerified => "Not verified",
        ClosureCheckStatus.Limited => "Limit",
        ClosureCheckStatus.Failed => "Failed",
        _ => "Info",
    };

    /// <summary>One line: what the status means (the status tag's tooltip).</summary>
    public static string Tooltip(ClosureCheckStatus status) => status switch
    {
        ClosureCheckStatus.Verified => "Checked by BirkNext from the named source.",
        ClosureCheckStatus.Reported => "Reported by the developer (pull request description). Shown, never counted as verified.",
        ClosureCheckStatus.NotVerified => "BirkNext could not check this. It limits the verdict until it is checked.",
        ClosureCheckStatus.Limited => "Checked, but it covers less than the story. It limits the verdict.",
        ClosureCheckStatus.Failed => "Checked and failing. The story cannot be closed until it is fixed.",
        _ => "Context only; it does not change the verdict.",
    };
}

/// <summary>The fact groups, in the order the page shows them.</summary>
public static class ClosureGroups
{
    public const string Implementation = "implementation", PullRequests = "pull-requests", Pipelines = "pipelines", Tests = "tests",
        Dependencies = "dependencies", ManualTesting = "manual-testing";

    public static IReadOnlyList<string> All { get; } = [Implementation, PullRequests, Pipelines, Tests, Dependencies, ManualTesting];

    public static string Title(string group) => group switch
    {
        Implementation => "Implementation in source",
        PullRequests => "Pull requests",
        Pipelines => "Pipeline runs after merge",
        Tests => "Automated tests",
        Dependencies => "Vulnerabilities and dependencies",
        ManualTesting => "Manual testing needed?",
        _ => group,
    };
}

/// <summary>One closure check: a kit CheckRow on the page and one readiness fact for the engine.</summary>
public sealed record ClosureCheck
{
    public string Id { get; init; } = "";
    public string Group { get; init; } = "";
    /// <summary>Plain words for what is checked («Pipeline «Proxy DEV»»).</summary>
    public string Label { get; init; } = "";
    /// <summary>What was found, one line («Succeeded 2026-12-12 10:41, build 20261212.3»).</summary>
    public string Value { get; init; } = "";
    /// <summary>Why, or what to do.</summary>
    public string? Detail { get; init; }
    public ClosureCheckStatus Status { get; init; }
    /// <summary>Where the fact comes from («Azure DevOps builds», «Imported source snapshot M2LB.zip», «Pull request 16872 description»).</summary>
    public string Source { get; init; } = "";
    public DateTimeOffset? CheckedAt { get; init; }
    public List<string> Tags { get; init; } = [];
    public string? FixLabel { get; init; }
    public string? FixHref { get; init; }
    /// <summary>An action the page handles («scope-limit», «create-test-cases», «recheck»).</summary>
    public string? FixAction { get; init; }
    /// <summary>The same fact as one Norwegian line for the Azure DevOps comment («Proxy DEV: grønn etter merge (bygg 20261212.3)»).</summary>
    public string Comment { get; init; } = "";

    [JsonIgnore] public ReadinessFactKind Kind => StoryClosureStatus.Kind(Status);

    /// <summary>The engine fact: the label and the value, so the verdict's summary names each limit and blocker.</summary>
    public ReadinessFact ToFact() => new(Kind, Group, Label, Value,
        FixLabel is null && FixHref is null && FixAction is null ? null : new ReadinessFix(FixLabel ?? "Fix", FixHref, FixAction));
}

/// <summary>A claim the pull request description makes («Proxy: 43/43 tests passed»). Always «reported by the developer», never verified.</summary>
public sealed record PrClaim(string Text, int? Passed = null, int? Total = null);

public sealed record ClosurePullRequest
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Url { get; init; }
    /// <summary>Azure DevOps status: «completed» (merged), «active», «abandoned».</summary>
    public string Status { get; init; } = "";
    public bool Merged { get; init; }
    public List<string> ApprovedBy { get; init; } = [];
    public bool Approved => ApprovedBy.Count > 0;
    public DateTimeOffset? MergedAt { get; init; }
    public string? MergeCommit { get; init; }
    public string TargetBranch { get; init; } = "";
    public string? Description { get; init; }
    public List<PrClaim> Claims { get; init; } = [];
    /// <summary>Files the pull request adds or edits (repository paths).</summary>
    public List<string> ChangedFiles { get; init; } = [];
    /// <summary>Files the pull request deletes (they must be absent from the source).</summary>
    public List<string> DeletedFiles { get; init; } = [];
    /// <summary>Repository id (for the merge-base comparison).</summary>
    public string? RepositoryId { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PipelineRunState { Succeeded, PartiallySucceeded, Failed, Canceled, InProgress, NotRunSinceMerge, NotReadable, NotConnected }

/// <summary>One pipeline that touches the changed files, and its newest run after the merge.</summary>
public sealed record ClosurePipelineRun
{
    public string Pipeline { get; init; } = "";
    /// <summary>The pipeline's YAML file in source, when known.</summary>
    public string? File { get; init; }
    public string? DefinitionId { get; init; }
    public PipelineRunState State { get; init; }
    public string? BuildNumber { get; init; }
    public string? Url { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    /// <summary>Why this pipeline is expected («Triggered by changes to Proxy/**», «Ran on the merge commit»).</summary>
    public string Basis { get; init; } = "";
    public string? Detail { get; init; }
    /// <summary>Deployment environments the pipeline reaches (Pipeline Review), e.g. «DEV».</summary>
    public List<string> Environments { get; init; } = [];
    /// <summary>The pipeline has a dependency or vulnerability scan step (Pipeline Review).</summary>
    public bool HasVulnerabilityScan { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestProjectRunKind { Runs, BuiltOnly, OptIn, Unknown, NotBuiltOrRun }

/// <summary>A test project a pipeline runs, builds only or runs on opt-in. Today from Pipeline Review's test steps; the Pipeline Review
/// test-project facts (which projects run, built-only and opt-in, TRX publishing) plug in through IClosurePipelineTestFacts.</summary>
public sealed record ClosureTestProject(string Pipeline, string Project, TestProjectRunKind Kind, bool? PublishesTrx, string Source, string? OptInVariable = null);

/// <summary>Imported test results (TRX) BirkNext holds for a test project or run.</summary>
public sealed record ClosureTestResult(string Name, int Passed, int Failed, int Skipped, DateTimeOffset? RunAt, string Source);

/// <summary>A module still on another version of a package the story touched.</summary>
public sealed record ModuleVersion(string Module, string Version, int Projects);

/// <summary>A package the story touched, its version, open advisories and the modules on other versions.</summary>
public sealed record ClosurePackage
{
    public string Package { get; init; } = "";
    public string Version { get; init; } = "";
    public List<string> Projects { get; init; } = [];
    public List<string> OpenAdvisories { get; init; } = [];
    public List<ModuleVersion> OtherModules { get; init; } = [];
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClosureChangeType
{
    /// <summary>No changed files are known.</summary>
    Unknown,
    /// <summary>Pipelines, build files and package versions only, in non-runtime projects.</summary>
    PipelineBuildDependencyOnly,
    /// <summary>A package or build change in a deployable (runtime) project: a shared library upgrade.</summary>
    SharedLibraryUpgrade,
    /// <summary>Application source changed.</summary>
    Functional,
}

/// <summary>A suggested Teknisk testing case, generated from the facts. Text is Norwegian (Technical Testing's language).</summary>
public sealed record ClosureTestCaseProposal
{
    /// <summary>Stable per story and subject («story-16843:pipeline:3f9a0c1b2d4e»): the duplicate guard. A hash of stable ids, never a name, so
    /// the production scrub cannot change it.</summary>
    public string Key { get; init; } = "";
    /// <summary>«TC01» … in the order shown.</summary>
    public string Number { get; init; } = "";
    public string Title { get; init; } = "";
    public string Purpose { get; init; } = "";
    public List<string> Steps { get; init; } = [];
    public string Expected { get; init; } = "";
    /// <summary>Which fact the case comes from (English, for the page).</summary>
    public string Basis { get; init; } = "";
    public bool AlreadyCreated { get; init; }
    public string? CreatedCaseId { get; init; }
}

public sealed record StoryClosureRequest
{
    public int WorkItemId { get; init; }
    public string? EnvironmentId { get; init; }
    /// <summary>The Azure DevOps project (optional): else the Change Traceability project, else the Test Plans destination project.</summary>
    public string? Project { get; init; }
    /// <summary>The selected BirkNext project (for the Teknisk testing cases already created from this story).</summary>
    public string? ProjectKey { get; init; }
    /// <summary>The project's imported source snapshot (the page's project); null = the newest snapshot.</summary>
    public Guid? SnapshotId { get; init; }
    /// <summary>Imported TRX results the workspace holds (they live in the browser's workspace state, so the page sends them).</summary>
    public List<ClosureTestResult> TestResults { get; init; } = [];
}

public sealed record StoryClosureScopeRequest
{
    public int WorkItemId { get; init; }
    public bool Limited { get; init; }
}

public sealed record StoryClosureCreateCasesRequest
{
    public int WorkItemId { get; init; }
    public string WorkItemTitle { get; init; } = "";
    public string ProjectKey { get; init; } = "";
    public string? ProjectName { get; init; }
    /// <summary>The proposals to create (as the check returned them); a key already created is skipped.</summary>
    public List<ClosureTestCaseProposal> Proposals { get; init; } = [];
}

public sealed record StoryClosureCreateCasesResult(int Created, int Skipped, string? PlanId, string? PlanName, string Message, List<string> CreatedKeys);

/// <summary>The whole check. The verdict is the shared engine's evaluation of <see cref="Checks"/> (pages evaluate the same facts again with
/// <see cref="Evaluate"/>, so the headline is computed from what is listed).</summary>
public sealed record StoryClosureResult
{
    public int WorkItemId { get; init; }
    public string Title { get; init; } = "";
    public string? WorkItemUrl { get; init; }
    public string? WorkItemState { get; init; }
    public string? WorkItemType { get; init; }
    public string? AcceptanceCriteria { get; init; }
    /// <summary>«AzureDevOps», «Mock» (developer demo evidence) or «NotConfigured».</summary>
    public string Source { get; init; } = "NotConfigured";
    public bool AdoConnected { get; init; }
    public DateTimeOffset CheckedAt { get; init; }
    public string? SourceSnapshot { get; init; }
    public DateTimeOffset? SourceSnapshotAt { get; init; }
    public List<ClosureCheck> Checks { get; init; } = [];
    public List<ClosurePullRequest> PullRequests { get; init; } = [];
    public List<ClosurePipelineRun> Pipelines { get; init; } = [];
    public List<ClosureTestProject> TestProjects { get; init; } = [];
    public List<ClosurePackage> Packages { get; init; } = [];
    public ClosureChangeType ChangeType { get; init; }
    public string ManualTestingRecommendation { get; init; } = "";
    public List<ClosureTestCaseProposal> Proposals { get; init; } = [];
    public bool ScopeLimited { get; init; }
    /// <summary>«acceptance-criteria» or «user».</summary>
    public string? ScopeLimitedBy { get; init; }
    public DateTimeOffset? ScopeLimitedAt { get; init; }
    /// <summary>The Norwegian, ready-to-copy Azure DevOps comment. Never posted by BirkNext.</summary>
    public string AdoComment { get; init; } = "";
    /// <summary>The engine's verdict label and summary at check time (also re-derivable from <see cref="Checks"/>).</summary>
    public string Verdict { get; init; } = "";
    public string VerdictSummary { get; init; } = "";

    public ReadinessEvaluation Evaluate() => StoryClosureVerdict.Evaluate(Checks, CheckedAt);
}

public static class StoryClosureVerdict
{
    public static readonly ReadinessLines Lines = new(
        Ready: "Ready to close: implementation, pull requests, pipelines after merge, tests and dependencies are verified",
        Limits: "Ready with limits: close only after the open points are checked",
        Checking: "Checking the story (read-only; nothing is sent to Azure DevOps)");

    public static ReadinessEvaluation Evaluate(IEnumerable<ClosureCheck> checks, DateTimeOffset? checkedAt) =>
        ReadinessEngine.Evaluate(checks.Select(c => c.ToFact()), Lines, checkedAt);
}
