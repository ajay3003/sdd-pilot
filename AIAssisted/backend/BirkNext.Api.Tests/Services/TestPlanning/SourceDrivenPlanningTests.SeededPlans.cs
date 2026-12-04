using System.Runtime.CompilerServices;
using System.Text.Json;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.TestPlanning;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Seeded test plans (2026-12-04): the two Renovate plans for M2LB (US 51518 M2LB.Common and US 52393 the school-attendance modules) are created
/// automatically once per application, like the protected plans, but are ordinary plans afterwards — they can be archived and deleted, are not
/// created again while they exist, and are not marked protected. The expected content is read from the definition files (raw JSON).
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    private static readonly string[] SeededKeys = ["m2lb-common-renovate", "m2lb-renovate-skolenaervaer"];

    private static JsonElement PlanFile(string key, [CallerFilePath] string here = "")
    {
        var backend = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(backend, "BirkNext.Api", "Services", "TestPlanning", "PermanentPlans", key + ".json"))).RootElement.Clone();
    }

    private static async Task<List<TestPlanDraft>> SeededPlansAsync(BirkNext.Api.Data.AppDbContext db) =>
        [.. (await db.TestPlanDrafts.IgnoreQueryFilters().AsNoTracking().Where(r => r.ContentJson.Contains("seedKey")).ToListAsync())
            .Select(r => JsonSerializer.Deserialize<TestPlanDraft>(r.ContentJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!)];

    [Fact]
    public void The_Renovate_plan_definitions_are_seeded_not_protected_and_valid()
    {
        foreach (var key in SeededKeys)
        {
            var definition = PermanentTestPlans.All.Single(d => d.Key == key);
            definition.Protected.Should().BeFalse(key);
            definition.ApplicationKey.Should().Be(M2lb);
            PlanFile(key).GetProperty("protected").GetBoolean().Should().BeFalse();
        }
        PermanentTestPlans.All.Where(d => d.Protected).Select(d => d.Key).Should().BeEquivalentTo(["m03-manuell-integrasjonstest", "m2lb-admin-manuell-tilgangstest"],
            "M03 and Admin stay protected");
        PermanentTestPlans.All.Single(d => d.Key == "m2lb-common-renovate").Cases.Select(c => c.Id).Should().Equal(
            "REN-01", "REN-02", "REN-03", "REN-04", "REN-05", "REN-06", "REN-07", "REN-08", "REN-09", "REN-10", "REN-11");
        PermanentTestPlans.All.Single(d => d.Key == "m2lb-renovate-skolenaervaer").Cases.Select(c => c.Id).Should().Equal("R52-01", "R52-02", "R52-03", "R52-04", "R52-05", "R52-06");
    }

    [Fact]
    public async Task The_Renovate_plans_are_seeded_once_for_M2LB_with_the_Seeded_mark_and_their_cases()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);

        var workspace = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);

        var seeded = await SeededPlansAsync(db);
        seeded.Select(p => p.SeedKey).Should().BeEquivalentTo(SeededKeys, "one plan per definition, never a second one");
        seeded.Should().OnlyContain(p => p.PermanentKey == null, "a seeded plan is not protected");
        foreach (var key in SeededKeys)
        {
            var file = PlanFile(key);
            var plan = seeded.Single(p => p.SeedKey == key);
            var summary = workspace.Drafts.Single(d => d.Id == plan.Id);
            (summary.PlanName, summary.Seeded, summary.Permanent, summary.Cases).Should().Be((file.GetProperty("planName").GetString(), true, false, file.GetProperty("cases").GetArrayLength()));
            plan.Suites.Select(s => s.Name).Should().Equal(file.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("name").GetString()));
            plan.DeliveryLabel.Should().Be(file.GetProperty("deliveryLabel").GetString());
        }
        // The open question about automerge for MAJOR updates starts the case as «Må avklares».
        var common = await x.Plans.DraftAsync(seeded.Single(p => p.SeedKey == "m2lb-common-renovate").Id, default);
        common.Cases.Single(c => c.Edits.Title!.StartsWith("REN-06", StringComparison.Ordinal)).Review.Should().Be(TestCaseReviewState.NeedsClarification);
    }

    [Fact]
    public async Task A_seeded_plan_can_be_archived_and_deleted_and_is_not_seeded_again()
    {
        var project = await ImportApplicationAsync("import-m2lb-seed-life", M2lb, "M2LB.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        var seeded = await SeededPlansAsync(db);
        var common = await x.Plans.DraftAsync(seeded.Single(p => p.SeedKey == "m2lb-common-renovate").Id, default);
        var schools = await x.Plans.DraftAsync(seeded.Single(p => p.SeedKey == "m2lb-renovate-skolenaervaer").Id, default);

        var copy = await x.Plans.DuplicateAsync(common.Id, new DuplicatePlanRequest("Renovate – kopi", null, null), "tester", default);
        copy.SeedKey.Should().BeNull("a copy is an ordinary plan");
        common = await x.Plans.DraftAsync(common.Id, default);
        await x.Plans.ArchiveAsync(common.Id, new TestPlanLifecycleRequest(common.Revision), "tester", default);
        await x.Plans.DeleteAsync(schools.Id, new DeleteTestPlanRequest(schools.Revision, schools.PlanName), "tester", default);

        var after = await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        after.Drafts.Should().NotContain(d => d.Seeded, "an archived or deleted seeded plan is not brought back");
        (await SeededPlansAsync(db)).Should().HaveCount(2, "nothing is created again");
    }
}
