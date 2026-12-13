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

    // ── 2026-12-13 audit of Pipeline Review on the real M2LB (user: «I thought Trivy was already scanning») ───────────────────────────────────

    /// <summary>M2LB's shape in small: a pipeline passes «environment» to a stage template whose job builds, runs a gate steps-template whose
    /// «enforce» is «${{ eq(parameters.environment, 'qa') }}», pushes, then runs an evidence template. The gate's and the evidence script's
    /// COMMENTS mention «docker build» / «docker push» — before analyzer v4 a comment was read as a command, so the gate itself became a push
    /// with no scan before it.</summary>
    private static (string, string)[] GatedImagePipelines() =>
    [
        ("repo/.pipeline/templates/stages/build-image.yml", """
            parameters:
              - name: environment
                type: string
              - name: dependsOn
                type: object
                default:
                  - UnitTest
            stages:
              - stage: Build
                dependsOn: ${{ parameters.dependsOn }}
                jobs:
                  - job: BuildPushImage
                    steps:
                      - script: docker build -t app:$(Build.BuildId) .
                        displayName: Docker build image
                      - template: /.pipeline/templates/image-scan-gate.yml
                        parameters:
                          enforce: ${{ eq(parameters.environment, 'qa') }}
                      - task: AzureCLI@2
                        displayName: Push image to ACR
                        inputs:
                          azureSubscription: sc
                          scriptType: bash
                          scriptLocation: inlineScript
                          inlineScript: |
                            docker push "acr/app:$(Build.BuildId)"
                      - template: /.pipeline/templates/image-scan-evidence.yml
            """),
        ("repo/.pipeline/templates/image-scan-gate.yml", """
            parameters:
              - name: enforce
                type: boolean
                default: true
            steps:
              - script: |
                  # Runs before docker push; --network host for the same reason the docker build steps use it.
                  TRIVY_IMAGE="docker.io/aquasec/trivy:0.58.2"
                  docker run --rm "$TRIVY_IMAGE" image --exit-code 2 "acr/app:$(Build.BuildId)" || rc=$?
                  if [[ "$ENFORCE" == "true" ]]; then exit 1; fi
                displayName: 'Image vulnerability gate (Trivy)'
                env:
                  ENFORCE: ${{ parameters.enforce }}
            """),
        ("repo/.pipeline/templates/image-scan-evidence.yml", """
            steps:
              - script: |
                  # RepoDigests is populated by `docker push`, so this reads back the registry digest.
                  docker image inspect "acr/app:$(Build.BuildId)"
                displayName: 'Image provenance record'
                continueOnError: true
            """),
        ("repo/.pipeline/templates/stages/unit-test.yml", """
            stages:
              - stage: UnitTest
                dependsOn: []
                jobs:
                  - job: UnitTests
                    steps:
                      - script: dotnet test tests/App.Tests/App.Tests.csproj
                        displayName: Unit tests
            """),
        ("repo/.pipeline/templates/stages/deploy.yml", """
            parameters:
              - name: environment
                type: string
              - name: dependsOn
                type: object
                default:
                  - Build
            stages:
              - stage: Deploy
                dependsOn: ${{ parameters.dependsOn }}
                jobs:
                  - deployment: DeployContainerApp
                    environment: ${{ parameters.environment }}
                    strategy:
                      runOnce:
                        deploy:
                          steps:
                            - script: az containerapp update --name app --image "acr/app:$(Build.BuildId)"
                              displayName: Update Container App
                            - task: AzureCLI@2
                              displayName: Wait for new revision to reach Running
                              inputs:
                                azureSubscription: sc
                                scriptType: bash
                                scriptLocation: inlineScript
                                inlineScript: |
                                  STATE=$(az containerapp revision show --name app --revision "$REV" --query properties.runningState -o tsv)
                                  [[ "$STATE" == Running ]] || exit 1
                            - ${{ if eq(parameters.environment, 'qa') }}:
                              - template: /.pipeline/templates/tag-workitems.yml
            """),
        ("repo/.pipeline/templates/tag-workitems.yml", """
            steps:
              - script: echo tag
                displayName: Tag work items
            """),
        .. new[] { "dev", "qa" }.Select(env => ($"repo/App/.pipeline/app-{env}.yml", $$"""
            trigger: none
            pr: none
            pool:
              name: pool
            stages:
              - template: /.pipeline/templates/stages/unit-test.yml
              - template: /.pipeline/templates/stages/build-image.yml
                parameters:
                  environment: {{env}}
              - template: /.pipeline/templates/stages/deploy.yml
                parameters:
                  environment: {{env}}
                  dependsOn: [Build]
            """)),
    ];

    [Fact]
    public void Trivy_in_a_gate_template_before_the_push_passes_and_blocks_only_in_qa_although_comments_mention_docker_push()
    {
        var snapshot = Snapshot([("repo/App.sln", ""), .. GatedImagePipelines()]);
        var steps = snapshot.EvidenceDomains!.CiCd.Pipelines.SelectMany(p => p.Steps).ToList();
        steps.Where(s => s.Kind == BirkNext.SourceDomains.PipelineStepKind.ContainerPush).Select(s => s.Name).Should().Equal(["Push image to ACR"],
            "comments are not commands: the evidence step reads a digest, the gate scans");
        steps.Where(s => s.Kind == BirkNext.SourceDomains.PipelineStepKind.ContainerBuild).Select(s => s.Name).Should().Equal(["Docker build image"]);

        var checks = PipelineReviewBuilder.Build(snapshot).SecurityChecks.ToDictionary(c => c.Id);
        var before = checks[PipelineSecurityCheckIds.ImageScanBeforePush];
        before.Result.Should().Be(PipelineCheckResult.Pass, before.Summary);
        before.Lines.Should().HaveCount(2).And.OnlyContain(l => l.Detail.StartsWith("«Image vulnerability gate (Trivy)» runs before «Push image to ACR»", StringComparison.Ordinal));
        var blocks = checks[PipelineSecurityCheckIds.ImageScanBlocks];
        blocks.Result.Should().Be(PipelineCheckResult.Pass, blocks.Summary);
        blocks.Lines.Single(l => l.Environment == "qa").Detail.Should().Be("Blocks: enforce: true.");
        blocks.Lines.Single(l => l.Environment == "dev").Detail.Should().StartWith("Reports only (enforce: false");
    }

    [Fact]
    public void Stage_dependencies_passed_as_list_parameters_and_steps_inserted_by_template_expressions_are_read()
    {
        var review = PipelineReviewBuilder.Build(Snapshot([("repo/App.sln", ""), .. GatedImagePipelines()]));
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.TestGatingGap,
            "Build depends on UnitTest (the template's default list) and Deploy on Build («dependsOn: [Build]»): the tests gate both deployments");
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.TemplateResolutionGap && f.Title.Contains("tag-workitems.yml"),
            "the template is used inside «- ${{ if eq(parameters.environment, 'qa') }}:»");
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.PostDeployValidationGap,
            "«Wait for new revision to reach Running» polls the revision's running state after the update");
    }

    [Fact]
    public void A_scoped_case_is_judged_on_its_own_pipelines_and_names_the_snapshot()
    {
        List<PipelineSecurityCheck> results =
        [
            new(PipelineSecurityCheckIds.CodeScan, "Code scan (SAST/MSDO) runs", PipelineCheckResult.Fail, "3 of 3 delivery pipelines run no code scan.",
            [
                new("api-qa", "qa", PipelineCheckResult.Fail, "No code scan: placeholder.", Area: "backend"),
                new("web-qa", "qa", PipelineCheckResult.Fail, "No code scan: placeholder. Runs instead (not a code scan): «Check for vulnerable packages».", Area: "frontend"),
                new("worker-qa", "qa", PipelineCheckResult.Pass, "«CodeQL» (CodeQL)", Area: "backend"),
            ]),
            new(PipelineSecurityCheckIds.PlaceholderScans, "No placeholder scans", PipelineCheckResult.Fail, "2 pipelines use a scan that does not scan.",
                [new("api-qa", null, PipelineCheckResult.Fail, "`msdo.yml` runs no scanner", Area: "backend"), new("web-qa", null, PipelineCheckResult.Fail, "`msdo.yml` runs no scanner", Area: "frontend")]),
        ];
        var ids = new[] { PipelineSecurityCheckIds.CodeScan, PipelineSecurityCheckIds.PlaceholderScans };
        var source = PipelineReviewCaseChecks.SourceLabel("M2LB.zip", DateTimeOffset.Parse("2026-12-10T07:08:27Z"), "98c4c23c88a0c3aab4ed");
        source.Should().Be("M2LB.zip (snapshot analyzed 2026-12-10 07:08 UTC, 98c4c23c88a0)");

        var frontend = PipelineReviewCaseChecks.Judge(ids, results, source, ["frontend"]);
        frontend.Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        frontend.Summary.Should().Contain("1 frontend pipeline (web-qa)").And.Contain("Check for vulnerable packages").And.Contain(source).And.NotContain("api-qa");
        frontend.Lines.Should().OnlyContain(l => l.Target.StartsWith("web-qa", StringComparison.Ordinal));

        var backend = PipelineReviewCaseChecks.Judge(ids, results, source, ["backend"]);
        backend.Summary.Should().Contain("1 of 2 backend pipelines (api-qa)").And.NotContain("web-qa");
        PipelineReviewCaseChecks.Judge(ids, results, source, ["worker"]).Kind.Should().Be(ReviewCaseVerdictKind.Passed, "worker-qa scans and has no placeholder");
        PipelineReviewCaseChecks.Judge(ids, results, source).Summary.Should().Contain("3 of 3 delivery pipelines", "no scope: every pipeline, as before");
    }

    private static PipelineReviewResult? M2lbReview()
    {
        var root = new DirectoryInfo(BirkNext.Api.Tests.Infrastructure.SourceTree.SearchStart);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "testdata", "M2LB.zip"))) root = root.Parent;
        if (root is null) return null;
        // The whole archive, read and analyzed as Project Sources imports it (not only the pipeline files).
        var (workspace, error) = BirkNext.Api.Services.Integrations.SourceEvidence.IqrSourceArchiveReader.Read("M2LB.zip", File.ReadAllBytes(Path.Combine(root.FullName, "testdata", "M2LB.zip")));
        error.Should().BeNull();
        var id = Guid.Parse("5a0b0000-0000-0000-0000-000000000002");
        var at = DateTimeOffset.Parse("2026-12-13T10:00:00Z");
        var architecture = BirkNext.Api.Services.SourceArchitecture.SourceArchitectureAnalyzer.Analyze(id, workspace!, at, null, default, out var input, out _);
        var observability = BirkNext.Api.Services.SourceAnalysis.Observability.ObservabilitySourceAnalyzer.Analyze(id, workspace!, input, architecture, at, default);
        var domains = BirkNext.Api.Services.SourceAnalysis.Evidence.SourceEvidenceAnalyzer.Analyze(id, workspace!, input, at, architecture, null, observability, null, default, out _);
        return PipelineReviewBuilder.Build(new BirkNext.Integrations.IqrSourceSnapshot { Id = id, Archive = new("M2LB.zip", domains.SourceFingerprint, workspace!.Files.Count), AnalyzedAt = at, Architecture = architecture, EvidenceDomains = domains });
    }

    /// <summary>The seeded plan «M2LB – Sikkerhetsskanning i pipelines» judged on the whole real M2LB.zip, case by case, with each case's checks and
    /// scope as the seed writes them: SEC-01 and SEC-11 pass (Trivy gate before the push, enforce true in QA / false in dev), SEC-06 fails on the
    /// 24 backend pipelines only and SEC-07 on the 2 frontend pipelines only (MSDO placeholder; the frontend runs the NuGet vulnerable-packages
    /// check), SEC-08 passes and says the ADO registration is not visible in source.</summary>
    [Fact]
    public void M2lb_seeded_security_plan_cases_are_judged_per_case_on_the_whole_archive()
    {
        var review = M2lbReview();
        if (review is null) return;
        var root = new DirectoryInfo(BirkNext.Api.Tests.Infrastructure.SourceTree.SearchStart);
        while (!File.Exists(Path.Combine(root!.FullName, "testdata", "M2LB.zip"))) root = root.Parent;
        using var seed = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root.FullName, "backend", "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans", "m2lb-pipeline-sikkerhetsskanning.json")));
        var cases = seed.RootElement.GetProperty("cases").EnumerateArray().Where(c => c.TryGetProperty("technical", out var t) && t.TryGetProperty("pipeline-review-checks", out _))
            .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.GetProperty("technical"));
        ReviewCaseVerdict Verdict(string stableId) => PipelineReviewCaseChecks.Judge(
            [.. PipelineReviewCaseChecks.Parse(cases[stableId].GetProperty("pipeline-review-checks").GetString()).Checks.Select(k => k.Id)], review.SecurityChecks, "M2LB.zip",
            PipelineReviewCaseChecks.ParseScope(cases[stableId].TryGetProperty("pipeline-review-scope", out var s) ? s.GetString() : null));

        Verdict("SEC-01").Kind.Should().Be(ReviewCaseVerdictKind.Passed, Verdict("SEC-01").Summary);
        Verdict("SEC-11").Kind.Should().Be(ReviewCaseVerdictKind.Passed, Verdict("SEC-11").Summary);
        Verdict("SEC-11").Lines.Should().Contain(l => l.Target == "person-qa (qa)" && l.Detail == "Blocks: enforce: true.")
            .And.Contain(l => l.Target == "person-dev (dev)" && l.Detail.StartsWith("Reports only (enforce: false", StringComparison.Ordinal));

        var backend = Verdict("SEC-06");
        backend.Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        backend.Summary.Should().Contain("24 backend pipelines").And.Contain("security-devops-scan.yml").And.NotContain("frontend-");
        backend.Lines.Select(l => l.Target.Split(' ')[0]).Distinct().Should().HaveCount(24).And.NotContain(t => t.StartsWith("frontend", StringComparison.Ordinal));

        var frontend = Verdict("SEC-07");
        frontend.Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        frontend.Summary.Should().Contain("2 frontend pipelines (frontend-dev, frontend-qa)").And.Contain("«Check for vulnerable packages»").And.NotContain("26");
        frontend.Lines.Select(l => l.Target.Split(' ')[0]).Distinct().Should().BeEquivalentTo(["frontend-dev", "frontend-qa"]);

        var rescan = Verdict("SEC-08");
        rescan.Kind.Should().Be(ReviewCaseVerdictKind.Passed);
        rescan.Summary.Should().Contain("30 3 * * *").And.Contain("registered in Azure DevOps");
    }

    /// <summary>The Findings view on the whole real M2LB.zip, against its YAML: tests gate every deployment (Build depends on UnitTest and
    /// IntegrationTest through the build-image.yml default list; Migrate on Build; Deploy on Migrate via «dependsOn: [Migrate]»), the revision
    /// state poll validates each Container App deployment, and tag-workitems-with-version.yml is used (inside «${{ if … }}»).</summary>
    [Fact]
    public void M2lb_findings_match_the_yaml()
    {
        var review = M2lbReview();
        if (review is null) return;
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.TestGatingGap, string.Join(" | ", review.Findings.Where(f => f.Category == PipelineFindingCategory.TestGatingGap).Take(2).Select(f => f.Explanation)));
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.TemplateResolutionGap && f.Title.Contains("tag-workitems-with-version.yml"));
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.PostDeployValidationGap && f.Pipelines.Any(p => p.Contains("person-qa", StringComparison.Ordinal)),
            "person-qa's Deploy polls the new revision until Running and fails on Failed/Degraded, and Migrate runs before Deploy");
        review.Findings.Should().NotContain(f => f.Category == PipelineFindingCategory.SecurityValidationGap && f.Title.Contains("do not appear to gate"),
            "the Trivy gate runs in Build with «condition: ${{ parameters.runCondition }}» = succeeded(), and every deployment depends on Build");
    }
}
