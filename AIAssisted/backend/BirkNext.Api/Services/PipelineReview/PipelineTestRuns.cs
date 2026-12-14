using System.Text.RegularExpressions;
using BirkNext.PipelineReview;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.PipelineReview;

/// <summary>
/// 2026-12-14 (test-lead audit: Pipeline Review said only «runs unit tests (dotnet test)»; the Aspire validation pipeline failed with exit code 5
/// because «dotnet test --report-trx» over Aspire.slnx also ran Aspire.E2ETests, which lacks the TRX extension). Per runnable pipeline, from the
/// stored CI/CD evidence (v5) only: what each test step selects after pipeline variables and template parameters are substituted, resolved to
/// the snapshot's solutions and test projects; which test projects are run, built but not run, or neither; the opt-in switches in their test
/// code; whether results are written and published; and the failure risks the files show. Nothing is run and no file is read here.
/// </summary>
internal static class PipelineTestRuns
{
    private const string Mtp = "Microsoft.Testing.Platform";

    public static (List<PipelineTestRunSummary> Runs, string? Note) Build(PipelineReviewBuilder.Context ctx, PipelineEvidence cicd)
    {
        if (cicd.AnalyzerVersion < PipelineTestRunText.RequiredCiCdVersion) return ([], PipelineTestRunText.NeedsReanalysis);
        var index = new Inventory(cicd);
        return ([.. ctx.Pipelines.Select(e => Pipeline(ctx, e, index))], null);
    }

    /// <summary>The snapshot's projects and solutions, looked up by path (case-insensitive; an archive may wrap the repository in a top folder).</summary>
    internal sealed class Inventory(PipelineEvidence cicd)
    {
        public List<DotNetProjectInfo> Projects { get; } = cicd.Projects;
        public List<DotNetSolutionInfo> Solutions { get; } = cicd.Solutions;
        public Dictionary<string, DotNetProjectInfo> ByPath { get; } = cicd.Projects.GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        public static string Dir(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

        /// <summary>A file path matched exactly or as a suffix («Aspire/Aspire.slnx» matches «repo/Aspire/Aspire.slnx»), nearest to <paramref name="near"/> first.</summary>
        public static T? Find<T>(IEnumerable<T> items, Func<T, string> path, IEnumerable<string> candidates, string near) where T : class
        {
            foreach (var c in candidates.Where(c => c.Length > 0))
            {
                if (items.FirstOrDefault(i => path(i).Equals(c, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
                var hits = items.Where(i => path(i).EndsWith("/" + c, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count > 0) return hits.OrderByDescending(h => Common(path(h), near)).ThenBy(h => path(h).Length).First();
            }
            return null;
        }

        private static int Common(string a, string b) { var i = 0; while (i < a.Length && i < b.Length && char.ToLowerInvariant(a[i]) == char.ToLowerInvariant(b[i])) i++; return i; }

        /// <summary>The solutions and projects directly in a folder (exact or suffix match), the folder nearest to <paramref name="near"/>.</summary>
        public (List<DotNetSolutionInfo> Solutions, List<DotNetProjectInfo> Projects, string? Folder) In(string folder, string near)
        {
            bool Match(string dir) => folder.Length == 0 ? dir.Length == 0 : dir.Equals(folder, StringComparison.OrdinalIgnoreCase) || dir.EndsWith("/" + folder, StringComparison.OrdinalIgnoreCase);
            var dirs = Solutions.Select(s => Dir(s.Path)).Concat(Projects.Select(p => Dir(p.Path))).Where(Match).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count == 0) return ([], [], null);
            // 2026-12-14: a working directory is relative to the repository root. In an archive with a top folder («PwPrTests/Aspire»), the
            // folder that holds the pipeline file wins (the shallowest one), so «Aspire» is never taken for the AppHost folder «…/Aspire/Aspire».
            bool Holds(string d) => near.StartsWith(d + "/", StringComparison.OrdinalIgnoreCase);
            var dir = dirs.FirstOrDefault(d => d.Equals(folder, StringComparison.OrdinalIgnoreCase))
                ?? dirs.OrderByDescending(Holds).ThenBy(d => Holds(d) ? d.Length : 0).ThenByDescending(d => Common(d, near)).ThenBy(d => d.Length).First();
            return (Solutions.Where(s => Dir(s.Path).Equals(dir, StringComparison.OrdinalIgnoreCase)).ToList(), Projects.Where(p => Dir(p.Path).Equals(dir, StringComparison.OrdinalIgnoreCase)).ToList(), dir);
        }
    }

    /// <summary>What one build or test step selects, resolved: the solutions and projects it builds or runs, or why that is not known.</summary>
    internal sealed record Resolution(string Kind, List<string> Targets, List<DotNetSolutionInfo> Solutions, List<DotNetProjectInfo> Projects, string? Unresolved);

    private static readonly Regex Root = new(@"\$\(\s*(Build\.SourcesDirectory|System\.DefaultWorkingDirectory|Build\.Repository\.LocalPath|Pipeline\.Workspace/s)\s*\)/?|\$\{\{\s*github\.workspace\s*\}\}/?|\$\{?GITHUB_WORKSPACE\}?/?|\$\{?CI_PROJECT_DIR\}?/?", RegexOptions.IgnoreCase);
    private static readonly Regex Variable = new(@"\$\(\s*([A-Za-z0-9_.]+)\s*\)|\$\{\{\s*variables\.([A-Za-z0-9_.]+)\s*\}\}", RegexOptions.IgnoreCase);

    /// <summary>Pipeline variables with a literal path value substituted; the repository-root variables removed; «./» and doubled slashes cleaned.</summary>
    internal static string Expand(string value, IReadOnlyDictionary<string, string> variables)
    {
        var s = value;
        for (var i = 0; i < 3 && Variable.IsMatch(s); i++)
        {
            s = Root.Replace(s, "");
            s = Variable.Replace(s, m => variables.TryGetValue(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, out var v) ? v : m.Value);
        }
        s = Root.Replace(s, "").Replace('\\', '/');
        s = Regex.Replace(s, "/{2,}", "/");
        while (s.StartsWith("./", StringComparison.Ordinal)) s = s[2..];
        return s.Trim().TrimEnd('/') is "." ? "" : s.Trim().TrimEnd('/');
    }

    private static bool Unexpanded(string s) => s.Contains("$(", StringComparison.Ordinal) || s.Contains("${", StringComparison.Ordinal);

    private static Regex Glob(string pattern, bool anchorAnywhere)
    {
        var p = Regex.Escape(pattern.Replace('\\', '/')).Replace(@"\*\*/", "(.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        return new Regex((anchorAnywhere ? "(^|/)" : "^") + p + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Resolve a selection against the snapshot, the way «dotnet test»/«dotnet build»/VSTest would pick files in the working directory.</summary>
    internal static Resolution Resolve(PipelineProjectSelection sel, IReadOnlyDictionary<string, string> variables, Inventory inv, string pipelineFile)
    {
        var wd = sel.WorkingDirectory is null ? "" : Expand(sel.WorkingDirectory, variables);
        var targets = sel.Targets.Select(t => (Exclude: t.StartsWith('!'), Path: Expand(t.TrimStart('!'), variables))).ToList();
        var shown = targets.Select(t => (t.Exclude ? "!" : "") + t.Path).ToList();
        if (Unexpanded(wd)) return new("Working directory", shown, [], [], $"the working directory `{wd}` is an expression or variable without a literal value");
        if (targets.FirstOrDefault(t => Unexpanded(t.Path)) is { Path.Length: > 0 } open) return new("Unresolved", shown, [], [], $"the target `{open.Path}` is an expression or variable without a literal value");
        if (targets.Any(t => t.Path.StartsWith('(')))
            return new("Test plan", shown, [], [], "the VSTest task selects tests from a test plan or test run, which is not in the source");
        var near = pipelineFile;
        string Combine(string path) => path.StartsWith('/') ? path.TrimStart('/') : wd.Length == 0 ? path : $"{wd}/{path}";
        var solutions = new List<DotNetSolutionInfo>();
        var projects = new List<DotNetProjectInfo>();
        var kinds = new List<string>();
        string? unresolved = null;
        void AddSolution(DotNetSolutionInfo s)
        {
            solutions.Add(s);
            projects.AddRange(s.Projects.Select(p => inv.ByPath.GetValueOrDefault(p)).OfType<DotNetProjectInfo>());
        }
        void Folder(string folder, string label)
        {
            var (sln, proj, dir) = inv.In(folder, near);
            if (dir is null && folder.Length == 0 && near.Contains('/')) (sln, proj, dir) = inv.In(near[..near.IndexOf('/')], near);
            if (sln.Count + proj.Count == 0) { unresolved ??= $"no project or solution file in {label}"; return; }
            if (sln.Count > 1 || (sln.Count == 0 && proj.Count > 1) || (sln.Count == 1 && proj.Count > 0))
            { unresolved ??= $"{label} (`{dir}`) holds more than one project or solution file ({string.Join(", ", sln.Select(s => Name(s.Path)).Concat(proj.Select(p => Name(p.Path))).Take(4))}), so the command must name one"; return; }
            if (sln.Count == 1) { kinds.Add("Solution"); AddSolution(sln[0]); }
            else { kinds.Add("Project"); projects.Add(proj[0]); }
        }
        if (targets.Count(t => !t.Exclude) == 0)
        {
            kinds.Add("Working directory");
            Folder(wd, wd.Length == 0 ? "the repository root" : $"the working directory `{wd}`");
        }
        foreach (var (_, path) in targets.Where(t => !t.Exclude))
        {
            if (path.Contains('*') || path.Contains('?'))
            {
                kinds.Add("Pattern");
                if (path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    // An assembly pattern (VSTest, dotnet test *.dll): matched on the file name, taking the assembly name to be the project name.
                    var name = Glob(path[(path.LastIndexOf('/') + 1)..], false);
                    projects.AddRange(inv.Projects.Where(p => p.IsTest && name.IsMatch(p.Name + ".dll")));
                }
                else
                {
                    var glob = Glob(Combine(path), true);
                    var loose = Glob(path, true);
                    var hits = inv.Projects.Where(p => glob.IsMatch(p.Path) || loose.IsMatch(p.Path)).ToList();
                    projects.AddRange(hits);
                    foreach (var s in inv.Solutions.Where(s => glob.IsMatch(s.Path) || loose.IsMatch(s.Path))) AddSolution(s);
                }
                continue;
            }
            if (Regex.IsMatch(path, @"\.slnx?$", RegexOptions.IgnoreCase))
            {
                kinds.Add("Solution");
                if (Inventory.Find(inv.Solutions, s => s.Path, [Combine(path), path], near) is { } s) AddSolution(s);
                else unresolved ??= $"the solution `{path}` is not in this snapshot";
                continue;
            }
            if (Regex.IsMatch(path, @"\.(cs|fs|vb)proj$", RegexOptions.IgnoreCase))
            {
                kinds.Add("Project");
                if (Inventory.Find(inv.Projects, p => p.Path, [Combine(path), path], near) is { } p) projects.Add(p);
                else unresolved ??= $"the project `{path}` is not in this snapshot";
                continue;
            }
            if (Regex.IsMatch(path, @"\.(dll|exe)$", RegexOptions.IgnoreCase))
            {
                kinds.Add("Project");
                var file = path[(path.LastIndexOf('/') + 1)..];
                if (inv.Projects.FirstOrDefault(p => (p.Name + path[path.LastIndexOf('.')..]).Equals(file, StringComparison.OrdinalIgnoreCase)) is { } p) projects.Add(p);
                else unresolved ??= $"no project in this snapshot builds `{file}`";
                continue;
            }
            kinds.Add("Folder");
            Folder(Combine(path), $"the folder `{path}`");
        }
        foreach (var (_, path) in targets.Where(t => t.Exclude))
        {
            // «!**\*TestAdapter.dll» excludes by assembly name; a folder exclusion («!**\obj\**») names no assembly and removes no project.
            var last = path[(path.LastIndexOf('/') + 1)..];
            var name = last.Contains('.') ? Glob(last, false) : null;
            var glob = Glob(Combine(path), true);
            projects.RemoveAll(p => name?.IsMatch(p.Name + ".dll") == true || glob.IsMatch(p.Path));
        }
        var kind = kinds.Where(k => k != "Working directory").Distinct().FirstOrDefault() ?? kinds.FirstOrDefault() ?? "Project";
        if (kinds.Contains("Working directory") && solutions.Count > 0) kind = "Solution";
        return new(kind, shown, [.. solutions.DistinctBy(s => s.Path)], [.. projects.DistinctBy(p => p.Path)], unresolved);
    }

    internal static string Name(string path) => System.IO.Path.GetFileName(path);
    private static string Bare(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

    private static IReadOnlyDictionary<string, string> Variables(PipelineReviewBuilder.Context ctx, EffectivePipeline e)
    {
        // The pipeline's own literal variables win; templates it expands may declare more.
        var vars = new Dictionary<string, string>(e.Definition.PathVariables, StringComparer.OrdinalIgnoreCase);
        foreach (var x in e.Expansions)
            if (ctx.Definitions.TryGetValue(x.File, out var t)) foreach (var (k, v) in t.PathVariables) vars.TryAdd(k, v);
        return vars;
    }

    private static PipelineEvidenceRef Ref(EffectivePipeline e, EStep s) => new()
    {
        File = s.File, Line = s.Step.Line, Pipeline = e.Id, Stage = s.Stage, Job = s.JobKey[(s.JobKey.IndexOf('|') + 1)..], Step = s.Step.Name, Condition = s.Step.Condition, TemplateOrigin = s.Origin,
    };

    private static bool Compatible(string publishFormat, IReadOnlyCollection<string> formats)
    {
        var f = publishFormat.ToLowerInvariant();
        if (formats.Count == 0) return false;
        if (f.Contains("vstest") || f.Contains("trx")) return formats.Contains("trx");
        if (f.Contains("junit")) return formats.Contains("junit");
        if (f.Contains("nunit")) return formats.Contains("nunit");
        if (f.Contains("xunit")) return formats.Any(x => x.StartsWith("xunit", StringComparison.Ordinal));
        return true;
    }

    internal static PipelineTestRunSummary Pipeline(PipelineReviewBuilder.Context ctx, EffectivePipeline e, Inventory inv)
    {
        var name = ctx.Name(e.Id);
        var vars = Variables(ctx, e);
        var observations = new List<PipelineTestObservation>();
        var built = new List<DotNetProjectInfo>();
        var solutionsBuilt = new List<DotNetSolutionInfo>();
        var scope = new List<string>();
        var stepRuns = new List<PipelineTestStepRun>();
        var run = new List<DotNetProjectInfo>();
        var publishers = e.Steps.Where(s => s.Step.ResultsPublish is not null).ToList();

        foreach (var s in e.Steps.Where(s => s.Step.Selection is not null))
        {
            var sel = s.Step.Selection!;
            var r = Resolve(sel, vars, inv, e.Definition.File);
            scope.AddRange(r.Solutions.Select(x => Inventory.Dir(x.Path)));
            if (sel.WorkingDirectory is { } wd && Expand(wd, vars) is { Length: > 0 } w && !Unexpanded(w)) scope.Add(w);
            var isTest = !sel.Command.EndsWith("build", StringComparison.Ordinal);
            if (!isTest)
            {
                built.AddRange(r.Projects);
                solutionsBuilt.AddRange(r.Solutions);
                continue;
            }
            if (!sel.NoBuild && sel.Command != "VSTest") built.AddRange(r.Projects);
            var tests = r.Projects.Where(p => p.IsTest).ToList();
            run.AddRange(tests);
            var evidence = Ref(e, s);
            var label = PipelineReviewBuilder.Friendly(s.Step);
            // Result files and who publishes them.
            var publisher = publishers.Where(p => p.JobKey == s.JobKey && p.Order > s.Order).Concat(publishers.Where(p => p.JobKey != s.JobKey))
                .FirstOrDefault(p => Compatible(p.Step.ResultsPublish!.Format, sel.ResultFormats));
            string results;
            var published = false;
            if (sel.PublishesResults) { results = "Published by the task"; published = true; }
            else if (sel.ResultFormats.Count == 0)
            {
                results = "No result file";
                observations.Add(new(PipelineTestObservationIds.ResultsNotProduced, PipelineTestObservationLevel.Attention, $"«{label}» writes no test result file",
                    publishers.Count > 0
                        ? $"The step asks for no result format (no --report-trx or --logger trx), so «{PipelineReviewBuilder.Friendly(publishers[0].Step)}» has no result of this step to publish."
                        : "The step asks for no result format (no --report-trx or --logger trx) and no step publishes test results, so the run shows no test results.", evidence));
            }
            else if (publisher is null)
            {
                results = "Not published";
                observations.Add(new(PipelineTestObservationIds.ResultsNotPublished, PipelineTestObservationLevel.Attention, $"«{label}» writes {string.Join(", ", sel.ResultFormats.Select(f => f.ToUpperInvariant()))} results that no step publishes",
                    $"The step writes {string.Join(", ", sel.ResultFormats.Select(f => f.ToUpperInvariant()))} ({sel.ResultsOption}), but no PublishTestResults step (or test-report action) publishes them, so the run shows no test results.", evidence));
            }
            else
            {
                results = $"Published by «{PipelineReviewBuilder.Friendly(publisher.Step)}»";
                published = true;
                if (!PipelineConditions.Tolerant(publisher.Step.Condition))
                    observations.Add(new(PipelineTestObservationIds.ResultsOnlyOnSuccess, PipelineTestObservationLevel.Attention, $"Results of «{label}» are published only when the tests pass",
                        $"«{PipelineReviewBuilder.Friendly(publisher.Step)}» has no «condition: succeededOrFailed()» (or always()), so a failing test run skips it and its results are not shown.", Ref(e, publisher)));
            }
            if (r.Unresolved is { } why)
                observations.Add(new(PipelineTestObservationIds.TargetUnresolved, PipelineTestObservationLevel.Attention, $"Which tests «{label}» runs is not known", $"{char.ToUpperInvariant(why[0])}{why[1..]}.", evidence));
            else if (tests.Count == 0 && r.Solutions.Count > 0)
                observations.Add(new(PipelineTestObservationIds.SolutionWithoutTests, PipelineTestObservationLevel.Attention, $"«{label}» finds no test project",
                    $"{string.Join(", ", r.Solutions.Select(x => Name(x.Path)))} lists no test project in this snapshot, so the step runs no tests.", evidence));
            else if (tests.Count == 0 && r.Unresolved is null)
                observations.Add(new(PipelineTestObservationIds.SolutionWithoutTests, PipelineTestObservationLevel.Attention, $"«{label}» finds no test project",
                    $"{(r.Targets.Count == 0 ? "The project in its working directory" : string.Join(", ", r.Targets))} is not a test project in this snapshot, so the step runs no tests.", evidence));
            if (sel.Filter is { Length: > 0 } filter)
                observations.Add(new(PipelineTestObservationIds.Filtered, PipelineTestObservationLevel.Info, $"«{label}» runs only the tests that match a filter", $"Filter `{filter}`: tests outside it are not run.", evidence));
            // Known failure risk: a Microsoft.Testing.Platform reporter option the selected test projects do not all have.
            if (sel.ResultsOption is { } opt && opt.Equals("--report-trx", StringComparison.OrdinalIgnoreCase) && tests.Where(p => !p.TrxReport).ToList() is { Count: > 0 } missing)
            {
                var mtp = missing.All(p => p.Runner == Mtp);
                var basis = missing.Select(p => p.RunnerBasis).FirstOrDefault(b => b is not null);
                var over = r.Solutions.Count > 0 ? $"runs {string.Join(", ", r.Solutions.Select(x => Name(x.Path)))}, which includes" : "runs";
                observations.Add(new(PipelineTestObservationIds.ReporterMissing, PipelineTestObservationLevel.Attention,
                    $"Likely failure (exit code 5): {string.Join(", ", missing.Select(p => p.Name))} {(missing.Count == 1 ? "has" : "have")} no TRX report extension",
                    $"«{label}» asks for --report-trx and {over} {string.Join(", ", missing.Select(p => p.Name))} without Microsoft.Testing.Extensions.TrxReport. "
                    + (mtp ? $"With the Microsoft.Testing.Platform runner ({basis}) the unknown option stops {(missing.Count == 1 ? "that test project" : "those test projects")} with exit code 5."
                           : "When «dotnet test» runs them on Microsoft.Testing.Platform, the unknown option stops them with exit code 5 (the files do not say which runner is used).")
                    + " Add the package, or run only the projects that have it (dotnet test --project …).", evidence));
            }
            var job = e.Job(s.JobKey);
            stepRuns.Add(new PipelineTestStepRun
            {
                Step = label, Stage = s.Stage, Job = job?.Name, Command = sel.Command, TargetKind = r.Kind, Targets = r.Targets, Solutions = [.. r.Solutions.Select(x => Name(x.Path))],
                TestProjects = [.. tests.Select(p => p.Name)], Filter = sel.Filter, ResultFormats = sel.ResultFormats, ResultsOption = sel.ResultsOption, Results = results, ResultsPublished = published,
                Unresolved = r.Unresolved, ContinueOnError = s.Step.ContinueOnError || job?.ContinueOnError == true, Condition = s.Step.Condition ?? job?.Condition, Evidence = evidence,
            });
        }

        // Scope of «not built or run»: the folders of the solutions it builds or tests, its working directories and its trigger path filters.
        foreach (var t in e.Definition.Triggers.SelectMany(t => t.PathsInclude))
        {
            var folder = Regex.Replace(t.Replace('\\', '/'), @"(/\*\*?)+$|\*.*$", "").Trim('/');
            if (folder.Length > 0 && !folder.Contains('.')) scope.Add(folder);
        }
        var runNames = run.Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var builtTests = built.Where(p => p.IsTest && !runNames.Contains(p.Path)).DistinctBy(p => p.Path).ToList();
        var builtNames = built.Select(p => p.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scopes = scope.Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var neither = stepRuns.Count == 0 && builtTests.Count == 0 && built.Count == 0 ? []
            : inv.Projects.Where(p => p.IsTest && !runNames.Contains(p.Path) && !builtNames.Contains(p.Path)
                && scopes.Any(sc => ("/" + p.Path).Contains("/" + sc + "/", StringComparison.OrdinalIgnoreCase))).ToList();
        var listed = run.Concat(builtTests).Concat(neither).DistinctBy(p => p.Path).ToList();
        var setHere = e.Definition.OptInsSet.Concat(e.Expansions.SelectMany(x => ctx.Definitions.TryGetValue(x.File, out var d) ? d.OptInsSet : [])).ToHashSet(StringComparer.Ordinal);
        var optIns = listed.SelectMany(p => p.OptIns.Select(o => new PipelineTestOptIn(o.Variable, o.Value, p.Name, o.File, o.Line, setHere.Contains(o.Variable)))).ToList();

        var reporting = stepRuns.Count == 0 ? "No test step"
            : stepRuns.All(s => s.ResultsPublished) ? "Published"
            : stepRuns.Any(s => s.ResultsPublished) ? "Partly published"
            : stepRuns.All(s => s.ResultFormats.Count == 0) ? "No result file" : "Not published";
        var summary = new PipelineTestRunSummary
        {
            Pipeline = e.Id, PipelineName = name, File = e.Definition.File, Steps = stepRuns,
            Runs = [.. run.Select(p => p.Name).Distinct(StringComparer.Ordinal)], BuiltNotRun = [.. builtTests.Select(p => p.Name)], NotBuiltOrRun = [.. neither.Select(p => p.Name).Distinct(StringComparer.Ordinal).Take(30)],
            SolutionsBuilt = [.. solutionsBuilt.Select(x => Name(x.Path)).Distinct(StringComparer.Ordinal)], OptIns = optIns, ResultsReporting = reporting,
            Observations = [.. observations.OrderBy(o => o.Level).ThenBy(o => o.Id, StringComparer.Ordinal)],
        };
        return summary with { Summary = Sentence(summary, story: false) };
    }

    /// <summary>
    /// The plain sentence about a pipeline's tests. Story form (names in `backticks`): «builds the `Aspire` solution and runs `Aspire.Tests`;
    /// `Aspire.E2ETests` is built but not run (opt-in `M2LB_RUN_E2E=1`)». Summary form (no backticks, starts with a capital).
    /// </summary>
    internal static string Sentence(PipelineTestRunSummary s, bool story)
    {
        string Q(string x) => story ? $"`{x}`" : x;
        string Join(IEnumerable<string> items) { var l = items.ToList(); return l.Count <= 1 ? string.Concat(l) : $"{string.Join(", ", l.Take(l.Count - 1))} and {l[^1]}"; }
        string OptIn(string project) => s.OptIns.Where(o => o.TestProject == project).Select(o => Q(o.Setting)).ToList() is { Count: > 0 } o ? $" (opt-in {string.Join(", ", o)}{(s.OptIns.Any(x => x.TestProject == project && x.SetByPipeline) ? ", set by this pipeline" : "")})" : "";
        var built = s.SolutionsBuilt.Count > 0 ? $"builds the {Join(s.SolutionsBuilt.Select(x => Q(Bare(x))))} solution{(s.SolutionsBuilt.Count > 1 ? "s" : "")} and " : "";
        var runs = s.Runs.Count > 0 ? $"runs {Join(s.Runs.Select(r => Q(r) + OptIn(r)))}"
            : s.Steps.Count == 0 ? "runs no test step"
            : s.Steps.Any(x => x.Unresolved is not null) ? "runs tests that cannot be traced to a test project" : "runs a test step that finds no test project";
        var parts = new List<string> { built + runs };
        if (s.BuiltNotRun.Count > 0) parts.Add($"{Join(s.BuiltNotRun.Select(p => Q(p) + (s.BuiltNotRun.Count == 1 ? "" : OptIn(p))))} {(s.BuiltNotRun.Count == 1 ? "is" : "are")} built but not run{(s.BuiltNotRun.Count == 1 ? OptIn(s.BuiltNotRun[0]) : "")}");
        if (s.NotBuiltOrRun.Count > 0) parts.Add($"{Join(s.NotBuiltOrRun.Take(5).Select(Q))}{(s.NotBuiltOrRun.Count > 5 ? $" and {s.NotBuiltOrRun.Count - 5} more" : "")} {(s.NotBuiltOrRun.Count == 1 ? "is" : "are")} neither built nor run");
        var text = string.Join("; ", parts);
        return story ? text : char.ToUpperInvariant(text[0]) + text[1..] + ".";
    }
}
