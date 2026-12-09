using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>2026-12-09 (user: «Testplan json export is necessary-- same with import»).</summary>
public sealed partial class SourceDrivenPlanningTests
{
    [Fact]
    public async Task An_exported_testplan_imports_as_a_new_own_editable_plan_and_nothing_is_approved_or_linked_by_the_file()
    {
        var s1 = await ImportVersionAsync("jx1", "repo:jx", 'j', DateTimeOffset.UtcNow.AddDays(-1), (SpecPath, Spec(A, B)));
        await using var db = Context();
        var x = Services(db);
        var d1 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:jx1", ProjectName = "JX", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
        var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
        {
            ProjectKey = "import:jx1", ProjectName = "JX", DiscoveryId = d1.DiscoveryId, CandidateIds = [.. Scenarios(d1).Select(c => c.CandidateId)], PlanName = "Eksport – Teknisk",
            Kind = ScenarioTestKind.Technical, Automation = new TestPlanAutomation(true, ["API Quality Review"]),
        }, "tester", default);
        var first = plan.Cases[0].Source.ScenarioId;
        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, first, TestCaseReviewState.Accepted, null), "lead", default);

        var export = await x.Plans.ExportJsonAsync(plan.Id, "tester", default);
        export.FileName.Should().Be("Eksport---Teknisk.testplan.json");
        export.Json.Should().Contain(SharedTestPlanFile.FormatName).And.Contain("\"exported\": true");

        var preview = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(export.Json, null, null, false, AsOwnCopy: true), "anna", default);
        preview.Problem.Should().BeNull("an export of one's own plan is imported as a new plan, never refused as «your own shared plan»");
        preview.Projects.Should().Contain(p => p.ProjectKey == "import:jx1");

        var applied = await x.Plans.ImportSharedAsync(new ImportSharedPlanRequest(export.Json, null, "import:jx1", true, AsOwnCopy: true), "anna", default);
        applied.Applied.Should().BeTrue();
        applied.PlanId.Should().NotBe(plan.Id, "always a new plan");
        var copy = await x.Plans.DraftAsync(applied.PlanId!.Value, default);
        copy.SharedFrom.Should().BeNull("its own plan, editable — not a read-only shared copy");
        copy.Kind.Should().Be(ScenarioTestKind.Technical, "it lands in Technical Testing, as exported");
        copy.Automation!.Tools.Should().Equal("API Quality Review");
        copy.Cases.Should().HaveCount(plan.Cases.Count);
        copy.Cases.Single(c => c.Source.ScenarioId == first).Review.Should().Be(TestCaseReviewState.UnderReview, "an import never approves a case");
        copy.Cases.Should().OnlyContain(c => c.VerifiedAzureDevOpsTestCaseId == null && c.ReviewHistory.Count == 0);
        copy.CreatedBy.Should().Be("anna");

        // The file is untrusted: anything else is refused, and nothing is written.
        var bad = () => x.Plans.ImportSharedAsync(new ImportSharedPlanRequest("{\"format\":\"something-else\"}", null, "import:jx1", true, AsOwnCopy: true), "anna", default);
        (await bad.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("import-invalid");
    }
}
