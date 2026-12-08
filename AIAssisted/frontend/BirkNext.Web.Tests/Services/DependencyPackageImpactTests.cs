using BirkNext.Dependencies;
using BirkNext.SourceArchitecture;
using BirkNext.SourceEvidence;
using BirkNext.TestPlanning;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// 2026-12-08 (user: «what if this package gets a major update?» — audit R1–R8, then «implement»): package → modules → connected modules → test cases
/// to run, from the current snapshot's files only. Each test guards one risk of the audit.
/// </summary>
public sealed class DependencyPackageImpactTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);

    private static DependencyReviewResult Review(params DeclaredDependency[] deps) => new()
    {
        CompletedAt = At, Repositories = [new RepositoryDependencyReview { Repository = "M2LB", Dependencies = [.. deps] }],
    };

    private static DeclaredDependency Nuget(string package, params string[] projects) =>
        new() { Manager = "nuget", DepType = "nuget", PackageName = package, CurrentValue = "1.0.0", OwnerFile = "Directory.Packages.props", ReferencedBy = [.. projects] };

    private static ArchitectureSnapshot Architecture() => new()
    {
        Components =
        [
            new ArchitectureComponent { Id = "svc", Name = "SkoleService.Api", Module = "SkoleService", SourceProject = "SkoleService/src/SkoleService.Api/SkoleService.Api.csproj" },
            new ArchitectureComponent { Id = "adp", Name = "SkoleAdapter.Worker", Module = "SkoleAdapter", SourceProject = "SkoleAdapter/src/SkoleAdapter.Worker/SkoleAdapter.Worker.csproj" },
            new ArchitectureComponent { Id = "rcv", Name = "Receiver", Module = "MeldingsutvekslerReceiver", SourceProject = "MeldingsutvekslerReceiver/Receiver.csproj" },
        ],
        Dependencies = [new ArchitectureDependency { Id = "d1", FromComponentId = "adp", ToId = "svc", DependencyType = ArchitectureDependencyType.Http }],
        MessagingChannels =
        [
            new MessagingChannel { Id = "q", Name = "skole-hendelser", Producers = [new("svc", ChannelRole.Producer, ArchitectureEvidenceState.Confirmed, null, [])],
                Consumers = [new("rcv", ChannelRole.Consumer, ArchitectureEvidenceState.Confirmed, null, [])] },
        ],
    };

    private static ManualTestingOverview Testplans(params OverviewCase[] cases) => new()
    {
        ProjectKey = "m2lb", ComputedAt = At,
        Specifications =
        [
            new OverviewSpecification("SkoleService/specs/001/spec.md", "SkoleService", "001", []),
            new OverviewSpecification("SkoleAdapter/specs/001/spec.md", "SkoleAdapter", "001", []),
            new OverviewSpecification("MeldingsutvekslerReceiver/specs/001/spec.md", "MeldingsutvekslerReceiver", "001", []),
        ],
        Cases = [.. cases],
    };

    private static OverviewCase Case(string module, string plan, TestCaseReviewState review = TestCaseReviewState.Accepted, ScenarioTestKind? kind = ScenarioTestKind.Manual) =>
        new() { PlanId = Guid.NewGuid(), PlanName = plan, CaseId = Guid.NewGuid().ToString("N"), Title = "t", Module = module, Review = review, TestKind = kind };

    [Fact]
    public void A_package_maps_to_its_modules_with_connections_one_step_out_and_the_test_cases_to_run()
    {
        var im = DependencyPackageImpact.Build("Azure.Messaging.ServiceBus",
            Review(Nuget("Azure.Messaging.ServiceBus", "SkoleService/src/SkoleService.Api/SkoleService.Api.csproj")), Architecture(),
            Testplans(Case("SkoleService", "Iterasjon 14"), Case("SkoleService", "M03", TestCaseReviewState.Generated, ScenarioTestKind.Technical), Case("SkoleAdapter", "M03")), At);

        var m = im.Modules.Should().ContainSingle().Subject;
        m.Module.Should().Be("SkoleService");
        m.UsedIn.Should().Equal("SkoleService.Api");
        m.ConnectedTo.Should().Equal("Receiver (MeldingsutvekslerReceiver)", "SkoleAdapter.Worker (SkoleAdapter)");
        (m.Cases, m.Approved, m.Manual, m.Technical).Should().Be((2, 1, 1, 1));
        m.Plans.Should().Equal("Iterasjon 14", "M03");
        im.NotLinked.Should().BeEmpty();
        im.Notes.Should().Contain(DependencyPackageImpact.NotAGuarantee, "R1: tests to run, never «covered»").And.Contain(DependencyPackageImpact.DirectOnly);
    }

    [Fact]
    public void A_module_without_test_cases_is_a_gap_with_zero_cases_and_a_path_no_module_matches_is_listed_not_dropped()
    {
        var im = DependencyPackageImpact.Build("Polly", Review(Nuget("Polly", "SkoleAdapter/src/SkoleAdapter.Worker/SkoleAdapter.Worker.csproj", "Tools/Seed/Seed.csproj")),
            Architecture(), Testplans(Case("SkoleService", "M03")), At);
        im.Modules.Single().Should().Match<PackageImpactModule>(x => x.Module == "SkoleAdapter" && x.Cases == 0);
        im.NotLinked.Should().ContainSingle().Which.Should().Be("Tools/Seed/Seed.csproj", "R2: «Tools» is not one of Testoversikt's modules");
    }

    [Fact]
    public void Module_names_use_the_projects_spelling_and_a_dockerfile_maps_by_its_folder()
    {
        var docker = new DeclaredDependency { Manager = "dockerfile", DepType = "final", PackageName = "mcr.microsoft.com/dotnet/aspnet", OwnerFile = "skoleservice/Dockerfile" };
        var im = DependencyPackageImpact.Build("mcr.microsoft.com/dotnet/aspnet", Review(docker), null, Testplans(), At);
        im.Modules.Single().Module.Should().Be("SkoleService", "R2 + R7: folder → module, case ignored, the project's spelling");
        im.Modules.Single().UsedIn.Should().Equal("skoleservice/Dockerfile");
        im.ArchitectureRead.Should().BeFalse();
        im.Notes.Should().Contain(n => n.Contains("no architecture"));
    }

    [Fact]
    public void A_package_used_in_nearly_every_module_says_so()
    {
        var modules = new[] { "A", "B", "C", "D" };
        var overview = new ManualTestingOverview { ComputedAt = At, Specifications = [.. modules.Select(m => new OverviewSpecification($"{m}/specs/1/spec.md", m, "1", []))] };
        var im = DependencyPackageImpact.Build("Microsoft.Extensions.Logging", Review(Nuget("Microsoft.Extensions.Logging", "A/a.csproj", "B/b.csproj", "C/c.csproj")), null, overview, At);
        im.NearlyAllModules.Should().BeTrue("R4: 3 of 4 modules");
        DependencyPackageImpact.Build("X", Review(Nuget("X", "A/a.csproj")), null, overview, At).NearlyAllModules.Should().BeFalse();
    }

    [Fact]
    public void Without_testplans_the_modules_still_show_and_the_reader_is_told_why_there_are_no_tests()
    {
        var im = DependencyPackageImpact.Build("Polly", Review(Nuget("Polly", "SkoleService/src/SkoleService.Api/SkoleService.Api.csproj")), Architecture(), null, At);
        im.TestplansRead.Should().BeFalse();
        im.Modules.Single().Module.Should().Be("SkoleService");
        im.Notes.Should().Contain(n => n.StartsWith("Testplans not read"));
    }

    [Fact]
    public void Evidence_status_counts_own_runs_and_a_result_older_than_the_snapshot_is_never_passed()
    {
        OverviewCase Ran(ScenarioExecutionStatus? status, DateTimeOffset? at, string? env = "TT02") =>
            Case("SkoleService", "M03") with { Execution = status, ExecutedAt = at, ExecutedIn = env };
        var im = DependencyPackageImpact.Build("Polly", Review(Nuget("Polly", "SkoleService/x.csproj")), null,
            Testplans(Ran(ScenarioExecutionStatus.Passed, At.AddHours(2)), Ran(ScenarioExecutionStatus.Failed, At.AddHours(3), "QA"),
                Ran(ScenarioExecutionStatus.Passed, At.AddDays(-5)), Ran(null, null), Ran(ScenarioExecutionStatus.NotRun, null)), At);
        var m = im.Modules.Single();
        (m.Passed, m.Failed, m.Blocked, m.RunBeforeSnapshot, m.NeverRun).Should().Be((1, 1, 0, 1, 2));
        m.Environments.Should().Equal("QA", "TT02");
        im.Notes.Should().Contain(DependencyPackageImpact.OwnRunsOnly, "pipeline results are never read (no Azure DevOps)");
    }

    [Fact]
    public void Sources_read_at_different_times_are_called_out()
    {
        var im = DependencyPackageImpact.Build("Polly", Review(Nuget("Polly", "SkoleService/x.csproj")), null, Testplans() with { ComputedAt = At.AddDays(3) }, At);
        im.Notes.Should().Contain(n => n.Contains("different times"), "R5");
        DependencyPackageImpact.Build("Polly", Review(Nuget("Polly", "SkoleService/x.csproj")), null, Testplans(), At).Notes.Should().NotContain(n => n.Contains("different times"));
    }

    // ── «See what the change affects» (item 2): previous vs new import per repository ─────────────────────────────────────────────────────────

    private static ReviewSourceSnapshot Snap(string repo, Guid id, int day) =>
        new() { SnapshotId = id, RepositoryKey = repo.ToLowerInvariant(), Repository = repo, AnalyzedAt = At.AddDays(day) };

    [Fact]
    public void A_reimported_repository_gets_its_previous_and_newest_snapshot_and_a_once_imported_one_gets_none()
    {
        Guid main1 = Guid.NewGuid(), common1 = Guid.NewGuid(), common2 = Guid.NewGuid(), common3 = Guid.NewGuid();
        var snapshots = new[] { Snap("M2LB", main1, 0), Snap("M2LB.Common", common1, 0), Snap("M2LB.Common", common2, 2), Snap("M2LB.Common", common3, 1) };
        var scope = new ReviewSourceScope
        {
            Primary = new SourceScopeEntry { SnapshotId = main1, RepositoryKey = "m2lb", Repository = "M2LB" },
            Related = [new SourceScopeEntry { SnapshotId = common2, RepositoryKey = "m2lb.common", Repository = "M2LB.Common" }],
        };
        var pair = DependencyPackageImpact.ChangePairs(scope, snapshots).Should().ContainSingle("M2LB was imported once").Subject;
        (pair.Repository, pair.Previous, pair.Latest, pair.ReviewedIsLatest).Should().Be(("M2LB.Common", common3, common2, true), "newest vs the one just before it, by time");
        pair.ImpactAnalysisHref.Should().Be($"/impact-analysis?baseline={common3}&current={common2}");
    }

    [Fact]
    public void A_review_of_an_older_import_says_a_newer_one_exists()
    {
        Guid old = Guid.NewGuid(), @new = Guid.NewGuid();
        var scope = new ReviewSourceScope { Primary = new SourceScopeEntry { SnapshotId = old, RepositoryKey = "m2lb", Repository = "M2LB" } };
        var pair = DependencyPackageImpact.ChangePairs(scope, [Snap("M2LB", old, 0), Snap("M2LB", @new, 1)]).Single();
        pair.ReviewedIsLatest.Should().BeFalse();
        (pair.Previous, pair.Latest).Should().Be((old, @new));
        DependencyPackageImpact.ChangePairs(null, []).Should().BeEmpty("a legacy upload has no snapshots");
    }
}
