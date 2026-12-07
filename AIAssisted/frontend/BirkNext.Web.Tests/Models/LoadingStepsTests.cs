using BirkNext.Web.Components;
using BirkNext.Web.Models;
using FluentAssertions;

namespace BirkNext.Web.Tests.Models;

/// <summary>2026-12-07 (user: «Laster scenarioer take 1 minute … show some steps, what it's doing»): a page load lists the steps it actually ran.</summary>
public sealed class LoadingStepsTests
{
    [Fact]
    public async Task Steps_are_listed_as_the_load_reaches_them_and_starting_one_finishes_the_one_before()
    {
        var changes = 0;
        var steps = new LoadingSteps(() => changes++);
        steps.Stages.Should().BeEmpty("nothing is listed before the load reaches it — never a guessed plan");

        steps.Start("project", "Henter prosjektet", "Reading the project");
        steps.Running.Should().Be("Henter prosjektet");
        steps.Start("plans", "Henter testplanene");
        steps.Stages.Select(s => (s.Key, s.State)).Should().Equal(("project", ReviewStageState.Done), ("plans", ReviewStageState.Running));
        steps.Stages[0].Duration.Should().NotBeNull();

        var count = await steps.RunAsync("count", "Teller", null, () => Task.FromResult(3), n => $"{n} scenarioer");
        count.Should().Be(3);
        steps.Stages.Last().Should().Match<ReviewStage>(s => s.State == ReviewStageState.Done && s.Detail == "3 scenarioer");

        steps.Done();
        steps.Stages.Should().OnlyContain(s => s.State == ReviewStageState.Done);
        changes.Should().BeGreaterThan(3);
    }

    [Fact]
    public async Task Parallel_reads_run_alongside_and_a_failure_is_shown_as_failed()
    {
        var steps = new LoadingSteps(norwegian: false);
        var slow = new TaskCompletionSource<int>();
        var a = steps.Alongside("a", "A no", "A en", slow.Task);
        var b = steps.Alongside("b", "B no", "B en", Task.FromException<int>(new InvalidOperationException("x")));
        steps.Stages.Single(s => s.Key == "a").State.Should().Be(ReviewStageState.Running, "a parallel read does not finish the other");
        steps.Stages.Single(s => s.Key == "a").Label.Should().Be("A en", "the explorers are English");
        await FluentActions.Awaiting(() => b).Should().ThrowAsync<InvalidOperationException>();
        steps.Stages.Single(s => s.Key == "b").State.Should().Be(ReviewStageState.Failed);
        slow.SetResult(1);
        await a;
        steps.Stages.Single(s => s.Key == "a").State.Should().Be(ReviewStageState.Done);
    }

    [Fact]
    public void The_step_list_speaks_Norwegian_in_Manual_and_Technical_Testing()
    {
        var done = new ReviewStage("k", "Henter", ReviewStageState.Done, Detail: "12 testplaner");
        ReviewStageList.Text(done, "pågår …", norwegian: true).Should().Be("ferdig · 12 testplaner");
        ReviewStageList.Text(done with { State = ReviewStageState.Pending }, "pågår …", norwegian: true).Should().Be("venter");
        ReviewStageList.Text(done with { State = ReviewStageState.Running }, "pågår …", norwegian: true).Should().Be("pågår …");
        ReviewStageList.Text(done).Should().Be("done · 12 testplaner", "English stays the default elsewhere");
    }

    [Fact]
    public async Task A_shared_service_reports_into_the_steps_of_the_load_that_called_it()
    {
        var mine = new LoadingSteps();
        LoadingSteps.Current = mine;
        await Task.Run(() => LoadingSteps.Current?.Start("svc", "Fra tjenesten"));
        mine.Stages.Should().ContainSingle(s => s.Key == "svc");
        LoadingSteps.Current = null;
    }
}
