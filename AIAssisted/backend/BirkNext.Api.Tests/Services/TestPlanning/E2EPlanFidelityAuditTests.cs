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

    // ── Independent oracle (follow-up 2026-12-02): the expected identities read from the RAW sources with this test's own parsing — the guide
    //    JSON (a business journey = a guide scenario whose own steps run through two or more components) and the archive's test specification
    //    documents («**TEST-E-nn** — title» lines) — never from the discovery engine or the classifier. ──

    private static string GuideJsonPath([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "BirkNext.Api", "Services", "SystemUnderstanding", "Guides", "skolenaervaer.guide.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("skolenaervaer.guide.json");
    }

    internal static (HashSet<string> GuideJourneys, Dictionary<string, string> GuideStates, HashSet<string> DocumentedE2E) Oracle(string? archive = null)
    {
        using var guide = System.Text.Json.JsonDocument.Parse(File.ReadAllText(GuideJsonPath()));
        var component = guide.RootElement.GetProperty("steps").EnumerateArray().ToDictionary(s => s.GetProperty("id").GetString()!, s => s.TryGetProperty("componentId", out var c) ? c.GetString() : null);
        var journeys = new HashSet<string>(StringComparer.Ordinal);
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in guide.RootElement.GetProperty("scenarios").EnumerateArray())
        {
            var id = s.GetProperty("id").GetString()!;
            states[id] = s.TryGetProperty("state", out var st) ? st.GetString() ?? "" : "";
            var systems = s.GetProperty("stepIds").EnumerateArray().Select(x => component.GetValueOrDefault(x.GetString()!)).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().Count();
            if (systems >= 2) journeys.Add($"guide:skolenaervaer/{id}");
        }
        using var zip = ZipFile.OpenRead(archive ?? M2lbArchive.Path()!);
        var documented = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                     && (e.Name.Contains("Testspesifikasjon", StringComparison.OrdinalIgnoreCase) || e.Name.Contains("Test-Specification", StringComparison.OrdinalIgnoreCase))))
        {
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(r.ReadToEnd(), @"^\*\*(TEST-E-\d+)\*\*", System.Text.RegularExpressions.RegexOptions.Multiline))
                documented.Add($"testspec:{e.FullName}#{m.Groups[1].Value}");
        }
        return (journeys, states, documented);
    }

    [M2lbArchiveFact]
    public void The_manual_and_technical_E2E_populations_equal_an_independent_oracle_read_from_the_raw_sources()
    {
        var (guideJourneys, states, documented) = Oracle();
        guideJourneys.Should().BeEquivalentTo(["guide:skolenaervaer/gyldig-rapport", "guide:skolenaervaer/utdanningsendring", "guide:skolenaervaer/bufdata-fil"],
            "oracle premise: three guide scenarios run through two or more components");
        documented.Should().HaveCount(8, "oracle premise: HendelseService TEST-E-01..03 and RevisjonService TEST-E-01..05");
        var pack = E2EOwnershipMeasurementTests.Pack();
        var packIds = pack.Journeys.SelectMany(j => j.Scenarios.Select(s => $"journey:{pack.PackId}:{j.JourneyId}:{s.ScenarioId}")).ToHashSet(StringComparer.Ordinal);
        packIds.Should().HaveCount(19, "the Skolenærvær pack definition: Utdanningsdata 1, Rapportmottak 12, Periodeavslutning 6");

        var classified = Population().Select(c => (c, w: TestWorkClassifier.Classify(c))).Where(x => x.w.E2E.IsE2E).ToList();
        classified.Where(x => x.w.ManualDefault).Select(x => x.c.CanonicalKey).Should().BeEquivalentTo(guideJourneys, "Manuell E2E = the business journeys, nothing else");
        classified.Where(x => x.w.TechnicalDefault).Select(x => x.c.CanonicalKey).Should().BeEquivalentTo(guideJourneys.Concat(documented).Concat(packIds),
            "Teknisk E2E = every E2E item (the guide journeys as «Begge»)");
        // Fidelity of the guide's own state: a scenario the guide marks «NeedsClarification» keeps no expected outcome (starts «Må avklares»).
        foreach (var (c, _) in classified.Where(x => guideJourneys.Contains(x.c.CanonicalKey)))
        {
            var id = c.CanonicalKey.Split('/').Last();
            (c.ExpectedBehaviour is null).Should().Be(states[id] == "NeedsClarification", $"{id}: the guide state is {states[id]}");
        }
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

    /// <summary>
    /// Per-scenario evidence for the E2E classification audit (2026-12-02 closure): for each E2E item its source, area, the systems and steps the
    /// source states, preconditions, test data, expected outcome and the classifier's reasons. Only facts already in the discovery are written —
    /// the audit's judgement is made by a person from this file. Set BIRKNEXT_E2E_AUDIT_OUT to write m2lb-e2e-audit.md.
    /// </summary>
    [M2lbArchiveFact]
    public void Writes_the_per_scenario_E2E_evidence_for_the_classification_audit()
    {
        var rows = Population().Select(c => (c, w: TestWorkClassifier.Classify(c))).Where(x => x.w.E2E.IsE2E)
            .OrderBy(x => x.c.CapabilityId, StringComparer.Ordinal).ThenBy(x => x.c.CanonicalKey, StringComparer.Ordinal).ToList();
        rows.Should().NotBeEmpty();
        rows.Should().OnlyContain(x => x.w.E2E.Reasons.Count > 0, "every E2E classification states its reasons");
        // The pack's read-only scenarios (instance evidence, message verification) say so as a precondition AND in every step: none tells the
        // tester to create, store or submit anything.
        var readOnly = rows.Where(x => x.c.Preconditions.Any(p => p.StartsWith("Read-only:", StringComparison.Ordinal))).ToList();
        readOnly.Select(x => x.c.CanonicalKey).Should().BeEquivalentTo(["journey:skolenaervaer:rapportmottak:instance-evidence", "journey:skolenaervaer:rapportmottak:message-verification"]);
        readOnly.SelectMany(x => x.c.Steps).Should().OnlyContain(st => st.Action.StartsWith(D.ReadOnlyStepPrefix, StringComparison.Ordinal));
        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        var sb = new StringBuilder($"# M2LB E2E population — per-scenario evidence\n\nArchive: `{M2lbArchive.Path()}`; {rows.Count} E2E items.\n");
        var i = 0;
        foreach (var (c, w) in rows)
        {
            sb.Append($"\n## {++i}. {c.Title}\n\n");
            sb.Append($"- key `{c.CanonicalKey}` · capability `{c.CapabilityId}` · area `{c.Area}` · type {c.Type} · source category {c.SourceCategory}\n");
            sb.Append($"- classification: category **{w.Category}**, subject {w.Subject}, E2E {w.E2E.Status}, proposed {w.E2E.Proposed}, surface {w.Surface}, manual {w.ManualDefault}, technical {w.TechnicalDefault}\n");
            sb.Append($"- reasons: {string.Join(" | ", w.E2E.Reasons)}\n");
            if (w.E2E.Evidence is { } ev) sb.Append($"- E2E evidence: trigger {ev.Trigger}, cross-boundary {ev.CrossBoundary} (proven {ev.CrossBoundaryProven}), outcome {ev.Outcome}, source {ev.Source}\n");
            sb.Append($"- systems: {string.Join(", ", c.ParticipatingSystems ?? [])}\n");
            sb.Append($"- sources: {string.Join("; ", c.Evidence.Select(e => $"{e.Kind}:{e.Reference}"))}\n");
            sb.Append($"- purpose: {c.Purpose}\n- expected: {c.ExpectedBehaviour ?? "(none — needs clarification)"}\n");
            sb.Append($"- preconditions: {string.Join(" | ", c.Preconditions)}\n- prerequisites: {string.Join(" | ", c.Prerequisites)}\n- test data: {string.Join(" | ", c.TestDataNeeds)}\n");
            sb.Append($"- existing tests: {string.Join(", ", c.ExistingTests.Select(t => t.Name))}\n- steps:\n");
            foreach (var st in c.Steps) sb.Append($"  1. {st.Action}{(st.Expected is { Length: > 0 } x ? $" → {x}" : "")}\n");
        }
        File.WriteAllText(Path.Combine(outDir, "m2lb-e2e-audit.md"), sb.ToString(), new UTF8Encoding(false));
    }
}
