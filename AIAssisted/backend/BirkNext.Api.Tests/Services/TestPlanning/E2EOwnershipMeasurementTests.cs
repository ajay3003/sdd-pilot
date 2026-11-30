using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services.IntegrationJourneys;
using BirkNext.Api.Services.IntegrationJourneys.Packs.SkoleNaervaer;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.SystemUnderstanding;
using BirkNext.Api.Tests.Services.AltinnTesting;
using BirkNext.Api.Tests.Services.IntegrationJourneys;
using BirkNext.SystemUnderstanding;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// E2E ownership and quality review (2026-11-30): the real discovery producers over the real M2LB source (AIAssisted/testdata/M2LB.zip, every
/// «&lt;module&gt;/specs/&lt;feature&gt;/spec.md»), the Skolenærvær System Understanding guide and the Skolenærvær test pack, finalised exactly as a
/// complete discovery is. The assertions are source-derived (the module is the folder the specification lies in), never a copy of a classifier rule.
/// Set BIRKNEXT_E2E_AUDIT_OUT to a directory to write the measured inventory (one row per candidate) for the review report.
/// </summary>
public sealed class E2EOwnershipMeasurementTests
{
    private const string Project = "m2lb";

    private static string Archive([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        // The test output may live outside the repository (--artifacts-path): search from this source file as well.
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(here) ?? "" })
        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "testdata", "M2LB.zip");
            if (File.Exists(candidate)) return candidate;
            candidate = Path.Combine(dir.FullName, "AIAssisted", "testdata", "M2LB.zip");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("AIAssisted/testdata/M2LB.zip was not found above the test output directory.");
    }

    /// <summary>Every module specification of the archive as a complete discovery reads it (several files, no selection: the scope is the path).</summary>
    internal static List<(string Path, string Module, DiscoveredScenario Scenario)> Specifications()
    {
        using var zip = ZipFile.OpenRead(Archive());
        var entries = zip.Entries.Where(e => e.Length > 0).ToList();
        string Read(ZipArchiveEntry e) { using var r = new StreamReader(e.Open(), Encoding.UTF8); return r.ReadToEnd(); }
        var result = new List<(string, string, DiscoveredScenario)>();
        foreach (var spec in entries.Where(e => e.FullName.Split('/') is { Length: 4 } p && p[1] == "specs" && p[3] == "spec.md"))
        {
            var folder = spec.FullName[..spec.FullName.LastIndexOf('/')];
            var siblings = entries.Where(e => e != spec && e.FullName.StartsWith(folder + "/", StringComparison.Ordinal) && e.FullName.EndsWith(".md", StringComparison.Ordinal)
                && e.FullName.Count(c => c == '/') == 3).Select(e => (e.FullName, Read(e))).ToList();
            var evidence = SpecificationEvidenceBuilder.Build(spec.FullName, Read(spec), null, siblings) with { ArtifactScope = spec.FullName };
            foreach (var c in D.FromSpecification(Project, evidence).Candidates) result.Add((spec.FullName, spec.FullName.Split('/')[0], c));
        }
        return result;
    }

    private static SystemGuideRevision Guide() =>
        new() { GuideKey = "skolenaervaer", Revision = 1, State = GuideRevisionState.Draft, Content = SystemGuideService.LoadSeed("SystemGuide.skolenaervaer.guide.json") };

    internal static IIntegrationJourneyPack Pack()
    {
        var flows = new IntegrationJourneyHarness.FakeMessageFlows();
        var kit = new AltinnTestKit();
        return new SkoleNaervaerJourneyPack(flows, kit.Policy, kit.Contracts(flows));
    }

    internal static List<DiscoveredScenario> Population(List<(string Path, string Module, DiscoveredScenario Scenario)> specs) =>
        D.Finalize(Project, "snapshot", [.. specs.Select(s => s.Scenario), .. D.FromGuide(Project, Guide(), new HashSet<string> { "m2lb" }), .. D.FromPackJourneys(Project, Pack())], [], []);

    [Fact]
    public void Every_M2LB_specification_scenario_keeps_the_module_its_specification_lies_in_wherever_the_module_is_read()
    {
        var specs = Specifications();
        specs.Should().NotBeEmpty();
        var byKey = specs.GroupBy(s => s.Scenario.CanonicalKey).ToDictionary(g => g.Key, g => g.First().Module);
        var population = Population(specs).Where(c => c.CapabilityId == D.Specification).ToList();
        population.Should().NotBeEmpty();
        foreach (var c in population)
        {
            var expected = byKey.TryGetValue(c.CanonicalKey, out var m) ? m : c.Evidence.Select(e => e.Reference.Split('/')[0]).First();
            D.SpecModule(c).Should().Be(expected, $"{c.CanonicalKey} is defined in {expected}");
            PlanStructure.FactsOf(c.CandidateId, c).Module.Should().Be(expected, $"a plan's «Modul» suite of {c.CanonicalKey} is the module its specification lies in");
            ScenarioSearchFilter.ModuleOf(c).Should().Be(expected, $"«Legg til scenarioer» filters {c.CanonicalKey} under its specification's module");
        }
        population.Select(c => PlanStructure.FactsOf(c.CandidateId, c).Module).Should().NotContain("Prosjektnivå", "M2LB has no specification at the repository root");
    }

    [Fact]
    public void Cross_service_journeys_have_no_owning_module_and_are_never_placed_at_project_level()
    {
        var population = Population(Specifications());
        var flows = population.Where(c => c.CapabilityId is D.SystemGuide or D.IntegrationJourneys).ToList();
        flows.Should().NotBeEmpty();
        // Application level by design: no specification path, so no module and never «Prosjektnivå» (which is reserved for a root specification).
        // PD-7: an end-to-end flow is planned and grouped at application level; any other guide item has no module group.
        foreach (var c in flows)
            PlanStructure.FactsOf(c.CandidateId, c).Module.Should().Be(PlanStructure.IsApplicationFlow(c) ? PlanStructure.ApplicationLevel : null, c.CanonicalKey);
        flows.Count(PlanStructure.IsApplicationFlow).Should().Be(flows.Count(c => TestWorkClassifier.Classify(c).E2E.IsE2E));
        flows.Select(ScenarioSearchFilter.ModuleOf).Should().OnlyContain(m => m == null, "a journey's or guide stage's name is not a module");
        // One logical flow per pack journey (its scenarios), one per guide scenario: never one per scenario row, never one per title.
        var pack = flows.Where(c => c.CanonicalKey.StartsWith("journey:", StringComparison.Ordinal)).ToList();
        E2EFlows.Count(pack).Should().Be(Pack().Journeys.Count(j => j.Scenarios.Count > 0));
        E2EFlows.Count(pack).Should().BeLessThan(pack.Count);
    }

    [Fact]
    public void Writes_the_measured_inventory_when_asked()
    {
        var specs = Specifications();
        var population = Population(specs);
        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        population.Should().NotBeEmpty();
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        var sb = new StringBuilder("capability\tcanonicalKey\tsourceIdentity\tspecModule\tplanModule\tfilterModule\tarea\ttype\tstatus\tsubject\tcategory\tproposed\tflowKey\tsteps\thasExpected\tpreconditions\ttestData\ttitle\n");
        foreach (var c in population)
        {
            var w = TestWorkClassifier.Classify(c);
            string Clean(string? s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
            sb.Append(string.Join('\t', c.CapabilityId, c.CanonicalKey, c.SourceIdentity, D.SpecModule(c) ?? "", PlanStructure.FactsOf(c.CandidateId, c).Module ?? "",
                ScenarioSearchFilter.ModuleOf(c) ?? "", Clean(c.Area), c.Type, w.E2E.Status, w.Subject, w.Category, w.E2E.Proposed, E2EFlows.KeyOf(c), c.Steps.Count,
                !string.IsNullOrWhiteSpace(c.ExpectedBehaviour), c.Preconditions.Count, c.TestDataNeeds.Count, Clean(c.Title))).Append('\n');
        }
        File.WriteAllText(Path.Combine(outDir, "m2lb-e2e-inventory.tsv"), sb.ToString(), new UTF8Encoding(false));
    }
}
