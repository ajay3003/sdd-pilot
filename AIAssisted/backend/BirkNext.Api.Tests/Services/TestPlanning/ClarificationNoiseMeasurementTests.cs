using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// «Trenger avklaring» on the real M2LB archive (2026-12-02): every item of the population (module specifications with their requirements, the
/// test specification documents, the Skolenærvær guide as the real app seeds it — revision 1, Draft — and the Skolenærvær pack) through the SAME
/// rule Finn og forstå's queue uses (<see cref="ScenarioWorkQueues.Clarifications"/>). Set BIRKNEXT_E2E_AUDIT_OUT to write the rows and the summary.
/// </summary>
public sealed class ClarificationNoiseMeasurementTests
{
    internal static string Kind(DiscoveredScenario c) =>
        c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal) ? "requirement-only" : c.CapabilityId;

    [M2lbArchiveFact]
    public void Measures_why_each_item_needs_clarification()
    {
        var population = E2EPlanFidelityAuditTests.Population();
        var rows = population.Select(c => (c, kind: Kind(c), reasons: ScenarioWorkQueues.Clarifications(c, null))).ToList();
        rows.Should().NotBeEmpty();
        // 2026-12-02 (noise fix): on M2LB every item still «Trenger avklaring» has a scenario-level reason — no expected result in its source, or
        // sources that disagree — and every item without an expected result is flagged. Before: 46 flagged, 31 of them only for their source.
        static bool Genuine(DiscoveredScenario c) => string.IsNullOrWhiteSpace(c.ExpectedBehaviour) || c.Conflicts.Count > 0
            || c.Gaps.Any(g => g.Kind == EvidenceGapKind.ContradictoryEvidence);
        rows.Where(r => r.reasons.Count > 0 && !Genuine(r.c)).Select(r => r.c.CanonicalKey).Should().BeEmpty("a source-level fact is a source note, not a clarification");
        rows.Where(r => string.IsNullOrWhiteSpace(r.c.ExpectedBehaviour) && r.kind != "requirement-only" && r.reasons.Count == 0).Select(r => r.c.CanonicalKey)
            .Should().BeEmpty("a missing expected result is always said");
        rows.Where(r => r.kind == "integration-journeys" && ScenarioWorkQueues.SourceNotes(r.c).Count == 0).Should().BeEmpty("the pack's link is said as a source note");
        // The rows are written BEFORE the count is asserted, so a changed count can be inspected.
        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        if (!string.IsNullOrWhiteSpace(outDir)) Write(outDir, rows);
        rows.Count(r => r.reasons.Count > 0).Should().Be(15, "measured on M2LB: specification 1, test specification 2, guide 3, test pack 9");
    }

    private static void Write(string outDir, List<(DiscoveredScenario c, string kind, List<string> reasons)> rows)
    {
        Directory.CreateDirectory(outDir);
        string Clean(string? s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        var sb = new StringBuilder("kind\tcanonicalKey\tconfidence\thasExpected\tgaps\treasons\ttitle\n");
        foreach (var (c, kind, reasons) in rows)
            sb.Append(string.Join('\t', kind, c.CanonicalKey, c.Confidence, !string.IsNullOrWhiteSpace(c.ExpectedBehaviour),
                string.Join("|", c.Gaps.Select(g => g.Kind)), string.Join(" | ", reasons), Clean(c.Title))).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "m2lb-clarifications.tsv"), sb.ToString(), new UTF8Encoding(false));
        var summary = rows.GroupBy(r => r.kind).ToDictionary(g => g.Key, g => new
        {
            items = g.Count(),
            needClarification = g.Count(r => r.reasons.Count > 0),
            byReason = g.SelectMany(r => r.reasons.Select(x => System.Text.RegularExpressions.Regex.Replace(x, @"^\d+ åpne? spørsmål.*", "N åpne spørsmål")))
                .GroupBy(x => x).OrderByDescending(x => x.Count()).ToDictionary(x => x.Key, x => x.Count()),
            onlyReason = g.Where(r => r.reasons.Count == 1).GroupBy(r => r.reasons[0]).ToDictionary(x => x.Key, x => x.Count()),
        });
        File.WriteAllText(Path.Combine(outDir, "m2lb-clarifications-summary.json"), JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    }
}
