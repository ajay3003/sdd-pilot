using BirkNext.TestPlanning;

namespace BirkNext.Dependencies;

/// <summary>What a rule-check finding is about. The testplan cases that check the same thing are linked by topic.</summary>
public enum RuleCheckTopic { Schedule, UpdateTypeSplit, MajorUpdates, Automerge, DockerImages, NeverUpdated, NotChecked }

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
    /// <summary>2026-12-08 (#5 attach as evidence): when the latest rule-check answer was attached to the case (not withdrawn); null = never.</summary>
    public DateTimeOffset? EvidenceAt { get; init; }
    /// <summary>False when the attached answer was made from other rules (another configuration hash): «rules changed since».</summary>
    public bool EvidenceCurrent { get; init; }
}

/// <summary>2026-12-08 (#5): attach the rule-check answer for one linked case as a file on that case. Evidence only — never a result.</summary>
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
    /// <summary>Whether the project's testplans could be read (a project chosen).</summary>
    public bool TestplansRead { get; init; }
}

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
    ];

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

    public static RuleCheckReport Build(RepositoryDependencyReview repo, ManualTestingOverview? overview)
    {
        var sims = repo.Simulations;
        var findings = new List<RuleCheckFinding>();
        var assessable = sims.Where(s => s.Result != PolicyResult.NotAssessable && s.Result != PolicyResult.Ignored).ToList();

        // 1. When Renovate opens pull requests.
        var schedules = assessable.SelectMany(s => s.Effective.Schedule).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        findings.Add(schedules.Count == 0
            ? new(RuleCheckTopic.Schedule, "When updates come", "At any time — no schedule is set, so Renovate opens pull requests whenever it runs.", RuleCheckTone.Info, [], [])
            : new(RuleCheckTopic.Schedule, "When updates come", $"Only within: {string.Join("; ", schedules)}.", RuleCheckTone.Ok,
                [.. assessable.Where(s => s.Effective.Schedule.Count > 0).Select(s => s.Effective.Sources.GetValueOrDefault("schedule")).OfType<string>().Distinct().Select(src => $"Set by {src}.")],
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

        // 7. What could not be checked.
        var notChecked = sims.Where(s => s.Result == PolicyResult.NotAssessable).ToList();
        if (notChecked.Count > 0 || repo.UnresolvedPresets.Count > 0)
            findings.Add(new(RuleCheckTopic.NotChecked, "Not checked",
                string.Join(" ", new[]
                {
                    notChecked.Count > 0 ? $"{notChecked.Count} scenario{(notChecked.Count == 1 ? "" : "s")} could not be checked." : null,
                    repo.UnresolvedPresets.Count > 0 ? $"Presets not expanded ({string.Join(", ", repo.UnresolvedPresets)}): rules they add are not part of this check." : null,
                }.OfType<string>()),
                RuleCheckTone.Info, [.. notChecked.Select(s => s.Explanation).Distinct().Take(4)], []));

        var coverage = repo.Dependencies.GroupBy(d => d.Manager).OrderBy(g => g.Key == "nuget" ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var reasons = g.Select(d => (d, Why: WhyNotCheckable(d))).Where(x => x.Why is not null).ToList();
                return new RuleCheckCoverage(g.Key, ManagerLabel(g.Key), g.Count(), g.Count() - reasons.Count,
                    [.. reasons.GroupBy(x => x.Why!).Select(r => $"{r.Count()} · {r.Key}")]);
            }).ToList();

        var cases = new List<RuleCheckCase>();
        if (overview is not null)
        {
            var plans = overview.Plans.Where(p => p.DefinitionKey is not null).ToDictionary(p => p.Id);
            foreach (var c in overview.Cases)
            {
                if (!plans.TryGetValue(c.PlanId, out var plan)) continue;
                foreach (var (_, _, topic) in CaseTopics.Where(t => t.Definition == plan.DefinitionKey && t.CaseId.Equals(c.CaseId, StringComparison.OrdinalIgnoreCase)))
                    if (findings.FirstOrDefault(f => f.Topic == topic) is { } f)
                        cases.Add(new(c.PlanId, c.PlanName, c.CaseId, c.Title, topic, f.Answer, f.Tone, c.Execution, c.ExecutedAt));
            }
        }

        return new RuleCheckReport
        {
            Repository = repo.Repository, Tally = Tally(sims), Findings = findings, Coverage = coverage,
            NotRead = [.. repo.UnsupportedManifests.Select(u => u.Split(':')[0]).Distinct()], Cases = [.. cases.OrderBy(c => c.CaseId, StringComparer.Ordinal)],
            TestplansRead = overview is not null,
        };
    }
}
