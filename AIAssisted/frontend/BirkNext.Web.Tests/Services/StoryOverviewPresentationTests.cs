using BirkNext.TestPlanning;
using BirkNext.Web.Components.ManualTesting;
using BirkNext.Web.Services;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using O = BirkNext.Web.Services.ManualTestingOverviewPresentation;
using S = BirkNext.Web.Services.StoryOverviewPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-12 (user decision): «Brukerhistorier» on Testoversikt — one row per spec user story with its task status, scenarios, test cases, the
/// latest results of the current round, the change since the previous import and the next step; Manual Testing's and Technical Testing's part of
/// the same stories; «—» for what is not available; the closing «Uten brukerhistorie» row for ADO-named seeded testplans.
/// </summary>
public sealed class StoryOverviewPresentationTests : BunitContext
{
    private const string Spec = "Frontend/specs/009-school-overview-page/spec.md";
    private static readonly Guid Manual = Guid.NewGuid(), Seeded = Guid.NewGuid(), Technical = Guid.NewGuid();
    private static string K(string story) => $"{Spec}#{story}";

    private static OverviewScenario Sc(string id, string story, string title) => new(id, K(story), story, title, 1, "P1", "Scenario " + id);

    private static OverviewCase Case(Guid plan, string id, string? identity, ScenarioExecutionStatus? result, string? storyKey = null, string planName = "Testplan") => new()
    {
        PlanId = plan, PlanName = planName, CaseId = id, Title = id, SpecificationPath = identity is null ? null : Spec, Module = "Frontend",
        ScenarioIdentity = identity, StoryKey = storyKey, Execution = result,
    };

    private static OverviewStoryChange Change(string story, StoryChangeKind kind) =>
        new(K(story), story, "Story " + story, Spec, kind, null, null, null, null, null);

    /// <summary>009 after the next import: US1 completed now (one case passed, one failed), US2 in progress and tested, US3 technical only and
    /// completed, US4 without scenarios, US6 new with a hand-written case, US5 removed; a seeded ADO-named testplan without a spec story.</summary>
    private static ManualTestingOverview Full(bool storiesAvailable = true, bool compared = true) => new()
    {
        ProjectKey = "p", ScenariosAvailable = true, StoryStatusAvailable = storiesAvailable,
        Specifications = [new(Spec, "Frontend", "009-school-overview-page",
            [Sc("s1a", "US1", "Reports"), Sc("s1b", "US1", "Reports"), Sc("s2a", "US2", "Summary"), Sc("s3a", "US3", "Month"), Sc("s6a", "US6", "Print"),
             new("fr-1", null, null, null, null, null, "FR-001", RequirementOnly: true)])],
        Stories =
        [
            new(K("US1"), "US1", "Reports", Spec, "Frontend", UserStoryTaskStatus.TasksCompleted, 6, 6, 0),
            new(K("US2"), "US2", "Summary", Spec, "Frontend", UserStoryTaskStatus.InProgress, 3, 4, 1),
            new(K("US3"), "US3", "Month", Spec, "Frontend", UserStoryTaskStatus.TasksCompleted, 3, 3, 0),
            new(K("US4"), "US4", "Find a child", Spec, "Frontend", UserStoryTaskStatus.NotStarted, 0, 2, 2),
            new(K("US6"), "US6", "Print", Spec, "Frontend", UserStoryTaskStatus.NotStarted, 0, 1, 1),
        ],
        MethodDecisions = [new(Spec, "c-s3a", "s3a", ScenarioTestKind.Technical, "tester", DateTimeOffset.UtcNow)],
        Plans =
        [
            new(Manual, "Sprint 12", 4, 0, 4, 0, ["Frontend"], DateTimeOffset.UtcNow),
            new(Seeded, "US 52881 – kodemappinger", 1, 0, 1, 0, ["Frontend"], DateTimeOffset.UtcNow) { Seeded = true },
            new(Technical, "Teknisk", 1, 0, 1, 0, ["Frontend"], DateTimeOffset.UtcNow) { Kind = ScenarioTestKind.Technical },
        ],
        Cases =
        [
            Case(Manual, "c1", "s1a", ScenarioExecutionStatus.Passed, storyKey: K("US1")), Case(Manual, "c2", "s1b", ScenarioExecutionStatus.Failed),
            Case(Manual, "c3", "s2a", ScenarioExecutionStatus.Passed),
            // A hand-written case linked to US6's scenario: its story is found through the specification.
            new() { PlanId = Manual, PlanName = "Sprint 12", CaseId = "c4", Title = "Print", Module = "Frontend", AlsoCovers = [new(Spec, "s6a")] },
            // A seeded testplan named after an ADO item: its story label is not a spec story.
            new() { PlanId = Seeded, PlanName = "US 52881 – kodemappinger", CaseId = "k1", Title = "Kodemapping", Module = "Frontend", StoryKey = "US 52881", StoryId = "US 52881", Execution = ScenarioExecutionStatus.Passed },
            Case(Technical, "t1", "s3a", ScenarioExecutionStatus.Passed),
        ],
        StoryChanges = compared
            ? new OverviewStoryComparison { Available = true, Application = "M2LB", ImportedAt = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero),
                Changes = [Change("US1", StoryChangeKind.CompletedNow), Change("US2", StoryChangeKind.Unchanged), Change("US3", StoryChangeKind.Unchanged),
                    Change("US4", StoryChangeKind.Unchanged), Change("US5", StoryChangeKind.Removed), Change("US6", StoryChangeKind.New)] }
            : new OverviewStoryComparison { Available = false, Reason = "Første import av M2LB: ingenting å sammenligne med ennå." },
    };

    /// <summary>2026-12-14 (missing things 3.3): results «fra testflyt» are labelled with the source (testflyt, step, run) in the report's words, and the
    /// counts stay exactly the same — the label never makes a row greener than its cases.</summary>
    [Fact]
    public void Results_from_a_testflyt_are_labelled_with_the_flow_and_run_in_the_reports_words_and_the_counts_do_not_change()
    {
        const string basis = "Fra testflyt «Barneprofil», steg 2, kjøring headless-e2e.trx (15.12.2026 03:00)";
        var plain = Full();
        var flowed = plain with
        {
            Cases = [.. plain.Cases.Select(c => c.CaseId switch
            {
                "c1" => c with { ExecutedOrigin = ScenarioResultOrigin.Testflow, ExecutedBasis = basis },
                "c2" => c with { ExecutedOrigin = ScenarioResultOrigin.Testflow, ExecutedBasis = basis.Replace("steg 2", "steg 3") },
                "c3" => c with { ExecutedOrigin = ScenarioResultOrigin.Manual },
                _ => c,
            })],
        };

        var before = ManualRows(plain).Single(r => r.StoryId == "US1");
        var us1 = ManualRows(flowed).Single(r => r.StoryId == "US1");
        us1.Results.Should().Be(before.Results, "the label only says where a result came from");
        us1.Tone.Should().Be(before.Tone);
        us1.FromTestflow.Should().Equal($"c1: fra testflyt · {basis}", $"c2: fra testflyt · {basis.Replace("steg 2", "steg 3")}");
        ManualRows(flowed).Single(r => r.StoryId == "US2").FromTestflow.Should().BeEmpty("a manual result is not «fra testflyt»");
        before.FromTestflow.Should().BeEmpty();

        var registration = PlanReportBuilder.Registration(new ScenarioExecutionEvent(Guid.NewGuid(), ScenarioExecutionStatus.Passed, null, null, "Headless E2E (testflyt)",
            DateTimeOffset.UtcNow, Origin: ScenarioResultOrigin.Testflow, Basis: basis));
        us1.FromTestflow[0].Should().EndWith(registration, "the same words as the report's «Registrering»");

        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<StoryStatusSection>(p => p.Add(x => x.Rows, ManualRows(flowed)).Add(x => x.Board, S.Board.Manual).Add(x => x.ProjectKey, "p"));
        var tag = cut.FindAll("[data-testid=sto-row]").Single(r => r.GetAttribute("data-story") == "US1").QuerySelector("[data-testid=sto-testflow]")!;
        tag.TextContent.Trim().Should().Be("2 fra testflyt");
        tag.GetAttribute("title").Should().Contain("Barneprofil").And.Contain("kjøring headless-e2e.trx");
        cut.FindAll("[data-testid=sto-row]").Single(r => r.GetAttribute("data-story") == "US2").QuerySelector("[data-testid=sto-testflow]").Should().BeNull();
    }

    [Fact]
    public void A_testflyt_result_that_is_not_run_is_not_labelled()
    {
        S.TestflowResults([new OverviewCase { CaseId = "x", Title = "X", ExecutedOrigin = ScenarioResultOrigin.Testflow, Execution = ScenarioExecutionStatus.NotRun }])
            .Should().BeEmpty();
    }

    private static IReadOnlyList<S.Row> ManualRows(ManualTestingOverview full) => S.Rows(full, O.ForManual(full), O.Scope.Project, S.Board.Manual);
    private static IReadOnlyList<S.Row> TechnicalRows(ManualTestingOverview full) => S.Rows(full, TechnicalTestingDashboard.ForTechnical(full), O.Scope.Project, S.Board.Technical);

    [Fact]
    public void Manual_rows_aggregate_status_scenarios_cases_and_results_per_story_most_urgent_first_with_the_closing_row()
    {
        var rows = ManualRows(Full());
        rows.Select(r => r.StoryId ?? r.Title).Should().Equal(["US1", "US2", "US6", "US4", "US5", "Uten brukerhistorie"],
            "red, amber, then neutral by change (new, unchanged, removed); US3 is technical only; the closing row last");

        var us1 = rows[0];
        (us1.Status, us1.Scenarios, us1.WithCase, us1.Results, us1.Change, us1.Tone).Should().Be(
            (UserStoryTaskStatus.TasksCompleted, 2, 2, new S.Results(1, 1, 0, 0), StoryChangeKind.CompletedNow, S.Tone.Red));
        us1.NextText.Should().Be("Følg opp 1 feilet");
        us1.Cases.Select(c => c.CaseId).Should().Equal("c1", "c2");

        rows[1].Tone.Should().Be(S.Tone.Amber, "tested while the implementation is still in progress");
        var us6 = rows[2];
        (us6.Scenarios, us6.WithCase, us6.Results, us6.Change, us6.Tone).Should().Be((1, 1, new S.Results(0, 0, 0, 1), StoryChangeKind.New, S.Tone.Neutral),
            "the hand-written case covers US6 through the specification; the requirement FR-001 is not a scenario");
        rows[3].Results.Should().BeNull("no case: «—», never 0");
        S.Figure(rows[3].Results?.Passed).Should().Be("—");
        rows[4].Change.Should().Be(StoryChangeKind.Removed);

        var closing = rows[^1];
        closing.WithoutStory.Should().BeTrue();
        closing.PlanNames.Should().Equal("US 52881 – kodemappinger");
        closing.Results.Should().Be(new S.Results(1, 0, 0, 0));
    }

    [Fact]
    public void Technical_rows_are_the_technical_part_and_a_completed_story_with_every_case_passed_is_green()
    {
        var rows = TechnicalRows(Full());
        rows.Select(r => r.StoryId).Should().Equal("US3");
        (rows[0].Scenarios, rows[0].WithCase, rows[0].Results, rows[0].Tone, rows[0].NextText).Should().Be((1, 1, new S.Results(1, 0, 0, 0), S.Tone.Green, "Ferdig testet"));
    }

    [Theory]
    [InlineData(UserStoryTaskStatus.TasksCompleted, 1, 1, 0, 0, S.Tone.Red)]
    [InlineData(UserStoryTaskStatus.TasksCompleted, 0, 0, 0, 2, S.Tone.Neutral)]
    [InlineData(UserStoryTaskStatus.TasksCompleted, 2, 0, 0, 0, S.Tone.Green)]
    [InlineData(UserStoryTaskStatus.TasksCompleted, 1, 0, 0, 1, S.Tone.Amber)]
    [InlineData(UserStoryTaskStatus.InProgress, 1, 0, 0, 0, S.Tone.Amber)]
    [InlineData(UserStoryTaskStatus.InProgress, 0, 0, 0, 3, S.Tone.Neutral)]
    [InlineData(UserStoryTaskStatus.Unknown, 0, 2, 0, 0, S.Tone.Neutral)]
    public void The_verdict_follows_the_agreed_rules(UserStoryTaskStatus status, int passed, int failed, int blocked, int notRun, S.Tone expected) =>
        S.ToneOf(status, new S.Results(passed, failed, blocked, notRun)).Should().Be(expected);

    [Fact]
    // 2026-12-13 (status honesty, user: «nothing run → grey, not red»): red «Må følges opp» is only for a real failure; a completed story with
    // nothing run is grey «Ikke vurdert» (it still offers «Test nå» and stays in the «Må følges opp» filter).
    public void A_completed_story_without_any_case_is_not_assessed_and_an_unavailable_status_is_neutral_and_shown_as_a_dash()
    {
        S.ToneOf(UserStoryTaskStatus.TasksCompleted, null).Should().Be(S.Tone.Neutral, "no test has run, and nothing failed");
        S.ToneOf(UserStoryTaskStatus.TasksCompleted, null, uncovered: 1).Should().Be(S.Tone.Neutral, "a scenario without a test case has not run either");
        S.ToneLabel(S.ToneOf(UserStoryTaskStatus.TasksCompleted, null)).Should().Be("Ikke vurdert");
        var rows = ManualRows(Full(storiesAvailable: false));
        rows.Where(r => !r.WithoutStory).Should().OnlyContain(r => r.Status == null && r.Tone == S.Tone.Neutral);
        S.StatusLabel(null).Should().Be("—");
    }

    [Fact]
    public void Change_labels_the_filter_and_the_banner()
    {
        new[] { StoryChangeKind.CompletedNow, StoryChangeKind.New, StoryChangeKind.Progressing, StoryChangeKind.Regressed, StoryChangeKind.Unchanged, StoryChangeKind.Removed }
            .Select(StoryChangeText.Label).Should().Equal("Fullført nå", "Ny", "Pågår videre", "Tilbakegang", "Uendret", "Fjernet");
        var full = Full();
        var rows = ManualRows(full);
        S.OnlyChanged(rows).Select(r => r.StoryId).Should().Equal("US1", "US6", "US5");
        var banner = S.BannerOf(full.StoryChanges, rows, "M2LB")!;
        (banner.CompletedNow, banner.New, banner.Regressed, banner.Scenarios, banner.Uncovered).Should().Be((1, 1, 0, 3, 0));
        banner.Text.Should().StartWith("M2LB (import 19.12): 1 brukerhistorie fullført siden forrige versjon · 1 ny · 0 tilbakegang. 0 av 3 scenarioer i dem har ikke testtilfelle ennå.");

        var first = Full(compared: false);
        S.BannerOf(first.StoryChanges, ManualRows(first), "M2LB").Should().BeNull();
        ManualRows(first).Should().OnlyContain(r => r.Change == null, "no previous import: «—»");
        S.NoComparisonReason(first.StoryChanges).Should().Be("Første import av M2LB: ingenting å sammenligne med ennå.");
    }

    [Fact]
    public void A_story_without_a_case_offers_Test_na_and_the_join_key_ignores_how_the_path_is_written()
    {
        var full = Full() with { Cases = [] };
        var us2 = ManualRows(full).Single(r => r.StoryId == "US2");
        (us2.Next, us2.NextText, us2.Uncovered).Should().BeEquivalentTo((S.NextKind.Prepare, "Klargjør 1 scenario uten testtilfelle", new[] { "s2a" }));
        S.StoryJoinKey(@"Frontend\Specs\009-School-Overview-Page\spec.md#US1").Should().Be(S.StoryJoinKey(K("US1")));
    }

    [Fact]
    public void The_section_renders_the_rows_with_dashes_the_banner_the_filter_and_pages()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var full = Full();
        var rows = ManualRows(full);
        var cut = Render<StoryStatusSection>(p => p.Add(x => x.Rows, rows).Add(x => x.Comparison, full.StoryChanges).Add(x => x.ProjectKey, "p").Add(x => x.ProjectName, "M2LB"));
        cut.Find("[data-testid=sto-banner]").GetAttribute("data-completed").Should().Be("1");
        cut.FindAll("[data-testid=sto-row]").Should().HaveCount(6);
        var us1 = cut.Find("[data-testid=sto-row][data-story=US1]");
        us1.GetAttribute("data-tone").Should().Be("Red");
        us1.QuerySelector("[data-testid=sto-change]")!.TextContent.Trim().Should().Be("Fullført nå");
        // 2026-12-13: the figures are the results bar (kit StatusBar); the cell keeps them as data, the bar reads them, «—» stays «—».
        us1.QuerySelector("[data-testid=sto-results]")!.GetAttribute("data-failed").Should().Be("1");
        us1.QuerySelector("[data-testid=sto-bar] .ui-statusbar-track")!.GetAttribute("aria-label").Should().Be("Bestått 1 · Feilet 1 · Blokkert 0 · Ikke kjørt 0 · Uten testtilfelle 0 av 2 scenarioer");
        cut.Find("[data-testid=sto-row][data-story=US4] [data-testid=sto-results]").GetAttribute("data-passed").Should().Be("—");
        cut.Find("[data-testid=sto-row][data-story=US4] [data-testid=sto-results]").TextContent.Trim().Should().Be("—");
        cut.Find("[data-testid=sto-row][data-without-story] [data-testid=sto-plans]").TextContent.Should().Be("US 52881 – kodemappinger");

        cut.Find("[data-testid=sto-only-changed]").Click();
        cut.FindAll("[data-testid=sto-row]").Select(r => r.GetAttribute("data-story")).Should().Equal("US1", "US6", "US5");

        // A long list is paged with the kit's Pagination.
        var many = Enumerable.Range(1, 20).Select(i => rows[0] with { Key = "k" + i, StoryId = "US" + i }).ToList();
        var paged = Render<StoryStatusSection>(p => p.Add(x => x.Rows, many).Add(x => x.ProjectKey, "p"));
        paged.FindAll("[data-testid=sto-row]").Should().HaveCount(StoryStatusSection.PageSize);
        paged.Find("[data-testid=sto-only-changed]").HasAttribute("disabled").Should().BeTrue("no comparison: the filter says why it is off");
    }

    [Fact]
    public void A_row_opens_its_cases_in_Testplaner()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<StoryStatusSection>(p => p.Add(x => x.Rows, ManualRows(Full())).Add(x => x.ProjectKey, "p"));
        cut.Find("[data-testid=sto-row][data-story=US1] [data-testid=sto-open]").Click();
        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith($"manual-testing/plan?draft={Manual}&cases=1"));
    }
}
