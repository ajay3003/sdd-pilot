using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Tests.TestInfrastructure;
using FluentAssertions;
using Xunit;
using D = BirkNext.Api.Services.TestPlanning.TestScenarioDiscoveryEngine;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Testoversikt correction (2026-12-03): an oracle for the M2LB → SkoleService figures of Testoversikt («Testgrunnlag», priorities, «docs»).
/// The acceptance scenarios and their priorities are counted from the RAW spec.md text (numbered «**Given**» lines under «### User Story N … (Priority:
/// Pn)»), independently of the discovery; the catalog the overview reads (<see cref="SpecificationEvidenceBuilder.BuildAll"/> over every Markdown
/// file of the archive, the import's rule) is then compared with it, and the requirements of every SkoleService document that is not under specs/
/// are listed with their identity and wording (set BIRKNEXT_E2E_AUDIT_OUT to write the evidence).
/// </summary>
public sealed class TestoversiktSkoleServiceOracleTests
{
    private const string Spec = "SkoleService/specs/001-skoleservice/spec.md";

    private static List<SpecificationCatalogService.Document> Documents()
    {
        using var zip = ZipFile.OpenRead(M2lbArchive.Path() ?? throw new FileNotFoundException("M2LB.zip is not available; the test should have been skipped."));
        return [.. zip.Entries.Where(e => e.Length > 0 && e.FullName.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Select(e =>
        {
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            return new SpecificationCatalogService.Document(e.FullName.Replace('\\', '/'), r.ReadToEnd());
        })];
    }

    /// <summary>Independent count: numbered «**Given**» items per user story, with the story's stated priority (a header may wrap one line).</summary>
    internal static List<(int Story, string Priority, int Scenarios)> RawStories(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var result = new List<(int, string, int)>();
        for (var i = 0; i < lines.Length; i++)
        {
            var head = Regex.Match(lines[i], @"^### User Story (\d+)\b");
            if (!head.Success) continue;
            var header = lines[i] + " " + (i + 1 < lines.Length ? lines[i + 1] : "");
            var priority = Regex.Match(header, @"Priority:\s*(P\d)").Groups[1].Value;
            var n = 0;
            for (var j = i + 1; j < lines.Length && !lines[j].StartsWith("### ", StringComparison.Ordinal) && !lines[j].StartsWith("## ", StringComparison.Ordinal); j++)
                if (Regex.IsMatch(lines[j], @"^\s*\d+\.\s+\*\*Given\*\*")) n++;
            result.Add((int.Parse(head.Groups[1].Value), priority, n));
        }
        return result;
    }

    [M2lbArchiveFact]
    public void SkoleService_acceptance_scenarios_priorities_and_requirement_only_records_match_an_independent_count()
    {
        var documents = Documents();
        var raw = RawStories(documents.Single(d => d.Path == Spec).Content);
        var catalog = SpecificationEvidenceBuilder.BuildAll(documents).Where(e => e.Path.StartsWith("SkoleService/", StringComparison.Ordinal)).ToList();
        var multi = catalog.Count > 1;
        var rows = catalog.Select(e =>
        {
            var candidates = D.SeparateTwins(D.FromSpecification("m2lb", e.Evidence with { ArtifactScope = multi ? e.Path : null }).Candidates
                    .Where(c => c.CapabilityId == D.Specification && c.SourceIdentity.Length > 0))
                .DistinctBy(c => c.SourceIdentity, StringComparer.Ordinal).ToList();
            var acceptance = candidates.Where(c => !c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal)).ToList();
            var requirementOnly = candidates.Where(c => c.CanonicalKey.StartsWith("requirement:", StringComparison.Ordinal)).ToList();
            return (e.Path, Acceptance: acceptance, RequirementOnly: requirementOnly, e.Evidence);
        }).ToList();

        var spec = rows.Single(r => r.Path == Spec);
        spec.Acceptance.Should().HaveCount(raw.Sum(s => s.Scenarios), "every numbered Given of the spec is one acceptance scenario");
        foreach (var p in raw.Select(s => s.Priority).Distinct())
            spec.Acceptance.Count(c => c.Story?.Priority?.Trim() == p).Should().Be(raw.Where(s => s.Priority == p).Sum(s => s.Scenarios), $"priority {p}");
        var others = rows.Where(r => r.Path != Spec).ToList();
        others.Should().OnlyContain(r => r.Acceptance.Count == 0, "no other SkoleService document states acceptance scenarios");

        var outDir = Environment.GetEnvironmentVariable("BIRKNEXT_E2E_AUDIT_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        var sb = new StringBuilder($"# Testoversikt oracle — M2LB SkoleService (archive {M2lbArchive.Sha256()[..12]})\n\n");
        sb.Append("## Independent count (raw spec.md)\n\n| Story | Priority | Acceptance scenarios |\n|---|---|---|\n");
        foreach (var s in raw) sb.Append($"| US{s.Story} | {s.Priority} | {s.Scenarios} |\n");
        sb.Append($"| **Total** | | **{raw.Sum(s => s.Scenarios)}** |\n\n## Catalog documents (the overview's rows)\n\n| Document | Acceptance | Requirements without scenario |\n|---|---|---|\n");
        foreach (var r in rows) sb.Append($"| {r.Path} | {r.Acceptance.Count} | {r.RequirementOnly.Count} |\n");
        foreach (var r in others)
        {
            sb.Append($"\n## {r.Path}: requirement-only records\n\n");
            foreach (var c in r.RequirementOnly) sb.Append($"- `{c.SourceIdentity}` — {c.Title}\n");
            sb.Append($"\nStated requirements: {string.Join("; ", r.Evidence.Requirements.Select(q => $"{q.Id}: {q.Text}"))}\n");
        }
        File.WriteAllText(Path.Combine(outDir, "m2lb-testoversikt-skoleservice-oracle.md"), sb.ToString(), new UTF8Encoding(false));
    }
}
