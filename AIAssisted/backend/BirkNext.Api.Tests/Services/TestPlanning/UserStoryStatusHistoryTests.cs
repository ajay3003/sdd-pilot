using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.ImplementationGaps;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.ManualReview;
using BirkNext.Api.Services.SourceAnalysis;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.Integrations;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-12 (Testoversikt «Brukerhistorier» → «Siden forrige import»): each import's story status is stored once and compared with the previous
/// import of the SAME application (the previous M2LB ZIP), on a temporary migrated database (TestPostgres refuses the real one). Covers the change
/// labels, the choice of the previous import (another application's import in between is never it), determinism (the second read writes nothing
/// and gives the same changes), the «—» reasons, and the story-key join Testoversikt relies on.
/// </summary>
public sealed class UserStoryStatusHistoryTests : IAsyncLifetime
{
    private const string Spec = "Frontend/specs/009-school-overview-page/spec.md";
    private const string SpecText = """
# Feature Specification: School attendance overview

## User Scenarios & Testing

### User Story 1 - See which reports have arrived for the month (Priority: P1)

**Acceptance Scenarios**:

1. **Given** a user with access to children, **When** the page opens, **Then** the list shows one row per child, sorted by name
2. **Given** a child with no report for the month, **When** the row is shown, **Then** the status is «Ikke mottatt»

### User Story 2 - Get the summary at a glance (Priority: P1)

**Acceptance Scenarios**:

1. **Given** children across units, **When** the page opens, **Then** the first card shows the number of children

### User Story 3 - Choose another reporting month (Priority: P2)

**Acceptance Scenarios**:

1. **Given** the page, **When** it opens, **Then** the month select lists six months
""";
    private const string NewStory = """

### User Story 6 - Print the overview (Priority: P3)

**Acceptance Scenarios**:

1. **Given** the overview, **When** the caseworker prints it, **Then** the printout shows every row of the list
""";
    private const string Tasks = """
## Phase 3: User Story 1 - See which reports have arrived for the month (Priority: P1)

- [X] T009 [US1] Report overview page
- [ ] T038 [P] [US1] Test that rows are sorted by name ignoring case

## Phase 4: User Story 2 - Summary at a glance (Priority: P1)

- [X] T013 [P] [US2] Add optional hint to KpiCard
- [ ] T039 [P] [US2] Test that the three cards do not change when a filter narrows the list

## Phase 5: User Story 3 - Choose another reporting month (Priority: P2)

- [X] T016 [P] [US3] FilterSelect
- [X] T017 [US3] Month select
""";

    private readonly string _database = TestPostgres.TemporaryName("birknext_ush");
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
    private AppDbContext Context() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(TestPostgres.Temporary(_database).ConnectionString).Options);

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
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
    }

    private static async Task Execute(string sql)
    {
        await using var connection = new NpgsqlConnection(TestPostgres.Admin().ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>What a project import stores: a Source Analysis snapshot of the archive (its name is the application's identity), the
    /// specification catalog and the extracted task lines — one hour after the previous import.</summary>
    private async Task<string> ImportAsync(AppDbContext db, string importId, string archive, string spec, string tasks, bool withSnapshot = true)
    {
        _clock.Now = _clock.Now.AddHours(1);
        Guid? snapshotId = null;
        if (withSnapshot)
        {
            var s = new IqrSourceSnapshot { Id = Guid.NewGuid(), IntegrationId = IqrSourceStore.SourceAnalysisOwner, Archive = new SourceArchive(archive, Guid.NewGuid().ToString("N") + new string('a', 32), 3), AnalyzedAt = _clock.Now };
            db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord { Id = s.Id, IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = s.AnalyzedAt, EvidenceJson = JsonSerializer.Serialize(s, new JsonSerializerOptions(JsonSerializerDefaults.Web)) });
            await db.SaveChangesAsync();
            snapshotId = s.Id;
        }
        await new SpecificationCatalogService(db, _clock).CaptureAsync(importId, "sha-" + importId, snapshotId, [new SpecificationCatalogService.Document(Spec, spec)], default);
        await new ImplementationGapService(db, new IqrSourceStore(db), new ManualReviewDecisionStore(db))
            .EvaluateDocumentsAsync(ImplementationGapService.ImportScope(importId), importId, [new(Spec, spec), new(Spec.Replace("spec.md", "tasks.md"), tasks)], [], snapshotId, default);
        return SpecificationCatalogService.ProjectKeyOf(importId);
    }

    private UserStoryStatusService Stories(AppDbContext db) => new(db, new SpecificationCatalogService(db, _clock), new ManualReviewDecisionStore(db), _clock);

    private UserStoryStatusHistory History(AppDbContext db) =>
        new(db, Stories(db), new SpecificationCatalogService(db, _clock), new SourceBaselineService(db, new IqrSourceStore(db)), _clock);

    private async Task<OverviewStoryComparison> CompareAsync(AppDbContext db, string projectKey) =>
        await History(db).CompareAsync(projectKey, await Stories(db).StatusAsync(projectKey, null, default), default);

    [Fact]
    public async Task A_new_import_of_the_same_application_shows_completed_new_and_unchanged_stories_against_the_previous_import()
    {
        await using var db = Context();
        var v1 = await ImportAsync(db, "m2lb-v1", "M2LB.zip", SpecText, Tasks);
        var first = await CompareAsync(db, v1);
        first.Available.Should().BeFalse();
        first.Reason.Should().Be("Første import av M2LB: ingenting å sammenligne med ennå.");
        first.Application.Should().Be("M2LB");
        (await db.UserStoryStatusRecords.CountAsync(r => r.ProjectKey == v1)).Should().Be(3, "the first import's status is stored when it is first computed");

        // Another application imported in between is never «the previous import» of M2LB.
        await ImportAsync(db, "other-v1", "Other.zip", SpecText, Tasks.Replace("- [ ] T038", "- [X] T038"));
        // The next M2LB ZIP: US1's last task is ticked, US2 is unchanged, and a new story US6 is added.
        var v2 = await ImportAsync(db, "m2lb-v2", "M2LB.zip", SpecText + NewStory, Tasks.Replace("- [ ] T038", "- [X] T038") + "\n## Phase 10: User Story 6 - Print the overview (Priority: P3)\n\n- [ ] T045 [US6] Print view\n");

        var second = await CompareAsync(db, v2);
        second.Available.Should().BeTrue(second.Reason);
        second.PreviousProjectKey.Should().Be(v1, "the previous import of the same application, not the other application's import in between");
        second.Changes.Select(c => (c.StoryId, c.Change)).Should().BeEquivalentTo(
            [("US1", StoryChangeKind.CompletedNow), ("US2", StoryChangeKind.Unchanged), ("US3", StoryChangeKind.Unchanged), ("US6", StoryChangeKind.New)]);
        var us1 = second.Changes.Single(c => c.StoryId == "US1");
        (us1.Before, us1.After, us1.CompletedBefore, us1.CompletedAfter).Should().Be((UserStoryTaskStatus.InProgress, UserStoryTaskStatus.TasksCompleted, 1, 2));

        // Deterministic and stored: a second read writes nothing and gives the same changes.
        var rows = await db.UserStoryStatusRecords.CountAsync();
        var again = await CompareAsync(db, v2);
        again.Changes.Should().BeEquivalentTo(second.Changes, o => o.WithStrictOrdering());
        (await db.UserStoryStatusRecords.CountAsync()).Should().Be(rows);
    }

    [Fact]
    public async Task The_previous_import_is_computed_and_stored_when_nobody_opened_it_and_regressed_and_removed_stories_are_named()
    {
        await using var db = Context();
        var v1 = await ImportAsync(db, "m2lb-r1", "M2LB.zip", SpecText, Tasks.Replace("- [ ] T038", "- [X] T038"));
        // Nobody opened Testoversikt for v1: no row is stored yet.
        (await db.UserStoryStatusRecords.CountAsync()).Should().Be(0);
        // v2 unticks US1's task and drops US3.
        var withoutUs3 = SpecText[..SpecText.IndexOf("### User Story 3", StringComparison.Ordinal)];
        var v2 = await ImportAsync(db, "m2lb-r2", "M2LB.zip", withoutUs3, Tasks[..Tasks.IndexOf("## Phase 5", StringComparison.Ordinal)]);

        var result = await CompareAsync(db, v2);
        result.Available.Should().BeTrue(result.Reason);
        result.Changes.Select(c => (c.StoryId, c.Change)).Should().BeEquivalentTo(
            [("US1", StoryChangeKind.Regressed), ("US2", StoryChangeKind.Unchanged), ("US3", StoryChangeKind.Removed)]);
        (await db.UserStoryStatusRecords.CountAsync(r => r.ProjectKey == v1)).Should().Be(3, "the previous import's status was computed from its own stored inputs and kept");
        result.Changes.Single(c => c.StoryId == "US3").After.Should().BeNull();
    }

    [Fact]
    public async Task Without_a_source_snapshot_or_task_lines_there_is_no_comparison_and_the_reason_is_said()
    {
        await using var db = Context();
        var noSource = await ImportAsync(db, "nosrc", "M2LB.zip", SpecText, Tasks, withSnapshot: false);
        var result = await CompareAsync(db, noSource);
        result.Available.Should().BeFalse();
        result.Reason.Should().Contain("ingen kildeanalyse");
        result.Changes.Should().BeEmpty();

        await new SpecificationCatalogService(db, _clock).CaptureAsync("notasks", "sha", null, [new SpecificationCatalogService.Document(Spec, SpecText)], default);
        var noTasks = await CompareAsync(db, "import:notasks");
        noTasks.Available.Should().BeFalse();
        noTasks.Reason.Should().Contain("tasks.md");
        (await db.UserStoryStatusRecords.CountAsync(r => r.ProjectKey == "import:notasks")).Should().Be(0, "an unknown status is never stored as a status");
    }

    [Fact]
    public async Task The_story_key_of_the_status_is_the_story_key_of_the_scenarios_Testoversikt_joins_on()
    {
        await using var db = Context();
        var key = await ImportAsync(db, "join", "M2LB.zip", SpecText, Tasks);
        var status = await Stories(db).StatusAsync(key, null, default);
        var stored = (await new SpecificationCatalogService(db, _clock).EvidenceAsync(null, key, default))!.Value.Evidence;
        // The same reader Testoversikt's scenarios come from (TestPlanSuggestionService.OverviewAsync → FromSpecification).
        var scenarioStories = stored.SelectMany(s => TestScenarioDiscoveryEngine.FromSpecification(key, s.Evidence).Candidates)
            .Select(c => c.Story?.Key).OfType<string>().Distinct().ToList();
        scenarioStories.Should().NotBeEmpty();
        status.Stories.Select(s => s.StoryKey).Should().BeEquivalentTo(scenarioStories, "OverviewStoryStatus.StoryKey equals OverviewScenario.StoryKey");
        status.Stories.Select(s => s.StoryKey).Should().OnlyContain(k => k.StartsWith(Spec + "#"));
    }

    [Theory]
    [InlineData(null, null, UserStoryTaskStatus.InProgress, 1, StoryChangeKind.New)]
    [InlineData(UserStoryTaskStatus.InProgress, 1, null, null, StoryChangeKind.Removed)]
    [InlineData(UserStoryTaskStatus.InProgress, 1, UserStoryTaskStatus.TasksCompleted, 2, StoryChangeKind.CompletedNow)]
    [InlineData(UserStoryTaskStatus.TasksCompleted, 2, UserStoryTaskStatus.InProgress, 1, StoryChangeKind.Regressed)]
    [InlineData(UserStoryTaskStatus.InProgress, 2, UserStoryTaskStatus.InProgress, 1, StoryChangeKind.Regressed)]
    [InlineData(UserStoryTaskStatus.NotStarted, 0, UserStoryTaskStatus.InProgress, 1, StoryChangeKind.Progressing)]
    [InlineData(UserStoryTaskStatus.InProgress, 1, UserStoryTaskStatus.InProgress, 1, StoryChangeKind.Unchanged)]
    [InlineData(UserStoryTaskStatus.TasksCompleted, 2, UserStoryTaskStatus.TasksCompleted, 3, StoryChangeKind.Progressing)]
    public void A_change_is_decided_from_the_two_stored_statuses_only(UserStoryTaskStatus? before, int? doneBefore, UserStoryTaskStatus? after, int? doneAfter, StoryChangeKind expected) =>
        StoryChangeText.Of(before, doneBefore, after, doneAfter).Should().Be(expected);

    [Fact]
    public void Compare_is_stable_by_specification_and_story()
    {
        UserStoryStatusRecord R(string story, string status, int done) => new() { StoryKey = $"{Spec}#{story}", StoryId = story, SpecificationPath = Spec, Status = status, Completed = done, Eligible = 2 };
        var changes = UserStoryStatusHistory.Compare([R("US2", "InProgress", 1), R("US1", "InProgress", 1)], [R("US3", "NotStarted", 0), R("US1", "TasksCompleted", 2)]);
        changes.Select(c => c.StoryId).Should().Equal("US1", "US2", "US3");
        changes.Select(c => StoryChangeText.Label(c.Change)).Should().Equal("Fullført nå", "Fjernet", "Ny");
    }
}
