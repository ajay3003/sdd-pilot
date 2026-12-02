using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.SystemUnderstanding;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Source-to-plan fidelity audit of «Manuell E2E» (2026-12-02), over the real M2LB archive (sha256 bbc3ec2b…): every producer a complete discovery
/// uses for E2E work — module specifications, the module test-specification documents (TEST-E-nn), the Skolenærvær guide and the Skolenærvær test
/// pack — finalised as a complete discovery is, then classified. Set BIRKNEXT_E2E_AUDIT_OUT to write the measured rows (m2lb-manual-e2e.tsv).
/// </summary>
public sealed class E2EPlanFidelityAuditTests
{
    private const string Project = "m2lb";

    /// <summary>The documented end-to-end tests of the archive's test specification documents, as Source Analysis reads them.</summary>
    internal static List<DiscoveredScenario> DocumentedE2E()
    {
        using var zip = ZipFile.OpenRead(M2lbArchive.Path()!);
        var docs = zip.Entries.Where(e => e.Length > 0 && e.FullName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            .Select(e => { using var r = new StreamReader(e.Open(), Encoding.UTF8); return (e.FullName, r.ReadToEnd()); }).ToList();
        var snapshot = DocumentedTestReader.Read(docs);
        return [.. snapshot.Tests.Where(t => TestSpecificationScenarioProvider.Offered.Contains(t.DeclaredLevel)).Select(t => TestSpecificationScenarioProvider.Candidate(Project, t))];
    }

    internal static List<DiscoveredScenario> Population()
    {
        var specs = E2EOwnershipMeasurementTests.Specifications();
        var guide = new SystemGuideRevision { GuideKey = "skolenaervaer", Revision = 1, State = GuideRevisionState.Draft,
            Content = BirkNext.Api.Services.SystemUnderstanding.SystemGuideService.LoadSeed("SystemGuide.skolenaervaer.guide.json") };
        return D.Finalize(Project, "snapshot", [.. specs.Select(s => s.Scenario), .. DocumentedE2E(), .. D.FromGuide(Project, guide, new HashSet<string> { "m2lb" }),
            .. D.FromPackJourneys(Project, E2EOwnershipMeasurementTests.Pack())], [], []);
    }

    /// <summary>
    /// The finding (e2e-rules/3): «Manuell E2E» took all 30 E2E items — 19 test-pack scenarios (checkpoints such as «PII absent» included), 8
    /// test-specification tests (health checks, a 100-event volume test) and 3 guide flows — because every one was proposed «Begge». The same rules
    /// classify 27 of them as subject «Teknisk E2E». The expectations below are read from the sources themselves: which producer an item comes from.
    /// </summary>
    [M2lbArchiveFact]
    public void Manual_E2E_holds_the_business_journeys_and_technical_chains_are_technical_work()
    {
        var classified = Population().Select(c => (c, w: TestWorkClassifier.Classify(c))).Where(x => x.w.E2E.IsE2E).ToList();
        var guide = classified.Where(x => x.c.CapabilityId == D.SystemGuide).ToList();
        var pack = classified.Where(x => x.c.CapabilityId == D.IntegrationJourneys).ToList();
        var documented = classified.Where(x => x.c.CapabilityId == D.TestSpecification).ToList();
        (guide.Count, pack.Count, documented.Count).Should().Be((3, 19, 8), "the measured M2LB E2E population (guide, Skolenærvær pack, HendelseService 3 + RevisjonService 5)");

        classified.Where(x => x.w.ManualDefault).Select(x => x.c.CanonicalKey).Should().BeEquivalentTo(guide.Select(x => x.c.CanonicalKey),
            "only the guide's business journeys are manual E2E work by default");
        foreach (var (c, w) in pack.Concat(documented))
        {
            w.Subject.Should().Be(TestSubject.TechnicalE2E, c.Title);
            w.Category.Should().Be(TestWorkCategory.TechnicalE2E, $"{c.Title}: a technical chain is proposed Teknisk");
            w.ManualDefault.Should().BeFalse(c.Title);
        }
        classified.Count(x => x.w.TechnicalDefault).Should().Be(30, "every E2E item is technical work by default (the guide's as «Begge»)");
    }

    [M2lbArchiveFact]
    public void Measures_the_manual_E2E_population_and_writes_one_row_per_item()
    {
        var population = Population();
        var manualE2E = population.Select(c => (c, w: TestWorkClassifier.Classify(c))).Where(x => x.w.ManualDefault && x.w.E2E.IsE2E).ToList();
        manualE2E.Should().NotBeEmpty();
        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        string Clean(string? s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        var sb = new StringBuilder("capability\tcanonicalKey\ttype\tstatus\tsubject\tcategory\tproposed\tmanual\ttechnical\tflowKey\tsteps\tdistinctSteps\thasExpected\tpreconditions\ttitle\n");
        foreach (var (c, w) in population.Select(c => (c, w: TestWorkClassifier.Classify(c))).Where(x => x.w.E2E.IsE2E).OrderBy(x => x.c.CapabilityId).ThenBy(x => x.c.CanonicalKey))
            sb.Append(string.Join('\t', c.CapabilityId, c.CanonicalKey, c.Type, w.E2E.Status, w.Subject, w.Category, w.E2E.Proposed, w.ManualDefault, w.TechnicalDefault,
                E2EFlows.KeyOf(c), c.Steps.Count, c.Steps.Select(s => s.Action).Distinct().Count(), !string.IsNullOrWhiteSpace(c.ExpectedBehaviour), c.Preconditions.Count,
                Clean(c.Title))).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "m2lb-e2e-population.tsv"), sb.ToString(), new UTF8Encoding(false));
    }
}
