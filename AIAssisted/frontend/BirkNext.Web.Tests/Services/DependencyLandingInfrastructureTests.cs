using BirkNext.SourceEvidence;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-08 (real-data check: the Terraform components of M2LB were never offered on the Dependency Review landing, because the
/// project link is the application id and ProjectName is the component's own name): which infrastructure the landing offers.</summary>
public sealed class DependencyLandingInfrastructureTests
{
    private const string M2lb = "app-m2lb";
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private static (SddProjectImportRecord Import, ReviewSourceSnapshot Snapshot) Import(string name, string? app, string status = "Ready",
        string[]? roles = null, int minutes = 0)
    {
        var snapshot = new ReviewSourceSnapshot { SnapshotId = Guid.NewGuid(), RepositoryKey = name.ToLowerInvariant(), Repository = name, SourceStatus = status, AnalyzedAt = T0.AddMinutes(minutes) };
        var import = new SddProjectImportRecord { ImportId = "import-" + Guid.NewGuid().ToString("N")[..8], ProjectName = name, ApplicationId = app, SourceSnapshotId = snapshot.SnapshotId };
        import.ConfirmedRoles.AddRange(roles ?? []);
        return (import, snapshot);
    }

    private static (List<ReviewSourceSnapshot> Project, List<ReviewSourceSnapshot> Unlinked) Find(params (SddProjectImportRecord Import, ReviewSourceSnapshot Snapshot)[] all) =>
        DependencyLandingInfrastructure.Find([.. all.Select(a => a.Import)], all[0].Import, [.. all.Select(a => a.Snapshot)], all[0].Snapshot.RepositoryKey);

    [Fact]
    public void A_component_of_the_same_application_with_the_infrastructure_role_is_offered_although_its_name_differs()
    {
        var (project, unlinked) = Find(Import("M2LB", M2lb), Import("Terraform-iac-m2lb", M2lb, roles: ["Infrastructure"]), Import("M2LB.Common", M2lb));

        project.Select(s => s.Repository).Should().Equal("Terraform-iac-m2lb");
        unlinked.Should().BeEmpty();
    }

    [Fact]
    public void A_component_without_a_role_is_offered_when_its_snapshot_is_infrastructure_only()
    {
        var (project, _) = Find(Import("M2LB", M2lb), Import("Terraform-iac-m2lbm01", M2lb, DependencyLandingInfrastructure.InfrastructureOnly));

        project.Select(s => s.Repository).Should().Equal("Terraform-iac-m2lbm01");
    }

    [Fact]
    public void Infrastructure_imported_as_its_own_project_is_offered_apart_and_a_real_other_project_is_not()
    {
        var (project, unlinked) = Find(
            Import("M2LB", M2lb),
            Import("Terraform-BasicOpsInfra_M2LBM01", "app-ops", DependencyLandingInfrastructure.InfrastructureOnly),
            Import("Tiltak 2", "app-tiltak"),
            Import("Tiltak 2 infra", "app-tiltak", DependencyLandingInfrastructure.InfrastructureOnly));

        project.Should().BeEmpty();
        unlinked.Select(s => s.Repository).Should().Equal(["Terraform-BasicOpsInfra_M2LBM01"], "an application with application code is a project, not loose infrastructure");
    }

    [Fact]
    public void The_reviewed_repository_itself_is_never_offered_and_each_repository_once_with_its_newest_snapshot()
    {
        var current = Import("M2LB", M2lb);
        var older = Import("Terraform-iac-m2lb", M2lb, roles: ["Infrastructure"], minutes: 1);
        var newer = Import("Terraform-iac-m2lb", M2lb, roles: ["Infrastructure"], minutes: 5);
        newer = (newer.Import, newer.Snapshot with { RepositoryKey = older.Snapshot.RepositoryKey });

        var (project, _) = Find(current, older, newer, (Import("M2LB", M2lb, roles: ["Infrastructure"]).Import, current.Snapshot));

        project.Should().ContainSingle().Which.SnapshotId.Should().Be(newer.Snapshot.SnapshotId);
    }

    [Fact]
    public void Without_an_application_id_the_project_name_is_the_link()
    {
        var current = Import("M2LB", null);
        var infra = Import("Infra", null, roles: ["Infrastructure"]);
        infra.Import.ProjectName = "M2LB";

        Find(current, infra).Project.Should().ContainSingle();
    }
}
