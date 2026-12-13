using System.Text.Json.Serialization;
using BirkNext.PipelineReview;

namespace BirkNext.PipelineReview
{
    // ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    // 2026-12-11 (user, about an M2LB security story: «Sjekke vi det i BirkNext?» — «Maybe we can have similar functionality as we did in AQR
    // and PTR in Pipeline review .. new tab etc.. create seeded testplan like iteration14»): security scanning as the pipeline definitions
    // configure it — read from the expanded pipelines (local templates included), never from a run. «Pass» means configured as required, not
    // that a scan ran or found nothing.
    // ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum PipelineCheckResult { Pass, Fail, NotFound, NotApplicable }

    /// <summary>What one pipeline (in one environment, when it has one) shows for a check, with where it is written. <paramref name="Area"/>
    /// (2026-12-13): «frontend» or «backend» for a delivery pipeline, null for anything else — so a testplan case can be judged on the
    /// pipelines it is about (<see cref="BirkNext.TestPlanning.PipelineReviewCaseChecks.Scoped"/>).</summary>
    public sealed record PipelineCheckLine(string Pipeline, string? Environment, PipelineCheckResult Result, string Detail, string? File = null, int Line = 0, string? Area = null);

    /// <summary>One security check over all pipelines of the snapshot.</summary>
    public sealed record PipelineSecurityCheck(string Id, string Label, PipelineCheckResult Result, string Summary, List<PipelineCheckLine> Lines);

    public static class PipelineSecurityCheckIds
    {
        public const string PlaceholderScans = "pipe-placeholder-scans";
        public const string CodeScan = "pipe-code-scan";
        public const string EveryPipelineScans = "pipe-every-pipeline-scans";
        public const string ImageScanBeforePush = "pipe-image-scan-before-push";
        public const string ImageScanBlocks = "pipe-image-scan-blocks";
        public const string NightlyRescan = "pipe-nightly-rescan";
    }
}

namespace BirkNext.TestPlanning
{
    /// <summary>A check of Pipeline Review a testplan case can name in «Sjekk i Pipeline Review».</summary>
    public sealed record PipelineReviewCheckName(string Id, string Label, IReadOnlyList<string> Aliases, string Description);

    /// <summary>
    /// 2026-12-11: ONE rule for testplan cases proved by Pipeline Review's security checks (like <see cref="ApiReviewCaseChecks"/> for API
    /// Quality Review). The case names the checks in «Sjekk i Pipeline Review»; Pipeline Review judges them against a source snapshot and
    /// «Record in testplans» writes Bestått / Feilet once per case and snapshot. Partly checked or not found is never recorded.
    /// </summary>
    public static class PipelineReviewCaseChecks
    {
        public const string Key = "pipeline-review-checks";
        public const string By = "Pipeline Review";
        /// <summary>Evidence marker of the source snapshot (and rules version) a result came from: one result per case and snapshot.</summary>
        public const string SnapshotMarker = "pipeline-review-snapshot:";

        public static readonly IReadOnlyList<PipelineReviewCheckName> Known =
        [
            new(PipelineSecurityCheckIds.PlaceholderScans, "No placeholder scans", ["placeholder", "placeholder scans", "plassholder", "ingen plassholder", "deaktivert skanning", "disabled scan"],
                "A step or template named as a security scan (MSDO, SAST, «security-devops-scan») must run a scanner. A template that only echoes «disabled» fails."),
            new(PipelineSecurityCheckIds.CodeScan, "Code scan (SAST/MSDO) runs", ["sast", "msdo", "microsoft security devops", "code scan", "kodeskanning", "sast/msdo", "msdo/sast"],
                "Every delivery pipeline runs a code scan: Microsoft Security DevOps, CodeQL, Sonar, Semgrep, Gitleaks or another static analysis step. A dependency or image scan does not count."),
            new(PipelineSecurityCheckIds.EveryPipelineScans, "Every delivery pipeline scans", ["frontend scan", "frontend skannes", "every pipeline scans", "alle pipelines skanner", "frontend"],
                "Every pipeline that deploys runs at least one real security, dependency or image scan (a placeholder does not count). The frontend pipelines are included."),
            new(PipelineSecurityCheckIds.ImageScanBeforePush, "Image scan before push", ["trivy before push", "trivy før push", "scan before push", "skanning før push", "image scan before push"],
                "In every pipeline that pushes a container image, an image vulnerability scan (Trivy or similar) runs in the same job before the push."),
            new(PipelineSecurityCheckIds.ImageScanBlocks, "Image scan blocks (QA/prod)", ["trivy blocks", "trivy blokkerer", "blocking", "blokkerer", "scan blocks", "image scan blocks"],
                "The image scan before the push stops the pipeline on findings in QA and production («enforce: true», no continueOnError). Dev may only report."),
            new(PipelineSecurityCheckIds.NightlyRescan, "Nightly rescan of deployed images", ["nightly rescan", "nattlig rescan", "rescan", "nattlig re-scan", "nightly re-scan"],
                "A scheduled pipeline re-scans the deployed images of every environment the pipelines deploy to. An environment no pipeline deploys to (production not provisioned) is not required yet."),
        ];

        public static (IReadOnlyList<PipelineReviewCheckName> Checks, IReadOnlyList<string> Unknown) Parse(string? value)
        {
            var checks = new List<PipelineReviewCheckName>();
            var unknown = new List<string>();
            foreach (var part in (value ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var hit = Known.FirstOrDefault(k => string.Equals(k.Id, part, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Label, part, StringComparison.OrdinalIgnoreCase)
                    || k.Aliases.Contains(part, StringComparer.OrdinalIgnoreCase));
                if (hit is null) unknown.Add(part);
                else if (!checks.Contains(hit)) checks.Add(hit);
            }
            return (checks, unknown);
        }

        public static string Describe(string label) => Known.FirstOrDefault(k => string.Equals(k.Label, label, StringComparison.OrdinalIgnoreCase))?.Description ?? "";

        public static IReadOnlyList<PipelineReviewCheckName> ChecksOf(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key)).Checks;

        /// <summary>2026-12-13 (user on M2LB: SEC-06 «MSDO/SAST kjører i backend-pipelinene» and SEC-07 «Frontend sikkerhetsskannes» both said
        /// «26 pipelines …»): which pipelines the case is about — «frontend», «backend» (every delivery pipeline that is not frontend) or a part of
        /// a pipeline name, separated by «;». Empty = every pipeline.</summary>
        public const string ScopeKey = "pipeline-review-scope";

        public static IReadOnlyList<string> ParseScope(string? value) =>
            [.. (value ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

        public static IReadOnlyList<string> ScopeOf(TestCaseEdits edits) => ParseScope(TechnicalCaseTemplates.Value(edits, ScopeKey));

        public static bool InScope(PipelineCheckLine line, IReadOnlyList<string> scope) => scope.Count == 0
            || scope.Any(t => string.Equals(t, line.Area, StringComparison.OrdinalIgnoreCase) || line.Pipeline.Contains(t, StringComparison.OrdinalIgnoreCase));

        /// <summary>The source a verdict was judged on: the archive, when its snapshot was analyzed and its fingerprint — so a result from an older
        /// import of the same archive name is recognisable (2026-12-13: the «Fails» on M2LB came from a snapshot of an earlier M2LB.zip).</summary>
        public static string SourceLabel(string? archive, DateTimeOffset analyzedAt, string? fingerprint) =>
            string.IsNullOrWhiteSpace(archive) ? "" : $"{archive} (snapshot analyzed {analyzedAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC{(string.IsNullOrWhiteSpace(fingerprint) ? "" : $", {fingerprint[..Math.Min(12, fingerprint.Length)]}")})";

        /// <summary>A check judged only on the pipelines in <paramref name="scope"/>: its lines filtered and its result and summary computed from
        /// them. «No placeholder scans» lists only failing pipelines, so none in scope is a pass; any other check with none in scope found nothing.</summary>
        public static PipelineSecurityCheck Scoped(PipelineSecurityCheck check, IReadOnlyList<string> scope)
        {
            if (scope.Count == 0) return check;
            var lines = check.Lines.Where(l => InScope(l, scope)).ToList();
            var judged = lines.Where(l => l.Result != PipelineCheckResult.NotApplicable).ToList();
            var names = judged.Select(l => l.Pipeline).Distinct(StringComparer.Ordinal).ToList();
            var area = string.Join("/", scope);
            string What(int n) => $"{area} pipeline{(n == 1 ? "" : "s")}";
            static string List(IReadOnlyList<string> items) => items.Count <= 6 ? string.Join(", ", items) : $"{string.Join(", ", items.Take(6))} and {items.Count - 6} more";
            if (judged.Count == 0)
                return check.Id == PipelineSecurityCheckIds.PlaceholderScans && check.Result != PipelineCheckResult.NotFound
                    ? check with { Result = PipelineCheckResult.Pass, Summary = $"No placeholder scan in the {What(2)}.", Lines = lines }
                    : check with { Result = PipelineCheckResult.NotFound, Summary = $"No {What(2)} to judge in this snapshot.", Lines = lines };
            var failed = judged.Where(l => l.Result == PipelineCheckResult.Fail).ToList();
            var details = (failed.Count > 0 ? failed : judged).Select(l => l.Detail).Distinct(StringComparer.Ordinal).Take(2).ToList();
            if (failed.Count > 0)
            {
                var failedNames = failed.Select(l => l.Pipeline).Distinct(StringComparer.Ordinal).ToList();
                var count = failedNames.Count == names.Count ? $"{failedNames.Count} {What(failedNames.Count)}" : $"{failedNames.Count} of {names.Count} {What(names.Count)}";
                return check with { Result = PipelineCheckResult.Fail, Summary = $"{count} ({List(failedNames)}): {string.Join(" ", details)}", Lines = lines };
            }
            if (judged.Any(l => l.Result == PipelineCheckResult.Pass))
                return check with { Result = PipelineCheckResult.Pass, Summary = $"All {names.Count} {What(names.Count)} ({List(names)}): {string.Join(" ", details)}", Lines = lines };
            return check with { Result = PipelineCheckResult.NotFound, Summary = $"Nothing to judge in the {What(2)}: {string.Join(" ", details)}", Lines = lines };
        }

        public static bool IsReviewChecked(TestCaseEdits edits) => ChecksOf(edits).Count > 0;

        /// <summary>A plan with at least one such case: Testplaner shows «Sjekkes av Pipeline Review».</summary>
        public static bool PlanIsReviewChecked(TestPlanDraft plan) => plan.Cases.Any(c => ToolTestPlans.Active(c) && IsReviewChecked(c.Edits));

        /// <summary>
        /// The case's verdict from one review: Failed when any named check fails on any pipeline; Passed only when every named check passed;
        /// partly checked when some passed and others found nothing to judge; not checked when none could be judged (no pipeline of that kind).
        /// With a <paramref name="scope"/> (the case's «Pipelines i Pipeline Review») each check is judged on those pipelines only.
        /// </summary>
        public static ReviewCaseVerdict Judge(IReadOnlyList<string> checkIds, IReadOnlyList<PipelineSecurityCheck> results, string source, IReadOnlyList<string>? scope = null)
        {
            var names = Known.Where(k => checkIds.Contains(k.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            if (names.Count == 0) return new(ReviewCaseVerdictKind.NotChecked, "The case names no check of Pipeline Review.", []);
            var lines = new List<ReviewCaseLine>();
            var judged = new List<(PipelineReviewCheckName Name, PipelineCheckResult Result, string Summary)>();
            foreach (var name in names)
            {
                var check = results.FirstOrDefault(r => string.Equals(r.Id, name.Id, StringComparison.OrdinalIgnoreCase)) is { } found ? Scoped(found, scope ?? []) : null;
                if (check is null) { judged.Add((name, PipelineCheckResult.NotFound, "Not assessed in this review.")); continue; }
                judged.Add((name, check.Result, check.Summary));
                lines.AddRange(check.Lines.Where(l => l.Result != PipelineCheckResult.NotApplicable)
                    .Select(l => new ReviewCaseLine(l.Environment is { Length: > 0 } e ? $"{l.Pipeline} ({e})" : l.Pipeline, name.Label, l.Result.ToString(), l.Detail)));
            }
            var on = string.IsNullOrWhiteSpace(source) ? "" : $" in {source}";
            var failed = judged.Where(j => j.Result == PipelineCheckResult.Fail).ToList();
            if (failed.Count > 0)
                return new(ReviewCaseVerdictKind.Failed, $"Failed{on}: {string.Join(" ", failed.Select(f => $"{f.Name.Label} — {f.Summary}"))}", lines);
            if (judged.All(j => j.Result is PipelineCheckResult.Pass or PipelineCheckResult.NotApplicable) && judged.Any(j => j.Result == PipelineCheckResult.Pass))
                return new(ReviewCaseVerdictKind.Passed, $"Configured as required{on}: {string.Join(" ", judged.Select(j => $"{j.Name.Label} — {j.Summary}"))}", lines);
            var open = judged.Where(j => j.Result is PipelineCheckResult.NotFound).Select(j => j.Name.Label).ToList();
            return judged.Any(j => j.Result == PipelineCheckResult.Pass)
                ? new(ReviewCaseVerdictKind.PartlyChecked, $"Partly checked{on}: nothing to judge for {string.Join(", ", open)}. Not recorded.", lines)
                : new(ReviewCaseVerdictKind.NotChecked, $"Not checked{on}: nothing to judge for {string.Join(", ", open)}.", lines);
        }
    }

    /// <summary>One case in Pipeline Review's «Testplans» view: the checks it names, its latest result recorded by Pipeline Review in the plan's
    /// current round, and what the review of the shown snapshot says for it.</summary>
    public sealed record PipelineReviewCheckedCaseView(string CaseId, string StableId, string Title, IReadOnlyList<string> Checks, IReadOnlyList<string> UnknownChecks)
    {
        public ScenarioExecutionEvent? Recorded { get; init; }
        public ReviewCaseVerdict? Now { get; init; }
    }

    public sealed record PipelineReviewCheckedPlanView(Guid PlanId, string PlanName, string? SeedKey, bool Archived, string? Kind, IReadOnlyList<PipelineReviewCheckedCaseView> Cases);

    /// <summary>The view judged against one source snapshot (<paramref name="Source"/> is its archive name).</summary>
    public sealed record PipelineReviewCheckedView(IReadOnlyList<PipelineReviewCheckedPlanView> Plans, Guid? SnapshotId, string? Source, IReadOnlyList<PipelineSecurityCheck> Checks);

    public sealed record PipelineReviewRecordRequest(string? ProjectKey, string? EnvironmentId, Guid SnapshotId);
}
