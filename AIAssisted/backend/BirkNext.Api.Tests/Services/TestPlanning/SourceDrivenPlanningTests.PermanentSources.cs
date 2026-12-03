using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-03: «Kildegrunnlag» of a permanent hand-written case — the source acceptance scenarios it verifies are resolved against the current
/// specification (by their Then text first, so a renumbered specification keeps the link) and count as covered in Testoversikt; requirement links
/// are added once through the normal save, and a tester's removal stands.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static DiscoveredScenario Ac(string story, int number, string then, string identity) => new()
    {
        SourceIdentity = identity, Title = $"{story} AC {number}", ExpectedBehaviour = then, NumberInStory = number,
        Story = new CoverageUserStory { Key = story, StoryId = story, Title = "Historie " + story },
    };

    [Fact]
    public void A_source_link_is_found_by_its_Then_text_first_so_a_renumbered_specification_keeps_it()
    {
        List<(string, DiscoveredScenario)> spec =
        [
            ("Frontend/specs/005-x/spec.md", Ac("US2", 1, "operations appear grouped by service", "tss-1")),
            // «2b» inserted before: the scenario the case verifies is now number 3.
            ("Frontend/specs/005-x/spec.md", Ac("US2", 2, "an extra scenario", "tss-2")),
            ("Frontend/specs/005-x/spec.md", Ac("US2", 3, "an informative message «Ingen operasjoner matcher valgte filter» is displayed.", "tss-3")),
        ];
        var links = TestPlanSuggestionService.ResolveSources(
        [
            new PermanentSourceRef { Specification = "Frontend/specs/005-x/spec.md", Story = "US2", Ac = 2, Then = "an informative message", Strength = "direct" },
            new PermanentSourceRef { Specification = "Frontend/specs/005-x/spec.md", Story = "US9", Ac = 1, Then = "gone", Strength = "partial" },
            new PermanentSourceRef { Specification = "Frontend/specs/005-x/spec.md", Requirement = "FR-006" },
        ], spec);

        links.Should().HaveCount(2, "a requirement is a requirement link, not a source scenario");
        (links[0].Identity, links[0].Number, links[0].Then).Should().Be(("tss-3", 3, "an informative message «Ingen operasjoner matcher valgte filter» is displayed."));
        (links[1].Found, links[1].Identity).Should().Be((false, null), "a scenario the current specification does not have is kept and shown as missing");
    }

    private static PermanentTestPlanDefinition SourcesDefinition(string key, string application) => new()
    {
        Key = key, ApplicationKey = application, ApplicationName = application, PlanName = "Kildeendring", Description = ["Beskrivelse"],
        Groups = [new("suite:r:k1", "1. Gruppe", ["K-01"])],
        Cases = [new PermanentTestCase
        {
            Id = "K-01", Title = "Gyldig rapport lagres", Priority = "P1", Purpose = "Kontrollere at en gyldig rapport lagres.", Preconditions = ["Rapport finnes."],
            TestData = "Gyldig rapport", Evidence = "Skjermbilde", Steps = [new PermanentTestStep("Send rapporten.", "Rapporten lagres.")],
            Sources = [new PermanentSourceRef { Specification = SpecPath, Story = "US1", Ac = 1, Then = "the report is stored", Strength = "direct" }],
        }],
    };

    [Fact]
    public async Task A_changed_source_scenario_is_flagged_blocks_approval_until_confirmed_and_an_unrecognisable_one_stops_counting()
    {
        var project = await ImportApplicationAsync("import-change", "change-app", "Change.zip");
        await using var db = Context();
        var x = Services(db);
        var definition = SourcesDefinition("change-test", "change-app");
        var plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, "change-app", default);
        var link = plan.Cases.Single().SourceLinks!.Single();
        (link.Match, link.Changed, link.NeedsReview, link.BaselineFingerprint == link.Fingerprint).Should().Be(("exact", false, false, true), "the first link is the baseline");

        async Task NewVersionAsync(string scenario)
        {
            await using var dbv = Context();
            await new BirkNext.Api.Services.Specifications.SpecificationCatalogService(dbv).CaptureAsync("import-change", null, null,
                [new BirkNext.Api.Services.Specifications.SpecificationCatalogService.Document(SpecPath, Spec(scenario))], default);
        }

        // 1. The scenario's expected result changes in a new source version (its start is the same): flagged, never silently accepted.
        await NewVersionAsync("**Given** a valid attendance report, **When** the report is submitted, **Then** the report is stored with a receipt and the service responds 202.");
        plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, "change-app", default);
        link = plan.Cases.Single().SourceLinks!.Single();
        (link.Match, link.Changed, link.NeedsReview, link.Counts).Should().Be(("exact", true, true, true));
        link.BaselineThen.Should().Contain("responds 200").And.NotBeNull();
        link.Then.Should().Contain("responds 202");
        var caseId = plan.Cases.Single().Source.ScenarioId;
        (await x.Plans.OverviewAsync(project, default)).Cases.Single(c => c.CaseId == caseId).SourceState.Should().Be(CaseSourceState.Changed, "«påvirket av kildeendringer»");
        var approve = () => x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, caseId, TestCaseReviewState.Accepted, null), "tester", default);
        (await approve.Should().ThrowAsync<TestPlanException>()).Which.Code.Should().Be("source-link-review");

        // 2. The tester confirms the case against the scenario as it now stands: the flag goes, approval is possible.
        plan = await x.Plans.ConfirmSourceLinkAsync(plan.Id, new ConfirmSourceLinkRequest(plan.Revision, caseId, link.Ref), "tester", default);
        link = plan.Cases.Single().SourceLinks!.Single();
        (link.Match, link.Changed, link.NeedsReview, link.ConfirmedBy).Should().Be(("confirmed", false, false, "tester"));
        plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, "change-app", default);
        plan.Cases.Single().SourceLinks!.Single().NeedsReview.Should().BeFalse("reading the plans again keeps the confirmation");
        plan = await x.Plans.ReviewAsync(plan.Id, new ReviewTestCaseRequest(plan.Revision, caseId, TestCaseReviewState.Accepted, null), "tester", default);
        plan.Cases.Single().Review.Should().Be(TestCaseReviewState.Accepted);

        // 3. The scenario is rewritten beyond recognition (a new identity, another text): found only by its number — «uncertain», not counted.
        await NewVersionAsync("**Given** an archived report, **When** an administrator opens it, **Then** the archive view is shown.");
        plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, "change-app", default);
        link = plan.Cases.Single().SourceLinks!.Single();
        (link.Match, link.Counts, link.NeedsReview).Should().Be(("uncertain", false, true));
        (await x.Plans.OverviewAsync(project, default)).Cases.Single(c => c.CaseId == caseId).AlsoCovers.Should().BeNull("an unconfirmed guess never counts as coverage");
    }

    [Fact]
    public async Task Linked_source_scenarios_count_as_covered_and_a_requirement_link_is_added_once()
    {
        var project = await ImportApplicationAsync("import-sources", "sources-app", "Sources.zip");
        await using var db = Context();
        var x = Services(db);
        var definition = new PermanentTestPlanDefinition
        {
            Key = "sources-test", ApplicationKey = "sources-app", ApplicationName = "Sources", PlanName = "Kildetest", Description = ["Beskrivelse"],
            Groups = [new("suite:r:s1", "1. Gruppe", ["S-01"])],
            Cases = [new PermanentTestCase
            {
                Id = "S-01", Title = "Gyldig rapport lagres", Priority = "P1", Purpose = "Kontrollere at en gyldig rapport lagres.", Preconditions = ["Rapport finnes."],
                TestData = "Gyldig rapport", Evidence = "Skjermbilde", Steps = [new PermanentTestStep("Send rapporten.", "Rapporten lagres.")],
                Sources =
                [
                    new PermanentSourceRef { Specification = SpecPath, Story = "US1", Ac = 1, Then = "the report is stored", Strength = "direct" },
                    new PermanentSourceRef { Specification = SpecPath, Requirement = "FR-001", Strength = "partial" },
                ],
            }],
        };

        var plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, "sources-app", default);
        var c = plan.Cases.Single();
        c.SourceLinks.Should().ContainSingle().Which.Found.Should().BeTrue("the import's specification has US1 AC1");
        c.RequirementLinks.Select(l => l.RequirementId).Should().Equal("FR-001");

        var overview = await x.Plans.OverviewAsync(project, default);
        var scenario = overview.Specifications.SelectMany(s => s.Scenarios).Single(s => s.StoryId == "US1" && s.Number == 1 && !s.RequirementOnly);
        var mine = overview.Cases.Single(oc => oc.CaseId == c.Source.ScenarioId);
        mine.AlsoCovers.Should().ContainSingle().Which.Identity.Should().Be(scenario.Identity, "the case covers the linked scenario in Testoversikt");
        mine.SpecificationPath.Should().Be(SpecPath, "the case belongs to the specification of its source scenario");

        // A tester removes the requirement link: reading the plans again never adds it back; the scenario link is kept current.
        plan = await x.Plans.SaveAsync(plan.Id, new SaveTestPlanDraftRequest
        {
            BaseRevision = plan.Revision, PlanName = plan.PlanName, Suites = plan.Suites, ScenarioIds = [c.Source.ScenarioId],
            Cases = [new TestCaseHumanPart { ScenarioId = c.Source.ScenarioId, SuiteId = c.SuiteId, Edits = c.Edits, RequirementLinks = [] }],
        }, "tester", default);
        plan = await x.Plans.EnsurePermanentPlanAsync(definition, project, "sources-app", default);
        plan.Cases.Single().RequirementLinks.Should().BeEmpty("a link a tester removed stays removed");
        plan.Cases.Single().SourceLinks.Should().ContainSingle().Which.Found.Should().BeTrue();
    }
}
