using System.Text.Json;
using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.MessagingReview;
using BirkNext.Api.Services.Specifications;
using BirkNext.Integrations;
using BirkNext.SourceEvidence;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-14: «Meldinger røyktest» is seeded by the shared seed rule for an application whose import uses Wolverine — once (reading the plans again
/// never adds a second), with all its cases, editable (not protected) — and never for an import without reviewed messaging.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private async Task<string> ImportWithMessagingAsync(string importId, string repositoryKey, BirkNext.MessagingReview.MessagingSourceEvidence? messaging)
    {
        var id = Guid.NewGuid();
        await using var db = Context();
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord
        {
            Id = id, EnvironmentId = "", IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = DateTimeOffset.UtcNow,
            EvidenceJson = JsonSerializer.Serialize(new IqrSourceSnapshot
            {
                Id = id, Archive = new SourceArchive("shop.zip", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 10, "shop.zip"), AnalyzedAt = DateTimeOffset.UtcNow,
                Repository = new SourceRepositoryIdentity(repositoryKey, repositoryKey.ToUpperInvariant(), "Archive file name"), MessagingEvidence = messaging,
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync();
        await new SpecificationCatalogService(db).CaptureAsync(importId, "shop.zip", id, [new SpecificationCatalogService.Document(SpecPath, Spec(A))], default);
        return SpecificationCatalogService.ProjectKeyOf(importId);
    }

    private static async Task<List<TestPlanDraftRecord>> MessagingRowsAsync(AppDbContext db, string application) =>
        await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains($"meldinger-royktest:{application}")).ToListAsync();

    [Fact]
    public async Task Meldinger_royktest_is_seeded_once_for_an_application_that_uses_Wolverine()
    {
        var project = await ImportWithMessagingAsync("import-shop-msg", "shop-msg", MessagingSourceAnalyzer.Analyze(BirkNext.Api.Tests.Services.MessagingReview.MessagingReviewFixture.Shop()));
        await using var db = Context();
        var x = Services(db);

        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        var rows = await MessagingRowsAsync(db, "shop-msg");
        rows.Should().ContainSingle("reading the plans twice never seeds a second «Meldinger røyktest»");
        var plan = await x.Plans.DraftAsync(rows[0].Id, default);
        plan.PlanName.Should().Be(MessagingReviewCaseChecks.PlanName);
        plan.Cases.Should().HaveCount(8);
        plan.Cases.Count(c => MessagingReviewCaseChecks.IsReviewChecked(c.Edits)).Should().Be(5, "MSG-01..05 are checked by the stand-in; the QA cases are manual");
    }

    [Fact]
    public async Task Meldinger_royktest_is_not_seeded_without_reviewed_messaging()
    {
        var project = await ImportWithMessagingAsync("import-shop-nomsg", "shop-nomsg", null);
        await using var db = Context();
        var x = Services(db);

        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        (await MessagingRowsAsync(db, "shop-nomsg")).Should().BeEmpty();
    }
}
