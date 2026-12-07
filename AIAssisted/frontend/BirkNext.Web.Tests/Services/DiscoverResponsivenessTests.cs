using BirkNext.TestCoverage;
using BirkNext.TestPlanning;
using BirkNext.Web.Services;
using FluentAssertions;
using S = BirkNext.Web.Services.ScenarioBrowserPresentation;
using TC = BirkNext.Web.Services.TechnicalCoveragePresentation;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// «Denne siden svarer ikke» on Finn og forstå (2026-12-07): the list's classification, type proposal and coverage state are remembered or computed
/// more cheaply — and must give exactly the answers they gave before: a remembered result is never reused for other settings or other requirement
/// texts, the glob cache never mixes up patterns, and the coverage state alone equals the full coverage's state. Writes are counted for the short
/// reuse of the project overview.
/// </summary>
public sealed class DiscoverResponsivenessTests
{
    private const string Skole = "SkoleService/specs/001-skoleservice/spec.md";

    private static DiscoveredScenario Scenario(string id, string path = Skole) => new()
    {
        CandidateId = id, ProjectKey = "p", CapabilityId = ScenarioOwnership.Specification, CanonicalKey = "scenario:" + id, Title = "Report accepted",
        Purpose = "Report accepted", ExpectedBehaviour = "Then the caseworker sees it", SourceIdentity = "sid-" + id,
        Story = new CoverageUserStory { Key = path + "#US1", StoryId = "US1", Title = "Story", SpecificationPath = path },
    };

    [Fact]
    public void Classification_is_remembered_per_settings_object_and_new_settings_classify_again()
    {
        var items = S.Items([Scenario("a")], new Dictionary<string, S.Prepared>());
        var manual = new ScenarioClassificationSettings { Enabled = true, Rules = [new() { Id = "skole", Pattern = "SkoleService/specs/*", Kind = ScenarioTestKind.Manual }] };
        var technical = manual with { Rules = [new() { Id = "skole", Pattern = "SkoleService/specs/*", Kind = ScenarioTestKind.Technical }] };

        S.WithClassification(items, manual)[0].Classification!.Kind.Should().Be(ScenarioTestKind.Manual);
        S.WithClassification(items, technical)[0].Classification!.Kind.Should().Be(ScenarioTestKind.Technical, "a saved rule is a new settings object and classifies again");
        S.WithClassification(items, manual)[0].Classification!.Kind.Should().Be(ScenarioTestKind.Manual, "back to the first settings: their own answer, not the last one");
    }

    [Fact]
    public void The_glob_cache_keeps_every_pattern_apart_beyond_the_regex_cache_size()
    {
        // More patterns than Regex's own static cache (15), each checked many times.
        for (var round = 0; round < 3; round++)
            for (var n = 0; n < 40; n++)
            {
                ScenarioClassification.Matches($"Module{n}/spec*.md", $"Module{n}/specs/001/spec.md").Should().BeFalse("«*» stays within one folder");
                ScenarioClassification.Matches($"Module{n}/specs/*", $"Module{n}/specs/001/spec.md").Should().BeTrue("a folder pattern matches at folder boundaries");
                ScenarioClassification.Matches($"Module{n}/specs/**", $"Module{n}/specs/001/spec.md").Should().BeTrue();
                ScenarioClassification.Matches($"Module{n}/specs/**", $"Module{n + 1}/specs/001/spec.md").Should().BeFalse();
                ScenarioClassification.Matches($"module{n}\\SPECS\\*", $"wrap/Module{n}/specs/x.md").Should().BeTrue("case-insensitive, «\\» like «/», any folder boundary");
            }
    }

    [Fact]
    public void A_type_proposal_follows_a_change_of_its_requirements_text()
    {
        var c = new DiscoveredScenario
        {
            CandidateId = "c", CapabilityId = "specification", CanonicalKey = "scenario:m|s", Title = "they search", ExpectedBehaviour = "the search completes",
            Template = [new("given", "Given", "x"), new("when", "When", "they search"), new("then", "Then", "the search completes")], RequirementIds = ["NFR-002"], Fingerprint = "f1",
        };
        ScenarioTypeClassifier.Propose(c, new Dictionary<string, string> { ["NFR-002"] = "Search must respond within 2 seconds." })
            .Qualities.Should().Contain(QualityAttribute.Performance);
        ScenarioTypeClassifier.Propose(c, new Dictionary<string, string> { ["NFR-002"] = "The page must meet WCAG 2.1 AA." })
            .Qualities.Should().Contain(QualityAttribute.Accessibility).And.NotContain(QualityAttribute.Performance);
    }

    [Fact]
    public void The_coverage_state_alone_equals_the_full_coverages_state()
    {
        CandidateTestAssociation T(string id, bool confirmed, string fp = "fp1") =>
            new(id, id, "S/tests/X.cs:10", "names scenario 9", confirmed) { Layer = "Integration", ClassName = "S.X", MethodName = "M_" + id, SourceFingerprint = fp };
        var scenarios = new[]
        {
            Scenario("none") with { ExistingTests = [] },
            Scenario("s9") with { ExistingTests = [T("t1", confirmed: false)], Fingerprint = "sc1" },
            Scenario("s9") with { ExistingTests = [T("t1", confirmed: true), T("t2", confirmed: false)], Fingerprint = "sc1" },
            Scenario("s9") with { ExistingTests = [T("t1", confirmed: true, fp: "changed")], Fingerprint = "sc1" },
        };
        var decisions = new Dictionary<string, TC.Decision>
        {
            [StoryGroupingEngine.TestLinkKey("s9", "t1")] = new(TestLinkReview.Confirmed, TechnicalCoverageExtent.Full, "fp1", "sc1", "anna", DateTimeOffset.UtcNow),
            [StoryGroupingEngine.TestLinkKey("s9", "gone")] = new(TestLinkReview.Confirmed, TechnicalCoverageExtent.Partial, "x", "sc1", "anna", DateTimeOffset.UtcNow),
        };
        foreach (var c in scenarios)
            foreach (var read in new[] { true, false })
            {
                TC.StateOf(c, decisions, read).Should().Be(TC.Of(c, decisions, read).State, $"{c.CandidateId} with {c.ExistingTests.Count} tests, read={read}");
                TC.StateOf(c, new Dictionary<string, TC.Decision>(), read).Should().Be(TC.Of(c, new Dictionary<string, TC.Decision>(), read).State);
            }
    }

    [Fact]
    public async Task Every_write_through_a_client_is_counted_before_and_after_it_and_reads_are_not()
    {
        using var client = new HttpClient(new ApiWriteEpochHandler { InnerHandler = new Ok() }) { BaseAddress = new Uri("http://localhost/") };
        var before = ApiWriteEpoch.Current;
        await client.GetAsync("api/x");
        ApiWriteEpoch.Current.Should().Be(before, "a read changes nothing");
        await client.PostAsync("api/x", new StringContent("{}"));
        ApiWriteEpoch.Current.Should().BeGreaterThanOrEqualTo(before + 2, "counted when it starts and when it has completed");
    }

    private sealed class Ok : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
