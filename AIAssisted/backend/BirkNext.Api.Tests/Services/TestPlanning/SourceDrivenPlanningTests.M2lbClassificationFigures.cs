using System.IO.Compression;
using System.Text;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.TestInfrastructure;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Real-archive check (2026-12-04): M2LB.zip's specification documents, the M2LB default classification rules, and what Testoversikt's manual view
/// counts per document — acceptance scenarios and requirements without a scenario — with the rules on. Writes the figures to
/// %TEMP%/birknext-m2lb-classification.txt.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    [RealArchiveFact("M2LB.zip")]
    [Trait("Category", RealArchiveTestGate.Category)]
    public async Task M2lb_default_rules_and_the_manual_figures_per_specification()
    {
        var documents = new List<(string Path, string Text)>();
        using (var zip = ZipFile.OpenRead(RealArchiveTestGate.Path("M2LB.zip")!))
            foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith("/spec.md", StringComparison.OrdinalIgnoreCase) && e.FullName.Contains("specs/", StringComparison.Ordinal)
                || e.FullName.StartsWith("docs/analysis/", StringComparison.Ordinal) && e.FullName.EndsWith(".md", StringComparison.Ordinal)
                || e.FullName.StartsWith("docs/operations/", StringComparison.Ordinal) && e.FullName.EndsWith(".md", StringComparison.Ordinal)))
            {
                using var reader = new StreamReader(e.Open());
                documents.Add((e.FullName, await reader.ReadToEndAsync()));
            }
        var snapshot = await ImportWithProvenanceAsync("imp-m2lb-cls", "m2lb", 'm', DateTimeOffset.UtcNow, [.. documents]);
        var project = SpecificationCatalogService.ProjectKeyOf("imp-m2lb-cls");
        var store = new ScenarioClassificationStore(Path.Combine(_dir, "classification-m2lb"));
        await using var db = Context();
        var x = Services(db, classification: store);
        var discovery = await x.Discovery.DiscoverAsync(new ScenarioDiscoveryRequest { ProjectKey = project, SnapshotId = snapshot, MemberSnapshotIds = [snapshot] }, default);
        var settings = await x.Plans.ClassificationSettingsAsync(project, default);
        var overview = await x.Plans.OverviewAsync(project, default);
        var status = await x.Plans.ClassificationStatusAsync(project, default);

        static string Key(string? path, string identity) => $"{(path ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant()}|{identity}";
        var technical = overview.MethodDecisions.Where(d => d.Kind == ScenarioTestKind.Technical && d.SourceIdentity is not null)
            .Select(d => Key(d.SpecificationPath, d.SourceIdentity!)).ToHashSet(StringComparer.Ordinal);
        var report = new StringBuilder();
        report.AppendLine($"documents {documents.Count}, discovery candidates {discovery.Candidates.Count} (specification {discovery.Candidates.Count(c => c.CapabilityId == "specification")}), seed {settings?.Seed}, rules {settings?.Rules.Count}, enabled {settings?.Enabled}");
        report.AppendLine($"decisions {overview.MethodDecisions.Count}, technical {technical.Count}; status technical-by-rules {status.TechnicalByRules}, new modules {string.Join(",", status.NewModules.Select(m => m.Module))}");
        int allScenarios = 0, allRequirements = 0, manualScenarios = 0, manualRequirements = 0;
        foreach (var spec in overview.Specifications.OrderBy(s => s.Path, StringComparer.OrdinalIgnoreCase))
        {
            var scen = spec.Scenarios.Count(s => !s.RequirementOnly);
            var req = spec.Scenarios.Count(s => s.RequirementOnly);
            var mScen = spec.Scenarios.Count(s => !s.RequirementOnly && !technical.Contains(Key(spec.Path, s.Identity)));
            var mReq = spec.Scenarios.Count(s => s.RequirementOnly && !technical.Contains(Key(spec.Path, s.Identity)));
            allScenarios += scen; allRequirements += req; manualScenarios += mScen; manualRequirements += mReq;
            var rule = settings is null ? null : ScenarioClassification.RuleFor(spec.Path, null, settings);
            report.AppendLine($"{spec.Path} | scenarios {scen} → manual {mScen} | requirements {req} → manual {mReq} | rule {rule?.Kind.ToString() ?? "-"}");
        }
        // The rules alone (what Testoversikt shows before a discovery) versus the rules plus a complete discovery; DIFF lines name the rows.
        var rulesOnlyManual = 0;
        foreach (var spec in overview.Specifications)
            foreach (var sc in spec.Scenarios)
            {
                var byRow = settings is not null && ScenarioClassification.RuleFor(spec.Path, sc.RequirementOnly ? null : sc.StoryId, settings)?.Kind == ScenarioTestKind.Technical;
                var byAll = technical.Contains(Key(spec.Path, sc.Identity));
                if (!byRow && !sc.RequirementOnly) rulesOnlyManual++;
                if (byRow != byAll) report.AppendLine($"DIFF {spec.Path} | {sc.Identity} | story {sc.StoryId ?? "-"} | requirementOnly {sc.RequirementOnly} | row {byRow} | discovery {byAll}");
            }
        report.AppendLine($"TOTAL scenarios {allScenarios} → manual {manualScenarios}; requirements without scenario {allRequirements} → manual {manualRequirements}");
        report.AppendLine($"RULES ONLY scenarios → manual {rulesOnlyManual}");
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "birknext-m2lb-classification.txt"), report.ToString());
        overview.Specifications.Should().NotBeEmpty();
    }
}
