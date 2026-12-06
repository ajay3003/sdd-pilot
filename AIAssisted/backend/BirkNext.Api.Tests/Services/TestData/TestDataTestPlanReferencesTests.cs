using BirkNext.Api.Services.TestData;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestData;

/// <summary>
/// Test Data → Details → «Used by» (2026-12-06): which testplan cases name a Test Data alias. Exact alias on word boundaries (never a prefix or a
/// substring guess), protected and seeded testplans included, other projects' testplans and developer-test reviews excluded, bounded. Read-only.
/// </summary>
public sealed class TestDataTestPlanReferencesTests
{
    private const string Project = "m2lb";

    private static TestCaseDraft Case(string id, string title, string? testData = null, IEnumerable<string>? steps = null, Dictionary<string, string>? template = null,
        IEnumerable<TestCaseDataLink>? links = null) => new()
    {
        Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, ScenarioId = id },
        Edits = new TestCaseEdits { Title = title, TestDataDescription = testData, Steps = steps?.ToList(), TemplateValues = template },
        TestData = links?.ToList() ?? [],
    };

    private static TestPlanDraft Plan(string name, string? project = Project, params TestCaseDraft[] cases) => new()
    {
        Id = Guid.NewGuid(), ProjectKey = project, GuideKey = $"project:{project}", PlanName = name, Cases = [.. cases],
    };

    /// <summary>A plan made from a definition in BirkNext's repository, with the cases' content as the definition writes it into a plan.</summary>
    private static TestPlanDraft FromDefinition(string key)
    {
        var d = PermanentTestPlans.All.Single(p => p.Key == key);
        return new TestPlanDraft
        {
            Id = Guid.NewGuid(), ProjectKey = Project, GuideKey = $"project:{Project}", PlanName = d.PlanName, Kind = d.Kind,
            SeedKey = d.Protected ? null : d.Key, PermanentKey = d.Protected ? d.Key : null,
            Cases = [.. d.Cases.Select(c => new TestCaseDraft { Source = new ScenarioReference { Kind = ScenarioSourceKind.Manual, ScenarioId = "case-" + c.Id }, Edits = c.Edits(d.BlockedBy) })],
        };
    }

    [Theory]
    [InlineData("Test Data «kode67-barn» og «kode67-saksbehandlere».", true)]
    [InlineData("kode67-barn", true)]
    [InlineData("Bruk kode67-barn.", true)]
    [InlineData("(kode67-barn)", true)]
    [InlineData("alias=kode67-barn, neste", true)]
    [InlineData("«kode67-barn-kopi»", false)]
    [InlineData("xkode67-barn", false)]
    [InlineData("kode67-barn2", false)]
    [InlineData("kode67_barn", false)]
    [InlineData("my_kode67-barn", false)]
    [InlineData("KODE67-BARN", false)]
    [InlineData("kode67-barnevern og kode67-barn", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void An_alias_matches_only_on_word_boundaries(string? text, bool expected) =>
        TestDataTestPlanReferences.Mentions(text, "kode67-barn").Should().Be(expected, text);

    [Fact]
    public void A_longer_alias_that_shares_the_prefix_is_not_a_match_for_the_shorter_one_and_the_other_way_round()
    {
        var plan = Plan("Testplan A", Project,
            Case("c1", "Bruker kopien", testData: "Test Data «kode67-barn-kopi»"),
            Case("c2", "Bruker originalen", steps: ["Send searchBarn med «kode67-barn»."]));

        var result = TestDataTestPlanReferences.Find(Project, [plan], ["kode67-barn", "kode67-barn-kopi", "kode67"]);

        result.Usages.Select(u => (u.Alias, u.CaseId)).Should().BeEquivalentTo([("kode67-barn-kopi", "c1"), ("kode67-barn", "c2")],
            "«kode67» and «kode67-barn» are never found inside a longer alias");
        result.Usages.Single(u => u.CaseId == "c1").Fields.Should().Equal("Test data");
        result.Usages.Single(u => u.CaseId == "c2").Fields.Should().Equal("Steps");
    }

    [Fact]
    public void Technical_fields_and_linked_Test_Data_count_and_the_stable_id_is_shown_with_the_title()
    {
        var plan = Plan("Teknisk testplan", Project,
            Case("c1", "searchBarn som A", template: new() { ["Fast test-ID"] = "K67-API-09", ["tech.api-changes"] = "variables = kode67-sok-testbarn" }),
            Case("c2", "Lenket", links: [new TestCaseDataLink { AssetId = "authored:kode67-sok-testbarn", Alias = "kode67-sok-testbarn" }]),
            Case("c3", "Fast test-ID alene", template: new() { ["Fast test-ID"] = "kode67-sok-testbarn" }));

        var result = TestDataTestPlanReferences.Find(Project, [plan], ["kode67-sok-testbarn"]);

        result.Usages.Select(u => u.CaseId).Should().Equal("c1", "c2");
        result.Usages[0].Fields.Should().Equal("Technical fields");
        result.Usages[0].CaseTitle.Should().Be("K67-API-09 searchBarn som A");
        result.Usages[1].Fields.Should().Equal("Linked Test Data");
    }

    [Fact]
    public void Seeded_and_protected_testplans_are_included_with_their_stored_names_and_titles()
    {
        var seeded = FromDefinition("m2lb-kode67-api-ende-til-ende");
        var manual = FromDefinition("m2lb-kode67-manuell");
        var protectedPlan = Plan("Beskyttet testplan", Project, Case("p1", "Bruker «kode67-saksbehandlere»")) with { PermanentKey = "protected-plan" };

        var result = TestDataTestPlanReferences.Find(Project, [seeded, manual, protectedPlan], ["kode67-barn", "kode67-saksbehandlere", "kode67-sok-testbarn"]);

        var barn = result.Usages.Where(u => u.Alias == "kode67-barn" && u.PlanId == seeded.Id).ToList();
        barn.Should().NotBeEmpty();
        barn.Should().OnlyContain(u => u.FromBirkNext && u.PlanName == "Kode 6/7 – API-kall ende til ende" && u.PlanKind == ScenarioTestKind.Technical);
        var first = barn.Single(u => u.CaseId == "case-K67-API-01");
        first.CaseTitle.Should().Be("K67-API-01 searchBarn som saksbehandler A viser alle fire testbarna med riktig sikkerhetsnivå", "the title as stored, its id first once");
        first.Fields.Should().Contain(["Preconditions", "Test data"]);
        result.Usages.Should().Contain(u => u.Alias == "kode67-sok-testbarn" && u.CaseId == "case-K67-API-01" && u.Fields.Contains("Steps"));
        result.Usages.Should().ContainSingle(u => u.PlanId == protectedPlan.Id).Which.FromBirkNext.Should().BeTrue("a protected testplan is read like every other");
        result.PlansRead.Should().Be(3);
        result.Truncated.Should().BeFalse();
    }

    [Fact]
    public void Other_projects_testplans_and_developer_test_reviews_are_excluded()
    {
        var own = Plan("Egen testplan", Project, Case("c1", "Bruker kode67-barn"));
        var other = Plan("Annet prosjekt", "other-project", Case("c2", "Bruker kode67-barn"));
        var review = Plan("Utviklertestgjennomgang", Project, Case("c3", "Bruker kode67-barn")) with { Purpose = TestPlanDraft.DeveloperTestReviewPurpose };

        var result = TestDataTestPlanReferences.Find(Project, [own, other, review], ["kode67-barn"]);

        result.Usages.Select(u => u.CaseId).Should().Equal("c1");
        result.PlansRead.Should().Be(1);
        result.ProjectKey.Should().Be(Project);
    }

    [Fact]
    public void The_result_is_bounded_and_says_so()
    {
        var plan = Plan("Mange", Project, [.. Enumerable.Range(1, 5).Select(i => Case($"c{i}", $"Tilfelle {i} bruker kode67-barn"))]);

        var result = TestDataTestPlanReferences.Find(Project, [plan], ["kode67-barn"], max: 3);

        result.Usages.Should().HaveCount(3);
        result.Truncated.Should().BeTrue();
    }
}
