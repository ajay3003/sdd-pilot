using BirkNext.TestPlanning;

namespace BirkNext.Dependencies;

/// <summary>What a rule-check finding is about. The testplan cases that check the same thing are linked by topic.</summary>
public enum RuleCheckTopic { Schedule, UpdateTypeSplit, MajorUpdates, Automerge, DockerImages, NeverUpdated, NotChecked, AfterUpdate }

/// <summary>How a finding reads: as configured (Ok), worth a look (Attention), or plain information.</summary>
public enum RuleCheckTone { Ok, Attention, Info }

/// <summary>One plain-language answer about what Renovate's rules do, with the rules it comes from.</summary>
public sealed record RuleCheckFinding(RuleCheckTopic Topic, string Title, string Answer, RuleCheckTone Tone, List<string> Details, List<int> Rules);

/// <summary>How many of one manager's packages the rule check could check, and why the others could not be checked.</summary>
public sealed record RuleCheckCoverage(string Manager, string Label, int Packages, int Checkable, List<string> NotCheckable);

/// <summary>A testplan case whose question the rule check answers from the rules file. Evidence only: the tester still records the result.</summary>
public sealed record RuleCheckCase(Guid PlanId, string PlanName, string CaseId, string Title, RuleCheckTopic Topic, string Answer, RuleCheckTone Tone,
    ScenarioExecutionStatus? Execution, DateTimeOffset? ExecutedAt)
{
    public string Href => $"manual-testing/plan?draft={PlanId}&case={Uri.EscapeDataString(CaseId)}";
    /// <summary>2026-12-09: the seeded case's stable id («REN-01»), shown instead of the plan's own case id; null for other cases.</summary>
    public string? StableId { get; init; }
    public string Key => StableId ?? CaseId;
    public string TitleRest => Title.StartsWith(Key + " ", StringComparison.Ordinal) ? Title[(Key.Length + 1)..] : Title;
    /// <summary>2026-12-08 (#5 attach as evidence): when the latest rule-check answer was attached to the case (not withdrawn); null = never.</summary>
    public DateTimeOffset? EvidenceAt { get; init; }
    /// <summary>False when the attached answer was made from other rules (another configuration hash): «rules changed since».</summary>
    public bool EvidenceCurrent { get; init; }
    /// <summary>2026-12-08: when facts from a Renovate log file were last attached to the case (not withdrawn); null = never.</summary>
    public DateTimeOffset? LogEvidenceAt { get; init; }
}

/// <summary>2026-12-08 (#5): attach the rule-check answer for one linked case as a file on that case. Evidence only — never a result.</summary>
public sealed record RuleCheckOpenCase(Guid PlanId, string PlanName, string CaseId, string Title, ScenarioExecutionStatus? Execution)
{
    public string Href => $"manual-testing/plan?draft={PlanId}&case={Uri.EscapeDataString(CaseId)}";
    public string? StableId { get; init; }
    public string Key => StableId ?? CaseId;
    public string TitleRest => Title.StartsWith(Key + " ", StringComparison.Ordinal) ? Title[(Key.Length + 1)..] : Title;
}

public sealed record RuleCheckAttachRequest(string Repository, Guid PlanId, string CaseId, string? ProjectKey);

/// <summary>The verdict tiles: what Renovate would do with the checked updates.</summary>
public sealed record RuleCheckTally(int Checked, int Allowed, int Automerged, int NeedsApproval, int WaitsForSchedule, int Blocked, int Ignored, int NotCheckable);

/// <summary>The «Rule check» of one repository: a short summary of what its Renovate rules do with synthetic updates.</summary>
public sealed record RuleCheckReport
{
    public string Repository { get; init; } = "";
    public RuleCheckTally Tally { get; init; } = new(0, 0, 0, 0, 0, 0, 0, 0);
    public List<RuleCheckFinding> Findings { get; init; } = [];
    public List<RuleCheckCoverage> Coverage { get; init; } = [];
    /// <summary>Ecosystems in the archive Dependency Review does not read (npm, Terraform, Helm …): never checked, never silent.</summary>
    public List<string> NotRead { get; init; } = [];
    public List<RuleCheckCase> Cases { get; init; } = [];
    /// <summary>2026-12-09 (Automation tab): the other cases of the same testplans — what the files cannot answer (runs, pull requests, merges,
    /// documentation). The tester records their evidence in the testplan; Dependency Review never judges them.</summary>
    public List<RuleCheckOpenCase> NotCheckable { get; init; } = [];
    /// <summary>Whether the project's testplans could be read (a project chosen).</summary>
    public bool TestplansRead { get; init; }
    /// <summary>2026-12-12 (final hardening): testplans about another repository (the M2LB.Common Renovate plan while M2LB is shown). Their
    /// cases are never answered from this repository's files; the tester is told which repository to review instead.</summary>
    public List<RuleCheckPlanElsewhere> OtherRepositoryPlans { get; init; } = [];
    /// <summary>2026-12-12 (D5, TesterJourneysRealM2lbTests): archived testplans about this repository. Their cases are not answered while the plan is
    /// archived; the tester is told so (as the other tools say «Archived in Testplaner»), instead of the cases silently disappearing.</summary>
    public List<RuleCheckArchivedPlan> ArchivedPlans { get; init; } = [];
}

/// <summary>An archived testplan whose cases Dependency Review would answer from this repository once it is restored.</summary>
public sealed record RuleCheckArchivedPlan(Guid PlanId, string PlanName);

/// <summary>A testplan whose cases are about another repository than the one checked.</summary>
public sealed record RuleCheckPlanElsewhere(Guid PlanId, string PlanName, string Repository);

/// <summary>
/// 2026-12-08 «Rule check» (was «Simulation»; user: keep it as a rules check — rename, short summary on top, pick the package, link verdicts as evidence
/// to the REN cases). Reads ONLY the stored review: the repository's declared dependencies, its Renovate rules and the synthetic scenarios already
/// evaluated. Nothing is built, downloaded or looked up; the versions are synthetic. A verdict says what the rules are configured to do — never that
/// Renovate did it — so a linked case is evidence for the tester, never a result.
/// </summary>
public static class RenovateRuleCheck
{
    public const string NotAnUpdateTest = "Shows what your Renovate rules would do with an update. Versions are made up; nothing is built, downloaded or changed.";
    public const string EvidenceOnly = "Evidence from the rules file: it shows what Renovate is configured to do, not that it did it. You still run the case and record the result.";
    /// <summary>The attachment label prefix; the rules' configuration hash follows, so a later change of the rules is seen.</summary>
    public const string EvidenceLabel = "Bevis fra Dependency Review";

    public static string ConfigTag(RepositoryDependencyReview repo) => string.IsNullOrEmpty(repo.ConfigHash) ? "ingen-regelfil" : repo.ConfigHash[..Math.Min(12, repo.ConfigHash.Length)];

    public static string EvidenceLabelFor(RepositoryDependencyReview repo) => $"{EvidenceLabel} · regler {ConfigTag(repo)}";

    /// <summary>The evidence file for one case (Norwegian frame, the page's English answer quoted): what was asked, what the rules answer, which rules,
    /// which review and configuration. Plain text; never a result.</summary>
    public static string EvidenceText(RuleCheckReport report, RuleCheckCase c, RuleCheckFinding finding, RepositoryDependencyReview repo, Guid runId, DateTimeOffset reviewedAt, DateTimeOffset now)
    {
        var lines = new List<string>
        {
            "Bevis fra Dependency Review — regelsjekk",
            "",
            $"Testtilfelle: {c.CaseId} {c.Title}",
            $"Testplan: {c.PlanName}",
            $"Hva regelsjekken svarer på: {finding.Title}",
            $"Svar fra Renovate-reglene: {finding.Answer}",
        };
        lines.AddRange(finding.Details.Select(d => $"  - {d}"));
        if (finding.Rules.Count > 0) lines.Add($"Regler (packageRules i renovate.json): {string.Join(", ", finding.Rules.Select(r => $"#{r}"))}");
        lines.AddRange(
        [
            "",
            $"Kilde: {report.Repository} · Renovate-konfigurasjon {ConfigTag(repo)}{(repo.ConfigFiles.Count > 0 ? $" ({string.Join(", ", repo.ConfigFiles.Select(f => f.Path))})" : "")}",
            $"Gjennomgang: {runId} · lest {reviewedAt.ToLocalTime():yyyy-MM-dd HH:mm}",
            $"Lagt ved: {now.ToLocalTime():yyyy-MM-dd HH:mm}",
            "",
            "Dette viser hva Renovate er konfigurert til å gjøre, ikke at det har skjedd. Versjonene i sjekken er syntetiske.",
            "Testeren kjører testtilfellet og registrerer resultatet selv. Ingen data er hentet fra Azure DevOps.",
        ]);
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>The cases of repo-held testplans whose question a topic answers (plan definition key, case id).</summary>
    public static readonly IReadOnlyList<(string Definition, string CaseId, RuleCheckTopic Topic)> CaseTopics =
    [
        ("m2lb-common-renovate", "REN-01", RuleCheckTopic.Schedule),
        ("m2lb-common-renovate", "REN-02", RuleCheckTopic.UpdateTypeSplit),
        ("m2lb-common-renovate", "REN-06", RuleCheckTopic.MajorUpdates),
        // #4: the version bump after an update is a postUpgradeTasks command — shown as written, never run; the cases stay manual.
        ("m2lb-common-renovate", "REN-04", RuleCheckTopic.AfterUpdate),
        ("m2lb-common-renovate", "REN-05", RuleCheckTopic.AfterUpdate),
        ("m2lb-common-renovate", "REN-07", RuleCheckTopic.AfterUpdate),
        // 2026-12-09 (Automation tab): the Skolenærvær Renovate rules (US 52393) — what renovate.json says about grouping, MAJOR, automerge and
        // the ignored Parquet.Net. Renovate configuration has no developer test, so this does not overlap one; runs/PRs stay with the tester.
        ("m2lb-renovate-skolenaervaer", "R52-01", RuleCheckTopic.UpdateTypeSplit),
        ("m2lb-renovate-skolenaervaer", "R52-03", RuleCheckTopic.MajorUpdates),
        ("m2lb-renovate-skolenaervaer", "R52-05", RuleCheckTopic.Automerge),
        ("m2lb-renovate-skolenaervaer", "R52-07", RuleCheckTopic.NeverUpdated),
    ];

    /// <summary>2026-12-12: the repository each repo-held testplan is about. A plan's cases are answered only from that repository's files; the
    /// M2LB.Common plan was answered from M2LB's renovate.json when only M2LB was reviewed.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefinitionRepositories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["m2lb-common-renovate"] = "M2LB.Common",
        ["m2lb-renovate-skolenaervaer"] = "M2LB",
    };

    /// <summary>Whether a reviewed repository is the one a plan definition is about: its name (or last path segment, without .zip/.git) equals it.</summary>
    public static bool IsRepositoryFor(string definitionKey, string repository)
    {
        if (!DefinitionRepositories.TryGetValue(definitionKey, out var wanted)) return true;
        var name = (repository ?? "").Replace('\\', '/').TrimEnd('/');
        name = name[(name.LastIndexOf('/') + 1)..];
        foreach (var suffix in new[] { ".zip", ".git" })
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) name = name[..^suffix.Length];
        return string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly DependencyUpdateType[] VersionTypes = [DependencyUpdateType.Patch, DependencyUpdateType.Minor, DependencyUpdateType.Major];

    private static bool Proposed(PolicySimulation s) => s.Result is PolicyResult.Allowed or PolicyResult.RequiresApproval or PolicyResult.DeferredBySchedule;

    private static List<int> RulesOf(IEnumerable<PolicySimulation> sims) => [.. sims.SelectMany(s => s.MatchedRules.Select(m => m.RuleIndex)).Distinct().Order()];

    public static string ManagerLabel(string manager) => manager switch
    {
        "nuget" => "NuGet packages",
        "dockerfile" => "Docker images (Dockerfile)",
        "docker-compose" => "Docker images (compose)",
        "azure-pipelines" => "Container images (pipelines)",
        "terraform" => "Terraform providers & modules",
        _ => manager,
    };

    public static RuleCheckTally Tally(IReadOnlyCollection<PolicySimulation> sims) => new(
        sims.Count,
        sims.Count(s => s.Result == PolicyResult.Allowed),
        sims.Count(s => s.Result == PolicyResult.Allowed && s.Effective.Automerge == true),
        sims.Count(s => s.Result == PolicyResult.RequiresApproval),
        sims.Count(s => s.Result == PolicyResult.DeferredBySchedule),
        sims.Count(s => s.Result is PolicyResult.Blocked or PolicyResult.BlockedByVersionConstraint or PolicyResult.NotProposed),
        sims.Count(s => s.Result == PolicyResult.Ignored),
        sims.Count(s => s.Result == PolicyResult.NotAssessable));

    private static System.Text.Json.Nodes.JsonObject? ParseConfig(string? normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized)) return null;
        try { return System.Text.Json.Nodes.JsonNode.Parse(normalized) as System.Text.Json.Nodes.JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>postUpgradeTasks at the top level and in packageRules (rule numbers from 1), as written in the redacted configuration.</summary>
    public static List<(int? Rule, List<string> Commands, List<string> Files)> PostUpgradeTasks(System.Text.Json.Nodes.JsonObject config)
    {
        static (List<string>, List<string>) Read(System.Text.Json.Nodes.JsonNode? node) =>
            node is System.Text.Json.Nodes.JsonObject o
                ? ([.. (o["commands"] as System.Text.Json.Nodes.JsonArray ?? []).Select(c => c?.ToString()).OfType<string>()],
                   [.. (o["fileFilters"] as System.Text.Json.Nodes.JsonArray ?? []).Select(c => c?.ToString()).OfType<string>()])
                : ([], []);
        var result = new List<(int?, List<string>, List<string>)>();
        var (topCommands, topFiles) = Read(config["postUpgradeTasks"]);
        if (topCommands.Count > 0) result.Add((null, topCommands, topFiles));
        var rules = config["packageRules"] as System.Text.Json.Nodes.JsonArray ?? [];
        for (var i = 0; i < rules.Count; i++)
        {
            var (commands, files) = Read(rules[i]?["postUpgradeTasks"]);
            if (commands.Count > 0) result.Add((i + 1, commands, files));
        }
        return result;
    }

    /// <summary>Why one declared dependency cannot be checked; null = it can.</summary>
    public static string? WhyNotCheckable(DeclaredDependency d)
    {
        if (d.IgnoredBy is not null) return null;
        if (d.Datasource == "docker" && string.IsNullOrWhiteSpace(d.CurrentValue))
            return string.IsNullOrEmpty(d.Digest) ? "no tag (Docker uses «latest»)" : null;
        if (d.Datasource == "docker" && d.CurrentValue!.Equals("latest", StringComparison.OrdinalIgnoreCase)) return "tag «latest» (no version to compare)";
        if (d.Datasource == "git-tags" && string.IsNullOrWhiteSpace(d.CurrentValue)) return "git module (its ?ref tag is not kept by Source Analysis)";
        if (d.IsRange) return "version range or floating version";
        if (string.IsNullOrWhiteSpace(d.CurrentValue)) return "no version declared";
        var digits = d.CurrentValue.TrimStart('v', 'V');
        if (digits.Length == 0 || !char.IsDigit(digits[0])) return $"«{d.CurrentValue}» is not a numeric version";
        if (digits.StartsWith("0.", StringComparison.Ordinal)) return "0.x version (update type not assessed)";
        return null;
    }

    public static RuleCheckReport Build(RepositoryDependencyReview repo, ManualTestingOverview? overview, DateTimeOffset? now = null,
        IReadOnlyList<(Guid PlanId, string PlanName, string? DefinitionKey)>? archived = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        var config = ParseConfig(repo.NormalizedConfig);
        var sims = repo.Simulations;
        var findings = new List<RuleCheckFinding>();
        var assessable = sims.Where(s => s.Result != PolicyResult.NotAssessable && s.Result != PolicyResult.Ignored).ToList();

        // 1. When Renovate opens pull requests.
        var schedules = assessable.SelectMany(s => s.Effective.Schedule).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var timezone = config?["timezone"]?.GetValue<string>() is { Length: > 0 } tzName ? tzName : "UTC";
        var pipelineCrons = repo.AutomationEvidence.Select(e => System.Text.RegularExpressions.Regex.Match(e, @"schedule cron '(?<cron>[^']+)'")).Where(m => m.Success)
            .Select(m => m.Groups["cron"].Value.Trim()).Distinct().ToList();
        var scheduleDetails = new List<string>();
        var scheduleTone = schedules.Count == 0 ? RuleCheckTone.Info : RuleCheckTone.Ok;
        RenovateSchedule.Window? window = null;
        if (schedules.Count > 0)
        {
            scheduleDetails.AddRange(assessable.Where(s => s.Effective.Schedule.Count > 0).Select(s => s.Effective.Sources.GetValueOrDefault("schedule")).OfType<string>().Distinct().Select(src => $"Set by {src}."));
            window = RenovateSchedule.Parse(schedules, timezone);
            if (window is null) scheduleDetails.Add($"Could not read the schedule «{string.Join("; ", schedules)}» — check it in renovate.json; no time is guessed.");
            else if (window.Next(at) is { } next) scheduleDetails.Add($"Next window opens {RenovateSchedule.Oslo(next)} (schedule in {timezone}).");
        }
        foreach (var cron in pipelineCrons)
        {
            if (RenovateSchedule.Cron.Parse(cron) is not { } pipeline) { scheduleDetails.Add($"The Renovate pipeline cron «{cron}» could not be read."); continue; }
            var runs = pipeline.Upcoming(at, TimeZoneInfo.Utc, 20);
            scheduleDetails.Add(runs.Count > 0 ? $"The Renovate pipeline runs on cron «{cron}» (UTC): next run {RenovateSchedule.Oslo(runs[0])}." : $"The Renovate pipeline cron «{cron}» has no run in the next weeks.");
            if (window is not null && runs.Count > 0 && !runs.Any(window.Contains))
            {
                scheduleDetails.Add("None of the next pipeline runs falls inside the schedule, so Renovate would open no pull requests. Check the schedule against the pipeline cron.");
                scheduleTone = RuleCheckTone.Attention;
            }
        }
        if (pipelineCrons.Count == 0) scheduleDetails.Add("When Renovate actually runs is decided by its pipeline; no pipeline schedule (cron) was found in this source.");
        findings.Add(schedules.Count == 0
            ? new(RuleCheckTopic.Schedule, "When updates come", "At any time — no schedule is set, so Renovate opens pull requests whenever it runs.", scheduleTone, scheduleDetails, [])
            : new(RuleCheckTopic.Schedule, "When updates come", $"Only within: {string.Join("; ", schedules)}.", scheduleTone, scheduleDetails,
                RulesOf(assessable.Where(s => s.Effective.Schedule.Count > 0))));

        // 2. One pull request per update type: the group each type lands in.
        var byType = VersionTypes.Select(t => (Type: t, Sims: assessable.Where(s => s.UpdateType == t && Proposed(s)).ToList())).Where(x => x.Sims.Count > 0).ToList();
        if (byType.Count > 0)
        {
            string Group(PolicySimulation s) => s.Effective.GroupName ?? "its own pull request per package";
            var lines = byType.Select(x => $"{x.Type}: {string.Join(" / ", x.Sims.Select(Group).Distinct())}{(x.Sims.SelectMany(s => s.Effective.Labels).Distinct().ToList() is { Count: > 0 } labels ? $" · labels {string.Join(", ", labels)}" : "")}").ToList();
            var shared = byType.SelectMany(x => x.Sims.Where(s => s.Effective.GroupName is not null).Select(s => (x.Type, Group: s.Effective.GroupName!)))
                .Distinct().GroupBy(x => x.Group).Where(g => g.Select(x => x.Type).Distinct().Count() > 1).ToList();
            findings.Add(shared.Count > 0
                ? new(RuleCheckTopic.UpdateTypeSplit, "Pull requests per update type",
                    $"Some update types share a pull request: {string.Join("; ", shared.Select(g => $"«{g.Key}» takes {string.Join(" and ", g.Select(x => x.Type.ToString().ToLowerInvariant()))}"))}.",
                    RuleCheckTone.Attention, lines, RulesOf(byType.SelectMany(x => x.Sims)))
                : new(RuleCheckTopic.UpdateTypeSplit, "Pull requests per update type", "Patch, minor and major updates end up in separate pull requests.", RuleCheckTone.Ok, lines,
                    RulesOf(byType.SelectMany(x => x.Sims))));
        }

        // 3. Major updates: who merges them.
        var majors = sims.Where(s => s.UpdateType == DependencyUpdateType.Major && s.Result != PolicyResult.NotAssessable && s.Result != PolicyResult.Ignored).ToList();
        if (majors.Count > 0)
        {
            var auto = majors.Where(s => s.Result == PolicyResult.Allowed && s.Effective.Automerge == true).ToList();
            var approval = majors.Count(s => s.Result == PolicyResult.RequiresApproval);
            var person = majors.Count(s => s.Result is PolicyResult.Allowed or PolicyResult.DeferredBySchedule && s.Effective.Automerge != true);
            var blocked = majors.Count(s => s.Result is PolicyResult.Blocked or PolicyResult.BlockedByVersionConstraint or PolicyResult.NotProposed);
            var details = new List<string>();
            if (approval > 0) details.Add($"{approval} need approval in the Dependency Dashboard before a pull request.");
            if (person > 0) details.Add($"{person} get a pull request a person must merge.");
            if (blocked > 0) details.Add($"{blocked} are blocked by the rules.");
            findings.Add(auto.Count > 0
                ? new(RuleCheckTopic.MajorUpdates, "Major updates", $"A major update would be merged automatically for {string.Join(", ", auto.Select(s => s.PackageName).Distinct().Take(4))}{(auto.Select(s => s.PackageName).Distinct().Count() > 4 ? " …" : "")}.",
                    RuleCheckTone.Attention, details, RulesOf(auto))
                : new(RuleCheckTopic.MajorUpdates, "Major updates", "No major update is merged automatically — a person decides.", RuleCheckTone.Ok, details, RulesOf(majors)));
        }

        // 4. Automerge for patch and minor.
        var small = assessable.Where(s => s.UpdateType is DependencyUpdateType.Patch or DependencyUpdateType.Minor && s.Result == PolicyResult.Allowed).ToList();
        if (small.Count > 0)
        {
            var merged = small.Where(s => s.Effective.Automerge == true).ToList();
            findings.Add(new(RuleCheckTopic.Automerge, "Patch and minor updates",
                merged.Count == 0 ? "Pull requests are opened; none is merged automatically." : merged.Count == small.Count ? "Merged automatically when the checks pass." : $"Merged automatically for {merged.Select(s => s.PackageName).Distinct().Count()} of {small.Select(s => s.PackageName).Distinct().Count()} checked packages.",
                RuleCheckTone.Info, [], RulesOf(merged.Count > 0 ? merged : small)));
        }

        // 5. Docker images pinned with a digest.
        var digests = sims.Where(s => s.UpdateType == DependencyUpdateType.Digest && s.Result != PolicyResult.NotAssessable).ToList();
        var images = repo.Dependencies.Where(d => d.Datasource == "docker").ToList();
        if (images.Count > 0)
        {
            var pinned = images.Count(d => !string.IsNullOrEmpty(d.Digest));
            var answer = digests.Count == 0
                ? pinned == 0 ? $"{images.Count} image{(images.Count == 1 ? "" : "s")}, none pinned with a digest: a rebuilt image with the same tag is not noticed." : "Pinned images found, but the digest update could not be checked."
                : $"A new digest of a pinned image: {string.Join("; ", digests.Select(s => DependencyLabels.Result(s.Result) + (s.Result == PolicyResult.Allowed ? s.Effective.Automerge == true ? " (automerge)" : " (pull request)" : "")).Distinct())}.";
            findings.Add(new(RuleCheckTopic.DockerImages, "Docker images", answer, pinned == 0 ? RuleCheckTone.Info : RuleCheckTone.Ok,
                [$"{pinned} of {images.Count} pinned with a digest (@sha256)."], RulesOf(digests)));
        }

        // 6. Never updated (ignoreDeps / disabled).
        var ignored = repo.Dependencies.Where(d => d.IgnoredBy is not null).Select(d => d.PackageName).Distinct().ToList();
        if (ignored.Count > 0)
            findings.Add(new(RuleCheckTopic.NeverUpdated, "Never updated", $"{ignored.Count} package{(ignored.Count == 1 ? " is" : "s are")} ignored by Renovate — not the same as up to date: {string.Join(", ", ignored.Take(6))}{(ignored.Count > 6 ? " …" : "")}.",
                RuleCheckTone.Attention, [], []));

        // 7. #4 postUpgradeTasks: what Renovate runs after an update (the version bump), as written. Never run by BirkNext.
        if (config is not null && PostUpgradeTasks(config) is { Count: > 0 } tasks)
            findings.Add(new(RuleCheckTopic.AfterUpdate, "After an update",
                $"Renovate runs {tasks.Sum(t => t.Commands.Count)} command{(tasks.Sum(t => t.Commands.Count) == 1 ? "" : "s")} after an update{(tasks.SelectMany(t => t.Files).Any() ? $" and keeps the changes in {string.Join(", ", tasks.SelectMany(t => t.Files).Distinct())}" : "")}.",
                RuleCheckTone.Info,
                [.. tasks.SelectMany(t => t.Commands.Select(c => $"{(t.Rule is { } r ? $"Rule #{r}" : "All updates")}: {c}")), "Shown as written; BirkNext never runs these commands. Whether the result is right (for example the new version) is checked in the case."],
                [.. tasks.Select(t => t.Rule).OfType<int>().Distinct().Order()]));

        // 8. What could not be checked.
        var notChecked = sims.Where(s => s.Result == PolicyResult.NotAssessable).ToList();
        if (notChecked.Count > 0 || repo.UnresolvedPresets.Count > 0)
            findings.Add(new(RuleCheckTopic.NotChecked, "Not checked",
                string.Join(" ", new[]
                {
                    notChecked.Count > 0 ? $"{notChecked.Count} scenario{(notChecked.Count == 1 ? "" : "s")} could not be checked." : null,
                    repo.UnresolvedPresets.Count > 0 ? $"Presets not expanded ({string.Join(", ", repo.UnresolvedPresets)}): rules they add are not part of this check." : null,
                }.OfType<string>()),
                RuleCheckTone.Info, [.. notChecked.Select(s => s.Explanation).Distinct().Take(4),
                    .. repo.ExpandedPresets.Count > 0 ? [$"Expanded offline from BirkNext's hand-written preset subset: {string.Join(", ", repo.ExpandedPresets)}."] : Array.Empty<string>()], []));

        var coverage = repo.Dependencies.GroupBy(d => d.Manager).OrderBy(g => g.Key == "nuget" ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var reasons = g.Select(d => (d, Why: WhyNotCheckable(d))).Where(x => x.Why is not null).ToList();
                return new RuleCheckCoverage(g.Key, ManagerLabel(g.Key), g.Count(), g.Count() - reasons.Count,
                    [.. reasons.GroupBy(x => x.Why!).Select(r => $"{r.Count()} · {r.Key}")]);
            }).ToList();

        var cases = new List<RuleCheckCase>();
        var open = new List<RuleCheckOpenCase>();
        var elsewhere = new List<RuleCheckPlanElsewhere>();
        if (overview is not null)
        {
            var plans = overview.Plans.Where(p => p.DefinitionKey is not null).ToDictionary(p => p.Id);
            foreach (var plan in plans.Values.Where(p => CaseTopics.Any(t => t.Definition == p.DefinitionKey) && !IsRepositoryFor(p.DefinitionKey!, repo.Repository)))
                elsewhere.Add(new(plan.Id, plan.Name, DefinitionRepositories[plan.DefinitionKey!]));
            foreach (var c in overview.Cases)
            {
                if (!plans.TryGetValue(c.PlanId, out var plan)) continue;
                // A plan about another repository is never answered from this one's files.
                if (!IsRepositoryFor(plan.DefinitionKey!, repo.Repository)) continue;
                // 2026-12-09 (AutomatedTestplanToolWorkflowTests): a seeded plan's case has its own id («manual-…»); the definition's id («REN-01»)
                // is its stable id. Matching on CaseId alone answered no case of a real seeded plan.
                var definitionId = c.StableId ?? c.CaseId;
                foreach (var (_, _, topic) in CaseTopics.Where(t => t.Definition == plan.DefinitionKey && t.CaseId.Equals(definitionId, StringComparison.OrdinalIgnoreCase)))
                    if (findings.FirstOrDefault(f => f.Topic == topic) is { } f)
                        cases.Add(new(c.PlanId, c.PlanName, c.CaseId, c.Title, topic, f.Answer, f.Tone, c.Execution, c.ExecutedAt) { StableId = c.StableId });
                if (CaseTopics.Any(t => t.Definition == plan.DefinitionKey) && !cases.Any(x => x.PlanId == c.PlanId && x.CaseId == c.CaseId))
                    open.Add(new(c.PlanId, c.PlanName, c.CaseId, c.Title, c.Execution) { StableId = c.StableId });
            }
        }

        return new RuleCheckReport
        {
            Repository = repo.Repository, Tally = Tally(sims), Findings = findings, Coverage = coverage,
            NotRead = [.. repo.UnsupportedManifests.Select(u => u.Split(':')[0]).Distinct()], Cases = [.. cases.OrderBy(c => c.CaseId, StringComparer.Ordinal)],
            NotCheckable = [.. open.DistinctBy(o => (o.PlanId, o.CaseId)).OrderBy(o => o.PlanName, StringComparer.Ordinal).ThenBy(o => o.CaseId, StringComparer.Ordinal)],
            TestplansRead = overview is not null,
            OtherRepositoryPlans = [.. elsewhere.OrderBy(e => e.PlanName, StringComparer.Ordinal)],
            ArchivedPlans = [.. (archived ?? [])
                .Where(a => a.DefinitionKey is { } d && CaseTopics.Any(t => t.Definition == d) && IsRepositoryFor(d, repo.Repository))
                .Select(a => new RuleCheckArchivedPlan(a.PlanId, a.PlanName)).OrderBy(a => a.PlanName, StringComparer.Ordinal)],
        };
    }
}

/// <summary>
/// 2026-12-08 (gap #3 «next run»): a small reader of Renovate schedules — the later.js text forms Renovate documents («after 10pm on wednesday»,
/// «before 4am on thursday», «every weekend», «on monday and tuesday», «after 10pm every weekday») and 5-field cron — and of the pipeline's cron.
/// Anything else is «could not read», never a guess (R6). Times are shown in Oslo time.
/// </summary>
public static class RenovateSchedule
{
    private static readonly string[] DayNames = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];

    public static TimeZoneInfo Zone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            if (id == "Europe/Oslo") try { return TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time"); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
            return TimeZoneInfo.Utc;
        }
    }

    private static readonly System.Globalization.CultureInfo English = System.Globalization.CultureInfo.GetCultureInfo("en-GB");

    public static string Oslo(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Zone("Europe/Oslo")).ToString("ddd d MMM HH:mm", English) + " Oslo time";

    /// <summary>A set of allowed minutes in a timezone: any of the parts (Renovate's schedule array is «any of»).</summary>
    public sealed class Window(IReadOnlyList<Func<DateTime, bool>> parts, TimeZoneInfo zone)
    {
        public bool Contains(DateTimeOffset at)
        {
            var local = TimeZoneInfo.ConvertTime(at, zone).DateTime;
            return parts.Any(p => p(local));
        }

        /// <summary>When the window next opens (now when already open); null when it does not open within 15 days.</summary>
        public DateTimeOffset? Next(DateTimeOffset from)
        {
            var t = new DateTimeOffset(from.Year, from.Month, from.Day, from.Hour, from.Minute, 0, from.Offset);
            if (Contains(t)) return t;
            for (var i = 0; i < 15 * 24 * 60; i++) { t = t.AddMinutes(1); if (Contains(t)) return t; }
            return null;
        }
    }

    public static Window? Parse(IReadOnlyList<string> schedules, string timezone)
    {
        var parts = new List<Func<DateTime, bool>>();
        foreach (var schedule in schedules)
        {
            if (Cron.Parse(schedule) is { } cron) { parts.Add(cron.Matches); continue; }
            if (Text(schedule) is not { } text) return null;
            parts.Add(text);
        }
        return parts.Count == 0 ? null : new Window(parts, Zone(timezone));
    }

    /// <summary>The later.js text subset; null = not understood.</summary>
    public static Func<DateTime, bool>? Text(string schedule)
    {
        var s = schedule.Trim().ToLowerInvariant();
        if (s is "at any time" or "") return _ => true;
        int? after = null, before = null;
        var days = new HashSet<DayOfWeek>();
        var rest = s;
        int Hour(System.Text.RegularExpressions.Match m)
        {
            var h = int.Parse(m.Groups["h"].Value) % 12;
            return m.Groups["ap"].Value == "pm" ? h + 12 : h;
        }
        var a = System.Text.RegularExpressions.Regex.Match(rest, @"after (?<h>\d{1,2})(?::00)?\s*(?<ap>am|pm)");
        if (a.Success) { after = Hour(a); rest = rest.Remove(a.Index, a.Length); }
        var b = System.Text.RegularExpressions.Regex.Match(rest, @"before (?<h>\d{1,2})(?::00)?\s*(?<ap>am|pm)");
        if (b.Success) { before = Hour(b); rest = rest.Remove(b.Index, b.Length); }
        if (rest.Contains("every weekend")) { days.Add(DayOfWeek.Saturday); days.Add(DayOfWeek.Sunday); rest = rest.Replace("every weekend", " "); }
        if (rest.Contains("every weekday")) { foreach (var d in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }) days.Add(d); rest = rest.Replace("every weekday", " "); }
        foreach (var (name, index) in DayNames.Select((n, i) => (n, i)))
            if (System.Text.RegularExpressions.Regex.IsMatch(rest, $@"\b{name}s?\b")) { days.Add((DayOfWeek)index); rest = System.Text.RegularExpressions.Regex.Replace(rest, $@"\b{name}s?\b", " "); }
        rest = System.Text.RegularExpressions.Regex.Replace(rest, @"\b(on|and|every|day|the)\b|[,]", " ").Trim();
        if (rest.Length > 0 || (after is null && before is null && days.Count == 0)) return null;
        return t =>
        {
            if (days.Count > 0 && !days.Contains(t.DayOfWeek)) return false;
            return (after, before) switch
            {
                (int x, int y) when x < y => t.Hour >= x && t.Hour < y,
                (int x, int y) => t.Hour >= x || t.Hour < y,
                (int x, null) => t.Hour >= x,
                (null, int y) => t.Hour < y,
                _ => true,
            };
        };
    }

    /// <summary>A 5-field cron (minute hour day-of-month month day-of-week): numbers, *, ranges, lists and steps.</summary>
    public sealed class Cron
    {
        private readonly HashSet<int>[] _fields;
        private Cron(HashSet<int>[] fields) => _fields = fields;

        public static Cron? Parse(string text)
        {
            var f = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length != 5) return null;
            int[][] bounds = [[0, 59], [0, 23], [1, 31], [1, 12], [0, 7]];
            var sets = new HashSet<int>[5];
            for (var i = 0; i < 5; i++)
            {
                sets[i] = [];
                foreach (var part in f[i].Split(','))
                {
                    var step = 1;
                    var range = part;
                    if (part.Contains('/')) { var ps = part.Split('/'); if (!int.TryParse(ps[1], out step) || step < 1) return null; range = ps[0]; }
                    int lo, hi;
                    if (range == "*") { lo = bounds[i][0]; hi = bounds[i][1]; }
                    else if (range.Contains('-')) { var rs = range.Split('-'); if (!int.TryParse(rs[0], out lo) || !int.TryParse(rs[1], out hi)) return null; }
                    else { if (!int.TryParse(range, out lo)) return null; hi = part.Contains('/') ? bounds[i][1] : lo; }
                    if (lo < bounds[i][0] || hi > bounds[i][1] || lo > hi) return null;
                    for (var v = lo; v <= hi; v += step) sets[i].Add(i == 4 && v == 7 ? 0 : v);
                }
            }
            return new Cron(sets);
        }

        public bool Matches(DateTime t) => _fields[0].Contains(t.Minute) && _fields[1].Contains(t.Hour) && _fields[2].Contains(t.Day) && _fields[3].Contains(t.Month)
            && _fields[4].Contains((int)t.DayOfWeek);

        /// <summary>The next runs (up to <paramref name="count"/>, within 21 days), as instants.</summary>
        public List<DateTimeOffset> Upcoming(DateTimeOffset from, TimeZoneInfo zone, int count)
        {
            var result = new List<DateTimeOffset>();
            var t = new DateTimeOffset(from.Year, from.Month, from.Day, from.Hour, from.Minute, 0, from.Offset).AddMinutes(1);
            for (var i = 0; i < 21 * 24 * 60 && result.Count < count; i++, t = t.AddMinutes(1))
                if (Matches(TimeZoneInfo.ConvertTime(t, zone).DateTime)) result.Add(t);
            return result;
        }
    }
}
