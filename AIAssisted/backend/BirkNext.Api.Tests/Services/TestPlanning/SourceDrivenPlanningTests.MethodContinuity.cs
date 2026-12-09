using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Technical Testing V3 (2026-11-28) — IMP-15…IMP-20 through the real pipeline on a fresh migrated PostgreSQL database: source import (snapshot +
/// specification catalog), discovery, Manuell/Teknisk/Begge decisions saved through <see cref="StoryGroupingService"/>, a plan with a technical case,
/// approvals and a case-level result — then a newer import of the same application (A unchanged, B changed) and of another application.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private const string AppM = "repo:v3-method-continuity";
    private const string AppOther = "repo:v3-other-application";

    private StoryGroupingService Grouping(BirkNext.Api.Data.AppDbContext db) => new(db, TimeProvider.System, NullLogger<StoryGroupingService>.Instance);

    private static async Task DecideAsync(StoryGroupingService grouping, string project, string scenarioId, ScenarioTestKind? kind)
    {
        var doc = await grouping.GetAsync(project, SpecPath, default);
        await grouping.ApplyAsync(project, SpecPath, new StoryGroupingChangeRequest
        {
            ExpectedRevision = doc.Revision,
            Operations = [new StoryGroupingOperation { Kind = StoryGroupingOperationKind.SetScenarioTestKind, ScenarioId = scenarioId, TestKind = kind, DisplayId = scenarioId }],
        }, "anna", default);
    }

    [Fact]
    public async Task V3_IMP_15_to_20_method_choices_plans_cases_and_results_continue_into_a_newer_import_of_the_same_application_only()
    {
        var day = DateTimeOffset.UtcNow.AddDays(-10);
        var s1 = await ImportVersionAsync("m1", AppM, 'm', day, (SpecPath, Spec(A, B, C)));
        Guid planId; string aV1, bV1, cV1, aIdentity, bIdentity, cIdentity;
        await using (var db = Context())
        {
            var x = Services(db);
            var d1 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:m1", ProjectName = "M", SnapshotId = s1, MemberSnapshotIds = [s1] }, default);
            (aV1, bV1, cV1) = (About(d1, "valid attendance").CandidateId, About(d1, "closed period").CandidateId, About(d1, "duplicate").CandidateId);
            (aIdentity, bIdentity, cIdentity) = (About(d1, "valid attendance").SourceIdentity, About(d1, "closed period").SourceIdentity, About(d1, "duplicate").SourceIdentity);
            // A: Teknisk, B: Begge, C: none (legacy unclassified — IMP-20).
            await DecideAsync(Grouping(db), "import:m1", aV1, ScenarioTestKind.Technical);
            await DecideAsync(Grouping(db), "import:m1", bV1, ScenarioTestKind.Both);

            var plan = await x.Plans.CreateProjectAsync(new CreateProjectTestPlanRequest
            {
                ProjectKey = "import:m1", ProjectName = "M", DiscoveryId = d1.DiscoveryId, CandidateIds = [aV1, bV1, cV1], PlanName = "Metode", Kind = ScenarioTestKind.Technical, // 2026-12-09: A is technical, so its plan is too (a manual plan would send it to its technical twin)
            }, "tester", default);
            plan = await x.Plans.SaveAsync(plan.Id, Human(plan, (c, part) => c.Source.ScenarioId == aV1
                ? part with { Edits = part.Edits with { TestKind = ScenarioTestKind.Technical, TemplateValues = new() { ["tech.type"] = "TechnicalApi", ["tech.objective"] = "Lagres" } } } : part), "tech", default);
            plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, aV1, TestCaseReviewState.Accepted, null), "lead", default);
            var occurrence = (await x.Plans.ExecutionAsync(plan.Id, default)).Occurrences.First(o => o.ScenarioId == aV1);
            await x.Plans.RecordResultAsync(plan.Id, new RecordScenarioResultRequest(occurrence.Key, ScenarioExecutionStatus.Failed, null, "BUG-1", null, CaseId: aV1,
                Environment: "test", Evidence: ["corr-123"]), "tech", default);
            planId = plan.Id;
        }

        // Another application with the SAME specification text: never inherits (IMP-11 through the pipeline).
        var so = await ImportVersionAsync("o1", AppOther, 'o', day.AddDays(1), (SpecPath, Spec(A, B, C)));
        // V2 of M: A unchanged, B's expected result changed (same situation → same identity), C removed.
        var s2 = await ImportVersionAsync("m2", AppM, 'n', day.AddDays(2), (SpecPath, Spec(A, BChanged)));
        await using (var db = Context())
        {
            var x = Services(db);
            await x.Baselines.SelectBaselineAsync(AppM, s2, "tester", "Ny versjon ved import", default);
            var dOther = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:o1", ProjectName = "O", SnapshotId = so, MemberSnapshotIds = [so] }, default);
            var d2 = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = "import:m2", ProjectName = "M", SnapshotId = s2, MemberSnapshotIds = [s2] }, default);
            var aV2 = About(d2, "valid attendance");
            var bV2 = About(d2, "closed period");
            aV2.SourceIdentity.Should().Be(aIdentity, "fixture premise: A is unchanged");
            bV2.SourceIdentity.Should().Be(bIdentity, "fixture premise: B's situation (Given/When) is unchanged, only Then changed");
            aV2.CandidateId.Should().NotBe(aV1, "fixture premise: candidate ids are import-specific");

            // Finn og forstå (grouping document of the newer import).
            var doc = await Grouping(db).GetAsync("import:m2", SpecPath, default);
            StoryGroupingEngine.TestKindDecisions(doc).Should().Equal(new Dictionary<string, ScenarioTestKind>
                { [aV2.CandidateId] = ScenarioTestKind.Technical, [bV2.CandidateId] = ScenarioTestKind.Both });
            doc.InheritedTestKinds.Should().NotContain(i => i.SourceIdentity == cIdentity, "C had no decision (IMP-20: unclassified stays unclassified)");

            // IMP-15/16: both workspaces read the overview's decisions — exact (scenario, identity, kind).
            var overview = await x.Plans.OverviewAsync("import:m2", default);
            overview.MethodDecisions.Select(m => (m.CandidateId, m.SourceIdentity, m.Kind)).Should().BeEquivalentTo(new[]
            {
                (aV2.CandidateId, (string?)aIdentity, ScenarioTestKind.Technical), (bV2.CandidateId, (string?)bIdentity, ScenarioTestKind.Both),
            });

            // IMP-17/18: the plan, the technical case details, the approval and the case-level result continue (same records, not copies).
            overview.Plans.Should().ContainSingle().Which.Id.Should().Be(planId);
            var aCase = overview.Cases.Single(c => c.CaseId == aV1);
            aCase.Review.Should().Be(TestCaseReviewState.Accepted);
            aCase.TestKind.Should().Be(ScenarioTestKind.Technical);
            aCase.Execution.Should().Be(ScenarioExecutionStatus.Failed);
            TechnicalCaseTemplates.Value((await x.Plans.DraftAsync(planId, default)).Cases.Single(c => c.Source.ScenarioId == aV1).Edits, "objective").Should().Be("Lagres");

            // IMP-20: the unclassified case (C, removed in v2) stays discoverable, with no decision invented.
            overview.Cases.Single(c => c.CaseId == cV1).TestKind.Should().BeNull();
            overview.MethodDecisions.Should().NotContain(m => m.SourceIdentity == cIdentity);

            // The other application never sees M's decisions.
            (await x.Plans.OverviewAsync("import:o1", default)).MethodDecisions.Should().BeEmpty();
            StoryGroupingEngine.TestKindDecisions(await Grouping(db).GetAsync("import:o1", SpecPath, default)).Should().BeEmpty();
            dOther.Candidates.Should().Contain(c => c.SourceIdentity == aIdentity, "premise: the other application has the same identities — isolation is by application");

            // IMP-13 through the pipeline: an explicit change in v2 wins; v1 keeps its own history (IMP-14).
            await DecideAsync(Grouping(db), "import:m2", aV2.CandidateId, ScenarioTestKind.Manual);
            (await x.Plans.OverviewAsync("import:m2", default)).MethodDecisions.Single(m => m.CandidateId == aV2.CandidateId).Kind.Should().Be(ScenarioTestKind.Manual);
            StoryGroupingEngine.TestKindDecision(await Grouping(db).GetAsync("import:m1", SpecPath, default), aV1)!.Kind.Should().Be(ScenarioTestKind.Technical);
        }
    }
}
