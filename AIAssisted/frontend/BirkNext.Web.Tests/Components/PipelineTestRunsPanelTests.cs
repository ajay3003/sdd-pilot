using BirkNext.PipelineReview;
using BirkNext.Web.Components;
using Bunit;
using FluentAssertions;

namespace BirkNext.Web.Tests.Components;

/// <summary>
/// 2026-12-14 (test-lead audit): Pipeline Review → Tests → «Which tests each pipeline runs». Runs / Built but not run / Not built or run as kit
/// tags, the opt-in, the results row, observations, the test steps table, the older-evidence note, and a stable open state (no flicker).
/// </summary>
public sealed class PipelineTestRunsPanelTests : BunitContext
{
    public PipelineTestRunsPanelTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private static PipelineTestRunSummary Aspire(bool risk = false) => new()
    {
        Pipeline = "Aspire/.pipeline/aspire-validation.yml", PipelineName = "aspire-validation", File = "Aspire/.pipeline/aspire-validation.yml",
        Runs = ["Aspire.Tests"], BuiltNotRun = risk ? [] : ["Aspire.E2ETests"], SolutionsBuilt = ["Aspire.slnx"], ResultsReporting = "Published",
        OptIns = [new("M2LB_RUN_E2E", "1", "Aspire.E2ETests", "Aspire/Aspire.E2ETests/ChainTests.cs", 31, false)],
        Steps = [new PipelineTestStepRun
        {
            Step = "Run tests", Command = "dotnet test", TargetKind = "Project", Targets = ["Aspire.Tests/Aspire.Tests.csproj"], TestProjects = ["Aspire.Tests"],
            ResultFormats = ["trx"], ResultsOption = "--report-trx", Results = "Published by «Publish test results»", ResultsPublished = true,
            Evidence = new() { File = "Aspire/.pipeline/aspire-validation.yml", Line = 72 },
        }],
        Observations = risk
            ? [new(PipelineTestObservationIds.ReporterMissing, PipelineTestObservationLevel.Attention, "Likely failure (exit code 5): Aspire.E2ETests has no TRX report extension", "«Run tests» asks for --report-trx …",
                new() { File = "Aspire/.pipeline/aspire-validation.yml", Line = 72 })]
            : [],
        Summary = "Builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).",
    };

    private static PipelineTestRunSummary Deploy => new() { Pipeline = "deploy.yml", PipelineName = "deploy", ResultsReporting = "No test step", Summary = "Runs no test step." };

    private IRenderedComponent<PipelineTestRunsPanel> Show(string? note = null, params PipelineTestRunSummary[] runs) =>
        Render<PipelineTestRunsPanel>(p => p.Add(x => x.Runs, runs).Add(x => x.Note, note));

    [Fact]
    public void A_pipeline_shows_what_it_runs_builds_without_running_and_the_opt_in()
    {
        var cut = Show(null, Aspire(), Deploy);
        var run = cut.Find("[data-testid=pr-test-run]");
        run.GetAttribute("data-pipeline").Should().Be("aspire-validation");
        run.HasAttribute("open").Should().BeTrue("a test project that is built but not run needs attention");
        cut.Find("[data-testid=pr-test-run-summary]").TextContent.Should().Be("Builds the Aspire solution and runs Aspire.Tests; Aspire.E2ETests is built but not run (opt-in M2LB_RUN_E2E=1).");
        cut.Find("[data-testid=pr-test-run-runs]").TextContent.Should().Contain("Aspire.Tests");
        cut.Find("[data-testid=pr-test-run-built-not-run]").TextContent.Should().Contain("Aspire.E2ETests").And.Contain("1 not run");
        cut.Find("[data-testid=pr-test-run-not-built]").TextContent.Should().Contain("None");
        var optIn = cut.Find("[data-testid=pr-test-run-opt-in]");
        optIn.GetAttribute("data-variable").Should().Be("M2LB_RUN_E2E");
        optIn.TextContent.Should().Contain("set M2LB_RUN_E2E=1").And.Contain("Not set here").And.Contain("ChainTests.cs:31");
        cut.Find("[data-testid=pr-test-run-results-row]").GetAttribute("data-status").Should().Be("Passed");
        cut.Find("[data-testid=pr-test-run-step]").TextContent.Should().Contain("Aspire.Tests/Aspire.Tests.csproj").And.Contain("Published by «Publish test results»");
        cut.Find("[data-testid=pr-test-runs-without]").TextContent.Should().Contain("deploy");
        cut.FindAll("[data-testid=pr-test-run]").Should().HaveCount(1, "a pipeline with no test step is listed once, not as an empty card");
    }

    [Fact]
    public void A_likely_failure_is_an_attention_row_with_where_it_is_written()
    {
        var cut = Show(null, Aspire(risk: true));
        cut.Find("[data-testid=pr-test-run-attention]").TextContent.Should().Contain("1 to check");
        var row = cut.Find("[data-testid=pr-test-run-observation]");
        row.GetAttribute("data-observation").Should().Be(PipelineTestObservationIds.ReporterMissing);
        row.GetAttribute("data-status").Should().Be("Warning");
        row.TextContent.Should().Contain("exit code 5").And.Contain("aspire-validation.yml:72").And.Contain("Attention");
    }

    [Fact]
    public void Older_evidence_says_so_and_no_pipelines_says_so()
    {
        Show(PipelineTestRunText.NeedsReanalysis).Find("[data-testid=pr-test-runs-note]").TextContent.Should().Contain("Analyze the archive again");
        Show(null, Deploy).Find("[data-testid=pr-test-runs-none]").TextContent.Should().Contain("No test step in any pipeline");
    }

    [Fact]
    public void The_open_state_is_kept_across_renders_and_follows_only_the_user()
    {
        var cut = Show(null, Aspire());
        cut.Render(p => p.Add(x => x.Runs, [Aspire()]));
        cut.Find("[data-testid=pr-test-run]").HasAttribute("open").Should().BeTrue("a re-render does not flip a pipeline closed");
        var quiet = Show(null, Aspire() with { BuiltNotRun = [], OptIns = [] });
        quiet.Find("[data-testid=pr-test-run]").HasAttribute("open").Should().BeFalse("nothing to check: closed by default");
    }

    [Fact]
    public void Every_status_and_label_has_a_tooltip()
    {
        var cut = Show(null, Aspire(risk: true), Deploy);
        cut.FindAll(".ui-check-row-status [title], .ui-check-row-label[title]").Should().NotBeEmpty();
        cut.FindAll(".ui-check-row-label").Should().OnlyContain(l => l.HasAttribute("title"));
        cut.FindAll("button").Should().BeEmpty("the section has no buttons, so nothing is disabled without a reason");
    }
}
