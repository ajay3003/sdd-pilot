using BirkNext.Api.Services.DependencyReview;
using BirkNext.Dependencies;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.DependencyReview;

/// <summary>
/// 2026-12-08 «Rule check» (was Policy simulation): a plain summary of what Renovate's rules do with synthetic updates, Docker digest updates, coverage
/// (what could not be checked, ecosystems not read) and the REN testplan cases it gives evidence for. Files only.
/// </summary>
public sealed class RuleCheckTests
{
    private static RepositoryFile F(string path, string content) => new(path, content);

    private static RepositoryDependencyReview Review(string renovate, params RepositoryFile[] files) =>
        DependencyReviewBuilder.Build(new RepositoryInput("M2LB.Common", "sha", [F("renovate.json", renovate), .. files]), null);

    private static readonly RepositoryFile Csproj = F("Common/Common.csproj",
        "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Serilog\" Version=\"3.1.1\" />\n    <PackageReference Include=\"Polly\" Version=\"8.2.0\" />\n  </ItemGroup>\n</Project>");

    private const string Renovate = """
        {
          "schedule": ["after 10pm on wednesday"],
          "packageRules": [
            { "matchUpdateTypes": ["patch"], "groupName": "patch updates", "automerge": true, "labels": ["patch"] },
            { "matchUpdateTypes": ["minor"], "groupName": "minor updates", "labels": ["minor"] },
            { "matchUpdateTypes": ["major"], "groupName": "major updates", "dependencyDashboardApproval": true, "labels": ["major"] },
            { "matchUpdateTypes": ["digest"], "automerge": true }
          ]
        }
        """;

    [Fact]
    public void DigestPinnedImageGetsADigestScenarioThroughTheRules()
    {
        var review = Review(Renovate, Csproj, F("Api/Dockerfile", "FROM mcr.microsoft.com/dotnet/aspnet:8.0.4@sha256:abc123\n"));

        var digest = review.Simulations.Single(s => s.Scenario == RenovatePolicyEvaluator.DigestScenario);
        digest.UpdateType.Should().Be(DependencyUpdateType.Digest);
        digest.PackageName.Should().Be("mcr.microsoft.com/dotnet/aspnet");
        digest.MatchedRules.Select(m => m.RuleIndex).Should().Contain(4, "matchUpdateTypes [digest] applies to a digest update");
        digest.Effective.Automerge.Should().BeTrue();
    }

    [Fact]
    public void ImageWithoutDigestGetsNoDigestScenario()
    {
        var review = Review(Renovate, F("Api/Dockerfile", "FROM mcr.microsoft.com/dotnet/aspnet:8.0.4\n"));

        review.Simulations.Should().NotContain(s => s.Scenario == RenovatePolicyEvaluator.DigestScenario);
    }

    [Fact]
    public void SimulateAllChecksAnyPackageTheTesterPicks()
    {
        var review = Review(Renovate, Csproj);
        var evaluator = new RenovatePolicyEvaluator(System.Text.Json.Nodes.JsonNode.Parse(review.NormalizedConfig!)!.AsObject(), review.UnresolvedPresets);

        var polly = evaluator.SimulateAll(review.Dependencies.Single(d => d.PackageName == "Polly"));

        polly.Select(s => s.Scenario).Should().Equal("Patch", "Minor", "Major", "Prerelease major");
        polly.Single(s => s.Scenario == "Major").Result.Should().Be(PolicyResult.RequiresApproval);
    }

    [Fact]
    public void SummaryAnswersScheduleSplitAndMajorInPlainWords()
    {
        var report = RenovateRuleCheck.Build(Review(Renovate, Csproj), null);

        report.Findings.Single(f => f.Topic == RuleCheckTopic.Schedule).Answer.Should().Contain("after 10pm on wednesday");
        var split = report.Findings.Single(f => f.Topic == RuleCheckTopic.UpdateTypeSplit);
        split.Tone.Should().Be(RuleCheckTone.Ok);
        split.Details.Should().Contain(d => d.StartsWith("Patch: patch updates") && d.Contains("labels patch"));
        var major = report.Findings.Single(f => f.Topic == RuleCheckTopic.MajorUpdates);
        major.Tone.Should().Be(RuleCheckTone.Ok);
        major.Answer.Should().Contain("a person decides");
        report.Tally.NeedsApproval.Should().BeGreaterThan(0);
        report.TestplansRead.Should().BeFalse();
    }

    [Fact]
    public void SharedGroupAndMajorAutomergeAreCalledOut()
    {
        var report = RenovateRuleCheck.Build(Review("""{ "packageRules": [ { "matchUpdateTypes": ["minor", "major"], "groupName": "all non-patch", "automerge": true } ] }""", Csproj), null);

        report.Findings.Single(f => f.Topic == RuleCheckTopic.UpdateTypeSplit).Tone.Should().Be(RuleCheckTone.Attention);
        report.Findings.Single(f => f.Topic == RuleCheckTopic.UpdateTypeSplit).Answer.Should().Contain("«all non-patch» takes minor and major");
        var major = report.Findings.Single(f => f.Topic == RuleCheckTopic.MajorUpdates);
        major.Tone.Should().Be(RuleCheckTone.Attention);
        major.Answer.Should().Contain("merged automatically");
    }

    [Fact]
    public void CoverageSaysWhatCouldNotBeCheckedAndWhy()
    {
        var review = Review(Renovate, Csproj, F("Api/Dockerfile", "FROM redis\nFROM nginx:latest\nFROM mcr.microsoft.com/dotnet/aspnet:8.0\n"))
            with { UnsupportedManifests = ["Helm: charts/api/Chart.yaml"] };

        var report = RenovateRuleCheck.Build(review, null);

        report.Coverage.Single(c => c.Manager == "nuget").Checkable.Should().Be(2);
        var docker = report.Coverage.Single(c => c.Manager == "dockerfile");
        docker.Packages.Should().Be(3);
        docker.Checkable.Should().Be(1);
        docker.NotCheckable.Should().Contain(r => r.Contains("no tag")).And.Contain(r => r.Contains("latest"));
        report.NotRead.Should().Equal("Helm");
        report.Findings.Single(f => f.Topic == RuleCheckTopic.DockerImages).Answer.Should().Contain("none pinned with a digest");
    }

    [Fact]
    public void RenCasesOfTheRenovatePlanGetTheMatchingAnswer()
    {
        var plan = Guid.NewGuid();
        var other = Guid.NewGuid();
        var overview = new ManualTestingOverview
        {
            Plans =
            [
                new OverviewPlan(plan, "M2LB.Common Renovate", 11, 0, 0, 0, [], DateTimeOffset.UtcNow) { DefinitionKey = "m2lb-common-renovate", Permanent = true },
                new OverviewPlan(other, "Another plan", 1, 0, 0, 0, [], DateTimeOffset.UtcNow),
            ],
            Cases =
            [
                new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "REN-01", Title = "Renovate kjører ukentlig" },
                new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "REN-06", Title = "Major-PR venter på godkjenning", Execution = ScenarioExecutionStatus.Passed },
                new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "REN-03", Title = "Work item" },
                new OverviewCase { PlanId = other, PlanName = "Another plan", CaseId = "REN-01", Title = "Not the Renovate plan" },
            ],
        };

        var report = RenovateRuleCheck.Build(Review(Renovate, Csproj), overview);

        report.TestplansRead.Should().BeTrue();
        report.Cases.Select(c => c.CaseId).Should().Equal("REN-01", "REN-06");
        report.Cases[0].Answer.Should().Contain("after 10pm on wednesday");
        report.Cases[0].Href.Should().Be($"manual-testing/plan?draft={plan}&case=REN-01");
        report.Cases[1].Topic.Should().Be(RuleCheckTopic.MajorUpdates);
        report.Cases[1].Execution.Should().Be(ScenarioExecutionStatus.Passed);
        // 2026-12-09 Automation tab: the plan's other cases are listed as not answered by the files; another plan's cases never are.
        report.NotCheckable.Should().ContainSingle().Which.CaseId.Should().Be("REN-03");
    }

    [Fact]
    public void An_archived_Renovate_plan_about_this_repository_is_named_as_archived_instead_of_its_cases_disappearing()
    {
        // 2026-12-12 (D5, TesterJourneysRealM2lbTests): archiving the seeded Renovate plan made its cases vanish from Dependency Review with no reason.
        var archivedHere = Guid.NewGuid();
        var archivedElsewhere = Guid.NewGuid();
        var unrelated = Guid.NewGuid();
        var report = RenovateRuleCheck.Build(Review(Renovate, Csproj), new ManualTestingOverview { ProjectKey = "m2lb" }, archived:
        [
            (archivedHere, "M2LB.Common Renovate", "m2lb-common-renovate"),
            (archivedElsewhere, "M2LB Renovate-regler", "m2lb-renovate-skolenaervaer"),
            (unrelated, "Kode 6/7 – manuell test", null),
        ]);

        report.Cases.Should().BeEmpty();
        report.ArchivedPlans.Should().ContainSingle().Which.Should().Be(new RuleCheckArchivedPlan(archivedHere, "M2LB.Common Renovate"),
            "only an archived plan whose cases this repository's files answer is named; plans about another repository or without a rule-check definition are not");
    }

    /// <summary>2026-12-09 (AutomatedTestplanToolWorkflowTests): in a real seeded plan a case has the plan's own id («manual-…») and the definition's id
    /// as its stable id; before, no case of a real seeded plan was answered (every one was «Not answered by the files»).</summary>
    [Fact]
    public void ASeededPlansCasesAreMatchedByTheirStableId_AndShownByIt()
    {
        var plan = Guid.NewGuid();
        var overview = new ManualTestingOverview
        {
            Plans = [new OverviewPlan(plan, "M2LB.Common Renovate", 2, 0, 0, 0, [], DateTimeOffset.UtcNow) { DefinitionKey = "m2lb-common-renovate" }],
            Cases =
            [
                new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "manual-c6728bfb3a9a", StableId = "REN-01", Title = "REN-01 Renovate kjører ukentlig" },
                new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "manual-36c96369f567", StableId = "REN-03", Title = "REN-03 Work item" },
            ],
        };

        var report = RenovateRuleCheck.Build(Review(Renovate, Csproj), overview);

        var answered = report.Cases.Should().ContainSingle().Subject;
        answered.Key.Should().Be("REN-01");
        answered.TitleRest.Should().Be("Renovate kjører ukentlig", "the id is shown once");
        answered.Href.Should().Be($"manual-testing/plan?draft={plan}&case=manual-c6728bfb3a9a", "the link opens the plan's own case");
        report.NotCheckable.Should().ContainSingle().Which.Key.Should().Be("REN-03");
    }

    [Fact]
    public void HelmAndGitHubActionsAreNamedAsNotRead_TerraformComesFromSourceAnalysis()
    {
        DependencyInventory.UnsupportedEcosystem("infra/main.tf").Should().BeNull("Terraform comes from Source Analysis Infrastructure evidence");
        DependencyInventory.UnsupportedEcosystem("charts/api/Chart.yaml").Should().Be("Helm");
        DependencyInventory.UnsupportedEcosystem(".github/workflows/build.yml").Should().Be("GitHub Actions");
        DependencyInventory.UnsupportedEcosystem("pipelines/build.yml").Should().BeNull();
    }

    [Fact]
    public void EvidenceFileSaysWhatWasAskedAnsweredAndThatItIsNoResult()
    {
        var repo = Review(Renovate, Csproj);
        var plan = Guid.NewGuid();
        var overview = new ManualTestingOverview
        {
            Plans = [new OverviewPlan(plan, "M2LB.Common Renovate", 1, 0, 0, 0, [], DateTimeOffset.UtcNow) { DefinitionKey = "m2lb-common-renovate" }],
            Cases = [new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "REN-06", Title = "Major-PR venter på godkjenning" }],
        };
        var report = RenovateRuleCheck.Build(repo, overview);
        var c = report.Cases.Single();
        var finding = report.Findings.Single(f => f.Topic == c.Topic);
        var run = Guid.NewGuid();

        var text = RenovateRuleCheck.EvidenceText(report, c, finding, repo, run, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

        text.Should().Contain("Testtilfelle: REN-06").And.Contain(finding.Answer).And.Contain(run.ToString())
            .And.Contain("ikke at det har skjedd").And.Contain("registrerer resultatet selv").And.Contain("Ingen data er hentet fra Azure DevOps");
        RenovateRuleCheck.EvidenceLabelFor(repo).Should().StartWith(RenovateRuleCheck.EvidenceLabel).And.Contain(RenovateRuleCheck.ConfigTag(repo));
        RenovateRuleCheck.EvidenceLabelFor(repo with { ConfigHash = "ffff0000ffff0000" }).Should().NotBe(RenovateRuleCheck.EvidenceLabelFor(repo), "a rules change gives another label");
    }

    // ── Gap #1: Terraform providers and modules (from Source Analysis Infrastructure evidence, never parsed here) ────────────────

    private static readonly BirkNext.SourceDomains.InfrastructureEvidence Infra = new()
    {
        LockedProviders = [new("registry.terraform.io/hashicorp/azurerm", "3.116.0", "~> 3.0", "infra", "infra/.terraform.lock.hcl", 2)],
        Providers =
        [
            new("azurerm", "hashicorp/azurerm", "~> 3.0", false, "infra/main.tf", 5),
            new("azuread", "hashicorp/azuread", "2.47.0", false, "infra/main.tf", 9),
        ],
        Modules =
        [
            new() { Name = "naming", Source = "Azure/naming/azurerm", Version = "0.4.1", File = "infra/main.tf", Line = 14 },
            new() { Name = "storage", Source = "git::https://dev.azure.com/bufdir/M2LB/_git/terraform-modules//storage", File = "infra/main.tf", Line = 19 },
            new() { Name = "local", Source = "./modules/network", Local = true, File = "infra/main.tf", Line = 23 },
        ],
    };

    private static RepositoryDependencyReview TerraformReview(string renovate, BirkNext.SourceDomains.InfrastructureEvidence infra)
    {
        var evidence = TerraformDependencies.With(new SourceDependencyEvidence { RenovateFiles = [new("renovate.json", "sha", renovate)] }, "Terraform-iac-m2lb", infra);
        return DependencyReviewBuilder.Build(SourceDependencyEvidenceExtractor.Input("Terraform-iac-m2lb", "sha", evidence), null);
    }

    [Fact]
    public void TerraformProvidersAndModulesComeFromInfrastructureEvidence()
    {
        var tf = TerraformDependencies.From("Terraform-iac-m2lb", Infra);

        tf.Select(d => $"{d.PackageName}|{d.CurrentValue}|{d.Datasource}|{d.DepType}").Should().BeEquivalentTo(
        [
            "hashicorp/azurerm|3.116.0|terraform-provider|provider",
            "hashicorp/azuread|2.47.0|terraform-provider|required_provider",
            "Azure/naming/azurerm|0.4.1|terraform-module|module",
            "https://dev.azure.com/bufdir/M2LB/_git/terraform-modules//storage||git-tags|module",
        ], "the lock file's exact version wins over «~> 3.0» (R1); the local module is not a dependency");
        tf.Single(d => d.PackageName == "hashicorp/azurerm").OwnerFile.Should().Be("infra/.terraform.lock.hcl");
        RenovateRuleCheck.WhyNotCheckable(tf.Single(d => d.Datasource == "git-tags")).Should().Contain("git module");
        TerraformDependencies.From("x", null).Should().BeEmpty();
    }

    [Fact]
    public void TerraformRuleCheck_AzurermMajorGoesThroughTheRules()
    {
        var review = TerraformReview("""{ "packageRules": [ { "matchManagers": ["terraform"], "matchUpdateTypes": ["major"], "dependencyDashboardApproval": true } ] }""", Infra);
        var evaluator = new RenovatePolicyEvaluator(System.Text.Json.Nodes.JsonNode.Parse(review.NormalizedConfig!)!.AsObject(), review.UnresolvedPresets);

        var azurerm = evaluator.SimulateAll(review.Dependencies.Single(d => d.PackageName == "hashicorp/azurerm"));

        azurerm.Single(s => s.Scenario == "Major").CandidateVersion.Should().Be("4.0.0");
        azurerm.Single(s => s.Scenario == "Major").Result.Should().Be(PolicyResult.RequiresApproval);
        azurerm.Single(s => s.Scenario == "Patch").Result.Should().Be(PolicyResult.Allowed);
        review.Managers.Should().Contain(m => m.Manager == "terraform" && m.State == ManagerState.Enabled);
        var coverage = RenovateRuleCheck.Build(review, null).Coverage.Single(c => c.Manager == "terraform");
        coverage.Label.Should().Be("Terraform providers & modules");
        coverage.Packages.Should().Be(4);
        coverage.Checkable.Should().Be(2);
        coverage.NotCheckable.Should().Contain(r => r.Contains("0.x")).And.Contain(r => r.Contains("git module"));
    }

    [Fact]
    public void TerraformRangeWithoutLockFileIsNotCheckable_NeverGuessed()
    {
        var azurerm = TerraformDependencies.From("x", Infra with { LockedProviders = [] }).Single(d => d.PackageName == "hashicorp/azurerm");

        azurerm.CurrentValue.Should().Be("~> 3.0");
        azurerm.IsRange.Should().BeTrue();
        RenovateRuleCheck.WhyNotCheckable(azurerm).Should().Contain("range");
    }

    // ── Gap #3 next run + #4 postUpgradeTasks ─────────────────────────────────────────────────────────────────────

    private static readonly DateTimeOffset Tuesday = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("after 10pm on wednesday", "2026-12-09T22:00:00Z")]
    [InlineData("before 4am on thursday", "2026-12-10T00:00:00Z")]
    [InlineData("every weekend", "2026-12-12T00:00:00Z")]
    [InlineData("on monday and tuesday", "2026-12-08T12:00:00Z")]
    [InlineData("0 3 * * 5", "2026-12-11T03:00:00Z")]
    public void ScheduleTextAndCronGiveTheNextWindow(string schedule, string expected)
    {
        RenovateSchedule.Parse([schedule], "UTC")!.Next(Tuesday).Should().Be(DateTimeOffset.Parse(expected));
    }

    [Fact]
    public void UnknownScheduleTextIsNotGuessed()
    {
        RenovateSchedule.Parse(["on the first day of the month"], "UTC").Should().BeNull();
        RenovateSchedule.Cron.Parse("61 * * * *").Should().BeNull();
    }

    [Fact]
    public void PipelineCronOutsideTheScheduleNeedsAttention()
    {
        var outside = Review(Renovate, Csproj) with { AutomationEvidence = ["pipelines/renovate.yml: Renovate job, schedule cron '0 3 * * *'"] };
        var inside = Review(Renovate, Csproj) with { AutomationEvidence = ["pipelines/renovate.yml: Renovate job, schedule cron '30 22 * * 3'"] };

        var bad = RenovateRuleCheck.Build(outside, null, Tuesday).Findings.Single(f => f.Topic == RuleCheckTopic.Schedule);
        var good = RenovateRuleCheck.Build(inside, null, Tuesday).Findings.Single(f => f.Topic == RuleCheckTopic.Schedule);

        bad.Tone.Should().Be(RuleCheckTone.Attention);
        bad.Details.Should().Contain(d => d.Contains("Next window opens Wed 9 Dec 23:00 Oslo time"));
        bad.Details.Should().Contain(d => d.Contains("would open no pull requests"));
        good.Tone.Should().Be(RuleCheckTone.Ok);
        good.Details.Should().Contain(d => d.Contains("next run Wed 9 Dec 23:30 Oslo time"));
        RenovateRuleCheck.Build(Review(Renovate, Csproj), null, Tuesday).Findings.Single(f => f.Topic == RuleCheckTopic.Schedule)
            .Details.Should().Contain(d => d.Contains("no pipeline schedule (cron) was found"));
    }

    [Fact]
    public void PostUpgradeTasksAreShownAsWrittenAndAnswerRen04()
    {
        var renovate = """
            { "postUpgradeTasks": { "commands": ["pwsh ./bump-version.ps1"], "fileFilters": ["Directory.Build.props"] },
              "packageRules": [ { "matchUpdateTypes": ["major"], "postUpgradeTasks": { "commands": ["dotnet build"] } } ] }
            """;
        var plan = Guid.NewGuid();
        var overview = new ManualTestingOverview
        {
            Plans = [new OverviewPlan(plan, "M2LB.Common Renovate", 1, 0, 0, 0, [], DateTimeOffset.UtcNow) { DefinitionKey = "m2lb-common-renovate" }],
            Cases = [new OverviewCase { PlanId = plan, PlanName = "M2LB.Common Renovate", CaseId = "REN-04", Title = "Versjonen økes etter oppdatering" }],
        };

        var report = RenovateRuleCheck.Build(Review(renovate, Csproj), overview, Tuesday);

        var after = report.Findings.Single(f => f.Topic == RuleCheckTopic.AfterUpdate);
        after.Answer.Should().Be("Renovate runs 2 commands after an update and keeps the changes in Directory.Build.props.");
        after.Details.Should().Contain("All updates: pwsh ./bump-version.ps1").And.Contain("Rule #1: dotnet build").And.Contain(d => d.Contains("never runs"));
        report.Cases.Single().Topic.Should().Be(RuleCheckTopic.AfterUpdate);
        RenovateRuleCheck.Build(Review(Renovate, Csproj), null, Tuesday).Findings.Should().NotContain(f => f.Topic == RuleCheckTopic.AfterUpdate);
    }
}
