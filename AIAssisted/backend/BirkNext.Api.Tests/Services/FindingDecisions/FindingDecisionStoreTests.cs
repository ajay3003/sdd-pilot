using System.Reflection;
using BirkNext.Api.Controllers;
using BirkNext.Api.Data;
using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.FindingDecisions;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.FindingDecisions;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BirkNext.Api.Tests.Services.FindingDecisions;

/// <summary>
/// 2026-12-12 (accept / dismiss findings on Dependency Review and Pipeline Review): decisions are stored per tool + project + finding key with who
/// and when, on a temporary migrated database (TestPostgres refuses the real one). Covers deciding, undo, the required dismiss reason, carrying a
/// decision over to a new review when the finding is unchanged, re-opening it when its content (fingerprint) changed, per-project and per-tool
/// scoping, and that the write endpoints are POSTs with the same write policy as the reviews' other writes.
/// </summary>
public sealed class FindingDecisionStoreTests : IAsyncLifetime
{
    private readonly string _database = TestPostgres.TemporaryName("birknext_fd");
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 12, 9, 30, 0, TimeSpan.Zero));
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

    private static FindingDecisionRequest Dismiss(string key = "M2LB|major-automerge|#3", string fingerprint = "fp-1", string scope = "M2LB", string tool = FindingDecisionTools.DependencyReview,
        FindingDismissReason? reason = FindingDismissReason.AcceptedRisk, string? comment = "Major updates are merged by the platform team") =>
        new() { Tool = tool, Scope = scope, FindingKey = key, Fingerprint = fingerprint, Decision = FindingDecisionKind.Dismissed, Reason = reason, Comment = comment, Title = "Major updates would be automerged" };

    [Fact]
    public async Task A_dismissal_is_stored_with_reason_comment_who_and_when_and_listed_for_its_project()
    {
        await using (var db = Context())
        {
            var stored = await new FindingDecisionStore(db, _clock).DecideAsync(Dismiss(), "tester@birk.no");
            stored.Should().BeEquivalentTo(new FindingDecisionRecordView(FindingDecisionTools.DependencyReview, "m2lb", "M2LB|major-automerge|#3", "fp-1", FindingDecisionKind.Dismissed,
                FindingDismissReason.AcceptedRisk, "Major updates are merged by the platform team", "Major updates would be automerged", "tester@birk.no", _clock.Now));
        }
        await using (var db = Context())
        {
            var list = await new FindingDecisionStore(db, _clock).ListAsync(FindingDecisionTools.DependencyReview, " m2lb ");
            list.Should().ContainSingle().Which.DecidedBy.Should().Be("tester@birk.no");
            FindingDecisionRules.Evaluate(list[0], "fp-1").State.Should().Be(FindingDecisionState.Dismissed);
            FindingDecisionRules.Evaluate(list[0], "fp-1").CountsAsOpen.Should().BeFalse();
        }
    }

    [Fact]
    public async Task Accepting_keeps_the_finding_open_and_deciding_again_replaces_the_decision()
    {
        await using var db = Context();
        var store = new FindingDecisionStore(db, _clock);
        var accepted = await store.DecideAsync(Dismiss() with { Decision = FindingDecisionKind.Accepted, Reason = null, Comment = null }, "a");
        FindingDecisionRules.Evaluate(accepted, "fp-1").Should().Match<FindingDecisionView>(v => v.State == FindingDecisionState.Accepted && v.CountsAsOpen && !v.Stale);
        _clock.Now = _clock.Now.AddHours(1);
        await store.DecideAsync(Dismiss(reason: FindingDismissReason.FalsePositive), "b");
        var list = await store.ListAsync(FindingDecisionTools.DependencyReview, "M2LB");
        list.Should().ContainSingle();
        list[0].Should().Match<FindingDecisionRecordView>(d => d.Decision == FindingDecisionKind.Dismissed && d.Reason == FindingDismissReason.FalsePositive && d.DecidedBy == "b" && d.DecidedAt == _clock.Now);
    }

    [Fact]
    public async Task Undo_removes_the_decision_so_the_finding_is_open_again()
    {
        await using var db = Context();
        var store = new FindingDecisionStore(db, _clock);
        await store.DecideAsync(Dismiss(), "a");
        (await store.UndoAsync(new FindingDecisionUndoRequest(FindingDecisionTools.DependencyReview, "M2LB", "M2LB|major-automerge|#3"))).Should().BeTrue();
        var list = await store.ListAsync(FindingDecisionTools.DependencyReview, "M2LB");
        list.Should().BeEmpty();
        FindingDecisionRules.Evaluate(list.FirstOrDefault(), "fp-1").Should().Be(FindingDecisionView.None);
        (await store.UndoAsync(new FindingDecisionUndoRequest(FindingDecisionTools.DependencyReview, "M2LB", "M2LB|major-automerge|#3"))).Should().BeFalse();
    }

    [Fact]
    public async Task Dismissing_needs_a_reason_and_nothing_is_stored_without_one()
    {
        await using var db = Context();
        var store = new FindingDecisionStore(db, _clock);
        var act = () => store.DecideAsync(Dismiss(reason: null), "a");
        await act.Should().ThrowAsync<ArgumentException>().WithMessage("Choose why the finding is dismissed.");
        (await store.ListAsync(FindingDecisionTools.DependencyReview, "M2LB")).Should().BeEmpty();
        FindingDecisionRules.Validate(Dismiss() with { Decision = FindingDecisionKind.Accepted }).Should().Be("A reason is only given when dismissing.");
        FindingDecisionRules.Validate(Dismiss(comment: new string('x', FindingDecisionRules.MaxComment + 1))).Should().Contain("at most");
        FindingDecisionRules.Validate(Dismiss(scope: " ")).Should().Be("Choose a project first.");
        FindingDecisionRules.Validate(Dismiss(tool: "somewhere-else")).Should().Be("Unknown tool.");
    }

    [Fact]
    public async Task An_unchanged_finding_in_a_new_review_keeps_its_decision_and_a_changed_one_is_open_again_with_why()
    {
        await using var db = Context();
        var store = new FindingDecisionStore(db, _clock);
        await store.DecideAsync(Dismiss(fingerprint: FindingDecisionRules.Fingerprint(["Major updates would be automerged", "NeedsReview", "rule #3 automerges major"])), "tester@birk.no");
        var decision = (await store.ListAsync(FindingDecisionTools.DependencyReview, "M2LB")).Single();

        // The next review run produces the same finding with the same content → the decision carries over.
        var unchanged = FindingDecisionRules.Evaluate(decision, FindingDecisionRules.Fingerprint(["Major updates would be automerged", "NeedsReview", "rule #3 automerges major"]));
        unchanged.Should().Match<FindingDecisionView>(v => v.State == FindingDecisionState.Dismissed && !v.Stale);

        // A later import changed the rule: same key, other content → open again, and the page can say why.
        var changed = FindingDecisionRules.Evaluate(decision, FindingDecisionRules.Fingerprint(["Major updates would be automerged", "NeedsReview", "rule #3 automerges major and minor"]));
        changed.Should().Match<FindingDecisionView>(v => v.State == FindingDecisionState.Open && v.Stale && v.CountsAsOpen && v.Decision == decision);
        FindingDecisionRules.ChangedSince(decision).Should().Be("Changed since it was dismissed on 2026-12-12 09:30 UTC by tester@birk.no: the earlier decision no longer applies, so it is open again.");
    }

    [Fact]
    public async Task Decisions_are_scoped_per_project_and_per_tool()
    {
        await using var db = Context();
        var store = new FindingDecisionStore(db, _clock);
        await store.DecideAsync(Dismiss(scope: "M2LB"), "a");
        await store.DecideAsync(Dismiss(scope: "Other.App", reason: FindingDismissReason.NotRelevant), "b");
        await store.DecideAsync(Dismiss(tool: FindingDecisionTools.PipelineReview, key: "TestGatingGap-0123456789"), "c");

        (await store.ListAsync(FindingDecisionTools.DependencyReview, "m2lb")).Should().ContainSingle().Which.DecidedBy.Should().Be("a");
        (await store.ListAsync(FindingDecisionTools.DependencyReview, "other.app")).Should().ContainSingle().Which.Reason.Should().Be(FindingDismissReason.NotRelevant);
        (await store.ListAsync(FindingDecisionTools.PipelineReview, "M2LB")).Should().ContainSingle().Which.FindingKey.Should().Be("TestGatingGap-0123456789");
        (await store.ListAsync(FindingDecisionTools.DependencyReview, "M2LB.Common")).Should().BeEmpty();

        // Undo in one project leaves the other untouched.
        await store.UndoAsync(new FindingDecisionUndoRequest(FindingDecisionTools.DependencyReview, "Other.App", "M2LB|major-automerge|#3"));
        (await store.ListAsync(FindingDecisionTools.DependencyReview, "m2lb")).Should().ContainSingle();
    }

    [Fact]
    public async Task The_api_refuses_a_dismissal_without_a_reason_and_records_the_local_user_when_signed_out()
    {
        await using var db = Context();
        var controller = new FindingDecisionsController(new FindingDecisionStore(db, _clock)) { ControllerContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } };

        var refused = await controller.Decide(Dismiss(reason: null), CancellationToken.None);
        refused.Result.Should().BeOfType<BadRequestObjectResult>();

        var ok = (await controller.Decide(Dismiss(), CancellationToken.None)).Result.Should().BeOfType<OkObjectResult>().Subject;
        ((FindingDecisionRecordView)ok.Value!).DecidedBy.Should().Be("Local user (this PC)");

        var listed = (await controller.List(FindingDecisionTools.DependencyReview, "M2LB", CancellationToken.None)).Result.Should().BeOfType<OkObjectResult>().Subject;
        ((List<FindingDecisionRecordView>)listed.Value!).Should().ContainSingle();
        (await controller.List("unknown", "M2LB", CancellationToken.None)).Result.Should().BeOfType<BadRequestObjectResult>();

        (await controller.Undo(new FindingDecisionUndoRequest(FindingDecisionTools.DependencyReview, "M2LB", "M2LB|major-automerge|#3"), CancellationToken.None)).Should().BeOfType<NoContentResult>();
        (await controller.Undo(new FindingDecisionUndoRequest(FindingDecisionTools.DependencyReview, "M2LB", "M2LB|major-automerge|#3"), CancellationToken.None)).Should().BeOfType<NotFoundObjectResult>();
    }

    [Theory]
    [InlineData(nameof(FindingDecisionsController.Decide), "")]
    [InlineData(nameof(FindingDecisionsController.Undo), "undo")]
    public void Deciding_and_undoing_are_posts_with_the_same_write_policy_as_the_reviews_other_writes(string action, string route)
    {
        var method = typeof(FindingDecisionsController).GetMethod(action, BindingFlags.Public | BindingFlags.Instance)!;
        (method.GetCustomAttribute<HttpPostAttribute>()!.Template ?? "").Should().Be(route);
        method.GetCustomAttribute<HttpDeleteAttribute>().Should().BeNull();
        method.GetCustomAttributes<AuthorizeAttribute>().Should().ContainSingle(a => a.Policy == BirkNextPermissions.IntegrationConfigurationWritePolicy);
        method.GetCustomAttribute<AllowAnonymousAttribute>().Should().BeNull();
        // The same policy as Dependency Review's own writes (package information, rule-check attachments).
        typeof(DependencyReviewController).GetMethods().SelectMany(m => m.GetCustomAttributes<AuthorizeAttribute>()).Select(a => a.Policy).Distinct()
            .Should().Equal(BirkNextPermissions.IntegrationConfigurationWritePolicy);
        typeof(FindingDecisionsController).GetMethod(nameof(FindingDecisionsController.List))!.GetCustomAttributes<AuthorizeAttribute>().Should().BeEmpty("reading is open like the reviews themselves");
    }

    [Fact]
    public void The_filter_shows_open_and_accepted_by_default_and_dismissed_on_request()
    {
        FindingDecisionRules.Matches(FindingDecisionFilter.OpenAndAccepted, FindingDecisionState.Open).Should().BeTrue();
        FindingDecisionRules.Matches(FindingDecisionFilter.OpenAndAccepted, FindingDecisionState.Accepted).Should().BeTrue();
        FindingDecisionRules.Matches(FindingDecisionFilter.OpenAndAccepted, FindingDecisionState.Dismissed).Should().BeFalse();
        FindingDecisionRules.Matches(FindingDecisionFilter.Dismissed, FindingDecisionState.Dismissed).Should().BeTrue();
        FindingDecisionRules.Matches(FindingDecisionFilter.Open, FindingDecisionState.Accepted).Should().BeFalse();
        FindingDecisionRules.Matches(FindingDecisionFilter.All, FindingDecisionState.Dismissed).Should().BeTrue();
        FindingDecisionRules.Reasons.Select(FindingDecisionRules.ReasonLabel).Should().Equal("Accepted risk", "Not relevant", "False positive");
    }
}
