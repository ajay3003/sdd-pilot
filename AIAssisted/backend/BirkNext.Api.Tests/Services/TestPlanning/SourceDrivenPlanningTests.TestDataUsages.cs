using BirkNext.Api.Services.TestData;
using FluentAssertions;
using Xunit;

namespace BirkNext.Api.Tests.Services.TestPlanning;

/// <summary>
/// Test Data → «Used by» (2026-12-06) on the stored plans: the read the Test Data API makes (the project's active plans, then the alias match) finds
/// the seeded Kode 6/7 testplan of M2LB and nothing in another project's testplans.
/// </summary>
public sealed partial class SourceDrivenPlanningTests
{
    [Fact]
    public async Task Test_Data_usages_read_the_projects_seeded_testplans_and_not_another_projects()
    {
        var project = await ImportApplicationAsync("import-m2lb-tdu", M2lb, "M2LB.zip");
        var other = await ImportApplicationAsync("import-other-tdu", "repo:other-app", "Other.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(other, null, true, default);

        var mine = TestDataTestPlanReferences.Find(project, await x.Plans.ProjectDraftsAsync(project, default), ["kode67-barn", "kode67-barn-kopi"]);
        mine.Usages.Should().Contain(u => u.Alias == "kode67-barn" && u.PlanName == "Kode 6/7 – API-kall ende til ende" && u.FromBirkNext && u.CaseTitle.StartsWith("K67-API-01 "));
        mine.Usages.Should().NotContain(u => u.Alias == "kode67-barn-kopi");

        var theirs = TestDataTestPlanReferences.Find(other, await x.Plans.ProjectDraftsAsync(other, default), ["kode67-barn"]);
        theirs.Usages.Should().BeEmpty("another project's testplans are never read for this project");
    }

    /// <summary>
    /// 2026-12-06: API Quality Review → «Testplans with real calls» asks for the selected project's testplans. The plans are stored under the owner
    /// key «project:{key}»; the read compared the owner with the bare key and so found none whenever a project was selected.
    /// </summary>
    [Fact]
    public async Task API_testplans_of_the_selected_project_are_found_and_another_projects_are_not()
    {
        var project = await ImportApplicationAsync("import-m2lb-atp", M2lb, "M2LB.zip");
        var other = await ImportApplicationAsync("import-other-atp", "repo:other-app", "Other.zip");
        await using var db = Context();
        var x = Services(db);
        await x.Plans.ProjectWorkspaceAsync(project, null, true, default);
        await x.Plans.ProjectWorkspaceAsync(other, null, true, default);

        var mine = await x.Plans.ApiTestPlansAsync(project, default);
        mine.Select(p => p.SeedKey).Should().Contain("m2lb-kode67-api-ende-til-ende", "the project's seeded API testplan");
        (await x.Plans.ApiTestPlansAsync(other, default)).Should().BeEmpty("the other project has no API testplans, and M2LB's are not its");
        (await x.Plans.ApiTestPlansAsync(null, default)).Select(p => p.PlanId).Should().Contain(mine.Select(p => p.PlanId), "no project = every project");
    }
}
