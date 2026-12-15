using Path = System.IO.Path;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BirkNext.Readiness;
using BirkNext.StoryClosure;

namespace BirkNext.Api.Services.StoryClosure;

/// <summary>
/// The Story closure check's rules: evidence → checks (one kit CheckRow and one readiness fact each), the verdict (the shared readiness engine),
/// the manual-testing recommendation, the suggested Teknisk testing cases and the Norwegian Azure DevOps comment. Pure and deterministic.
/// Status honesty: anything BirkNext could not read is «Not verified» (a Limit), never green; what the developer wrote is «Reported», never verified.
/// </summary>
public static partial class StoryClosureRules
{
    public const string OriginReview = "story-closure";
    /// <summary>The status of a linked pull request Azure DevOps did not return (its <c>Description</c> then says why).</summary>
    public const string NotReadableStatus = "not-readable";
    private static readonly CultureInfo Nb = CultureInfo.GetCultureInfo("nb-NO");

    public static StoryClosureResult Build(StoryClosureEvidence e)
    {
        var checks = new List<ClosureCheck>();
        var merged = e.PullRequests.Where(p => p.Merged).ToList();
        DateTimeOffset? mergedAt = merged.Select(p => p.MergedAt).Where(d => d is not null).Max();
        var changed = merged.SelectMany(p => p.ChangedFiles).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var deleted = merged.SelectMany(p => p.DeletedFiles).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var (changeType, runtimeProjects) = Classify(changed.Concat(deleted));
        var scopeByCriteria = AcceptanceCriteriaLimitScope(e.WorkItem?.AcceptanceCriteria, e.Pipelines.Select(p => p.Pipeline));
        var scopeLimited = e.ScopeLimitedByUser || scopeByCriteria;
        var scopeBy = e.ScopeLimitedByUser ? "user" : scopeByCriteria ? "acceptance-criteria" : null;

        Implementation(e, checks, merged, mergedAt, changed, deleted);
        PullRequests(e, checks, merged);
        Pipelines(e, checks, merged);
        Tests(e, checks, mergedAt);
        Dependencies(e, checks, scopeLimited, scopeBy);
        var (recommendation, recommendationNb) = Recommendation(changeType, runtimeProjects, changed.Count);
        ManualTesting(e, checks, changeType, recommendation, recommendationNb);

        var proposals = Propose(e, changeType, runtimeProjects, scopeLimited);
        var evaluation = StoryClosureVerdict.Evaluate(checks, e.CheckedAt);
        var result = new StoryClosureResult
        {
            WorkItemId = e.WorkItemId, Title = e.WorkItem?.Title ?? $"Work item {e.WorkItemId}", WorkItemUrl = e.WorkItem?.Url, WorkItemState = e.WorkItem?.State,
            WorkItemType = e.WorkItem?.Type, AcceptanceCriteria = PlainText(e.WorkItem?.AcceptanceCriteria), Source = e.AdoSource, AdoConnected = e.AdoConnected,
            CheckedAt = e.CheckedAt, SourceSnapshot = e.Source?.Name, SourceSnapshotAt = e.Source?.AnalyzedAt, Checks = checks, PullRequests = e.PullRequests,
            Pipelines = e.Pipelines, TestProjects = e.TestProjects, Packages = e.Dependencies.Packages, ChangeType = changeType, ManualTestingRecommendation = recommendation,
            Proposals = proposals, ScopeLimited = scopeLimited, ScopeLimitedBy = scopeBy, ScopeLimitedAt = e.ScopeLimitedByUser ? e.ScopeLimitedAt : null,
            Verdict = evaluation.Label, VerdictSummary = evaluation.Summary,
        };
        return result with { AdoComment = Comment(result, evaluation, recommendationNb) };
    }

    // ── 1. Implementation in source ────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static void Implementation(StoryClosureEvidence e, List<ClosureCheck> checks, List<ClosurePullRequest> merged, DateTimeOffset? mergedAt,
        List<string> changed, List<string> deleted)
    {
        const string g = ClosureGroups.Implementation;
        if (!e.AdoConnected) { checks.Add(NotConnected(g, "impl-files", "Changed files in the imported source", "endrede filer i kildekoden", e.CheckedAt)); return; }
        if (e.AdoError is { } error)
        {
            checks.Add(Check(g, "impl-files", "Changed files in the imported source", $"Not verified: the work item could not be read ({error})", ClosureCheckStatus.NotVerified,
                "Azure DevOps", e.CheckedAt, $"Endrede filer er ikke sjekket: arbeidselementet kunne ikke leses ({error}).", fixLabel: "Check again", fixAction: "recheck"));
            return;
        }
        if (merged.Count == 0)
        {
            checks.Add(Check(g, "impl-files", "Changed files in the imported source", "Not verified: no merged pull request to compare", ClosureCheckStatus.NotVerified,
                "Azure DevOps pull requests", e.CheckedAt, "Endrede filer er ikke sjekket: ingen merget pull request."));
            return;
        }
        var source = e.Source;
        if (source is null)
        {
            checks.Add(Check(g, "impl-files", "Changed files in the imported source", "Not verified: no imported source for this project", ClosureCheckStatus.NotVerified,
                "Project sources", e.CheckedAt, "Endrede filer er ikke sjekket mot kildekoden: ingen importert kildekode.", "Import the project's source in Prosjektkilder.",
                "Open Prosjektkilder", ClosureLinks.ProjectSources));
            return;
        }
        var older = mergedAt is { } m && source.AnalyzedAt < m;
        var sourceText = $"{source.Name} (analysed {Stamp(source.AnalyzedAt)})";
        if (older)
        {
            checks.Add(Check(g, "impl-files", "Changed files in the imported source", $"Not verified: the imported source predates the merge ({Stamp(mergedAt)})", ClosureCheckStatus.Limited,
                sourceText, e.CheckedAt, $"Importert kildekode ({source.Name}) er eldre enn merge {StampNb(mergedAt)}: importer kildekoden på nytt.",
                "Import the source again after the merge.", "Open Prosjektkilder", ClosureLinks.ProjectSources));
            return;
        }
        if (source.Files is not { } files)
        {
            checks.Add(Check(g, "impl-files", "Changed files in the imported source", "Not verified: the imported source has no complete file list", ClosureCheckStatus.NotVerified,
                sourceText, e.CheckedAt, "Endrede filer er ikke sjekket: den importerte kildekoden mangler filoversikt.", "Import the source again to build the file list.",
                "Open Prosjektkilder", ClosureLinks.ProjectSources));
        }
        else
        {
            var index = new SourceIndex(files);
            var missing = changed.Where(f => !index.Contains(f)).ToList();
            var stillThere = deleted.Where(index.Contains).ToList();
            if (missing.Count + stillThere.Count == 0)
                checks.Add(Check(g, "impl-files", "Changed files in the imported source", $"All {changed.Count} changed file(s) are in the imported source" + (deleted.Count > 0 ? $"; {deleted.Count} deleted file(s) are gone" : ""),
                    ClosureCheckStatus.Verified, sourceText, e.CheckedAt, $"Alle {changed.Count} endrede filer finnes i importert kildekode ({source.Name})."));
            else
                checks.Add(Check(g, "impl-files", "Changed files in the imported source",
                    $"{missing.Count + stillThere.Count} of {changed.Count + deleted.Count} changed file(s) do not match the imported source",
                    ClosureCheckStatus.Failed, sourceText, e.CheckedAt,
                    $"{missing.Count + stillThere.Count} endrede filer stemmer ikke med importert kildekode ({source.Name}).",
                    string.Join("; ", missing.Take(5).Select(f => "missing " + f).Concat(stillThere.Take(5).Select(f => "still present " + f)))));
        }
        var mergeCommit = merged.Select(p => p.MergeCommit).FirstOrDefault(c => c is { Length: > 0 });
        switch (source.ContainsMerge)
        {
            case true:
                checks.Add(Check(g, "impl-lines", "Changed lines", $"The imported commit {Short(source.Commit)} contains the merge commit {Short(mergeCommit)}", ClosureCheckStatus.Verified,
                    "Azure DevOps merge base", e.CheckedAt, $"Importert kildekode (commit {Short(source.Commit)}) inneholder merge-commit {Short(mergeCommit)}.",
                    "Later commits may still change these lines."));
                break;
            case false:
                checks.Add(Check(g, "impl-lines", "Changed lines", $"The imported commit {Short(source.Commit)} does not contain the merge commit {Short(mergeCommit)}", ClosureCheckStatus.Limited,
                    "Azure DevOps merge base", e.CheckedAt, $"Importert kildekode (commit {Short(source.Commit)}) inneholder ikke merge-commit {Short(mergeCommit)}.",
                    "Import the source from the target branch after the merge.", "Open Prosjektkilder", ClosureLinks.ProjectSources));
                break;
            default:
                checks.Add(Check(g, "impl-lines", "Changed lines", "Not verified: " + (source.ContainsMergeDetail ?? "the imported commit could not be compared with the merge commit"),
                    ClosureCheckStatus.NotVerified, "Azure DevOps merge base", e.CheckedAt, "Endrede linjer er ikke sjekket: importert commit kunne ikke sammenlignes med merge-commit.",
                    "The snapshot keeps file names, not file text; the lines are verified when its commit contains the merge."));
                break;
        }
    }

    // ── 2. Pull requests ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static void PullRequests(StoryClosureEvidence e, List<ClosureCheck> checks, List<ClosurePullRequest> merged)
    {
        const string g = ClosureGroups.PullRequests;
        if (!e.AdoConnected) { checks.Add(NotConnected(g, "pr", "Linked pull requests", "pull requests", e.CheckedAt)); return; }
        if (e.AdoError is { } error)
        {
            checks.Add(Check(g, "pr", "Linked pull requests", $"Not verified: {error}", ClosureCheckStatus.NotVerified, "Azure DevOps", e.CheckedAt,
                $"Pull requests er ikke sjekket: {error}.", fixLabel: "Check again", fixAction: "recheck"));
            return;
        }
        if (e.PullRequests.Count == 0)
        {
            checks.Add(Check(g, "pr", "Linked pull requests", "None: the work item has no linked pull request", ClosureCheckStatus.Failed, "Azure DevOps work item links", e.CheckedAt,
                "Ingen pull request er koblet til brukerhistorien.", "Link the pull request to the work item in Azure DevOps."));
            return;
        }
        foreach (var pr in e.PullRequests)
        {
            var label = $"Pull request {pr.Id}";
            var src = $"Azure DevOps pull request {pr.Id}";
            if (pr.Merged && pr.Approved)
                checks.Add(Check(g, $"pr-{pr.Id}", label, $"Merged {Stamp(pr.MergedAt)} into {pr.TargetBranch}; approved by {string.Join(", ", pr.ApprovedBy)}", ClosureCheckStatus.Verified,
                    src, e.CheckedAt, $"PR {pr.Id} er merget til {pr.TargetBranch} {StampNb(pr.MergedAt)} og godkjent.", pr.Title));
            else if (pr.Merged)
                checks.Add(Check(g, $"pr-{pr.Id}", label, $"Merged {Stamp(pr.MergedAt)} without a recorded approval", ClosureCheckStatus.Limited, src, e.CheckedAt,
                    $"PR {pr.Id} er merget uten registrert godkjenning.", pr.Title));
            else if (pr.Status == NotReadableStatus)
                checks.Add(Check(g, $"pr-{pr.Id}", label, $"Not verified: the pull request could not be read{(pr.Description is { Length: > 0 } why ? $" ({why})" : "")}",
                    ClosureCheckStatus.NotVerified, src, e.CheckedAt, $"PR {pr.Id} kunne ikke leses.", fixLabel: "Check again", fixAction: "recheck"));
            else if (string.Equals(pr.Status, "abandoned", StringComparison.OrdinalIgnoreCase))
                checks.Add(Check(g, $"pr-{pr.Id}", label, "Abandoned: not counted", ClosureCheckStatus.Info, src, e.CheckedAt, $"PR {pr.Id} er forkastet og telles ikke.", pr.Title));
            else
                checks.Add(Check(g, $"pr-{pr.Id}", label, $"Not merged ({(pr.Status.Length > 0 ? pr.Status : "unknown")})", ClosureCheckStatus.Failed, src, e.CheckedAt,
                    $"PR {pr.Id} er ikke merget ({pr.Status}).", pr.Title));
            if (pr.Claims.Count > 0)
                checks.Add(Check(g, $"pr-{pr.Id}-claims", $"Reported in pull request {pr.Id}", string.Join("; ", pr.Claims.Select(c => c.Text)), ClosureCheckStatus.Reported,
                    $"Pull request {pr.Id} description", e.CheckedAt, $"Rapportert av utvikler i PR {pr.Id}: {string.Join("; ", pr.Claims.Select(c => c.Text))}",
                    "Reported by the developer. BirkNext has not verified these results."));
        }
        if (merged.Count == 0 && e.PullRequests.All(p => string.Equals(p.Status, "abandoned", StringComparison.OrdinalIgnoreCase)))
            checks.Add(Check(g, "pr-none-merged", "Merged pull request", "None: every linked pull request is abandoned", ClosureCheckStatus.Failed, "Azure DevOps", e.CheckedAt,
                "Ingen koblet pull request er merget."));
    }

    // ── 3. Pipeline runs after the merge ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static void Pipelines(StoryClosureEvidence e, List<ClosureCheck> checks, List<ClosurePullRequest> merged)
    {
        const string g = ClosureGroups.Pipelines;
        if (!e.AdoConnected) { checks.Add(NotConnected(g, "pipe", "Pipeline runs after the merge", "pipelinekjøringer etter merge", e.CheckedAt)); return; }
        if (e.AdoError is not null || merged.Count == 0)
        {
            checks.Add(Check(g, "pipe", "Pipeline runs after the merge", "Not verified: no merged pull request, so there is no merge to read runs after", ClosureCheckStatus.NotVerified,
                "Azure DevOps builds", e.CheckedAt, "Pipelinekjøringer er ikke sjekket: ingen merget pull request."));
            return;
        }
        if (e.PipelineMappingLimit is { } limit)
            checks.Add(Check(g, "pipe-mapping", "Pipelines the change starts", limit, ClosureCheckStatus.Limited, "Pipeline Review", e.CheckedAt,
                $"Hvilke pipelines endringen starter er ikke helt kjent: {limit}", "Unknown pipelines are never counted as green.", "Open Pipeline Review", ClosureLinks.PipelineReview));
        if (e.Pipelines.Count == 0)
        {
            checks.Add(Check(g, "pipe", "Pipeline runs after the merge", "Not verified: no pipeline was found for the changed files", ClosureCheckStatus.NotVerified,
                "Azure DevOps builds and Pipeline Review", e.CheckedAt, "Ingen pipeline ble funnet for de endrede filene.", null, "Open Pipeline Review", ClosureLinks.PipelineReview));
            return;
        }
        foreach (var p in e.Pipelines)
        {
            var (value, status, nb) = p.State switch
            {
                PipelineRunState.Succeeded => ($"Succeeded {Stamp(p.FinishedAt)}{Build(p)}", ClosureCheckStatus.Verified, $"grønn etter merge{BuildNb(p)}"),
                PipelineRunState.PartiallySucceeded => ($"Partially succeeded {Stamp(p.FinishedAt)}{Build(p)}: some steps failed and were allowed to continue", ClosureCheckStatus.Limited, $"delvis vellykket{BuildNb(p)}"),
                PipelineRunState.Failed => ($"Failed {Stamp(p.FinishedAt)}{Build(p)}", ClosureCheckStatus.Failed, $"feilet etter merge{BuildNb(p)}"),
                PipelineRunState.Canceled => ($"Canceled {Stamp(p.FinishedAt)}{Build(p)}", ClosureCheckStatus.Failed, $"avbrutt{BuildNb(p)}"),
                PipelineRunState.InProgress => ($"Running{Build(p)}: the result is not known yet", ClosureCheckStatus.Limited, "kjører fortsatt; resultat ikke kjent"),
                PipelineRunState.NotRunSinceMerge => ("Not run since the merge", ClosureCheckStatus.Limited, "ikke kjørt etter merge"),
                PipelineRunState.NotConnected => ("Not verified: Azure DevOps not connected", ClosureCheckStatus.NotVerified, "ikke sjekket (Azure DevOps ikke tilkoblet)"),
                _ => ($"Not readable{(p.Detail is { Length: > 0 } d ? ": " + d : "")}", ClosureCheckStatus.NotVerified, "kunne ikke leses"),
            };
            var tags = p.Environments.Select(env => "Deploys to " + env).ToList();
            if (p.HasVulnerabilityScan) tags.Add("Vulnerability scan");
            checks.Add(Check(g, "pipe-" + Slug(p.Pipeline), $"Pipeline «{p.Pipeline}»", value, status, "Azure DevOps builds", e.CheckedAt, $"{p.Pipeline}: {nb}.",
                p.Basis, p.Url is { Length: > 0 } ? "Open the run in Azure DevOps" : null, p.Url, tags: tags));
        }
    }

    private static string Build(ClosurePipelineRun p) => p.BuildNumber is { Length: > 0 } b ? $", build {b}" : "";
    private static string BuildNb(ClosurePipelineRun p) => p.BuildNumber is { Length: > 0 } b ? $" (bygg {b})" : "";

    // ── 4. Automated tests ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static void Tests(StoryClosureEvidence e, List<ClosureCheck> checks, DateTimeOffset? mergedAt)
    {
        const string g = ClosureGroups.Tests;
        if (e.TestProjects.Count == 0)
            checks.Add(Check(g, "tests-projects", "Test projects the pipelines run", $"Not verified: {e.TestProjectsSource} found no test step in the pipelines that touch the change",
                ClosureCheckStatus.NotVerified, e.TestProjectsSource, e.CheckedAt, "Hvilke testprosjekter pipelinene kjører er ikke kjent.", null, "Open Pipeline Review", ClosureLinks.PipelineReview));
        foreach (var t in e.TestProjects)
        {
            var trx = t.PublishesTrx switch { true => "; publishes TRX", false => "; does not publish TRX", _ => "; TRX publishing not known" };
            var (value, status, nb) = t.Kind switch
            {
                TestProjectRunKind.Runs => ($"Runs in {t.Pipeline}{trx}", ClosureCheckStatus.Info, $"{t.Project} kjøres i {t.Pipeline}."),
                TestProjectRunKind.BuiltOnly => ($"Built only in {t.Pipeline}: not run", ClosureCheckStatus.Limited, $"{t.Project} bygges, men kjøres ikke i {t.Pipeline}."),
                TestProjectRunKind.NotBuiltOrRun => ($"Neither built nor run in {t.Pipeline}", ClosureCheckStatus.Limited, $"{t.Project} bygges ikke og kjøres ikke i {t.Pipeline}."),
                TestProjectRunKind.OptIn => ($"Runs only on opt-in in {t.Pipeline}{(t.OptInVariable is { Length: > 0 } v ? $" ({v})" : "")}", ClosureCheckStatus.Limited,
                    $"{t.Project} kjøres bare ved opt-in i {t.Pipeline}{(t.OptInVariable is { Length: > 0 } v2 ? $" ({v2})" : "")}."),
                _ => ($"Not known whether {t.Pipeline} runs it", ClosureCheckStatus.Info, $"Ukjent om {t.Pipeline} kjører {t.Project}."),
            };
            checks.Add(Check(g, $"tests-{Slug(t.Pipeline)}-{Slug(t.Project)}", t.Project, value, status, t.Source, e.CheckedAt, nb,
                "A test step in the pipeline is configuration, not a result."));
        }
        checks.AddRange(e.TestExtra);
        checks.AddRange(e.MessagingExtra);
        checks.AddRange(e.GatewayExtra);
        checks.AddRange(e.InfrastructureExtra);
        var relevant = e.TestResults.Where(r => mergedAt is { } m && r.RunAt is { } at && at >= m).ToList();
        var older = e.TestResults.Count - relevant.Count;
        if (relevant.Count == 0)
            checks.Add(Check(g, "tests-trx", "Imported test results (TRX)", older > 0 ? $"Not verified: {older} imported result(s), none run after the merge" : "Not verified: no imported test results",
                ClosureCheckStatus.NotVerified, "Imported TRX (Execution Results)", e.CheckedAt, "Ingen importerte testresultater (TRX) etter merge.",
                "Import the TRX files of the pipeline runs after the merge.", "Open Execution Results", ClosureLinks.ExecutionResults));
        foreach (var r in relevant)
        {
            var total = r.Passed + r.Failed + r.Skipped;
            var (status, value, nb) = r.Failed > 0 ? (ClosureCheckStatus.Failed, $"{r.Failed} failed of {total}", $"{r.Name}: {r.Failed} av {total} tester feilet.")
                : r.Passed == 0 ? (ClosureCheckStatus.NotVerified, "No passed tests in the file", $"{r.Name}: ingen beståtte tester.")
                : (ClosureCheckStatus.Verified, $"{r.Passed}/{total} passed{(r.Skipped > 0 ? $", {r.Skipped} skipped" : "")}, run {Stamp(r.RunAt)}", $"{r.Name}: {r.Passed}/{total} bestått (importert TRX).");
            checks.Add(Check(g, "tests-trx-" + Slug(r.Name), $"Test results «{r.Name}»", value, status, r.Source, e.CheckedAt, nb));
        }
    }

    // ── 5. Vulnerabilities and dependencies ─────────────────────────────────────────────────────────────────────────────────────────────

    private static void Dependencies(StoryClosureEvidence e, List<ClosureCheck> checks, bool scopeLimited, string? scopeBy)
    {
        const string g = ClosureGroups.Dependencies;
        var d = e.Dependencies;
        if (!d.Available)
        {
            checks.Add(Check(g, "deps", "Package versions and advisories", "Not verified: " + (d.Note ?? "Dependency Review has no evidence for the imported source"),
                ClosureCheckStatus.NotVerified, d.Source, d.CheckedAt ?? e.CheckedAt, "Pakker og sårbarheter er ikke sjekket.", null, "Open Dependency Review", ClosureLinks.DependencyReview));
            checks.AddRange(d.Extra);
            return;
        }
        if (d.Packages.Count == 0)
            checks.Add(Check(g, "deps", "Package versions", "No package version is declared in the changed files", ClosureCheckStatus.Info, d.Source, d.CheckedAt ?? e.CheckedAt,
                "Ingen pakkeversjoner er endret i de endrede filene."));
        foreach (var p in d.Packages)
        {
            var id = "deps-" + Slug(p.Package);
            if (p.OpenAdvisories.Count > 0)
                checks.Add(Check(g, id, $"{p.Package} {p.Version}", $"Open advisory: {string.Join(", ", p.OpenAdvisories)}", ClosureCheckStatus.Failed, "Dependency Health advisories",
                    d.CheckedAt ?? e.CheckedAt, $"{p.Package} {p.Version} har åpen sårbarhet: {string.Join(", ", p.OpenAdvisories)}.", null, "Open Dependency Review", ClosureLinks.DependencyReview,
                    tags: p.Projects));
            else if (d.AdvisoriesNotChecked.Contains($"{p.Package} {p.Version}", StringComparer.OrdinalIgnoreCase))
                checks.Add(Check(g, id, $"{p.Package} {p.Version}", "Not verified: no Dependency Health run checked this version", ClosureCheckStatus.NotVerified, "Dependency Health advisories",
                    d.CheckedAt ?? e.CheckedAt, $"{p.Package} {p.Version}: sårbarheter er ikke sjekket.", null, "Open Dependency Review", ClosureLinks.DependencyReview, tags: p.Projects));
            else
                checks.Add(Check(g, id, $"{p.Package} {p.Version}", "No open advisories", ClosureCheckStatus.Verified, "Dependency Health advisories", d.CheckedAt ?? e.CheckedAt,
                    $"{p.Package} {p.Version}: ingen åpne sårbarheter.", tags: p.Projects));
            if (p.OtherModules.Count > 0)
            {
                var modules = Join(p.OtherModules.Select(m => m.Module).Distinct(), "and");
                var versions = string.Join("/", p.OtherModules.Select(m => m.Version).Distinct());
                var text = $"{modules} still use{(p.OtherModules.Select(m => m.Module).Distinct().Count() == 1 ? "s" : "")} {p.Package} {versions}: check separately";
                var nbText = $"{Join(p.OtherModules.Select(m => m.Module).Distinct(), "og")} bruker fortsatt {p.Package} {versions}: sjekkes separat";
                checks.Add(scopeLimited
                    ? Check(g, id + "-others", "Other modules on other versions", $"{text} (outside the story's scope)", ClosureCheckStatus.Info, "Dependency Review (imported source)",
                        d.CheckedAt ?? e.CheckedAt, $"{nbText} (utenfor brukerhistorien).", scopeBy == "user" ? "Scope limited to these pipelines by the user." : "The acceptance criteria limit the scope.")
                    : Check(g, id + "-others", "Other modules on other versions", text, ClosureCheckStatus.Limited, "Dependency Review (imported source)", d.CheckedAt ?? e.CheckedAt,
                        nbText + ".", "Unless the story is limited to these pipelines.", "Scope limited to these pipelines…", fixAction: "scope-limit"));
            }
        }
        if (d.Packages.Count > 0 && d.IndirectChecked != true)
            checks.Add(Check(g, "deps-indirect", "Indirect packages", "Not checked: advisories of indirect (transitive) packages are not in the evidence", ClosureCheckStatus.NotVerified,
                d.Source, d.CheckedAt ?? e.CheckedAt, "Indirekte pakker er ikke sjekket for sårbarheter.", "Run the vulnerability scan of the pipeline, or Dependency Health with an SBOM.",
                "Open Dependency Review", ClosureLinks.DependencyReview));
        // Dependency Review's supply-chain facts; with the scope limited to these pipelines, version differences in other modules are context.
        checks.AddRange(d.Extra.Select(x => scopeLimited && x.Id.StartsWith("deps-" + BirkNext.Dependencies.DependencySupplyChainFacts.Areas.InSourceVersions, StringComparison.Ordinal)
            && x.Status == ClosureCheckStatus.Limited ? x with { Status = ClosureCheckStatus.Info, Detail = (x.Detail is { Length: > 0 } dd ? dd + " " : "") + "Outside the story's scope." } : x));
    }

    // ── 6. Manual testing needed? ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static void ManualTesting(StoryClosureEvidence e, List<ClosureCheck> checks, ClosureChangeType type, string recommendation, string recommendationNb)
    {
        const string g = ClosureGroups.ManualTesting;
        const string src = "Classified from the changed file paths";
        checks.Add(type switch
        {
            ClosureChangeType.PipelineBuildDependencyOnly => Check(g, "manual", "Manual functional testing", "Not needed: technical verification only", ClosureCheckStatus.Info, src, e.CheckedAt,
                recommendationNb, recommendation),
            ClosureChangeType.SharedLibraryUpgrade => Check(g, "manual", "Smoke test of the affected flows", "Recommended, not recorded", ClosureCheckStatus.Limited, src, e.CheckedAt,
                recommendationNb, recommendation, "Create the test cases…", fixAction: "create-test-cases"),
            ClosureChangeType.Functional => Check(g, "manual", "Manual functional testing", "Recommended, not recorded", ClosureCheckStatus.Limited, src, e.CheckedAt,
                recommendationNb, recommendation, "Open Manual Testing", "manual-testing"),
            _ => Check(g, "manual", "Manual testing needed?", "Not verified: no changed files were read", ClosureCheckStatus.NotVerified, src, e.CheckedAt,
                "Behov for manuell testing er ikke vurdert: ingen endrede filer er lest.", recommendation),
        });
    }

    public static (string English, string Norwegian) Recommendation(ClosureChangeType type, IReadOnlyList<string> runtimeProjects, int changedFiles) => type switch
    {
        ClosureChangeType.PipelineBuildDependencyOnly => (
            "Technical verification only: the change is pipelines, build files and package versions outside deployable projects. No manual functional testing.",
            "Kun teknisk verifisering: endringen gjelder pipelines, byggfiler og pakkeversjoner utenfor prosjekter som deployes. Ingen manuell funksjonell testing."),
        ClosureChangeType.SharedLibraryUpgrade => (
            $"Smoke test of the affected flows in {Join(runtimeProjects, "and")}: a package or build setting changed in a deployable project. No full manual functional testing.",
            $"Røyktest av berørte flyter i {Join(runtimeProjects, "og")}: en pakke eller byggeinnstilling er endret i et prosjekt som deployes. Ingen full manuell funksjonell testing."),
        ClosureChangeType.Functional => (
            $"Manual functional testing recommended: application source changed ({changedFiles} changed file(s)).",
            $"Manuell funksjonell testing anbefales: applikasjonskode er endret ({changedFiles} endrede filer)."),
        _ => ("Not known: no changed files were read.", "Ikke vurdert: ingen endrede filer er lest."),
    };

    /// <summary>The change type from the changed paths: pipeline/build/dependency only, a package or build change in a deployable project, or
    /// application source. Honest: a file it does not recognise counts as application source.</summary>
    public static (ClosureChangeType Type, IReadOnlyList<string> RuntimeProjects) Classify(IEnumerable<string> paths)
    {
        var list = paths.Select(Normalize).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0) return (ClosureChangeType.Unknown, []);
        var functional = false;
        var runtime = new List<string>();
        foreach (var p in list)
        {
            if (IsDocumentation(p) || IsPipeline(p)) continue;
            if (IsBuildFile(p))
            {
                if (!IsNonRuntime(p)) runtime.Add(ProjectName(p));
                continue;
            }
            if (IsNonRuntime(p)) continue; // test code, Aspire host
            functional = true;
        }
        var projects = runtime.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (functional) return (ClosureChangeType.Functional, projects);
        return projects.Count > 0 ? (ClosureChangeType.SharedLibraryUpgrade, projects) : (ClosureChangeType.PipelineBuildDependencyOnly, projects);
    }

    private static bool IsPipeline(string p) => p.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);
    private static bool IsDocumentation(string p) => p.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || p.StartsWith("docs/", StringComparison.OrdinalIgnoreCase);

    private static bool IsBuildFile(string p)
    {
        var name = Path.GetFileName(p);
        return name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".props", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
            || name.Equals("nuget.config", StringComparison.OrdinalIgnoreCase) || name.Equals("global.json", StringComparison.OrdinalIgnoreCase)
            || name.Equals("packages.lock.json", StringComparison.OrdinalIgnoreCase) || name.StartsWith(".vulnerable-packages", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Dockerfile", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Test projects and the Aspire/AppHost orchestration: built and run by pipelines, never deployed.</summary>
    private static bool IsNonRuntime(string p) => p.Split('/').Any(s =>
        s.Contains("test", StringComparison.OrdinalIgnoreCase) || s.Contains("Aspire", StringComparison.OrdinalIgnoreCase)
        || s.Contains("AppHost", StringComparison.OrdinalIgnoreCase) || s.Equals("E2E", StringComparison.OrdinalIgnoreCase));

    private static string ProjectName(string p)
    {
        var name = Path.GetFileName(p);
        if (name.EndsWith("proj", StringComparison.OrdinalIgnoreCase)) return Path.GetFileNameWithoutExtension(name);
        var folder = p.Contains('/') ? p[..p.LastIndexOf('/')] : "";
        return folder.Length > 0 ? folder.Split('/')[^1] : name;
    }

    // ── 7. Suggested Teknisk testing cases ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Cases like the review's TC01–TC09, from the facts. Keys are stable per story and subject, so a case is created once.
    /// A key never carries a name: it is computed here, before the response is scrubbed, from stable ids (the work item id, the pipeline
    /// definition id, the package id), hashed, so «[production, not shown]» can never change it and a re-check finds the case it created.</summary>
    public static List<ClosureTestCaseProposal> Propose(StoryClosureEvidence e, ClosureChangeType type, IReadOnlyList<string> runtimeProjects, bool scopeLimited)
    {
        var list = new List<ClosureTestCaseProposal>();
        var branch = e.PullRequests.FirstOrDefault(p => p.Merged)?.TargetBranch is { Length: > 0 } b ? b : "main";
        void Add(string key, string title, string purpose, List<string> steps, string expected, string basis) =>
            list.Add(new ClosureTestCaseProposal { Key = key, Title = title, Purpose = purpose, Steps = steps, Expected = expected, Basis = basis });
        string Key(string kind, params string?[] subject) => ProposalKey(e.WorkItemId, kind, subject);

        foreach (var p in e.Pipelines.Where(p => p.State != PipelineRunState.NotConnected))
        {
            var pipelineId = PipelineIdentity(p);
            var deploy = p.Environments.Count > 0 ? $", inkludert deploy til {Join(p.Environments, "og")}" : "";
            Add(Key("pipeline", pipelineId), $"{p.Pipeline} kjører grønt etter merge{deploy}", $"Bekrefte at {p.Pipeline} er grønn etter merge til {branch}.",
                [$"Åpne pipelinen {p.Pipeline} i Azure DevOps.", $"Finn kjøringen etter merge til {branch}, eller start en ny kjøring på {branch}.", "Følg kjøringen til alle steg er ferdige."],
                $"Alle steg er grønne{(p.Environments.Count > 0 ? $", og deploy til {Join(p.Environments, "og")} er fullført" : "")}.", $"Pipeline run after the merge ({p.Pipeline})");
            var runs = e.TestProjects.Where(t => t.Pipeline == p.Pipeline && t.Kind == TestProjectRunKind.Runs).Select(t => t.Project).Distinct().ToList();
            if (runs.Count > 0)
                Add(Key("trx", pipelineId), $"Testresultater (TRX) fra {p.Pipeline} er publisert", $"Bekrefte at {Join(runs, "og")} kjøres og at resultatene publiseres.",
                    [$"Åpne kjøringen av {p.Pipeline} etter merge.", "Åpne fanen Tests.", $"Kontroller at resultatene for {Join(runs, "og")} vises."],
                    $"Testresultatene for {Join(runs, "og")} vises, uten feilede tester.", $"Test projects run by {p.Pipeline}");
            foreach (var t in e.TestProjects.Where(t => t.Pipeline == p.Pipeline && t.Kind is TestProjectRunKind.BuiltOnly or TestProjectRunKind.OptIn))
                Add(Key("builtonly", pipelineId, t.Project), $"{t.Project} bygges, men kjøres ikke i {p.Pipeline}",
                    $"Bekrefte at {t.Project} bygges uten å kjøre{(t.OptInVariable is { Length: > 0 } v ? $" (opt-in {v})" : "")}.",
                    [$"Åpne kjøringen av {p.Pipeline} etter merge.", $"Kontroller at {t.Project} bygges.", $"Kontroller at {t.Project} ikke kjøres{(t.OptInVariable is { Length: > 0 } v2 ? $" når {v2} ikke er satt" : "")}."],
                    $"{t.Project} er bygget og ikke kjørt.", $"{t.Project} is built only / opt-in in {p.Pipeline}");
            if (p.HasVulnerabilityScan || e.Dependencies.Packages.Count > 0)
                Add(Key("scan", pipelineId), $"Sårbarhetsskanning i {p.Pipeline} er ren", "Bekrefte at sårbarhetsskanningen ikke finner sårbare pakker etter endringen.",
                    [$"Åpne kjøringen av {p.Pipeline} etter merge.", "Åpne loggen for sårbarhetsskanningen (dotnet list package --vulnerable eller tilsvarende).", "Kontroller resultatet, også indirekte pakker."],
                    "Ingen sårbare pakker rapporteres.", p.HasVulnerabilityScan ? $"{p.Pipeline} has a vulnerability scan step" : "The story changed package versions");
        }
        if (!scopeLimited)
            foreach (var pkg in e.Dependencies.Packages.Where(p => p.OtherModules.Count > 0))
            {
                var modules = pkg.OtherModules.Select(m => m.Module).Distinct().ToList();
                Add(Key("modules", pkg.Package.ToLowerInvariant()), $"Sjekk {Join(modules, "og")} som fortsatt bruker {pkg.Package} {string.Join("/", pkg.OtherModules.Select(m => m.Version).Distinct())}",
                    $"Avklare om {Join(modules, "og")} også må oppgraderes til {pkg.Package} {pkg.Version}.",
                    [.. modules.Select(m => $"Sjekk {m}: hvilken versjon av {pkg.Package} brukes, og har den kjente sårbarheter?"), "Opprett egen sak hvis modulen må oppgraderes."],
                    "Det er avklart for hver modul om den skal oppgraderes, og en sak finnes der det trengs.", $"Other modules on older {pkg.Package}");
            }
        if (type == ClosureChangeType.SharedLibraryUpgrade)
            Add(Key("smoke", [.. runtimeProjects.Order(StringComparer.Ordinal)]), $"Røyktest av {Join(runtimeProjects, "og")}: berørte flyter",
                $"Bekrefte at de viktigste flytene i {Join(runtimeProjects, "og")} virker etter oppgraderingen.",
                ["Deploy til DEV (eller bruk deployen etter merge).", "Kjør de viktigste flytene: innlogging, tilgangsstyring og ruting av kall.", "Se etter feil i logger og svar."],
                "Flytene virker som før, uten nye feil i loggene.", $"Package or build change in {Join(runtimeProjects, "and")}");
        if (type == ClosureChangeType.Functional)
            Add(Key("functional"), "Manuell funksjonell test av endringen", "Bekrefte at den endrede funksjonaliteten virker.",
                ["Les akseptansekriteriene.", "Test hvert kriterium i testmiljøet."], "Alle akseptansekriterier er oppfylt.", "Application source changed");

        return [.. list.Select((p, i) => p with
        {
            Number = $"TC{i + 1:00}",
            AlreadyCreated = e.CreatedCases.ContainsKey(p.Key),
            CreatedCaseId = e.CreatedCases.TryGetValue(p.Key, out var id) ? id : null,
        })];
    }

    // ── 8. The Norwegian Azure DevOps comment ────────────────────────────────────────────────────────────────────────────────────────────

    public static string Comment(StoryClosureResult r, ReadinessEvaluation evaluation, string recommendationNb)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Lukkesjekk for brukerhistorie {r.WorkItemId}: {r.Title}");
        sb.AppendLine($"Sjekket i BirkNext {StampNb(r.CheckedAt)}.");
        sb.AppendLine();
        var open = r.Checks.Where(c => c.Status == ClosureCheckStatus.Failed).Concat(r.Checks.Where(c => c.Status is ClosureCheckStatus.Limited or ClosureCheckStatus.NotVerified)).ToList();
        sb.AppendLine(evaluation.State switch
        {
            ReadinessState.Ready => "Vurdering: Klar for lukking. Alle fakta er verifisert.",
            ReadinessState.ReadyWithLimits => "Vurdering: Klar for teknisk verifisering. Lukk når de åpne punktene er sjekket.",
            _ => $"Vurdering: Ikke klar for lukking. {open.FirstOrDefault()?.Comment}".TrimEnd(),
        });
        void Section(string title, IEnumerable<string> lines)
        {
            var l = lines.Where(x => x.Length > 0).Distinct().ToList();
            if (l.Count == 0) return;
            sb.AppendLine();
            sb.AppendLine(title);
            foreach (var line in l) sb.AppendLine("- " + line);
        }
        Section("Bekreftet:", r.Checks.Where(c => c.Status == ClosureCheckStatus.Verified).Select(c => c.Comment));
        Section("Rapportert av utvikler (ikke verifisert av BirkNext):", r.PullRequests.SelectMany(p => p.Claims.Select(c => $"PR {p.Id}: {c.Text}")));
        Section("Åpne punkter:", open.Select(c => c.Comment));
        sb.AppendLine();
        sb.AppendLine("Manuell testing: " + recommendationNb);
        Section("Foreslåtte tekniske testtilfeller:", r.Proposals.Select(p => $"{p.Number} {p.Title}"));
        if (r.ScopeLimited)
        {
            sb.AppendLine();
            sb.AppendLine(r.ScopeLimitedBy == "user" ? "Omfang: begrenset til disse pipelinene (bekreftet i BirkNext)." : "Omfang: begrenset av akseptansekriteriene.");
        }
        return sb.ToString().Replace("\r\n", "\n").TrimEnd(); // the same line breaks on every OS (pasted into Azure DevOps)
    }

    // ── PR description: claims «reported by the developer» ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Lines of a pull request description that claim a result («Proxy: 43/43 tests passed», «Pipeline green in CI»). Each is shown as
    /// reported by the developer and never counted as verified. Counts are read when the line has «passed/total».</summary>
    public static List<PrClaim> ParseClaims(string? description)
    {
        var claims = new List<PrClaim>();
        if (string.IsNullOrWhiteSpace(description)) return claims;
        foreach (var raw in PlainText(description)!.Split('\n'))
        {
            var line = ListMarker().Replace(raw.Trim(), "").Trim().Trim('|').Trim();
            if (line.Length == 0) continue;
            var count = CountPattern().Match(line);
            int? passed = null, total = null;
            if (count.Success && int.TryParse(count.Groups["p"].Value, out var p) && int.TryParse(count.Groups["t"].Value, out var t) && t > 0 && p <= t) (passed, total) = (p, t);
            if (passed is null && !ResultWords().IsMatch(line)) continue;
            claims.Add(new PrClaim(line.Length > 200 ? line[..200] + "…" : line, passed, total));
            if (claims.Count == 10) break;
        }
        return claims;
    }

    [GeneratedRegex(@"^([-*+#>]+|\d+[.)])\s*")] private static partial Regex ListMarker();
    [GeneratedRegex(@"(?<![\d/.])(?<p>\d{1,5})\s*/\s*(?<t>\d{1,5})(?![\d/.])")] private static partial Regex CountPattern();
    [GeneratedRegex(@"(?i)\b(passed|passes|pass|succeeded|green|grønn|grønt|bestått|failed|feilet|flaky|tests? (ran|run|ok))\b")] private static partial Regex ResultWords();
    [GeneratedRegex(@"<[^>]+>")] private static partial Regex Tags();

    /// <summary>Markdown/HTML to plain lines (Azure DevOps keeps acceptance criteria as HTML).</summary>
    public static string? PlainText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = Regex.Replace(text, @"(?i)<\s*(br|/p|/div|/li)\s*/?>", "\n", RegexOptions.None, TimeSpan.FromMilliseconds(200));
        t = Tags().Replace(t, "");
        t = System.Net.WebUtility.HtmlDecode(t).Replace("\r", "");
        return t.Trim();
    }

    /// <summary>The acceptance criteria limit the scope when they say so («kun», «only», «begrenset til», «limited to», «utenfor scope») AND name
    /// one of the pipelines. Anything less is not read as a limit (the user can still confirm it).</summary>
    public static bool AcceptanceCriteriaLimitScope(string? criteria, IEnumerable<string> pipelines)
    {
        if (PlainText(criteria) is not { } text) return false;
        if (!Regex.IsMatch(text, @"(?i)\b(kun|only|begrenset til|limited to|utenfor scope|out of scope)\b", RegexOptions.None, TimeSpan.FromMilliseconds(200))) return false;
        return pipelines.Any(p => p.Length > 0 && text.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    private static ClosureCheck NotConnected(string group, string id, string label, string what, DateTimeOffset checkedAt) =>
        Check(group, id, label, "Not verified: Azure DevOps not connected", ClosureCheckStatus.NotVerified, "Azure DevOps", checkedAt,
            $"Ikke sjekket: Azure DevOps er ikke tilkoblet ({what}).", "Not configured: add the organization in System Settings › Azure DevOps (Connection) to read the work item, pull requests and pipeline runs.",
            "Open Azure DevOps settings", ClosureLinks.AdoSettings);

    private static ClosureCheck Check(string group, string id, string label, string value, ClosureCheckStatus status, string source, DateTimeOffset? at, string comment,
        string? detail = null, string? fixLabel = null, string? fixHref = null, string? fixAction = null, IEnumerable<string>? tags = null) => new()
    {
        Id = id, Group = group, Label = label, Value = value, Status = status, Source = source, CheckedAt = at, Comment = comment, Detail = detail,
        FixLabel = fixLabel, FixHref = fixHref, FixAction = fixAction, Tags = tags?.ToList() ?? [],
    };

    /// <summary>The duplicate guard of a proposed case: «story-{id}:{kind}:{12 hex}». The hash covers the subject's stable ids, so the key
    /// has no name in it (the production scrub leaves it alone: no production word, no letter beyond a–f in the hash).</summary>
    public static string ProposalKey(int workItemId, string kind, params string?[] subject)
    {
        var raw = string.Join("\u001f", subject.Select(s => s ?? ""));
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{workItemId}\u001e{kind}\u001e{raw}"));
        return $"story-{workItemId.ToString(CultureInfo.InvariantCulture)}:{kind}:{Convert.ToHexString(hash, 0, 6).ToLowerInvariant()}";
    }

    /// <summary>Whether a key sent back by the page is one <see cref="ProposalKey"/> made for this story (anything else is ignored).</summary>
    public static bool IsProposalKey(string? key, int workItemId) =>
        key is { Length: > 0 } && ProposalKeyShape.Match(key) is { Success: true } m && m.Groups[1].Value == workItemId.ToString(CultureInfo.InvariantCulture);

    private static readonly Regex ProposalKeyShape = new(@"^story-(\d+):(pipeline|trx|builtonly|scan|modules|smoke|functional):[0-9a-f]{12}$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    /// <summary>A pipeline's stable id: its YAML file in source (known from Pipeline Review whether or not Azure DevOps answers), else its
    /// Azure DevOps definition id, else its name. The file comes first so a definition lookup that fails once cannot change the key.</summary>
    private static string PipelineIdentity(ClosurePipelineRun p) =>
        p.File is { Length: > 0 } f ? "file:" + Normalize(f).ToLowerInvariant() : p.DefinitionId is { Length: > 0 } d ? "def:" + d : "name:" + p.Pipeline.ToLowerInvariant();

    public static string Normalize(string path) => path.Replace('\\', '/').Trim().TrimStart('/');

    public static string Slug(string text)
    {
        var s = Regex.Replace(text.ToLowerInvariant(), "[^a-z0-9æøå]+", "-", RegexOptions.None, TimeSpan.FromMilliseconds(200)).Trim('-');
        return s.Length > 60 ? s[..60] : s;
    }

    private static string Join(IEnumerable<string> items, string and)
    {
        var l = items.Where(i => i.Length > 0).ToList();
        return l.Count switch { 0 => "", 1 => l[0], _ => $"{string.Join(", ", l.Take(l.Count - 1))} {and} {l[^1]}" };
    }

    private static string Short(string? commit) => commit is { Length: > 8 } c ? c[..8] : commit ?? "(unknown)";
    private static string Stamp(DateTimeOffset? at) => at is { } a ? a.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "(time unknown)";
    private static string StampNb(DateTimeOffset? at) => at is { } a ? a.ToString("dd.MM.yyyy HH:mm", Nb) : "(ukjent tidspunkt)";

    /// <summary>Repository paths against the snapshot's paths, which may carry the archive's top folder.</summary>
    private sealed class SourceIndex(IReadOnlyCollection<string> files)
    {
        private readonly HashSet<string> _exact = files.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _all = files.Select(Normalize).ToList();

        public bool Contains(string path)
        {
            var p = Normalize(path);
            return _exact.Contains(p) || _all.Any(f => f.EndsWith("/" + p, StringComparison.OrdinalIgnoreCase));
        }
    }
}
