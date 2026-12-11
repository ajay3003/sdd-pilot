using BirkNext.PipelineReview;
using BirkNext.TestPlanning;
using BirkNext.Web.Components;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-11 (user: «similar functionality as we did in AQR and PTR in Pipeline review .. new tab etc.. create seeded testplan»): Pipeline
/// Review → Testplans (what the snapshot says per case, the recorded result, Record in testplans, archived disabled) and → Security.
/// </summary>
public sealed class PipelineReviewTestplansPanelTests : BunitContext
{
    private readonly Mock<IPipelineReviewApiService> _api = new();
    private static readonly Guid Snapshot = Guid.NewGuid();

    public PipelineReviewTestplansPanelTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_api.Object);
    }

    private static ReviewCaseVerdict Verdict(ReviewCaseVerdictKind kind, string summary) => new(kind, summary, []);

    private static PipelineReviewCheckedPlanView Plan(string name, bool archived = false) => new(Guid.NewGuid(), name, "m2lb-pipeline-sikkerhetsskanning", archived, "Technical",
    [
        new("c1", "SEC-01", "Trivy skanner imaget etter bygg og før push i QA", ["Image scan before push"], [])
            { Now = Verdict(ReviewCaseVerdictKind.Passed, "Configured as required in M2LB.zip: Image scan before push — in all 24 pipelines …") },
        new("c6", "SEC-06", "MSDO/SAST kjører i backend-pipelinene", ["Code scan (SAST/MSDO) runs", "No placeholder scans"], ["Sonar quality gate"])
        {
            Now = Verdict(ReviewCaseVerdictKind.Failed, "Failed in M2LB.zip: Code scan (SAST/MSDO) runs — 26 of 26 delivery pipelines run no code scan (only a placeholder)."),
            Recorded = new(Guid.NewGuid(), ScenarioExecutionStatus.Failed, "Failed", null, PipelineReviewCaseChecks.By, DateTimeOffset.UtcNow, "c6", "Pipeline source (M2LB.zip)"),
        },
        new("c3", "SEC-03", "QA-bygg med kontrollert alvorlig sårbarhet stopper før push", [], []),
    ]);

    private void Returns(params PipelineReviewCheckedPlanView[] plans) =>
        _api.Setup(a => a.TestplansAsync("qa", Snapshot, "m2lb", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new PipelineReviewCheckedView(plans, Snapshot, "M2LB.zip", []), null));

    private IRenderedComponent<PipelineReviewTestplansPanel> Open()
    {
        var cut = Render<PipelineReviewTestplansPanel>(p => p.Add(x => x.EnvironmentId, "qa").Add(x => x.SnapshotId, Snapshot).Add(x => x.ProjectKey, "m2lb"));
        cut.WaitForAssertion(() => cut.Find("[data-testid=prt-refresh]").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    [Fact]
    public void Each_case_shows_what_the_snapshot_says_and_what_the_testplan_holds()
    {
        Returns(Plan("M2LB – Sikkerhetsskanning i pipelines"));
        var cut = Open();
        cut.Find("[data-testid=prt-source]").TextContent.Should().Contain("M2LB.zip");
        var cases = cut.FindAll("[data-testid=prt-case]");
        cases.Select(c => c.GetAttribute("data-now")).Should().Equal("passed", "failed", "none");
        cases.Select(c => c.GetAttribute("data-recorded")).Should().Equal("none", "failed", "none");
        cases[1].QuerySelector("[data-testid=prt-case-now]")!.TextContent.Should().Contain("Fails").And.Contain("only a placeholder");
        cases[1].QuerySelector("[data-testid=prt-case-unknown]")!.TextContent.Should().Contain("Sonar quality gate");
        cases[1].QuerySelectorAll("[data-testid=prt-check]")[0].GetAttribute("title").Should().Contain("Microsoft Security DevOps");
        cases[2].QuerySelector("[data-testid=prt-case-manual]")!.TextContent.Should().Contain("names no check");
        cut.Find("[data-testid=prt-plan-open]").GetAttribute("href").Should().StartWith(TechnicalTestingPresentation.PlanRoute + "?draft=");
    }

    [Fact]
    public void Record_in_testplans_writes_once_and_says_what_it_did()
    {
        Returns(Plan("M2LB – Sikkerhetsskanning i pipelines"));
        _api.Setup(a => a.RecordAsync("qa", Snapshot, "m2lb", It.IsAny<CancellationToken>())).ReturnsAsync(([
            new(Guid.NewGuid(), "p", "c1", "SEC-01", ReviewCaseVerdictKind.Passed, true, "Configured"),
            new(Guid.NewGuid(), "p", "c6", "SEC-06", ReviewCaseVerdictKind.Failed, false, "Already recorded from this run."),
        ], null));
        var cut = Open();
        cut.Find("[data-testid=prt-record]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-testid=prt-notice]").TextContent.Should().Contain("Recorded 1 result: 1 passed, 0 failed").And.Contain("1 already recorded"));
        _api.Verify(a => a.RecordAsync("qa", Snapshot, "m2lb", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Archived_plans_are_disabled_and_cannot_be_recorded_alone()
    {
        Returns(Plan("Gammel sikkerhetsplan", archived: true));
        var cut = Open();
        cut.Find("[data-testid=prt-plan]").GetAttribute("title").Should().Be(ApiTestPlansPresentation.ArchivedTip);
        cut.Find("[data-testid=prt-record]").HasAttribute("disabled").Should().BeTrue("an archived plan is never written to");
        PipelineReviewTestplansPresentation.Filter([Plan("a"), Plan("b", archived: true)], "", "failed").Should().ContainSingle(p => !p.Archived);
    }

    [Fact]
    public void The_security_tab_lists_each_check_with_its_failing_pipelines_first()
    {
        List<PipelineSecurityCheck> checks =
        [
            new(PipelineSecurityCheckIds.PlaceholderScans, "No placeholder scans", PipelineCheckResult.Fail, "26 pipelines use a scan that does not scan (security-devops-scan.yml).",
                [new("frontend-qa", null, PipelineCheckResult.Fail, "`security-devops-scan.yml` (step «Microsoft Security DevOps (disabled)») runs no scanner", "repo/.pipeline/templates/security-devops-scan.yml", 15)]),
            new(PipelineSecurityCheckIds.ImageScanBlocks, "Image scan blocks (QA/prod)", PipelineCheckResult.Pass, "Blocks on findings in 12 pipelines; reports only in dev (allowed).",
                [new("person-qa", "qa", PipelineCheckResult.Pass, "Blocks: enforce: true."), new("person-dev", "dev", PipelineCheckResult.Pass, "Reports only (enforce: false) — allowed in dev.")]),
        ];
        var cut = Render<PipelineSecurityChecksPanel>(p => p.Add(x => x.Checks, checks));
        cut.FindAll("[data-testid=pr-security-check]").Select(c => c.GetAttribute("data-result")).Should().Equal("Fail", "Pass");
        cut.FindAll("[data-testid=pr-security-result]").Select(t => t.TextContent).Should().Equal("Fails", "Configured");
        cut.FindAll("[data-testid=pr-security-toggle]")[0].Click();
        cut.Find("[data-testid=pr-security-line] code").TextContent.Should().Be(".pipeline/templates/security-devops-scan.yml:15");
        cut.FindAll("[data-testid=pr-security-toggle]")[1].Click();
        cut.FindAll("[data-check=pipe-image-scan-blocks] [data-testid=pr-security-line]").Should().BeEmpty("passing pipelines are hidden until asked for");
        cut.Find("[data-check=pipe-image-scan-blocks] input[data-testid=pr-security-all]").Change(true);
        cut.FindAll("[data-check=pipe-image-scan-blocks] [data-testid=pr-security-line]").Should().HaveCount(2);
    }
}
