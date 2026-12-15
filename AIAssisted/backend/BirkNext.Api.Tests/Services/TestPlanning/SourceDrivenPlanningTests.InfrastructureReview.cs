using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.Services.InfrastructureReview;
using BirkNext.InfrastructureReview;
using BirkNext.Integrations;
using BirkNext.SourceDomains;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-14: «Infrastruktur røyktest i QA» is seeded by the shared seed rule for an application whose import holds non-production Terraform — once,
/// with all five cases, editable and deletable (not protected), its description naming what is left to the developers — and never for an import
/// without Terraform or with production Terraform only. Infrastructure Review › Testplan lists it.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private async Task<string> ImportWithInfrastructureAsync(string importId, string repositoryKey, SourceEvidenceDomainsSnapshot? domains)
    {
        var id = Guid.NewGuid();
        await using var db = Context();
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord
        {
            Id = id, EnvironmentId = "", IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = DateTimeOffset.UtcNow,
            EvidenceJson = JsonSerializer.Serialize(new IqrSourceSnapshot
            {
                Id = id, Archive = new SourceArchive("shop.zip", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 10, "shop.zip"), AnalyzedAt = DateTimeOffset.UtcNow,
                Repository = new SourceRepositoryIdentity(repositoryKey, repositoryKey.ToUpperInvariant(), "Archive file name"), EvidenceDomains = domains,
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync();
        await new SpecificationCatalogService(db).CaptureAsync(importId, "shop.zip", id, [new SpecificationCatalogService.Document(SpecPath, Spec(A))], default);
        return SpecificationCatalogService.ProjectKeyOf(importId);
    }

    private static async Task<List<TestPlanDraftRecord>> InfrastructureRowsAsync(AppDbContext db, string application) =>
        await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains(InfrastructureTestPlans.Key(application))).ToListAsync();

    [Fact]
    public async Task Infrastruktur_royktest_is_seeded_once_editable_for_an_import_with_Terraform()
    {
        var project = await ImportWithInfrastructureAsync("import-shop-infra", "shop-infra", InfrastructureReviewRulesTests.Shop());
        await using var db = Context();
        var x = Services(db);

        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        var rows = await InfrastructureRowsAsync(db, "shop-infra");
        rows.Should().ContainSingle("reading the plans twice never seeds a second «Infrastruktur røyktest i QA»");
        var plan = await x.Plans.DraftAsync(rows[0].Id, default);
        plan.PlanName.Should().Be(InfrastructureReviewNames.SmokePlanName);
        plan.Cases.Select(c => c.Edits.TemplateValues?.GetValueOrDefault(PermanentTestCase.StableIdKey)).Should().BeEquivalentTo(["INFRA-01", "INFRA-02", "INFRA-03", "INFRA-04", "INFRA-05"]);
        plan.Cases.Should().OnlyContain(c => ToolTestPlans.UsesTool(c, CaseTools.InfrastructureReview));

        var listed = await x.Plans.InfrastructurePlansAsync(project, default);
        listed.Should().ContainSingle(p => p.PlanName == InfrastructureReviewNames.SmokePlanName).Which.Cases.Select(c => c.StableId).Should().Equal("INFRA-01", "INFRA-02", "INFRA-03", "INFRA-04", "INFRA-05");
    }

    [Fact]
    public async Task Infrastruktur_royktest_is_not_seeded_without_Terraform()
    {
        var project = await ImportWithInfrastructureAsync("import-shop-noinfra", "shop-noinfra", null);
        await using var db = Context();
        var x = Services(db);

        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        (await InfrastructureRowsAsync(db, "shop-noinfra")).Should().BeEmpty();
        (await x.Plans.InfrastructurePlansAsync(project, default)).Should().BeEmpty();
    }

    /// <summary>A Source Analysis snapshot of its own (no specification catalog): the Terraform ZIP imported beside the project's app ZIP.</summary>
    private async Task<Guid> SeparateSnapshotAsync(string repositoryKey, SourceEvidenceDomainsSnapshot? domains)
    {
        var id = Guid.NewGuid();
        await using var db = Context();
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord
        {
            Id = id, EnvironmentId = "", IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = DateTimeOffset.UtcNow,
            EvidenceJson = JsonSerializer.Serialize(new IqrSourceSnapshot
            {
                Id = id, Archive = new SourceArchive("infra.zip", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 10, "infra.zip"), AnalyzedAt = DateTimeOffset.UtcNow,
                Repository = new SourceRepositoryIdentity(repositoryKey, repositoryKey.ToUpperInvariant(), "Archive file name"), EvidenceDomains = domains,
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync();
        return id;
    }

    [Fact]
    public async Task Infrastruktur_royktest_is_seeded_from_the_reviewed_Terraform_snapshot_when_the_app_import_has_none()
    {
        // 2026-12-15 bug: the project's app ZIP holds no Terraform; the Terraform came in a separate import (its own snapshot), which Infrastructure
        // Review reads. The seed condition read only the app snapshot, so the Testplan tab said «No infrastructure testplan yet».
        var project = await ImportWithInfrastructureAsync("import-shop-app-only", "shop-app", null);
        var terraform = await SeparateSnapshotAsync("shop-iac", InfrastructureReviewRulesTests.Shop());
        await using var db = Context();
        var x = Services(db);

        (await x.Plans.InfrastructurePlansAsync(project, default)).Should().BeEmpty("without the reviewed snapshot the app import alone has no Terraform");
        (await InfrastructureRowsAsync(db, "shop-app")).Should().BeEmpty();

        var listed = await x.Plans.InfrastructurePlansAsync(project, default, terraform);
        listed.Should().ContainSingle(p => p.PlanName == InfrastructureReviewNames.SmokePlanName).Which.Cases.Should().HaveCount(5);
        await x.Plans.InfrastructurePlansAsync(project, default, terraform);
        (await InfrastructureRowsAsync(db, "shop-app")).Should().ContainSingle("opening the page again never seeds a second plan");
    }

    [Fact]
    public async Task A_reviewed_snapshot_without_Terraform_seeds_nothing()
    {
        var project = await ImportWithInfrastructureAsync("import-shop-app-noiac", "shop-app2", null);
        var other = await SeparateSnapshotAsync("shop-docs", null);
        await using var db = Context();
        var x = Services(db);

        (await x.Plans.InfrastructurePlansAsync(project, default, other)).Should().BeEmpty("never shown as present when it is not");
        (await InfrastructureRowsAsync(db, "shop-app2")).Should().BeEmpty();
    }

    [Fact]
    public void The_definition_is_valid_editable_and_says_what_is_left_to_the_developers()
    {
        var d = InfrastructureTestPlans.Definition("shop");
        d.Protected.Should().BeFalse("a seeded plan is always editable and deletable");
        d.Automated.Should().BeFalse("every case is run by a tester in QA: BirkNext contacts no environment");
        d.Cases.Should().HaveCount(5).And.OnlyContain(c => c.Environment == "QA" && c.ExecutionMethod == TestExecutionMethod.Manual);
        string.Join(" ", d.Description).Should().Contain("Overlates til utviklerne").And.Contain("terraform validate").And.Contain("produksjon testes aldri");
        InfrastructureTestPlans.ByKey(d.Key)!.PlanName.Should().Be(d.PlanName);
        InfrastructureTestPlans.ByKey("meldinger-royktest:shop").Should().BeNull();
    }

    [Fact]
    public void Only_non_production_Terraform_seeds_the_plan()
    {
        InfrastructureTestPlans.Applies(null).Should().BeFalse();
        InfrastructureTestPlans.Applies(InfrastructureReviewRulesTests.Shop().Infrastructure).Should().BeTrue();
        var prodOnly = new InfrastructureEvidence
        {
            Resources = [new() { Id = "prod/azurerm_key_vault.kv", ResourceType = "azurerm_key_vault", LogicalName = "kv", File = "prod/main.tf", Line = 1, Environment = new(SourceEnvironmentKind.Production, "prod") }],
        };
        InfrastructureTestPlans.Applies(prodOnly).Should().BeFalse("production Terraform is never shown, so it seeds nothing");
    }
}
