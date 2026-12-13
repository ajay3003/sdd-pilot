using System.Text.RegularExpressions;
using BirkNext.PipelineReview;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.PipelineReview;

/// <summary>
/// 2026-12-11 (user, about an M2LB security story — MSDO/SAST in the pipelines, Trivy before push and blocking, nightly rescan, frontend scanned —
/// «Sjekke vi det i BirkNext?»): security scanning as the expanded pipelines configure it (<see cref="PipelineSecurityCheckIds"/>). Reads only
/// the CI/CD evidence (steps, order, jobs, template parameters); a «Pass» is configuration, never a run.
/// </summary>
internal static partial class PipelineSecurityRules
{
    private static readonly PipelineStepKind[] ScanKinds = [PipelineStepKind.SecurityScan, PipelineStepKind.StaticAnalysis, PipelineStepKind.DependencyScan];

    [GeneratedRegex(@"secur|scan|sast|msdo|devops-scan|trivy|vulnerab|codeql|sonar|semgrep|gitleaks", RegexOptions.IgnoreCase)]
    private static partial Regex SecurityNamed();
    [GeneratedRegex(@"\b(disabled|placeholder|deaktivert|skipped|turned off|no-?op)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DisabledNamed();
    [GeneratedRegex(@"image|trivy|container|vulnerab|re-?scan", RegexOptions.IgnoreCase)]
    private static partial Regex ImageNamed();
    [GeneratedRegex(@"dockerfile|misconfig", RegexOptions.IgnoreCase)]
    private static partial Regex ConfigScanNamed();
    [GeneratedRegex(@"msdo|security devops|codeql|sonar|semgrep|gitleaks|sast|checkov|tfsec|kics|bandit|brakeman|snyk code", RegexOptions.IgnoreCase)]
    private static partial Regex CodeScanNamed();
    [GeneratedRegex(@"\b(dev|develop|development|test|sandbox|sbx|local)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ReportOnlyAllowed();
    [GeneratedRegex(@"^(enforce|blocking|failonfindings|failbuild|failonvulnerabilities|exitcode)$", RegexOptions.IgnoreCase)]
    private static partial Regex EnforceParameter();

    /// <summary>A real scan: a scan step, or a repository script with a scan-like name («Check for vulnerable packages» → a .sh the analyzer
    /// does not open).</summary>
    private static bool IsScan(EStep s) => ScanKinds.Contains(s.Step.Kind)
        || s.Step.Kind is PipelineStepKind.LocalScript or PipelineStepKind.Other && SecurityNamed().IsMatch($"{s.Step.Name} {s.Step.Script?.Path}") && !DisabledNamed().IsMatch(s.Step.Name);
    [GeneratedRegex(@"sbom|provenance|evidence|scan", RegexOptions.IgnoreCase)]
    private static partial Regex NotAPush();
    private static bool IsPush(EStep s) => s.Step.Kind == PipelineStepKind.ContainerPush && !NotAPush().IsMatch(s.Step.Name);
    private static bool IsImageScan(EStep s) => s.Step.Kind == PipelineStepKind.SecurityScan && ImageNamed().IsMatch($"{s.Step.Name} {s.File}") && !ConfigScanNamed().IsMatch(s.Step.Name);
    private static bool IsCodeScan(EStep s) => s.Step.Kind == PipelineStepKind.StaticAnalysis
        || s.Step.Kind is PipelineStepKind.SecurityScan or PipelineStepKind.DependencyScan && CodeScanNamed().IsMatch($"{s.Step.Tool} {s.Step.Name}");
    private static string FileName(string path) => path.Replace('\\', '/').Split('/')[^1];

    public static List<PipelineSecurityCheck> Evaluate(PipelineReviewBuilder.Context ctx)
    {
        var delivery = ctx.Pipelines.Where(p => ctx.Deployments.Any(d => d.Pipeline == p.Id)).ToList();
        var deployedEnvironments = ctx.Deployments.Select(d => d.Environment).Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();
        string Envs(EffectivePipeline p) => string.Join(", ", ctx.Deployments.Where(d => d.Pipeline == p.Id).Select(d => d.Environment).Distinct(StringComparer.OrdinalIgnoreCase));
        var placeholders = ctx.Pipelines.ToDictionary(p => p.Id, Placeholders, StringComparer.Ordinal);
        List<PipelineSecurityCheck> checks =
        [
            PlaceholderCheck(ctx, placeholders),
            CodeScanCheck(ctx, delivery, placeholders, Envs),
            EveryPipelineCheck(ctx, delivery, placeholders, Envs),
            BeforePushCheck(ctx),
            BlocksCheck(ctx),
            RescanCheck(ctx, deployedEnvironments),
        ];
        // 2026-12-13: every line of a delivery pipeline says whether it is frontend or backend, so a case can be judged on its own pipelines.
        var areas = delivery.GroupBy(p => ctx.Name(p.Id), StringComparer.Ordinal).ToDictionary(g => g.Key, g => Area(g.First()), StringComparer.Ordinal);
        return [.. checks.Select(c => c with { Lines = [.. c.Lines.Select(l => l with { Area = areas.GetValueOrDefault(l.Pipeline) })] })];
    }

    [GeneratedRegex(@"(^|[/\\_.\-])(frontend|front-end|spa)([/\\_.\-]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex FrontendNamed();

    /// <summary>«frontend» when the pipeline's file or name says so, or it builds/tests a JavaScript frontend or deploys a static web app;
    /// otherwise «backend».</summary>
    private static string Area(EffectivePipeline p) =>
        FrontendNamed().IsMatch(p.Definition.File) || FrontendNamed().IsMatch(p.Name)
        || p.Steps.Any(s => s.Step.Kind == PipelineStepKind.FrontendTest || s.Step.Tool is "frontend build" or "npm/yarn install" or "npm task" or "Azure Static Web App")
            ? "frontend" : "backend";

    /// <summary>Security-named templates that run no scanner, and security-named steps marked disabled.</summary>
    private static List<(string What, string File, int Line)> Placeholders(EffectivePipeline p)
    {
        var list = new List<(string, string, int)>();
        foreach (var x in p.Expansions.Where(x => x.Level == "steps" && SecurityNamed().IsMatch(FileName(x.File))))
        {
            var own = p.Steps.Where(s => s.File == x.File && s.JobKey == x.JobKey).ToList();
            // Only inline scripts, none of them a scanner, and a step that says it is disabled: the template is there, the scan is not. Without
            // that word the script may scan (BirkNext does not read script text), so it is not called a placeholder.
            if (own.Count == 0 || own.Any(IsScan) || own.Any(s => s.Step.Kind != PipelineStepKind.Other) || !own.Any(s => DisabledNamed().IsMatch(s.Step.Name))) continue;
            var named = own.Select(s => s.Step.Name).FirstOrDefault(n => n.Length > 0);
            list.Add(($"`{FileName(x.File)}`{(named is null ? "" : $" (step «{named}»)")} runs no scanner", x.File, own.FirstOrDefault()?.Step.Line ?? 0));
        }
        foreach (var s in p.Steps.Where(s => !IsScan(s) && SecurityNamed().IsMatch(s.Step.Name) && DisabledNamed().IsMatch(s.Step.Name)))
            if (!list.Any(l => l.Item2 == s.File)) list.Add(($"step «{s.Step.Name}» is a disabled scan", s.File, s.Step.Line));
        return list;
    }

    private static PipelineSecurityCheck PlaceholderCheck(PipelineReviewBuilder.Context ctx, Dictionary<string, List<(string What, string File, int Line)>> placeholders)
    {
        var lines = placeholders.Where(kv => kv.Value.Count > 0)
            .Select(kv => new PipelineCheckLine(ctx.Name(kv.Key), null, PipelineCheckResult.Fail, string.Join("; ", kv.Value.Select(v => v.What).Distinct()), kv.Value[0].File, kv.Value[0].Line)).ToList();
        if (lines.Count == 0)
            return new(PipelineSecurityCheckIds.PlaceholderScans, Label(PipelineSecurityCheckIds.PlaceholderScans), PipelineCheckResult.Pass,
                "No security-named step or template without a scanner.", []);
        var files = placeholders.Values.SelectMany(v => v).Select(v => FileName(v.File)).Distinct().ToList();
        return new(PipelineSecurityCheckIds.PlaceholderScans, Label(PipelineSecurityCheckIds.PlaceholderScans), PipelineCheckResult.Fail,
            $"{lines.Count} {(lines.Count == 1 ? "pipeline uses" : "pipelines use")} a scan that does not scan ({string.Join(", ", files)}): the step is there, the scanner is not.", lines);
    }

    private static PipelineSecurityCheck CodeScanCheck(PipelineReviewBuilder.Context ctx, List<EffectivePipeline> delivery,
        Dictionary<string, List<(string What, string File, int Line)>> placeholders, Func<EffectivePipeline, string> envs)
    {
        const string id = PipelineSecurityCheckIds.CodeScan;
        if (delivery.Count == 0) return new(id, Label(id), PipelineCheckResult.NotFound, "No pipeline in this snapshot deploys.", []);
        var lines = delivery.Select(p =>
        {
            var scan = p.Steps.FirstOrDefault(IsCodeScan);
            var placeholder = placeholders[p.Id].FirstOrDefault();
            // 2026-12-13 (user on SEC-07 «Frontend sikkerhetsskannes»): say what does run, so «no code scan» is not read as «no scan at all».
            var other = p.Steps.Where(s => IsScan(s) && !IsCodeScan(s)).Select(s => s.Step.Name).Distinct(StringComparer.Ordinal).Take(4).ToList();
            var runs = other.Count == 0 ? " No other security scan runs either." : $" Runs instead (not a code scan): {string.Join(", ", other.Select(n => $"«{n}»"))}.";
            return scan is not null
                ? new PipelineCheckLine(ctx.Name(p.Id), envs(p), PipelineCheckResult.Pass, $"«{scan.Step.Name}» ({scan.Step.Tool})", scan.File, scan.Step.Line)
                : new PipelineCheckLine(ctx.Name(p.Id), envs(p), PipelineCheckResult.Fail,
                    (placeholder.What is { } what ? $"No code scan: {what}." : "No code scan (MSDO, CodeQL, Sonar, Semgrep …) in this pipeline.") + runs, placeholder.File ?? p.Definition.File, placeholder.Line);
        }).ToList();
        var missing = lines.Count(l => l.Result == PipelineCheckResult.Fail);
        return new(id, Label(id), missing == 0 ? PipelineCheckResult.Pass : PipelineCheckResult.Fail,
            missing == 0 ? $"All {lines.Count} delivery pipelines run a code scan." : $"{missing} of {lines.Count} delivery pipelines run no code scan{(lines.Any(l => l.Detail.Contains("runs no scanner")) ? " (only a placeholder)" : "")}.", lines);
    }

    private static PipelineSecurityCheck EveryPipelineCheck(PipelineReviewBuilder.Context ctx, List<EffectivePipeline> delivery,
        Dictionary<string, List<(string What, string File, int Line)>> placeholders, Func<EffectivePipeline, string> envs)
    {
        const string id = PipelineSecurityCheckIds.EveryPipelineScans;
        if (delivery.Count == 0) return new(id, Label(id), PipelineCheckResult.NotFound, "No pipeline in this snapshot deploys.", []);
        var lines = delivery.Select(p =>
        {
            var scans = p.Steps.Where(IsScan).Select(s => s.Step.Name).Distinct().ToList();
            var placeholder = placeholders[p.Id].FirstOrDefault();
            return scans.Count > 0
                ? new PipelineCheckLine(ctx.Name(p.Id), envs(p), PipelineCheckResult.Pass, string.Join(", ", scans.Take(4).Select(n => $"«{n}»")))
                : new PipelineCheckLine(ctx.Name(p.Id), envs(p), PipelineCheckResult.Fail,
                    placeholder.What is { } what ? $"Not scanned: {what}." : "Not scanned: no security, dependency or image scan.", placeholder.File ?? p.Definition.File, placeholder.Line);
        }).ToList();
        var missing = lines.Where(l => l.Result == PipelineCheckResult.Fail).Select(l => l.Pipeline).ToList();
        return new(id, Label(id), missing.Count == 0 ? PipelineCheckResult.Pass : PipelineCheckResult.Fail,
            missing.Count == 0 ? $"All {lines.Count} delivery pipelines run a real scan." : $"Not scanned: {string.Join(", ", missing)}.", lines);
    }

    private static PipelineSecurityCheck BeforePushCheck(PipelineReviewBuilder.Context ctx)
    {
        const string id = PipelineSecurityCheckIds.ImageScanBeforePush;
        var lines = new List<PipelineCheckLine>();
        foreach (var p in ctx.Pipelines)
            foreach (var push in p.Steps.Where(IsPush))
            {
                var job = p.Steps.Where(s => s.JobKey == push.JobKey).ToList();
                var before = job.Where(s => s.Order < push.Order && IsImageScan(s)).ToList();
                var after = job.Where(s => s.Order > push.Order && IsImageScan(s)).ToList();
                lines.Add(before.Count > 0
                    ? new(ctx.Name(p.Id), null, PipelineCheckResult.Pass, $"«{before[^1].Step.Name}» runs before «{push.Step.Name}» in job {Job(push)}.", before[^1].File, before[^1].Step.Line)
                    : new(ctx.Name(p.Id), null, PipelineCheckResult.Fail, after.Count > 0
                        ? $"The image is scanned only after «{push.Step.Name}» (job {Job(push)}): a vulnerable image reaches the registry first."
                        : $"No image scan before «{push.Step.Name}» in job {Job(push)}.", push.File, push.Step.Line));
            }
        if (lines.Count == 0) return new(id, Label(id), PipelineCheckResult.NotFound, "No pipeline in this snapshot pushes a container image.", []);
        var failed = lines.Where(l => l.Result == PipelineCheckResult.Fail).Select(l => l.Pipeline).Distinct().ToList();
        return new(id, Label(id), failed.Count == 0 ? PipelineCheckResult.Pass : PipelineCheckResult.Fail,
            failed.Count == 0 ? $"In all {lines.Select(l => l.Pipeline).Distinct().Count()} pipelines that push an image, the image is scanned before the push."
                : $"No image scan before the push in: {string.Join(", ", failed)}.", lines);
    }

    /// <summary>Whether a scan step stops its pipeline: continueOnError → reports only; an «enforce»-like template parameter decides when written
    /// (literal or a comparison with the environment, evaluated per pipeline); otherwise a failing step stops the job.</summary>
    private static (bool? Blocks, string How) Blocking(EffectivePipeline p, EStep scan)
    {
        if (scan.Step.ContinueOnError) return (false, "continueOnError: the pipeline continues on findings");
        var expansion = p.Expansions.LastOrDefault(x => x.File == scan.File && x.JobKey == scan.JobKey);
        if (expansion?.Parameters.FirstOrDefault(kv => EnforceParameter().IsMatch(kv.Key)) is { Key: { } key } kv)
        {
            var v = kv.Value.Trim();
            if (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1") return (true, $"{key}: true");
            if (v.Equals("false", StringComparison.OrdinalIgnoreCase) || v == "0") return (false, $"{key}: false — findings are reported only");
            return (null, $"{key} is set by an expression that could not be read ({v})");
        }
        return (true, "the step fails the job on findings (no report-only switch)");
    }

    private static PipelineSecurityCheck BlocksCheck(PipelineReviewBuilder.Context ctx)
    {
        const string id = PipelineSecurityCheckIds.ImageScanBlocks;
        var lines = new List<PipelineCheckLine>();
        foreach (var p in ctx.Pipelines)
            foreach (var push in p.Steps.Where(IsPush))
            {
                var gate = p.Steps.Where(s => s.JobKey == push.JobKey && s.Order < push.Order && IsImageScan(s)).LastOrDefault();
                if (gate is null) continue;
                var (blocks, how) = Blocking(p, gate);
                var envs = ctx.Deployments.Where(d => d.Pipeline == p.Id).Select(d => d.Environment).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var env = envs.Count > 0 ? string.Join(", ", envs) : null;
                var mayReport = envs.Count > 0 && envs.All(e => ReportOnlyAllowed().IsMatch(e));
                lines.Add(blocks switch
                {
                    true => new(ctx.Name(p.Id), env, PipelineCheckResult.Pass, $"Blocks: {how}.", gate.File, gate.Step.Line),
                    false when mayReport => new(ctx.Name(p.Id), env, PipelineCheckResult.Pass, $"Reports only ({how}) — allowed in {env}.", gate.File, gate.Step.Line),
                    false => new(ctx.Name(p.Id), env, PipelineCheckResult.Fail, $"Does not block{(env is null ? "" : $" in {env}")}: {how}.", gate.File, gate.Step.Line),
                    null => new(ctx.Name(p.Id), env, PipelineCheckResult.NotFound, $"Not known whether it blocks: {how}.", gate.File, gate.Step.Line),
                });
            }
        if (lines.Count == 0) return new(id, Label(id), PipelineCheckResult.NotFound, "No image scan before a push to judge.", []);
        var failed = lines.Where(l => l.Result == PipelineCheckResult.Fail).ToList();
        var unknown = lines.Count(l => l.Result == PipelineCheckResult.NotFound);
        var reportOnly = lines.Where(l => l.Result == PipelineCheckResult.Pass && l.Detail.StartsWith("Reports only", StringComparison.Ordinal)).Select(l => l.Environment).Distinct().ToList();
        var result = failed.Count > 0 ? PipelineCheckResult.Fail : unknown == lines.Count ? PipelineCheckResult.NotFound : PipelineCheckResult.Pass;
        var summary = failed.Count > 0 ? $"Does not block in: {string.Join(", ", failed.Select(l => l.Environment ?? l.Pipeline).Distinct())}."
            : $"Blocks on findings in {lines.Count(l => l.Result == PipelineCheckResult.Pass) - lines.Count(l => l.Detail.StartsWith("Reports only", StringComparison.Ordinal))} pipelines"
              + (reportOnly.Count > 0 ? $"; reports only in {string.Join(", ", reportOnly)} (allowed)" : "") + (unknown > 0 ? $"; {unknown} not known" : "") + ".";
        return new(id, Label(id), result, summary, lines);
    }

    private static PipelineSecurityCheck RescanCheck(PipelineReviewBuilder.Context ctx, List<string> deployedEnvironments)
    {
        const string id = PipelineSecurityCheckIds.NightlyRescan;
        var scheduled = ctx.Pipelines.Where(p => p.Definition.Triggers.Any(t => t.Type == "schedule") && p.Steps.Any(IsImageScan)).ToList();
        if (scheduled.Count == 0)
            return new(id, Label(id), deployedEnvironments.Count == 0 ? PipelineCheckResult.NotFound : PipelineCheckResult.Fail,
                deployedEnvironments.Count == 0 ? "No pipeline deploys and none re-scans on a schedule." : "No scheduled pipeline re-scans the deployed images: an image is scanned once, at build time.", []);
        // Which environment each scheduled scan covers: the «environment» parameter of the template it runs in, else the job's name.
        var covered = new List<(string Env, EffectivePipeline P, EStep Scan)>();
        foreach (var p in scheduled)
            foreach (var scan in p.Steps.Where(IsImageScan))
            {
                var x = p.Expansions.LastOrDefault(x => x.File == scan.File && x.JobKey == scan.JobKey);
                var env = x?.Parameters.FirstOrDefault(kv => kv.Key.Equals("environment", StringComparison.OrdinalIgnoreCase)).Value
                    ?? scan.JobKey[(scan.JobKey.IndexOf('|') + 1)..];
                covered.Add((env, p, scan));
            }
        var schedule = string.Join(", ", scheduled.SelectMany(p => p.Definition.Triggers.Where(t => t.Type == "schedule").Select(t => $"{ctx.Name(p.Id)} `{t.Schedule}`")));
        var lines = new List<PipelineCheckLine>();
        foreach (var env in deployedEnvironments)
        {
            var hit = covered.FirstOrDefault(c => string.Equals(c.Env, env, StringComparison.OrdinalIgnoreCase));
            if (hit.P is null) { lines.Add(new("(scheduled re-scan)", env, PipelineCheckResult.Fail, $"Deployed to {env}, but no scheduled re-scan covers it.")); continue; }
            var (blocks, how) = Blocking(hit.P, hit.Scan);
            lines.Add(new(ctx.Name(hit.P.Id), env, PipelineCheckResult.Pass, $"Re-scanned on schedule ({(blocks == true ? "red run on findings" : blocks == false ? "report only" : "blocking not known")}: {how}).", hit.Scan.File, hit.Scan.Step.Line));
        }
        if (!deployedEnvironments.Any(e => e.Contains("prod", StringComparison.OrdinalIgnoreCase)))
            lines.Add(new("(production)", "prod", PipelineCheckResult.NotApplicable, "No pipeline deploys to production in this snapshot: its re-scan is not required yet (add it when production is provisioned)."));
        var missing = lines.Where(l => l.Result == PipelineCheckResult.Fail).Select(l => l.Environment).ToList();
        return new(id, Label(id), missing.Count == 0 ? PipelineCheckResult.Pass : PipelineCheckResult.Fail,
            missing.Count == 0 ? $"Every deployed environment ({string.Join(", ", deployedEnvironments)}) is re-scanned on a schedule ({schedule})."
                + (lines.Any(l => l.Result == PipelineCheckResult.NotApplicable) ? " Production: not deployed yet." : "")
                // 2026-12-13: a schedule in YAML runs only when the pipeline is registered in Azure DevOps — not visible in the source.
                + " Configured in the YAML; whether the pipeline is registered in Azure DevOps and its schedule runs is not visible in the source."
                : $"Not re-scanned on a schedule: {string.Join(", ", missing)}.", lines);
    }

    private static string Job(EStep s) => s.JobKey[(s.JobKey.IndexOf('|') + 1)..];

    private static string Label(string id) => BirkNext.TestPlanning.PipelineReviewCaseChecks.Known.First(k => k.Id == id).Label;
}
