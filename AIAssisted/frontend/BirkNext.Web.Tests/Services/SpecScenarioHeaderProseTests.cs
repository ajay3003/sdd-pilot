using BirkNext.Web.Services;
using FluentAssertions;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// DEF-V3-02 (Technical Testing V3, 2026-11-28): found on the real M2LB import — a revision note in prose ("Scenarios 1 and 2 are replaced by:
/// **Given** …, **When** …, **Then** …") became an acceptance scenario titled "s 1 and 2 are replaced by: …", because the scenario-header rule
/// matched the beginning of the word "Scenarios". A false scenario feeds the E2E and classification rules as if the source had specified it.
/// The header rule now needs the whole word; legitimate headers and numbered Given/When/Then items are parsed as before.
/// </summary>
public sealed class SpecScenarioHeaderProseTests
{
    private static IReadOnlyList<(string Title, string? Given, string? When, string? Then)> Scenarios(string spec) =>
        [.. SpecExplorerService.BuildSemanticModel(SpecExplorerService.Parse(spec), spec).AcceptanceScenarios.Select(s => (s.Title, s.Given, s.When, s.Then))];

    private const string RevisedStory = """
        # Feature Specification: Example

        ## User Scenarios & Testing *(mandatory)*

        ### User Story 1 - Existing data survives the rename (Priority: P1)

        An environment is upgraded.

        **Revised 2026-11-02**: data is no longer kept; the database is reset.
        Scenarios 1 and 2 are replaced by: **Given** an empty database, **When** `InitialCreate` runs, **Then**
        every table has the new name. Scenario 3 still applies.

        **Acceptance Scenarios**:

        1. ~~**Given** a database with rows, **When** the upgrade runs, **Then** row counts are unchanged.~~
        2. ~~**Given** an empty database, **When** all migrations run, **Then** the result is identical.~~
        3. **Given** the upgraded schema, **When** the module starts, **Then** the model and the database agree.

        ---
        """;

    [Fact]
    public void A_prose_sentence_that_begins_with_Scenarios_is_not_a_scenario()
    {
        var scenarios = Scenarios(RevisedStory);
        scenarios.Should().NotContain(s => s.Title.StartsWith("s ", StringComparison.Ordinal) || s.Title.Contains("replaced by", StringComparison.OrdinalIgnoreCase));
        scenarios.Should().ContainSingle(s => s.Given != null && s.Given.Contains("upgraded schema"), "the live numbered scenario is still parsed");
    }

    [Theory]
    [InlineData("**Scenario 1:** Valid attendance is saved")]
    [InlineData("Scenario: Valid attendance is saved")]
    [InlineData("**Scenario #2** Valid attendance is saved")]
    public void A_real_scenario_header_with_its_steps_is_still_a_scenario(string header)
    {
        var spec = $"""
            # Feature Specification: Example

            ## User Scenarios & Testing *(mandatory)*

            ### User Story 1 - Attendance (Priority: P1)

            **Acceptance Scenarios**:

            {header}
            - **Given** a pupil in a class
            - **When** the teacher saves attendance
            - **Then** the attendance is stored
            """;
        Scenarios(spec).Should().ContainSingle(s => s.Title == "Valid attendance is saved" && s.Given == "a pupil in a class" && s.Then == "the attendance is stored");
    }
}
