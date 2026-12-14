using System.Text.Json;
using BirkNext.Api.Models;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.Specifications;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Api.Tests.Services.GatewayReview;
using BirkNext.GatewayReview;
using BirkNext.Integrations;
using BirkNext.SourceEvidence;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// 2026-12-14: Gateway Review seeds «Proxy røyktest» for a project whose import has a reviewed gateway — through the shared seeding (add-missing
/// only, never a second copy, not protected, editable) — and the Testplans view judges its cases against a check run. A unique application key
/// keeps the runtime-registered definition away from the M2LB seeding tests.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private const string GatewayApp = "gw-shop-seed";

    private async Task<string> ImportGatewayApplicationAsync(string importId, GatewaySourceEvidence? gateway, string application = GatewayApp)
    {
        var id = Guid.NewGuid();
        await using var db = Context();
        db.IqrSourceSnapshots.Add(new IqrSourceSnapshotRecord
        {
            Id = id, EnvironmentId = "", IntegrationId = IqrSourceStore.SourceAnalysisOwner, AnalyzedAt = DateTimeOffset.UtcNow,
            EvidenceJson = JsonSerializer.Serialize(new IqrSourceSnapshot
            {
                Id = id, Archive = new SourceArchive("shop.zip", Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), 10, "shop.zip"), AnalyzedAt = DateTimeOffset.UtcNow,
                Repository = new SourceRepositoryIdentity(application, application.ToUpperInvariant(), "Archive file name"), GatewayEvidence = gateway,
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync();
        await new SpecificationCatalogService(db).CaptureAsync(importId, "shop.zip", id, [new SpecificationCatalogService.Document(SpecPath, Spec(A))], default);
        return SpecificationCatalogService.ProjectKeyOf(importId);
    }

    private static GatewaySourceEvidence ShopProxy() => GatewaySourceAnalyzerTests.Analyze(
        ("src/Shop.Proxy/appsettings.json", GatewaySourceAnalyzerTests.Base), ("src/Shop.Proxy/appsettings.Qa.json", GatewaySourceAnalyzerTests.Qa));

    [Fact]
    public async Task Proxy_roeyktest_is_seeded_once_for_a_project_with_a_reviewed_gateway_and_is_editable()
    {
        var project = await ImportGatewayApplicationAsync("import-gw-shop", ShopProxy());
        await using var db = Context();
        var x = Services(db);

        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.GatewayCheckedPlansAsync(project, null, default);

        var key = TestPlanSuggestionService.GatewaySmokeKey(GatewayApp);
        var seeded = (await SeededPlansAsync(db)).Where(p => p.SeedKey == key).ToList();
        seeded.Should().ContainSingle("add-missing only: reading three times never makes a second copy");
        var plan = seeded.Single();
        plan.PlanName.Should().Be("Proxy røyktest");
        plan.PermanentKey.Should().BeNull("a seeded plan is not protected: it can be edited, archived and deleted");
        plan.DeliveryLabel.Should().Be("Shop Proxy (YARP)");

        var definition = PermanentTestPlans.All.Single(d => d.Key == key);
        definition.Protected.Should().BeFalse();
        definition.Automated.Should().BeTrue();
        definition.Tools.Should().Contain(CaseTools.GatewayReview);
        definition.Cases.Select(c => c.Id).Should().Equal("GW-01", "GW-02", "GW-03", "GW-04", "GW-05", "GW-06", "GW-07", "GW-08");
        definition.Cases.Where(c => c.Priority == "P1").Select(c => c.Id).Should().Equal("GW-01", "GW-02", "GW-03", "GW-04");
    }

    [Fact]
    public async Task The_Testplans_view_judges_the_smoke_cases_against_a_run()
    {
        var project = await ImportGatewayApplicationAsync("import-gw-shop-view", ShopProxy());
        await using var db = Context();
        var x = Services(db);
        var check = new GatewayCheck("orders:anonymous", GatewayCheckKind.Anonymous, "orders", "GET", "/api/orders", "none", "401 or 403");
        var unknown = new GatewayCheck("gateway:unknown-path", GatewayCheckKind.UnknownPath, null, "GET", GatewayCheckPlanner.UnknownPathProbe, "none", "404");
        var run = new GatewayCheckRun("run-1", "qa", "QA", "https://gw.qa.example.test", "Qa", DateTimeOffset.UtcNow, null,
            [new(check, GatewayCheckOutcome.Passed, "401", []), new(unknown, GatewayCheckOutcome.Failed, "200", [])], "Shop Proxy (YARP)", null);

        var plans = await x.Plans.GatewayCheckedPlansAsync(project, run, default);
        var smoke = plans.Single(p => p.SeedKey == TestPlanSuggestionService.GatewaySmokeKey(GatewayApp));
        smoke.Cases.Single(c => c.StableId == "GW-01").Now!.Kind.Should().Be(ReviewCaseVerdictKind.Passed);
        smoke.Cases.Single(c => c.StableId == "GW-04").Now!.Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        smoke.Cases.Single(c => c.StableId == "GW-05").Now!.Kind.Should().Be(ReviewCaseVerdictKind.NotChecked, "latency did not run");

        var writes = await x.Plans.RecordGatewayReviewAsync(project, run, default);
        writes.Where(w => w.Recorded).Select(w => w.Verdict).Should().BeEquivalentTo([ReviewCaseVerdictKind.Passed, ReviewCaseVerdictKind.Failed]);
        (await x.Plans.RecordGatewayReviewAsync(project, run, default)).Should().NotContain(w => w.Recorded, "once per case and run");

        // The Story closure check reads these results (2026-12-14): case, status, when and in which testmiljø.
        var results = await x.Plans.GatewaySmokeResultsAsync(project, "Proxy røyktest", default);
        results.Select(r => r.Status).Should().BeEquivalentTo([ScenarioExecutionStatus.Passed, ScenarioExecutionStatus.Failed]);
        results.Should().OnlyContain(r => BirkNext.Api.Services.StoryClosure.MessagingReviewClosureFacts.IsQa(r.Environment));
    }

    [Fact]
    public async Task Without_a_gateway_no_smoke_plan_is_seeded()
    {
        var project = await ImportGatewayApplicationAsync("import-gw-none", new GatewaySourceEvidence(1, null, [], [], [], 0, new GatewayCodeFacts(), []), "gw-none-seed");
        await using var db = Context();
        var x = Services(db);
        (await x.Plans.GatewayCheckedPlansAsync(project, null, default)).Should().BeEmpty();
    }
}
