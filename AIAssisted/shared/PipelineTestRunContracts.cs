using System.Text.Json.Serialization;
using BirkNext.Readiness;

namespace BirkNext.PipelineReview;

// ── Pipeline Review → Tests: which tests each pipeline really runs ─────────────────────────────────────────────────────────
// 2026-12-14 (test-lead audit of BirkNext: Pipeline Review only said «runs unit tests (dotnet test)»; the M2LB Aspire validation pipeline failed
// with exit code 5 because «dotnet test --report-trx» over Aspire.slnx also ran Aspire.E2ETests, which has no TRX extension). Per runnable
// pipeline: the test projects its test steps run, the ones it builds but never runs, the ones in its folders it neither builds nor runs, the
// opt-in switches in test code, whether results are written and published, and known failure risks. Read from source only: a test step that is
// defined is not a test that ran or passed. Other features read <see cref="PipelineTestRunSummary"/> and the facts of
// <see cref="PipelineTestRunReadiness"/> (shared ReadinessEngine).

/// <summary>How much an observation about a pipeline's test steps matters. Attention: likely to hide or break test results. Info: context.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PipelineTestObservationLevel { Attention, Info }

/// <summary>Stable ids of the test-run observations (tests and other features filter on them).</summary>
public static class PipelineTestObservationIds
{
    /// <summary>A step asks for a reporter (--report-trx) that a test project it runs lacks: likely exit code 5 on Microsoft.Testing.Platform.</summary>
    public const string ReporterMissing = "reporter-missing";
    /// <summary>A test step over a solution (or folder) that holds no test project.</summary>
    public const string SolutionWithoutTests = "solution-without-tests";
    /// <summary>A test step writes a result file, but no step publishes it to the run.</summary>
    public const string ResultsNotPublished = "results-not-published";
    /// <summary>A test step writes no result file and nothing publishes results.</summary>
    public const string ResultsNotProduced = "results-not-produced";
    /// <summary>Results are published only when the tests pass (the publish step has no succeededOrFailed()/always()).</summary>
    public const string ResultsOnlyOnSuccess = "results-only-on-success";
    /// <summary>What a test step runs could not be resolved from the snapshot.</summary>
    public const string TargetUnresolved = "target-unresolved";
    /// <summary>A test step runs only the tests that match a filter.</summary>
    public const string Filtered = "filtered";
}

/// <summary>One observation about a pipeline's test steps, worded from what the files show.</summary>
public sealed record PipelineTestObservation(string Id, PipelineTestObservationLevel Level, string Title, string Detail, PipelineEvidenceRef? Evidence = null);

/// <summary>An opt-in switch: test code runs some tests only when <see cref="Variable"/> is set. <see cref="SetByPipeline"/>: this pipeline sets it.</summary>
public sealed record PipelineTestOptIn(string Variable, string? Value, string TestProject, string File, int Line, bool SetByPipeline)
{
    /// <summary>«M2LB_RUN_E2E=1» (or the variable alone when the value is not a literal).</summary>
    public string Setting => Value is { Length: > 0 } v ? $"{Variable}={v}" : Variable;
    /// <summary>«Opt-in: set M2LB_RUN_E2E=1».</summary>
    public string Text => $"Opt-in: set {Setting}";
}

/// <summary>One test step of a pipeline: what it runs and how it reports.</summary>
public sealed record PipelineTestStepRun
{
    public string Step { get; init; } = "";
    public string? Stage { get; init; }
    public string? Job { get; init; }
    /// <summary>«dotnet test», «DotNetCoreCLI test», «VSTest».</summary>
    public string Command { get; init; } = "";
    /// <summary>«Project», «Solution», «Pattern», «Working directory».</summary>
    public string TargetKind { get; init; } = "";
    /// <summary>The targets after pipeline variables and template parameters are substituted.</summary>
    public List<string> Targets { get; init; } = [];
    public List<string> Solutions { get; init; } = [];
    /// <summary>Names of the test projects the step runs.</summary>
    public List<string> TestProjects { get; init; } = [];
    public string? Filter { get; init; }
    public List<string> ResultFormats { get; init; } = [];
    public string? ResultsOption { get; init; }
    /// <summary>«Published by the task», «Published by «Publish test results»», «Not published», «No result file».</summary>
    public string Results { get; init; } = "";
    public bool ResultsPublished { get; init; }
    /// <summary>Why the targets could not be resolved; null when they were.</summary>
    public string? Unresolved { get; init; }
    public bool ContinueOnError { get; init; }
    public string? Condition { get; init; }
    public PipelineEvidenceRef Evidence { get; init; } = new();
}

/// <summary>Which tests one pipeline runs, builds but does not run, and neither builds nor runs — with opt-ins, result reporting and risks.</summary>
public sealed record PipelineTestRunSummary
{
    public string Pipeline { get; init; } = "";
    public string PipelineName { get; init; } = "";
    public string File { get; init; } = "";
    public List<PipelineTestStepRun> Steps { get; init; } = [];
    /// <summary>Test project names the pipeline's test steps run («Aspire.Tests»).</summary>
    public List<string> Runs { get; init; } = [];
    /// <summary>Test projects a build step builds (in a solution it builds) that no test step runs («Aspire.E2ETests»).</summary>
    public List<string> BuiltNotRun { get; init; } = [];
    /// <summary>Test projects in the folders this pipeline builds, tests or triggers on that it neither builds nor runs.</summary>
    public List<string> NotBuiltOrRun { get; init; } = [];
    /// <summary>The solutions the pipeline builds («Aspire.slnx»).</summary>
    public List<string> SolutionsBuilt { get; init; } = [];
    public List<PipelineTestOptIn> OptIns { get; init; } = [];
    /// <summary>«Published», «Partly published», «Not published», «No result file», «No test step».</summary>
    public string ResultsReporting { get; init; } = "";
    public List<PipelineTestObservation> Observations { get; init; } = [];
    /// <summary>One plain sentence: «Runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).»</summary>
    public string Summary { get; init; } = "";
    /// <summary>Every test step's targets were resolved against the snapshot.</summary>
    public bool Resolved => Steps.All(s => s.Unresolved is null);
}

/// <summary>Pipeline Review's test-run text and the CI/CD evidence version it needs.</summary>
public static class PipelineTestRunText
{
    /// <summary>CI/CD evidence v5 records what build/test steps select and the snapshot's test projects.</summary>
    public const int RequiredCiCdVersion = 5;
    public const string NeedsReanalysis = "This snapshot was analyzed before Source Analysis read which tests a pipeline runs (CI/CD evidence v5). Analyze the archive again in Source Analysis to see them.";
    public const string Boundary = "Read from the pipeline definitions, solutions and test projects in the snapshot. A test step that is defined is not a test that ran or passed.";
}

/// <summary>
/// Readiness facts (shared <see cref="ReadinessEngine"/>) about one pipeline's tests, for any feature that needs to know whether a pipeline really
/// runs the tests a story relies on (Story closure check, Pipeline Review). Area <see cref="Area"/>; labels in <see cref="PipelineTestRunFactLabels"/>.
/// Runs → Ok · Opt-in → Info · Built but not run, Not built or run, results not published or not produced, unresolved targets, no test step → Limit ·
/// a likely failing test step (reporter missing) → Blocker.
/// </summary>
public static class PipelineTestRunReadiness
{
    public const string Area = "pipeline-tests";

    public static IReadOnlyList<ReadinessFact> Facts(PipelineTestRunSummary run)
    {
        var facts = new List<ReadinessFact>();
        var name = run.PipelineName;
        if (run.Steps.Count == 0)
            facts.Add(ReadinessFact.Limit(Area, PipelineTestRunFactLabels.NoTestStep, $"{name} has no test step"));
        if (run.Runs.Count > 0)
            facts.Add(ReadinessFact.Ok(Area, PipelineTestRunFactLabels.Runs, $"{string.Join(", ", run.Runs)} ({name})"));
        foreach (var o in run.Observations.Where(o => o.Id == PipelineTestObservationIds.ReporterMissing))
            facts.Add(ReadinessFact.Blocker(Area, PipelineTestRunFactLabels.LikelyFailure, $"{name}: {o.Title}"));
        if (run.BuiltNotRun.Count > 0)
            facts.Add(ReadinessFact.Limit(Area, PipelineTestRunFactLabels.BuiltNotRun, $"{string.Join(", ", run.BuiltNotRun)} ({name})"));
        if (run.NotBuiltOrRun.Count > 0)
            facts.Add(ReadinessFact.Limit(Area, PipelineTestRunFactLabels.NotBuiltOrRun, $"{string.Join(", ", run.NotBuiltOrRun)} ({name})"));
        foreach (var o in run.OptIns)
            facts.Add(ReadinessFact.Info(Area, PipelineTestRunFactLabels.OptIn, $"set {o.Setting} ({o.TestProject}{(o.SetByPipeline ? $", set by {name}" : "")})"));
        foreach (var o in run.Observations.Where(o => o.Id is PipelineTestObservationIds.ResultsNotPublished or PipelineTestObservationIds.ResultsNotProduced))
            facts.Add(ReadinessFact.Limit(Area, o.Id == PipelineTestObservationIds.ResultsNotPublished ? PipelineTestRunFactLabels.ResultsNotPublished : PipelineTestRunFactLabels.ResultsNotProduced, $"{name}: {o.Detail}"));
        foreach (var o in run.Observations.Where(o => o.Id is PipelineTestObservationIds.TargetUnresolved or PipelineTestObservationIds.SolutionWithoutTests))
            facts.Add(ReadinessFact.Limit(Area, o.Id == PipelineTestObservationIds.TargetUnresolved ? PipelineTestRunFactLabels.Unresolved : PipelineTestRunFactLabels.NoTestsInSolution, $"{name}: {o.Detail}"));
        return facts;
    }

    /// <summary>All pipelines' facts through the shared engine.</summary>
    public static ReadinessEvaluation Evaluate(IEnumerable<PipelineTestRunSummary> runs) =>
        ReadinessEngine.Evaluate(runs.SelectMany(Facts), new ReadinessLines(Ready: "The pipelines run their tests and publish the results"));
}

/// <summary>The labels of <see cref="PipelineTestRunReadiness"/> facts (fact text: «Label: detail»).</summary>
public static class PipelineTestRunFactLabels
{
    public const string Runs = "Runs";
    public const string BuiltNotRun = "Built but not run";
    public const string NotBuiltOrRun = "Not built or run";
    public const string OptIn = "Opt-in";
    public const string ResultsNotPublished = "Test results are not published";
    public const string ResultsNotProduced = "No test result file";
    public const string LikelyFailure = "Test step likely fails";
    public const string NoTestStep = "Runs no tests";
    public const string NoTestsInSolution = "Test step finds no test project";
    public const string Unresolved = "Which tests run is not known";
}
