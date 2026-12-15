using BirkNext.StoryClosure;

namespace BirkNext.Api.Services.StoryClosure;

// The raw evidence the Story closure check gathers (I/O in StoryClosureService and its sources); StoryClosureRules turns it into checks, the verdict,
// the suggested Teknisk testing cases and the Norwegian comment — pure, so every combination is unit-tested without Azure DevOps.

/// <summary>The work item as Azure DevOps has it.</summary>
public sealed record ClosureWorkItem(int Id, string Title, string? Url, string State, string Type, string? AcceptanceCriteria);

/// <summary>What the imported source snapshot says about the changed files.</summary>
/// <param name="Files">Every file path of the snapshot (forward slashes), or null when the snapshot has no complete file index.</param>
/// <param name="ContainsMerge">Whether the snapshot's commit contains the merge commit (Azure DevOps merge base): true, false, or null (not readable).</param>
public sealed record ClosureSourceFacts(string Name, DateTimeOffset AnalyzedAt, string? Commit, IReadOnlyCollection<string>? Files, bool? ContainsMerge, string? ContainsMergeDetail = null);

/// <summary>Dependency and vulnerability facts for the packages the story touched. Today from Dependency Review (declared versions of the imported
/// source) and the newest stored Dependency Health run (advisories); <see cref="Extra"/> is where further Dependency Review facts plug in (in-source
/// version differences, suppressed NuGet warnings, ignore-file entries) through <see cref="IClosureDependencyFacts"/>.</summary>
public sealed record ClosureDependencyFacts
{
    /// <summary>False when no Dependency Review evidence exists for the imported source (the check then says «Not verified»).</summary>
    public bool Available { get; init; }
    public string Source { get; init; } = "Dependency Review";
    public DateTimeOffset? CheckedAt { get; init; }
    public string? Note { get; init; }
    public List<ClosurePackage> Packages { get; init; } = [];
    /// <summary>Packages whose advisories no stored Dependency Health run checked («package version»).</summary>
    public List<string> AdvisoriesNotChecked { get; init; } = [];
    /// <summary>Whether indirect (transitive) packages were checked for advisories: null or false → a Limit «Indirect packages not checked».</summary>
    public bool? IndirectChecked { get; init; }
    /// <summary>Further facts from Dependency Review extensions, already as checks.</summary>
    public List<ClosureCheck> Extra { get; init; } = [];
}

/// <summary>Everything the check knows about one story.</summary>
public sealed record StoryClosureEvidence
{
    public int WorkItemId { get; init; }
    public ClosureWorkItem? WorkItem { get; init; }
    /// <summary>«AzureDevOps», «Mock» or «NotConfigured».</summary>
    public string AdoSource { get; init; } = "NotConfigured";
    public bool AdoConnected { get; init; }
    /// <summary>Why the work item or its pull requests could not be read (null when they were).</summary>
    public string? AdoError { get; init; }
    public DateTimeOffset CheckedAt { get; init; }
    public List<ClosurePullRequest> PullRequests { get; init; } = [];
    public ClosureSourceFacts? Source { get; init; }
    public List<ClosurePipelineRun> Pipelines { get; init; } = [];
    /// <summary>Why the expected pipelines are not fully known (no Pipeline Review of the imported source, a file no definition uses).</summary>
    public string? PipelineMappingLimit { get; init; }
    public List<ClosureTestProject> TestProjects { get; init; } = [];
    public string TestProjectsSource { get; init; } = "Pipeline Review";
    /// <summary>Further Pipeline Review facts about the test steps (likely failures, results not published, unresolved targets), already as checks.</summary>
    public List<ClosureCheck> TestExtra { get; init; } = [];
    /// <summary>Messaging Review's closure hook (2026-12-14): «Run Meldinger røyktest in QA» and the latest stand-in checks, when the story changes
    /// a message handler, the messaging configuration, WolverineFx or the library the services register Wolverine through. Already as checks.</summary>
    public List<ClosureCheck> MessagingExtra { get; init; } = [];
    /// <summary>Gateway Review's closure hook (2026-12-14): «Run Proxy røyktest in QA» and the latest check run, when the story changes the gateway's
    /// project or a package it uses. Already as checks.</summary>
    public List<ClosureCheck> GatewayExtra { get; init; } = [];
    /// <summary>Infrastructure Review's closure hook (2026-12-14): «Run Infrastruktur røyktest i QA in QA» when the story changes Terraform or other
    /// infrastructure files. Already as checks.</summary>
    public List<ClosureCheck> InfrastructureExtra { get; init; } = [];
    public List<ClosureTestResult> TestResults { get; init; } = [];
    public ClosureDependencyFacts Dependencies { get; init; } = new();
    public bool ScopeLimitedByUser { get; init; }
    public DateTimeOffset? ScopeLimitedAt { get; init; }
    /// <summary>Proposal key → the Teknisk testing case already created from it.</summary>
    public IReadOnlyDictionary<string, string> CreatedCases { get; init; } = new Dictionary<string, string>();
}

/// <summary>Links the page uses as fixes.</summary>
public static class ClosureLinks
{
    public const string AdoSettings = "admin/system-settings?section=azure-devops&tab=connection";
    public const string ProjectSources = "project-import";
    public const string PipelineReview = "pipeline-review";
    public const string DependencyReview = "dependency-review";
    public const string ExecutionResults = "execution-results";
}
