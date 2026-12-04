using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;
using P = BirkNext.Web.Services.PlanPreparePresentation;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// Planlegg og klargjør with the project's classification rules (2026-12-04): a rule for the case's specification document (and story) decides which
/// cases count as technical (hidden behind «Vis teknisk innhold»); rules off or no settings = exactly the earlier reasons; a person's own choice and
/// work still win.
/// </summary>
public sealed partial class ManualTestingPlanTests
{
    private static readonly CoverageUserStory AdapterStory = new() { Key = "a1", StoryId = "US1", Title = "User Story 1 - Continuous event stream processing", SpecificationPath = "HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md" };
    private static readonly CoverageUserStory MasterData = new() { Key = "s7", StoryId = "US7", Title = "User Story 7 - Maintain education master data", SpecificationPath = "SkoleService/specs/001-skoleservice/spec.md" };
    private static readonly CoverageUserStory Reports = new() { Key = "s1", StoryId = "US1", Title = "User Story 1 - Accept a valid report", SpecificationPath = "SkoleService/specs/001-skoleservice/spec.md" };

    private static ScenarioClassificationSettings Rules(bool enabled = true) => new()
    {
        Enabled = enabled,
        Rules =
        [
            new() { Id = "adapters", Pattern = "*Adapter/specs/*", Kind = ScenarioTestKind.Technical },
            new() { Id = "master-data", Pattern = "SkoleService/specs/001-skoleservice", Story = "US7", Kind = ScenarioTestKind.Technical },
            new() { Id = "translate", Pattern = "specs/001", Kind = ScenarioTestKind.Manual },
        ],
    };

    [Fact]
    public void Classification_rules_decide_which_plan_cases_are_technical_and_off_keeps_the_earlier_reasons()
    {
        var adapter = Case("h1", "Event is delivered", story: AdapterStory);
        var master = Case("s7", "Master data is stored", story: MasterData);
        var report = Case("s1", "A valid report is accepted", story: Reports);
        P.TechnicalReason(adapter, Rules()).Should().Contain("*Adapter/specs/*");
        P.TechnicalReason(master, Rules()).Should().Contain("US7");
        P.TechnicalReason(report, Rules()).Should().BeNull();
        foreach (var c in new[] { adapter, master, report })
        {
            P.TechnicalReason(c, Rules(enabled: false)).Should().Be(P.TechnicalReason(c), "rules off = the earlier reason");
            P.TechnicalReason(c, null).Should().Be(P.TechnicalReason(c));
        }
        // A manual rule wins over the word rule for its document (TechStory's words would make it technical).
        P.TechnicalReason(Case("t1", "Rename identifiers", story: TechStory), Rules()).Should().BeNull();
        P.TechnicalReason(Case("t1", "Rename identifiers", story: TechStory)).Should().NotBeNull();
        // A person's choice and work still win.
        P.TechnicalReason(adapter with { Review = TestCaseReviewState.Accepted }, Rules()).Should().BeNull();
    }

    [Fact]
    public void Classification_rules_hide_technical_cases_in_the_plan_list_and_count_them()
    {
        var plan = Plan(Case("h1", "Event is delivered", story: AdapterStory), Case("s7", "Master data is stored", story: MasterData), Case("s1", "A valid report is accepted", story: Reports));
        var (rows, hidden) = P.Rows(plan, showTechnical: false, rules: Rules());
        rows.SelectMany(r => r.Cases).Select(c => c.Source.ScenarioId).Should().Equal("s1");
        hidden.Should().Be(2);
        P.Rows(plan, showTechnical: false).HiddenTechnical.Should().Be(0, "without the rules nothing here is technical");
        P.MostlyTechnical(plan, Rules()).Should().BeTrue();
        P.MostlyTechnical(plan).Should().BeFalse();
    }

    [Fact]
    public void Classification_rules_respect_the_module_scope_in_the_plan()
    {
        var adapter = Case("h1", "Event is delivered", story: AdapterStory);
        P.TechnicalReason(adapter, Rules() with { Modules = ["SkoleService"] }).Should().BeNull("HendelseAdapter is outside the chosen modules: as before");
        P.TechnicalReason(adapter, Rules() with { Modules = ["HendelseAdapter"] }).Should().NotBeNull();
    }
}
