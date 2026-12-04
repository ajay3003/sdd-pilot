using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Finn og forstå's counts and filters with the project's classification rules (2026-12-04) — the shared engine the page and the server both run
/// (Items → Enrich → Apply/CountsOf): rules on move whole documents and stories; rules off (and no settings) = exactly the earlier figures; a tester's
/// Manuell/Teknisk/Begge choice always wins; the requirement filter follows the same rules.
/// </summary>
public sealed class ScenarioClassificationCountTests
{
    private const string Skole = "SkoleService/specs/001-skoleservice/spec.md", Adapter = "HendelseAdapter/specs/001-birk-hendelse-adapter/spec.md";

    private static DiscoveredScenario Scenario(string id, string path, string story, string title, string expected = "Then the caseworker sees it") => new()
    {
        CandidateId = id, ProjectKey = "library", CapabilityId = ScenarioOwnership.Specification, CanonicalKey = $"scenario:{story}-{id}", Title = title, Purpose = title,
        ExpectedBehaviour = expected, SourceIdentity = "sid-" + id,
        Story = new CoverageUserStory { Key = path + "#" + story, StoryId = story, Title = "Story " + story, SpecificationPath = path },
    };

    private static readonly List<DiscoveredScenario> Candidates =
    [
        Scenario("a", Skole, "US1", "Report accepted"), Scenario("b", Skole, "US1", "Report rejected"), Scenario("c", Skole, "US7", "Master data stored"),
        Scenario("d", Adapter, "US1", "Event delivered"), Scenario("e", Adapter, "US2", "Child resolved"),
        Scenario("f", Skole, "US2", "Developers rename identifiers to English", "Then the build passes"),
    ];

    private static ScenarioClassificationSettings Rules(bool enabled = true) => new()
    {
        Enabled = enabled,
        Rules =
        [
            new() { Id = "adapters", Pattern = "*Adapter/specs/*", Kind = ScenarioTestKind.Technical },
            new() { Id = "master-data", Pattern = "SkoleService/specs/001-skoleservice", Story = "US7", Kind = ScenarioTestKind.Technical },
        ],
    };

    private static S.Counts Count(ScenarioClassificationSettings? settings, Dictionary<string, ScenarioTestKind?>? decisions = null, S.Filter? filter = null)
    {
        var items = S.Items(Candidates, new Dictionary<string, S.Prepared>());
        items = S.Enrich(items, new S.Enrichment { Classification = settings, KindDecisionsByIdentity = decisions ?? [], KindSpecificationPath = Skole });
        return S.CountsOf(items, filter ?? new S.Filter());
    }

    [Fact]
    public void Rules_on_move_documents_and_stories_out_of_the_manual_view()
    {
        var counts = Count(Rules());
        counts.ViewManual.Should().Be(2, "a, b (US7, the adapter and the word-rule scenario are technical)");
        counts.ViewTechnical.Should().Be(4);
        counts.Shown.Should().Be(2, "the default list is the manual view");
        counts.HiddenTechnical.Should().Be(4);
    }

    [Fact]
    public void Rules_off_and_no_settings_give_exactly_the_earlier_figures()
    {
        var before = Count(null);
        before.ViewManual.Should().Be(5, "only the word rule (f) was technical before");
        Count(Rules(enabled: false)).Should().BeEquivalentTo(before);
        Count(ScenarioClassificationSettings.Off()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public void A_testers_choice_wins_over_the_rules()
    {
        var counts = Count(Rules(), new() { ["sid-c"] = ScenarioTestKind.Manual });
        counts.ViewManual.Should().Be(3, "US7's scenario was chosen Manuell by a tester");
        var items = S.Enrich(S.Items(Candidates, new Dictionary<string, S.Prepared>()),
            new S.Enrichment { Classification = Rules(), KindDecisionsByIdentity = new() { ["sid-c"] = ScenarioTestKind.Manual }, KindSpecificationPath = Skole });
        var c = items.Single(i => i.Id == "c");
        c.Relevance.Should().Be(S.Relevance.Manual);
        c.Suggested.Should().Be(S.Relevance.Technical, "the rule's suggestion is kept beside the choice");
        S.SuggestionReason(c).Should().Contain("US7");
    }

    [Fact]
    public void The_technical_filter_and_the_reason_follow_the_rules()
    {
        var shown = S.Apply(S.Enrich(S.Items(Candidates, new Dictionary<string, S.Prepared>()), new S.Enrichment { Classification = Rules() }), new S.Filter(Technical: true, OnlyTechnical: true)).Shown;
        shown.Select(i => i.Id).Should().BeEquivalentTo(["c", "d", "e", "f"]);
        shown.Single(i => i.Id == "d").Classification!.Layer.Should().Be(ClassificationLayer.Rule);
        shown.Single(i => i.Id == "f").Classification!.Layer.Should().Be(ClassificationLayer.Words);
    }

    [Fact]
    public void Technical_Testing_names_a_rule_decision_as_a_rule_and_a_persons_choice_as_a_persons()
    {
        var decisions = TechnicalTestingDashboard.Decisions(
        [
            new OverviewMethodDecision(Adapter, "d", "sid-d", ScenarioTestKind.Technical, ScenarioClassification.RuleActor, DateTimeOffset.MinValue),
            new OverviewMethodDecision(Skole, "a", "sid-a", ScenarioTestKind.Technical, "anna", DateTimeOffset.UtcNow),
        ]);
        var work = TechnicalTestingDashboard.Classify(Candidates, decisions).ToDictionary(w => w.Candidate.CandidateId);
        work["d"].Classification.E2E.Reasons.Should().Contain(r => r.StartsWith("Klassifiseringsregel: Teknisk")).And.NotContain(r => r.StartsWith("Personens valg"));
        work["a"].Classification.E2E.Reasons.Should().Contain(r => r.StartsWith("Personens valg: Teknisk"));
        // A person's later choice replaces the rule's (and is named as the person's).
        var later = TechnicalTestingDashboard.Decisions(
        [
            new OverviewMethodDecision(Adapter, "d", "sid-d", ScenarioTestKind.Technical, ScenarioClassification.RuleActor, DateTimeOffset.MinValue),
            new OverviewMethodDecision(Adapter, "d", "sid-d", ScenarioTestKind.Manual, "anna", DateTimeOffset.UtcNow),
        ]);
        TechnicalTestingDashboard.Classify(Candidates, later).Single(w => w.Candidate.CandidateId == "d").Classification.E2E.Reasons
            .Should().Contain(r => r.StartsWith("Personens valg: Manuell"));
    }

    [Fact]
    public void The_requirement_filter_follows_the_rules()
    {
        var requirements = new List<ProjectRequirementOption>
        {
            new("FR-001", "The adapter forwards every row", Adapter),
            new("FR-002", "A caseworker sees the report", Skole),
        };
        ManualTestingPresentation.FilterRequirements(requirements, new Dictionary<string, PreparedRequirementTrace>(), ManualTestingPresentation.AllRequirements, null, showTechnical: false, Rules())
            .Select(r => r.RequirementId).Should().Equal("FR-002");
        ManualTestingPresentation.FilterRequirements(requirements, new Dictionary<string, PreparedRequirementTrace>(), ManualTestingPresentation.AllRequirements, null, showTechnical: false)
            .Should().HaveCount(2, "without the rules both are for manual testing");
    }
}
