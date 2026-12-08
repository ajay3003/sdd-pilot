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
            with { UnsupportedManifests = ["Terraform: infra/main.tf"] };

        var report = RenovateRuleCheck.Build(review, null);

        report.Coverage.Single(c => c.Manager == "nuget").Checkable.Should().Be(2);
        var docker = report.Coverage.Single(c => c.Manager == "dockerfile");
        docker.Packages.Should().Be(3);
        docker.Checkable.Should().Be(1);
        docker.NotCheckable.Should().Contain(r => r.Contains("no tag")).And.Contain(r => r.Contains("latest"));
        report.NotRead.Should().Equal("Terraform");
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
    }

    [Fact]
    public void TerraformHelmAndGitHubActionsAreNamedAsNotRead()
    {
        DependencyInventory.UnsupportedEcosystem("infra/main.tf").Should().Be("Terraform");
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
}
