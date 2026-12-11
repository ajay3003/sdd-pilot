using System.IO.Compression;
using BirkNext.Api.Services.PipelineReview;
using BirkNext.PipelineReview;
using BirkNext.TestPlanning;
using FluentAssertions;
using static BirkNext.Api.Tests.Services.PipelineReview.PipelineReviewFixtures;

namespace BirkNext.Api.Tests.Services.PipelineReview;

/// <summary>
/// 2026-12-11 (user, about the M2LB security story: «Sjekke vi det i BirkNext?»; «similar functionality as we did in AQR and PTR in Pipeline
/// review»): Pipeline Review's security checks — placeholder scans, code scan, every delivery pipeline scanned, image scan before push and
/// blocking (report-only allowed in dev), nightly rescan per deployed environment — on small pipelines and on the real M2LB source.
/// </summary>
public sealed class PipelineSecurityRulesTests
{
    /// <summary>One build-and-push pipeline that deploys to <paramref name="env"/>; the job's steps are given in order.</summary>
    private static string Pipeline(string env, params string[] steps) => Pipeline(env, "", steps);
    private static string Pipeline(string env, string schedule, string[] steps) { var buildSteps = string.Join('\n', steps); return $"""
        trigger: none
        {schedule}
        pool:
          vmImage: ubuntu-latest
        stages:
          - stage: Build
            jobs:
              - job: Image
                steps:
                  - script: docker build -t app:$(Build.BuildId) .
                    displayName: Build image
        {buildSteps}
          - stage: Deploy
            jobs:
              - deployment: Deploy
                environment: {env}
                strategy:
                  runOnce:
                    deploy:
                      steps:
                        - script: echo deploy
        """; }

    private const string Scan = """
                  - script: trivy image --exit-code 1 app:$(Build.BuildId)
                    displayName: Trivy image scan
        """;
    private const string ReportOnlyScan = """
                  - script: trivy image app:$(Build.BuildId)
                    displayName: Trivy image scan
                    continueOnError: true
        """;
    private const string Push = """
                  - script: docker push app:$(Build.BuildId)
                    displayName: Push image
        """;

    private static Dictionary<string, PipelineSecurityCheck> Review(params (string Path, string Content)[] files)
    {
        var review = PipelineReviewBuilder.Build(Snapshot([("app/App.sln", ""), .. files]));
        review.SecurityChecks.Select(c => c.Id).Should().Equal(PipelineSecurityCheckIds.PlaceholderScans, PipelineSecurityCheckIds.CodeScan,
            PipelineSecurityCheckIds.EveryPipelineScans, PipelineSecurityCheckIds.ImageScanBeforePush, PipelineSecurityCheckIds.ImageScanBlocks, PipelineSecurityCheckIds.NightlyRescan);
        return review.SecurityChecks.ToDictionary(c => c.Id);
    }

    [Fact]
    public void A_scan_before_the_push_that_fails_the_job_passes()
    {
        var checks = Review(("app/pipelines/qa.yml", Pipeline("qa", Scan, Push)));
        checks[PipelineSecurityCheckIds.ImageScanBeforePush].Result.Should().Be(PipelineCheckResult.Pass);
        checks[PipelineSecurityCheckIds.ImageScanBlocks].Result.Should().Be(PipelineCheckResult.Pass);
        checks[PipelineSecurityCheckIds.EveryPipelineScans].Result.Should().Be(PipelineCheckResult.Pass);
        checks[PipelineSecurityCheckIds.CodeScan].Result.Should().Be(PipelineCheckResult.Fail, "Trivy scans images, not code");
    }

    [Fact]
    public void A_scan_after_the_push_fails_and_says_the_image_reached_the_registry_first()
    {
        var check = Review(("app/pipelines/qa.yml", Pipeline("qa", Push, Scan)))[PipelineSecurityCheckIds.ImageScanBeforePush];
        check.Result.Should().Be(PipelineCheckResult.Fail);
        check.Lines.Should().ContainSingle().Which.Detail.Should().Contain("only after «Push image»");
    }

    [Fact]
    public void Report_only_is_allowed_in_dev_but_fails_in_qa()
    {
        Review(("app/pipelines/dev.yml", Pipeline("dev", ReportOnlyScan, Push)))[PipelineSecurityCheckIds.ImageScanBlocks].Result.Should().Be(PipelineCheckResult.Pass);
        var qa = Review(("app/pipelines/qa.yml", Pipeline("qa", ReportOnlyScan, Push)))[PipelineSecurityCheckIds.ImageScanBlocks];
        qa.Result.Should().Be(PipelineCheckResult.Fail);
        qa.Summary.Should().Contain("qa");
    }

    [Fact]
    public void Without_a_scheduled_rescan_the_deployed_environment_is_not_rescanned_and_nothing_pushed_is_not_found()
    {
        var checks = Review(("app/pipelines/qa.yml", Pipeline("qa", Scan, Push)));
        checks[PipelineSecurityCheckIds.NightlyRescan].Result.Should().Be(PipelineCheckResult.Fail);
        Review(Shop())[PipelineSecurityCheckIds.ImageScanBeforePush].Result.Should().Be(PipelineCheckResult.NotFound, "the shop pushes no image");
    }

    [Fact]
    public void A_disabled_security_step_is_a_placeholder()
    {
        var placeholder = """
                  - script: echo "MSDO is not enabled yet"
                    displayName: Microsoft Security DevOps (disabled)
        """;
        var checks = Review(("app/pipelines/qa.yml", Pipeline("qa", placeholder, Scan, Push)));
        checks[PipelineSecurityCheckIds.PlaceholderScans].Result.Should().Be(PipelineCheckResult.Fail);
        checks[PipelineSecurityCheckIds.PlaceholderScans].Lines.Should().ContainSingle().Which.Detail.Should().Contain("disabled scan");
    }

    [Fact]
    public void Cases_are_judged_by_the_checks_they_name()
    {
        List<PipelineSecurityCheck> results =
        [
            new(PipelineSecurityCheckIds.ImageScanBeforePush, "Image scan before push", PipelineCheckResult.Pass, "ok", []),
            new(PipelineSecurityCheckIds.CodeScan, "Code scan (SAST/MSDO) runs", PipelineCheckResult.Fail, "26 of 26 run no code scan", []),
            new(PipelineSecurityCheckIds.NightlyRescan, "Nightly rescan of deployed images", PipelineCheckResult.NotFound, "nothing", []),
        ];
        PipelineReviewCaseChecks.Judge(PipelineReviewCaseChecks.Parse("Image scan before push").Checks.Select(c => c.Id).ToList(), results, "M2LB.zip").Kind.Should().Be(ReviewCaseVerdictKind.Passed);
        PipelineReviewCaseChecks.Judge(PipelineReviewCaseChecks.Parse("Image scan before push; Code scan (SAST/MSDO) runs").Checks.Select(c => c.Id).ToList(), results, "M2LB.zip").Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        PipelineReviewCaseChecks.Judge(PipelineReviewCaseChecks.Parse("Image scan before push; Nightly rescan of deployed images").Checks.Select(c => c.Id).ToList(), results, "M2LB.zip").Kind
            .Should().Be(ReviewCaseVerdictKind.PartlyChecked);
        PipelineReviewCaseChecks.Parse("Image scan before push; Sonar quality gate").Unknown.Should().Equal("Sonar quality gate");
    }

    /// <summary>The real M2LB source (testdata/M2LB.zip; the test returns early when the folder is not checked out): MSDO is a disabled
    /// placeholder, Trivy scans before the push and blocks in QA, and dev/qa are re-scanned nightly.</summary>
    [Fact]
    public void M2lb_matches_the_security_story()
    {
        var root = new DirectoryInfo(BirkNext.Api.Tests.Infrastructure.SourceTree.SearchStart);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "testdata", "M2LB.zip"))) root = root.Parent;
        if (root is null) return;
        using var archive = ZipFile.OpenRead(Path.Combine(root.FullName, "testdata", "M2LB.zip"));
        var files = archive.Entries.Where(e => e.FullName.EndsWith(".yml", StringComparison.Ordinal) && (e.FullName.Contains(".pipeline/", StringComparison.Ordinal) || e.FullName == "renovate-pipeline.yml"))
            .Select(e => { using var r = new StreamReader(e.Open()); return ("repo/" + e.FullName, r.ReadToEnd()); }).ToList();
        files.Add(("repo/M2LB.sln", ""));
        var checks = PipelineReviewBuilder.Build(Snapshot([.. files])).SecurityChecks.ToDictionary(c => c.Id);

        checks[PipelineSecurityCheckIds.PlaceholderScans].Result.Should().Be(PipelineCheckResult.Fail);
        checks[PipelineSecurityCheckIds.PlaceholderScans].Summary.Should().Contain("security-devops-scan.yml");
        checks[PipelineSecurityCheckIds.CodeScan].Result.Should().Be(PipelineCheckResult.Fail);
        checks[PipelineSecurityCheckIds.EveryPipelineScans].Result.Should().Be(PipelineCheckResult.Pass, "the frontend runs «Check for vulnerable packages»");
        checks[PipelineSecurityCheckIds.ImageScanBeforePush].Result.Should().Be(PipelineCheckResult.Pass);
        checks[PipelineSecurityCheckIds.ImageScanBlocks].Result.Should().Be(PipelineCheckResult.Pass);
        checks[PipelineSecurityCheckIds.ImageScanBlocks].Lines.Should().Contain(l => l.Environment == "qa" && l.Detail.StartsWith("Blocks", StringComparison.Ordinal));
        var rescan = checks[PipelineSecurityCheckIds.NightlyRescan];
        rescan.Result.Should().Be(PipelineCheckResult.Pass);
        rescan.Lines.Where(l => l.Result == PipelineCheckResult.Pass).Select(l => l.Environment).Should().BeEquivalentTo(["dev", "qa"]);
        rescan.Lines.Should().Contain(l => l.Environment == "prod" && l.Result == PipelineCheckResult.NotApplicable);
    }
}
