using BirkNext.TestPlanning;
using FluentAssertions;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-02 (user report): «Barnespesifikke roller: «Aktiver»» — a button found in the UI source, what it does unknown — was listed among the
/// manual scenarios. A UI suggestion WITHOUT an expected result is a screen suggestion: hidden by default with its count, shown on request, shown
/// when a drill-down hands over its identity. A UI scenario WITH an expected result, and every other scenario, is unchanged.
/// </summary>
public sealed class ScreenSuggestionTests
{
    private static DiscoveredScenario Ui(string id, string title, string? expected) => new()
    {
        CandidateId = id, ProjectKey = "m2lb", CapabilityId = ScenarioOwnership.UiSource, Type = ScenarioCandidateType.UiFunctional, Title = title,
        Area = "Barnespesifikke roller", ExpectedBehaviour = expected, SourceIdentity = "tss-" + id,
        Steps = [new DiscoveredStep("Open /roller", null), new DiscoveredStep($"Click \"{title}\"", null)],
    };

    private static readonly DiscoveredScenario Aktiver = Ui("aktiver", "Barnespesifikke roller: \"Aktiver\"", null);
    private static readonly DiscoveredScenario Deaktiver = Ui("deaktiver", "Barnespesifikke roller: \"Deaktiver\"", null);
    private static readonly DiscoveredScenario Search = Ui("search", "Søk etter barn", "Barnet vises i resultatlisten");
    private static readonly DiscoveredScenario Spec = new()
    {
        CandidateId = "spec", ProjectKey = "m2lb", CapabilityId = ScenarioOwnership.Specification, Type = ScenarioCandidateType.BusinessFunctional,
        Title = "Rapport sendes", ExpectedBehaviour = "Rapporten lagres", SourceIdentity = "tss-spec",
    };
    private static readonly DiscoveredScenario SpecWithoutResult = Spec with { CandidateId = "spec2", SourceIdentity = "tss-spec2", Title = "Uklar", ExpectedBehaviour = null };

    private static List<S.Item> Items() => S.Items([Aktiver, Deaktiver, Search, Spec, SpecWithoutResult], new Dictionary<string, S.Prepared>());

    [Fact]
    public void Only_a_UI_suggestion_without_an_expected_result_is_a_screen_suggestion()
    {
        (S.IsScreenSuggestion(Aktiver), S.IsScreenSuggestion(Search), S.IsScreenSuggestion(Spec), S.IsScreenSuggestion(SpecWithoutResult))
            .Should().Be((true, false, false, false), "a specification scenario without a result still needs clarification — it is not a screen suggestion");
    }

    [Fact]
    public void Screen_suggestions_are_hidden_by_default_counted_and_shown_on_request()
    {
        var items = Items();
        var f = new S.Filter(All: true);

        S.Apply(items, f).Shown.Select(i => i.Candidate.CandidateId).Should().BeEquivalentTo(["search", "spec", "spec2"]);
        S.HiddenScreenSuggestions(items, f).Should().Be(2);
        S.CountsOf(items, f).HiddenScreenSuggestions.Should().Be(2, "the server's complete count uses the same rule");

        var shown = f with { ScreenSuggestions = true };
        S.Apply(items, shown).Shown.Select(i => i.Candidate.CandidateId).Should().Contain(["aktiver", "deaktiver"]);
        S.HiddenScreenSuggestions(items, shown).Should().Be(0);
        S.ResetFilters(shown).ScreenSuggestions.Should().BeTrue("resetting the filters keeps the tester's choice, like «Vis teknisk innhold»");
    }

    [Fact]
    public void A_drill_down_with_exact_identities_shows_them_whatever_they_are()
    {
        var f = new S.Filter(All: true, Identities: ["tss-aktiver"]);
        S.Apply(Items(), f).Shown.Select(i => i.Candidate.CandidateId).Should().Equal("aktiver");
    }
}
