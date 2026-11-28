using BirkNext.Integrations;
using BirkNext.Web.Models;
using BirkNext.Web.Services.ProjectImport;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Package vs logical application rules: a legacy workspace gets one deterministic application without anything else changing; a shared
/// package names its application; MU next to M2LB is a related source, never the primary; an unclassified package's role is never guessed.
/// </summary>
public sealed class ApplicationContextsTests
{
    private static SddProjectImportRecord Record(string name, int minutes, Guid? snapshot = null) => new()
    {
        ImportId = "import-" + name.ToLowerInvariant().Replace(' ', '-'), ProjectName = name, ArchiveFileName = name + ".zip",
        ImportedAt = new DateTimeOffset(2026, 11, 2, 7, minutes, 0, TimeSpan.Zero), SourceSnapshotId = snapshot, SourceState = snapshot is null ? "NotDetected" : "Created",
    };

    private static SourceSetupView Setup(params (SddProjectImportRecord Record, int Services, int Shared)[] packages) => new()
    {
        Snapshots = [.. packages.Select(p => new SourceSetupSnapshot(p.Record.SourceSnapshotId!.Value, p.Record.ArchiveFileName, "f", p.Record.ImportedAt, "Partial")
            { ImportId = p.Record.ImportId, Areas = [new("Application code", "Complete")], ServiceProjectCount = p.Services, SharedProjectCount = p.Shared })],
    };

    [Fact]
    public void ALegacyWorkspace_GetsOneDeterministicApplication_AndNothingElseChanges()
    {
        SddLifecycleState Legacy() => new()
        {
            ProjectImports = [Record("M2LB", 8, Guid.NewGuid()), Record("M2LB.Common", 14, Guid.NewGuid()), Record("Tiltak 2", 16, Guid.NewGuid())],
            CurrentProjectImportId = "import-tiltak-2",
        };
        var first = Legacy(); var second = Legacy();
        ApplicationContexts.Ensure(first, DateTimeOffset.UtcNow).Should().BeTrue();
        ApplicationContexts.Ensure(second, DateTimeOffset.UtcNow);

        first.Applications.Should().ContainSingle();
        first.Applications[0].Id.Should().Be(second.Applications[0].Id, "reloading an unsaved legacy workspace must not re-key its activity");
        first.Applications[0].Name.Should().Be("M2LB", "M2LB.Common names the application it belongs to");
        first.ProjectImports.Should().OnlyContain(i => i.ApplicationId == first.Applications[0].Id);
        first.CurrentApplicationId.Should().Be(first.Applications[0].Id);
        first.CurrentProjectImportId.Should().Be("import-tiltak-2", "the migration never changes what is shown");
        ApplicationContexts.Ensure(first, DateTimeOffset.UtcNow).Should().BeFalse("idempotent");
    }

    [Fact]
    public void DEF_V4_02_a_new_version_of_the_same_package_stays_shown_after_its_import_once_the_setup_classifies_it()
    {
        // «Ny versjon av eksisterende applikasjon»: two imports of the same package, both classified as the primary application source.
        var v1 = Record("Eridanus", 1, Guid.NewGuid());
        var v2 = Record("Eridanus", 5, Guid.NewGuid());
        v2.ImportId = "import-eridanus-v2";
        var lifecycle = new SddLifecycleState { ProjectImports = [v1, v2], CurrentProjectImportId = v2.ImportId };
        ApplicationContexts.Ensure(lifecycle, DateTimeOffset.UtcNow);
        var applicationId = lifecycle.Applications.Single().Id;
        var setup = Setup((v1, 1, 0), (v2, 1, 0));

        ApplicationContexts.Primary(ApplicationContexts.Packages(lifecycle, applicationId, setup))!.ImportId.Should().Be(v2.ImportId, "the newest version stands for the package");
        ApplicationContexts.DocumentImport(lifecycle, applicationId, setup, v2.ImportId).Should().Be(v2.ImportId, "the import just made current is never replaced by the older version");
        // Before the setup has classified the new snapshot (the race that made the defect order-dependent) the result is the same.
        ApplicationContexts.DocumentImport(lifecycle, applicationId, Setup((v1, 1, 0)), v2.ImportId).Should().Be(v2.ImportId);
    }

    [Fact]
    public void DEF_V4_02_different_packages_without_an_anchor_still_keep_the_first_package_as_primary()
    {
        var first = Record("Alpha", 1, Guid.NewGuid());
        var later = Record("Beta", 5, Guid.NewGuid());
        var lifecycle = new SddLifecycleState { ProjectImports = [first, later], CurrentProjectImportId = later.ImportId };
        ApplicationContexts.Ensure(lifecycle, DateTimeOffset.UtcNow);
        var setup = Setup((first, 2, 0), (later, 2, 0));
        ApplicationContexts.Primary(ApplicationContexts.Packages(lifecycle, lifecycle.Applications.Single().Id, setup))!.ImportId.Should().Be(first.ImportId, "unchanged rule for distinct packages");
    }

    [Fact]
    public void MuNextToM2lb_IsARelatedSource_TheApplicationKeepsM2lbAsPrimary_InAnyOrder()
    {
        foreach (var muFirst in new[] { true, false })
        {
            var mu = Record("Tiltak 2", muFirst ? 1 : 30, Guid.NewGuid());
            var common = Record("M2LB.Common", 10, Guid.NewGuid());
            var m2lb = Record("M2LB", muFirst ? 20 : 2, Guid.NewGuid());
            var lifecycle = new SddLifecycleState { ProjectImports = [mu, common, m2lb] };
            ApplicationContexts.Ensure(lifecycle, DateTimeOffset.UtcNow);
            // V8 (2026-11-26): without a current import nothing becomes the current application by itself.
            lifecycle.CurrentApplicationId.Should().BeNull("no current import: no project is chosen automatically");
            var applicationId = lifecycle.Applications.Single().Id;
            var setup = Setup((mu, 5, 3), (common, 0, 1), (m2lb, 16, 23));

            var packages = ApplicationContexts.Packages(lifecycle, applicationId, setup);
            ApplicationContexts.Primary(packages)!.DisplayName.Should().Be("M2LB", $"M2LB.Common points to M2LB (MU first: {muFirst})");
            packages.Single(p => p.DisplayName == "Tiltak 2").Role.Should().Be(PackageEvidenceRole.RelatedApplicationSource);
            packages.Single(p => p.DisplayName == "M2LB.Common").Role.Should().Be(PackageEvidenceRole.SupportingSource);
            ApplicationContexts.Reconcile(lifecycle, setup);
            lifecycle.Applications.Single().Name.Should().Be("M2LB");
            ApplicationContexts.DocumentImport(lifecycle, applicationId, setup, mu.ImportId).Should().Be(m2lb.ImportId);
        }
    }

    [Fact]
    public void AnUnclassifiedPackage_IsNeverGuessed_AndKeepsItsPlace()
    {
        var a = Record("orders-a", 1, Guid.NewGuid());
        var b = Record("orders-b", 2, Guid.NewGuid());
        var lifecycle = new SddLifecycleState { ProjectImports = [a, b] };
        ApplicationContexts.Ensure(lifecycle, DateTimeOffset.UtcNow);

        ApplicationContexts.Packages(lifecycle, lifecycle.CurrentApplicationId, null).Should().OnlyContain(p => p.Role == PackageEvidenceRole.NotClassified);
        ApplicationContexts.Packages(lifecycle, lifecycle.CurrentApplicationId, new SourceSetupView()).Should().OnlyContain(p => p.Role == PackageEvidenceRole.NotClassified,
            "a snapshot the backend does not report is not classified");
        ApplicationContexts.DocumentImport(lifecycle, lifecycle.CurrentApplicationId!, null, b.ImportId).Should().Be(b.ImportId);
    }

    [Theory]
    [InlineData("M2LB.Common", "M2LB")]
    [InlineData("Orders.Shared.Contracts", "Orders.Shared")]
    [InlineData("M2LB", null)]
    [InlineData("Terraform-iac-m2lb", null)]
    public void FamilyOf_NamesTheApplicationOfASharedPackageOnly(string name, string? family) =>
        ApplicationContexts.FamilyOf(name).Should().Be(family);

    [Fact]
    public void ANewApplication_IsSeparate_AndAReimportStaysWithItsApplication()
    {
        var lifecycle = new SddLifecycleState();
        var m2lb = Record("M2LB", 1); lifecycle.ProjectImports.Add(m2lb);
        var first = ApplicationContexts.Assign(lifecycle, m2lb, ImportTarget.CurrentApplication, DateTimeOffset.UtcNow);
        var orders = Record("Orders", 2); lifecycle.ProjectImports.Add(orders);
        var second = ApplicationContexts.Assign(lifecycle, orders, ImportTarget.NewApplication, DateTimeOffset.UtcNow);
        second.Id.Should().NotBe(first.Id);
        lifecycle.CurrentApplicationId.Should().Be(second.Id);

        ApplicationContexts.Assign(lifecycle, m2lb, ImportTarget.CurrentApplication, DateTimeOffset.UtcNow).Id.Should().Be(first.Id, "re-importing M2LB keeps it in M2LB");
    }

    [Fact]
    public void Belongs_to_project_puts_a_ZIP_into_any_existing_project_not_only_the_current_one()
    {
        var lifecycle = new SddLifecycleState();
        var m2lb = Record("M2LB", 1); lifecycle.ProjectImports.Add(m2lb);
        var first = ApplicationContexts.Assign(lifecycle, m2lb, ImportTarget.CurrentApplication, DateTimeOffset.UtcNow);
        var orders = Record("Orders", 2); lifecycle.ProjectImports.Add(orders);
        ApplicationContexts.Assign(lifecycle, orders, ImportTarget.NewApplication, DateTimeOffset.UtcNow);

        var docs = Record("M2LB docs", 3); lifecycle.ProjectImports.Add(docs);
        ApplicationContexts.Assign(lifecycle, docs, ImportTarget.CurrentApplication, DateTimeOffset.UtcNow, first.Id).Id.Should().Be(first.Id, "chosen in Belongs to project although Orders is current");
        lifecycle.CurrentApplicationId.Should().Be(first.Id, "the chosen project becomes current, as with any import");
        ApplicationContexts.Assign(lifecycle, m2lb, ImportTarget.CurrentApplication, DateTimeOffset.UtcNow, "app-unknown").Id.Should().Be(first.Id, "an unknown choice falls back to the package's own project");
    }
}
