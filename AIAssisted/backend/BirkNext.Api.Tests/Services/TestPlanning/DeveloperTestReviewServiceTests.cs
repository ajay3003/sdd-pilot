using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.CriticalE2E;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.IntegrationJourneys;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.SystemUnderstanding;
using BirkNext.Api.Services.TestData;
using BirkNext.Api.Services.TestEvidence;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.Services.Integrations;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.Integrations;
using BirkNext.TestData;
using BirkNext.TestEvidence;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Developer-test review plans on a fresh migrated PostgreSQL database (2026-12-02): a REVIEW plan is stored apart from the ordinary plans (no plan
/// list, execution or figure sees it), preview and plan hold the same groups, a decision needs a rationale and keeps its history, a clarification has
/// an owner and a resolution, a finding becomes ONE draft case in an ordinary plan (never twice), and a newer source version asks only the changed
/// groups for a new review — the earlier decision kept.
/// </summary>
public sealed class DeveloperTestReviewServiceTests : IAsyncLifetime, IDisposable
{
    private readonly string _database = TestPostgres.TemporaryName("birknext_dtr");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dtr-" + Guid.NewGuid().ToString("N")[..8]);
    private const string Project = "library";

    private AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(TestPostgres.Temporary(_database).ConnectionString).Options);

    private TestPlanSuggestionService Plans(AppDbContext db)
    {
        var registry = new TestDataRegistryStore(Path.Combine(_dir, "reg"), NullLogger<TestDataRegistryStore>.Instance);
        var catalog = new TestDataCatalog([new RegisteredTestDataProvider(registry)], TimeProvider.System, registry, null, new TestDataIdentityStore(Path.Combine(_dir, "ids")));
        var sources = new NoSources();
        var testData = new TestDataCatalogService(new TestDataSchemaValidationService(catalog, new NoSchemas()), catalog, registry, new TestDataCandidateService(sources, registry), sources, TimeProvider.System);
        var store = new IqrSourceStore(db);
        return new TestPlanSuggestionService(db, new SystemGuideService(db, [], Array.Empty<IIntegrationJourneyPack>()), new SourceBaselineService(db, store), testData,
            Array.Empty<IIntegrationJourneyPack>(), new CriticalE2EStore(Path.Combine(_dir, "e2e"), NullLogger<CriticalE2EStore>.Instance), sourceStore: store);
    }

    public async ValueTask InitializeAsync()
    {
        await Execute($"CREATE DATABASE \"{_database}\"");
        await using var db = Context();
        await DatabaseMigrationLock.MigrateAsync(db);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await Execute($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)");
        // xUnit v3 calls only DisposeAsync on a class that has both; v2 called Dispose after it, so the folder is removed here.
        Dispose();
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static async Task Execute(string sql)
    {
        await using var connection = new NpgsqlConnection(TestPostgres.Admin().ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private sealed class NoSources : IReviewSourceEvidenceProvider
    {
        public bool SourceAnalysisEnabled => false;
        public Task<IReadOnlyList<IqrSourceSnapshot>> ListAsync(string environmentId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IqrSourceSnapshot>>([]);
        public Task<IqrSourceSnapshot?> ResolveAsync(string environmentId, Guid snapshotId, CancellationToken ct = default) => Task.FromResult<IqrSourceSnapshot?>(null);
    }

    private sealed class NoSchemas : ITestDataSchemaSource
    {
        public Task<TestDataSchemaPackage?> FindAsync(TestDataSchemaReference reference, CancellationToken ct) => Task.FromResult<TestDataSchemaPackage?>(null);
    }

    private const string Csproj = """
        <Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="xunit.v3" Version="1" /><PackageReference Include="Shouldly" Version="1" /><PackageReference Include="NSubstitute" Version="1" /></ItemGroup></Project>
        """;

    private static string Loans(string extra = "") => $$"""
        using Shouldly; using NSubstitute; using Xunit;
        namespace Lib.Tests;
        public class LoanTests
        {
            [Fact] public void A_loan_is_stored() { var repo = Substitute.For<ILoanRepository>(); 1.ShouldBe(1); }
            [Fact] public void A_late_loan_is_flagged() { true.ShouldBeTrue(); {{extra}} }
        }
        """;

    private const string Members = """
        using Shouldly; using Xunit;
        namespace Lib.Tests;
        public class MemberTests { [Fact] public void A_member_is_found() { "a".ShouldBe("a"); } }
        """;

    /// <summary>A Source Analysis snapshot holding the developer-test inventory of the given test files (the discovery the import runs).</summary>
    private static async Task<Guid> SnapshotAsync(AppDbContext db, string loans)
    {
        var (workspace, error) = IqrSourceArchiveReader.Read("lib.zip", IqrSourceEvidenceTests.Zip([("Lib/tests/Lib.Tests/Lib.Tests.csproj", Csproj),
            ("Lib/tests/Lib.Tests/Loans/LoanTests.cs", loans), ("Lib/tests/Lib.Tests/MemberTests.cs", Members)]));
        error.Should().BeNull();
        var id = Guid.NewGuid();
        var snapshot = new IqrSourceSnapshot
        {
            Id = id, IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = DateTimeOffset.UtcNow,
            TestInventory = DotNetXunitTestDiscoveryProvider.Discover(id, "fp-" + id, "Lib", workspace!),
        };
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord { Id = id, IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = snapshot.AnalyzedAt,
            EvidenceJson = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task A_review_plan_holds_the_previewed_groups_and_is_never_an_ordinary_plan()
    {
        await using var db = Context();
        var plans = Plans(db);
        var snapshot = await SnapshotAsync(db, Loans());
        var preview = await plans.DeveloperReviewPreviewAsync(Project, snapshot, null, default);
        preview.Groups.Should().HaveCount(2, "one group per test class");

        var review = await plans.CreateDeveloperReviewAsync(new CreateDevReviewPlanRequest(Project, snapshot, null, null), "anna", default);
        review.Content.Groups.Select(g => g.GroupId).Should().Equal(preview.Groups.Select(g => g.GroupId), "preview/create parity");
        review.Groups.Should().OnlyContain(g => g.Decision == null && !g.NeedsReassessment);

        var ordinary = await plans.ProjectWorkspaceAsync(Project, null, true, default);
        ordinary.Drafts.Should().BeEmpty("a review plan is stored under its own owner key: no ordinary plan list, execution or figure sees it");
        (await plans.DeveloperReviewsAsync(Project, default)).Should().ContainSingle(r => r.PlanId == review.PlanId);
        var stored = await db.TestPlanDrafts.AsNoTracking().SingleAsync(d => d.Id == review.PlanId);
        stored.GuideKey.Should().Be(TestPlanSuggestionService.DeveloperReviewOwner(Project));
        JsonSerializer.Deserialize<TestPlanDraft>(stored.ContentJson, TestPlanSuggestionEngine.Json)!.Cases.Should().BeEmpty("a review plan holds no test cases");
    }

    [Fact]
    public async Task A_decision_needs_a_rationale_keeps_its_history_and_a_clarification_has_an_owner_and_a_resolution()
    {
        await using var db = Context();
        var plans = Plans(db);
        var snapshot = await SnapshotAsync(db, Loans());
        var review = await plans.CreateDeveloperReviewAsync(new CreateDevReviewPlanRequest(Project, snapshot, null, "Lån"), "anna", default);
        var group = review.Groups.First().Planned.GroupId;

        var refused = () => plans.DecideDeveloperReviewAsync(review.PlanId, new DevReviewDecisionRequest(review.Revision, group, DevReviewStatus.PossibleGap, " "), "anna", null, default);
        (await refused.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("rationale-required");

        review = await plans.DecideDeveloperReviewAsync(review.PlanId, new DevReviewDecisionRequest(review.Revision, group, DevReviewStatus.NeedsClarification, "Usikker på mocken"), "anna", null, default);
        review = await plans.DecideDeveloperReviewAsync(review.PlanId, new DevReviewDecisionRequest(review.Revision, group, DevReviewStatus.PossibleGap, "Lagring er bare testet mot en testdobbel"), "lead", null, default);
        var state = review.Groups.Single(g => g.Planned.GroupId == group);
        state.Decision!.Status.Should().Be(DevReviewStatus.PossibleGap);
        state.Decision.Reviewer.Should().Be("lead");
        state.History.Select(h => h.Status).Should().Equal([DevReviewStatus.PossibleGap, DevReviewStatus.NeedsClarification], "events, the earlier one kept");
        state.Decision.SnapshotKey.Should().Be(snapshot.ToString("N"));

        var stale = () => plans.DecideDeveloperReviewAsync(review.PlanId, new DevReviewDecisionRequest(review.Revision - 1, group, DevReviewStatus.NoFurtherTest, "x y z"), "anna", null, default);
        await stale.Should().ThrowAsync<TestPlanException>();

        review = await plans.AddDeveloperReviewClarificationAsync(review.PlanId, new DevReviewClarificationRequest(review.Revision, group, "Er ekte database testet?", "utvikler", null), "anna", null, default);
        var clarification = review.Groups.Single(g => g.Planned.GroupId == group).Clarifications.Single();
        clarification.Owner.Should().Be("utvikler");
        review = await plans.UpdateDeveloperReviewClarificationAsync(review.PlanId, clarification.Id, new DevReviewClarificationUpdate(review.Revision, "Sjekker", null), "dev", null, default);
        review = await plans.UpdateDeveloperReviewClarificationAsync(review.PlanId, clarification.Id, new DevReviewClarificationUpdate(review.Revision, null, "Ja, i integrasjonstestene"), "dev", null, default);
        var resolved = review.Groups.Single(g => g.Planned.GroupId == group).Clarifications.Single();
        resolved.Should().Match<DevReviewClarification>(c => c.Resolved && c.Resolution == "Ja, i integrasjonstestene" && c.ResolvedBy == "dev" && c.Comments.Count == 1);
    }

    [Fact]
    public async Task A_finding_becomes_one_draft_case_in_an_ordinary_plan_never_twice_and_never_before_a_finding()
    {
        await using var db = Context();
        var plans = Plans(db);
        var snapshot = await SnapshotAsync(db, Loans());
        var review = await plans.CreateDeveloperReviewAsync(new CreateDevReviewPlanRequest(Project, snapshot, null, null), "anna", default);
        var group = review.Groups.First().Planned.GroupId;
        var ordinary = await plans.CreateProjectAsync(new CreateProjectTestPlanRequest { ProjectKey = Project, ManualCaseTitle = "Eksisterende" }, "anna", default);

        var early = () => plans.DeveloperReviewFollowUpAsync(review.PlanId, new DevReviewFollowUpRequest(review.Revision, group, ordinary.Id, ordinary.Revision, "Lån med ekte database", null, "Manual"), "anna", null, default);
        (await early.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("finding-required");

        review = await plans.DecideDeveloperReviewAsync(review.PlanId, new DevReviewDecisionRequest(review.Revision, group, DevReviewStatus.ManualTestProposed, "Trenger manuell kontroll"), "anna", null, default);
        review = await plans.DeveloperReviewFollowUpAsync(review.PlanId, new DevReviewFollowUpRequest(review.Revision, group, ordinary.Id, ordinary.Revision, "Lån med ekte database", "Se at lånet lagres", "Manual"), "anna", null, default);
        var followUp = review.Groups.Single(g => g.Planned.GroupId == group).FollowUps.Single();
        var target = await plans.DraftAsync(ordinary.Id, default);
        var created = target.Cases.Single(c => c.Source.ScenarioId == followUp.CaseId);
        created.Origin!.Review.Should().Be(TestCaseOrigin.DeveloperTestReview);
        created.Origin.FindingKey.Should().Be(group);
        created.Review.Should().NotBe(TestCaseReviewState.Accepted, "a draft, never ready by itself");
        created.EffectiveExpected.Should().BeNullOrEmpty("no expected result is generated from developer-test names");

        // The same group again in the same plan: the existing case, no duplicate.
        review = await plans.DeveloperReviewFollowUpAsync(review.PlanId, new DevReviewFollowUpRequest(review.Revision, group, ordinary.Id, target.Revision, "Lån med ekte database", null, "Manual"), "anna", null, default);
        (await plans.DraftAsync(ordinary.Id, default)).Cases.Count(c => c.Origin?.FindingKey == group).Should().Be(1);
        review.Groups.Single(g => g.Planned.GroupId == group).FollowUps.Should().ContainSingle();
    }

    [Fact]
    public async Task A_newer_source_version_asks_only_the_changed_group_for_a_new_review_and_keeps_the_decision()
    {
        await using var db = Context();
        var plans = Plans(db);
        var v1 = await SnapshotAsync(db, Loans());
        var review = await plans.CreateDeveloperReviewAsync(new CreateDevReviewPlanRequest(Project, v1, null, null), "anna", default);
        foreach (var g in review.Groups.ToList())
            review = await plans.DecideDeveloperReviewAsync(review.PlanId, new DevReviewDecisionRequest(review.Revision, g.Planned.GroupId, DevReviewStatus.NoFurtherTest, "Dekket av testene"), "anna", null, default);

        var v2 = await SnapshotAsync(db, Loans(extra: "Assert.True(true);"));
        var reviewed = await plans.DeveloperReviewAsync(review.PlanId, v2, default);
        var loans = reviewed.Groups.Single(g => g.Planned.DisplayName.Contains("Loan"));
        var members = reviewed.Groups.Single(g => g.Planned.DisplayName.Contains("Member"));
        loans.NeedsReassessment.Should().BeTrue("a test of the class changed");
        loans.Decision!.Status.Should().Be(DevReviewStatus.NoFurtherTest, "the earlier decision is kept, never overwritten");
        members.NeedsReassessment.Should().BeFalse("an unchanged group is not marked stale");
        loans.Current!.Questions.Should().Contain(q => q.Rule == "DEV-008", "the new always-true assertion is seen in the new version");
    }
}
