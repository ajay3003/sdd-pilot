using BirkNext.Dependencies;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>
/// 2026-12-08 «files only» (REN cases needed run, branch and PR facts the rules file cannot give, and Azure DevOps is never called): what a Renovate
/// log file says — text format with pipeline timestamps, and LOG_FORMAT=json — and what that answers per REN topic. Never a result.
/// </summary>
public sealed class RenovateLogReaderTests
{
    private const string TextLog = """
        2026-12-03T00:00:05.1000000Z  INFO: Repository started (repository=bufdir/M2LB.Common)
        2026-12-03T00:00:05.2000000Z        "renovateVersion": "39.42.4"
        2026-12-03T00:00:20.0000000Z DEBUG: Executing post-upgrade task (repository=bufdir/M2LB.Common, branch=renovate/patch-updates)
        2026-12-03T00:00:20.1000000Z        "cmd": "pwsh ./bump-version.ps1 -Part patch"
        2026-12-03T00:00:30.0000000Z  INFO: PR created (repository=bufdir/M2LB.Common, branch=renovate/patch-updates)
        2026-12-03T00:00:30.1000000Z        "pr": 412,
        2026-12-03T00:00:30.2000000Z        "prTitle": "Update patch updates"
        2026-12-03T00:00:40.0000000Z  WARN: Package lookup slow (repository=bufdir/M2LB.Common)
        2026-12-03T00:00:50.0000000Z DEBUG: Branch summary (repository=bufdir/M2LB.Common)
        2026-12-03T00:00:50.1000000Z        "branchesInformation": [
        2026-12-03T00:00:50.2000000Z          {
        2026-12-03T00:00:50.3000000Z            "branchName": "renovate/patch-updates",
        2026-12-03T00:00:50.4000000Z            "prNo": 412,
        2026-12-03T00:00:50.5000000Z            "prTitle": "Update patch updates",
        2026-12-03T00:00:50.6000000Z            "result": "pr-created",
        2026-12-03T00:00:50.7000000Z            "upgrades": [
        2026-12-03T00:00:50.8000000Z              { "depName": "Serilog", "currentVersion": "3.1.1", "newVersion": "3.1.2", "updateType": "patch", "packageFile": "Common/Common.csproj" },
        2026-12-03T00:00:50.9000000Z              { "depName": "Polly", "currentVersion": "8.2.0", "newVersion": "8.2.1", "updateType": "patch", "packageFile": "Common/Common.csproj" }
        2026-12-03T00:00:51.0000000Z            ]
        2026-12-03T00:00:51.1000000Z          },
        2026-12-03T00:00:51.2000000Z          {
        2026-12-03T00:00:51.3000000Z            "branchName": "renovate/major-updates",
        2026-12-03T00:00:51.4000000Z            "prNo": 413,
        2026-12-03T00:00:51.5000000Z            "result": "pr-created",
        2026-12-03T00:00:51.6000000Z            "upgrades": [
        2026-12-03T00:00:51.7000000Z              { "depName": "Polly", "currentVersion": "8.2.0", "newVersion": "9.0.0", "updateType": "major" }
        2026-12-03T00:00:51.8000000Z            ]
        2026-12-03T00:00:51.9000000Z          }
        2026-12-03T00:00:52.0000000Z        ]
        2026-12-03T00:01:00.0000000Z  INFO: Repository finished (repository=bufdir/M2LB.Common)
        2026-12-03T00:01:00.1000000Z        "cloned": true,
        2026-12-03T00:01:00.2000000Z        "durationMs": 55000
        """;

    [Fact]
    public void A_text_log_with_pipeline_timestamps_gives_the_run_branches_prs_updates_and_post_upgrade_tasks()
    {
        var log = RenovateLogReader.Read(TextLog);

        log.Format.Should().Be(RenovateLogFormat.Text);
        log.Repositories.Should().Equal("bufdir/M2LB.Common");
        log.RenovateVersion.Should().Be("39.42.4");
        log.Finished.Should().BeTrue();
        log.ErrorCount.Should().Be(0);
        log.WarningCount.Should().Be(1);
        log.StartedAt.Should().Be(new DateTimeOffset(2026, 12, 3, 0, 0, 5, 100, TimeSpan.Zero));
        log.Branches.Select(b => (b.BranchName, b.PrNo)).Should().Equal(("renovate/major-updates", 413), ("renovate/patch-updates", 412));
        log.Branches.Single(b => b.PrNo == 412).Upgrades.Select(u => $"{u.DepName} {u.CurrentVersion}→{u.NewVersion}").Should().Equal("Serilog 3.1.1→3.1.2", "Polly 8.2.0→8.2.1");
        log.PostUpgrade.Should().ContainSingle().Which.Should().Contain("bump-version.ps1");
    }

    [Fact]
    public void A_json_log_is_read_with_bunyan_levels_and_errors_are_redacted()
    {
        var json = string.Join("\n",
            """{"name":"renovate","level":30,"msg":"Repository started","time":"2026-12-03T00:00:05.000Z","repository":"bufdir/M2LB.Common","renovateVersion":"39.42.4"}""",
            """{"name":"renovate","level":50,"msg":"Repository has invalid config","time":"2026-12-03T00:00:06.000Z","repository":"bufdir/M2LB.Common","err":"auth failed for https://bot:s3cr3t@dev.azure.com/x token=abc123"}""",
            """{"name":"renovate","level":20,"msg":"Branch summary","time":"2026-12-03T00:00:07.000Z","repository":"bufdir/M2LB.Common","branchesInformation":[{"branchName":"renovate/all","prNo":7,"upgrades":[{"depName":"Serilog","currentVersion":"3.1.1","newVersion":"3.2.0","updateType":"minor"},{"depName":"Polly","currentVersion":"8.2.0","newVersion":"8.2.1","updateType":"patch"}]}]}""");

        var log = RenovateLogReader.Read(json);

        log.Format.Should().Be(RenovateLogFormat.Json);
        log.Finished.Should().BeFalse();
        log.ErrorCount.Should().Be(1);
        log.Errors.Single().Should().Contain("://***@").And.Contain("token=***").And.NotContain("s3cr3t").And.NotContain("abc123");
        var split = RenovateLogReader.FactFor(log, RuleCheckTopic.UpdateTypeSplit)!;
        split.Tone.Should().Be(RuleCheckTone.Attention, "one branch carries a minor and a patch update");
        split.Answer.Should().Contain("renovate/all");
        var schedule = RenovateLogReader.FactFor(log, RuleCheckTopic.Schedule)!;
        schedule.Tone.Should().Be(RuleCheckTone.Attention);
        schedule.Answer.Should().Contain("does not show «Repository finished»");
    }

    [Fact]
    public void Facts_per_topic_never_claim_more_than_the_log_shows()
    {
        var log = RenovateLogReader.Read(TextLog);

        RenovateLogReader.FactFor(log, RuleCheckTopic.Schedule)!.Should().Match<RenovateLogFact>(f => f.Tone == RuleCheckTone.Ok && f.Answer.Contains("without errors"));
        RenovateLogReader.FactFor(log, RuleCheckTopic.Schedule)!.Details.Should().Contain(d => d.StartsWith("Started Thursday 2026-12-03 01:00"), "the Oslo time and weekday of the run");
        RenovateLogReader.FactFor(log, RuleCheckTopic.UpdateTypeSplit)!.Tone.Should().Be(RuleCheckTone.Ok);
        RenovateLogReader.FactFor(log, RuleCheckTopic.MajorUpdates)!.Details.Should().ContainSingle().Which.Should().Contain("PR #413").And.Contain("Polly 8.2.0 → 9.0.0");
        RenovateLogReader.FactFor(log, RuleCheckTopic.AfterUpdate)!.Answer.Should().Contain("post-upgrade tasks 1 time(s)").And.Contain("PR's change");
        RenovateLogReader.FactFor(log, RuleCheckTopic.Automerge).Should().BeNull("the log answers only the topics it has facts for");
    }

    [Fact]
    public void A_file_that_is_not_a_renovate_log_is_said_so_and_answers_nothing()
    {
        var log = RenovateLogReader.Read("Starting: Build\n##[section]Finishing: Build\n{\"some\":\"json\"}\n");

        log.Format.Should().Be(RenovateLogFormat.NotRenovate);
        RenovateLogReader.FactFor(log, RuleCheckTopic.Schedule).Should().BeNull();
    }

    [Fact]
    public void The_evidence_file_names_the_log_by_hash_and_says_it_is_not_a_result()
    {
        var log = RenovateLogReader.Read(TextLog);
        var fact = RenovateLogReader.FactFor(log, RuleCheckTopic.MajorUpdates)!;
        var c = new RuleCheckCase(Guid.NewGuid(), "M2LB.Common Renovate", "REN-06", "Major-PR …", RuleCheckTopic.MajorUpdates, "", RuleCheckTone.Info, null, null);

        var text = RenovateLogReader.EvidenceText(log, fact, c, "renovate-output.log", RenovateLogReader.Sha256(TextLog), DateTimeOffset.UtcNow);

        text.Should().Contain("Testtilfelle: REN-06").And.Contain(RenovateLogReader.Sha256(TextLog)).And.Contain("registrerer resultatet selv").And.Contain("Ingen data er hentet fra Azure DevOps");
        RenovateLogReader.EvidenceLabelFor(TextLog).Should().StartWith(RenovateLogReader.EvidenceLabel);
    }
}
