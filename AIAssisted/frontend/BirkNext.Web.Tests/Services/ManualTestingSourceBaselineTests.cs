using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// SRC-001 (2026-11-27) and per-component versions (2026-12-01): Testoversikt names the import behind its numbers and warns only about a newer
/// VERSION of the same component (an explicit «new version» of that source line). A project of several components (M2LB + Tiltak 2 + …) never
/// calls one component «older» because another one was imported later; each component — Tiltak 2 as well as M2LB — is warned about its own newer
/// versions. Imports without an explicit relation are never read as a newer version. Nothing switches by itself.
/// </summary>
public sealed class ManualTestingSourceBaselineTests
{
    private const string Project = "app-m2lb"; // the project (SddApplicationContext) every component below belongs to

    private static SddProjectImportRecord Import(string id, string file, string at, string? line, ImportRelation? relation = null, string? supersedes = null) =>
        new()
        {
            ImportId = id, ArchiveFileName = file, ArchiveSha256 = "bbc3ec2b1fe08251dd7377f2", ImportedAt = DateTimeOffset.Parse(at), ApplicationId = Project,
            SourceLineKey = line, Relation = relation, SupersedesImportId = supersedes,
        };

    private static SddLifecycleState Lifecycle(params SddProjectImportRecord[] imports)
    {
        var lifecycle = new SddLifecycleState();
        lifecycle.ProjectImports.AddRange(imports);
        return lifecycle;
    }

    private static readonly SddProjectImportRecord M2lb = Import("import-m2lb", "M2LB.zip", "2026-12-01T07:30:00Z", "m2lb");
    private static readonly SddProjectImportRecord Tiltak2 = Import("import-t2", "Tiltak 2 - Sikkert digitalt økosystem.zip", "2026-12-01T07:34:00Z", "tiltak2", ImportRelation.Supplementary);

    [Fact]
    public void SRC001_the_current_import_is_named_with_its_archive_time_and_hash()
    {
        var b = ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb))!;
        b.Current.ArchiveFileName.Should().Be("M2LB.zip");
        b.Text.Should().StartWith("M2LB.zip · importert ").And.NotContain("SHA-256", "the one-line source is for testers (2026-12-07)");
        b.Main.Detail.Should().EndWith("SHA-256 bbc3ec2b1fe0", "the fingerprint is under «Vis kilder»");
        b.Warning.Should().BeNull("no newer version exists");
    }

    [Fact]
    public void Another_component_imported_later_into_the_same_project_never_makes_M2LB_older()
    {
        // The reported case: Tiltak 2 added to the M2LB project after M2LB.zip. Same project, another component.
        var b = ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb, Tiltak2), ["import-t2"])!;

        b.Warning.Should().BeNull("Tiltak 2 is another component, not a newer version of M2LB");
        b.Components.Should().ContainSingle().Which.InUse.ImportId.Should().Be("import-t2", "the component is named with its own version");
        b.Components[0].Warning.Should().BeNull();
    }

    [Fact]
    public void The_environment_s_newer_version_bound_as_a_source_is_still_the_newer_version_of_the_shown_import_not_a_component()
    {
        // fc6 LARGE_5000: the Target Environment binds V2; the tester shows V1. V2 comes in as a bound source, but it is V1's newer version.
        var m2lbV2 = Import("import-m2lb-2", "M2LB (10).zip", "2026-12-01T09:00:00Z", "m2lb", ImportRelation.NewVersion, "import-m2lb");

        var b = ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb, Tiltak2, m2lbV2), ["import-m2lb-2", "import-t2"])!;

        b.Newer.Select(i => i.ImportId).Should().Equal("import-m2lb-2");
        b.Warning.Should().Contain("En nyere versjon av M2LB.zip");
        b.Components.Select(c => c.InUse.ImportId).Should().Equal(["import-t2"], "another version of the main import is never a separate component");
    }

    [Fact]
    public void A_newer_version_of_M2LB_warns_and_names_it()
    {
        var m2lbV2 = Import("import-m2lb-2", "M2LB (10).zip", "2026-12-01T09:00:00Z", "m2lb", ImportRelation.NewVersion, "import-m2lb");

        var b = ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb, Tiltak2, m2lbV2), ["import-t2"])!;

        b.Newer.Select(i => i.ImportId).Should().Equal("import-m2lb-2");
        b.Warning.Should().Contain("En nyere versjon av M2LB.zip").And.Contain("M2LB (10).zip").And.Contain("bygger på den eldre versjonen");
        b.Components.Single().Warning.Should().BeNull("Tiltak 2 has no newer version");
    }

    [Fact]
    public void A_newer_version_of_Tiltak_2_warns_on_Tiltak_2_only_just_like_M2LB()
    {
        var tiltak2V2 = Import("import-t2-2", "Tiltak 2 v2.zip", "2026-12-01T10:00:00Z", "tiltak2", ImportRelation.NewVersion, "import-t2");
        var tiltak2V3 = Import("import-t2-3", "Tiltak 2 v3.zip", "2026-12-01T11:00:00Z", "tiltak2", ImportRelation.NewVersion, "import-t2-2");

        var b = ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb, Tiltak2, tiltak2V2, tiltak2V3), ["import-t2"])!;

        b.Warning.Should().BeNull("M2LB has no newer version");
        var t2 = b.Components.Single();
        t2.Newer.Select(i => i.ImportId).Should().Equal(["import-t2-3", "import-t2-2"], "newest first, through the whole version line");
        t2.Warning.Should().Contain("En nyere versjon av Tiltak 2 - Sikkert digitalt økosystem.zip").And.Contain("Tiltak 2 v3.zip").And.Contain("og 1 til");
    }

    [Fact]
    public void A_newer_version_already_in_use_is_not_reported_as_newer()
    {
        var tiltak2V2 = Import("import-t2-2", "Tiltak 2 v2.zip", "2026-12-01T10:00:00Z", "tiltak2", ImportRelation.NewVersion, "import-t2");

        var b = ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb, Tiltak2, tiltak2V2), ["import-t2-2"])!;

        b.Components.Single().InUse.ImportId.Should().Be("import-t2-2");
        b.Components.Single().Warning.Should().BeNull("the newest version is the one in use");
    }

    [Fact]
    public void A_later_import_without_an_explicit_relation_is_never_read_as_a_newer_version()
    {
        var unknown = Import("import-loose", "M2LB-copy.zip", "2026-12-01T12:00:00Z", "m2lb");

        ManualTestingSourceBaseline.Of("import:import-m2lb", Lifecycle(M2lb, unknown))!.Warning.Should().BeNull("an unknown relation is not «new version»");
    }

    [Fact]
    public void STALE_01_a_later_documents_only_import_of_the_same_project_is_its_newer_version()
    {
        // Documents only (no source): «Ny versjon» is never offered, so no relation can be recorded; the project-level rule from before applies.
        var v1 = Import("import-c1", "Cirrus.zip", "2026-12-02T00:12:00Z", line: null);
        var v2 = Import("import-c2", "Cirrus.zip", "2026-12-02T00:15:00Z", line: null);

        var b = ManualTestingSourceBaseline.Of("import:import-c1", Lifecycle(v1, v2))!;

        b.Newer.Select(i => i.ImportId).Should().Equal("import-c2");
        b.Warning.Should().Contain("En nyere versjon av Cirrus.zip");
        ManualTestingSourceBaseline.Of("import:import-c2", Lifecycle(v1, v2))!.Warning.Should().BeNull("the newest import has nothing newer");
    }

    [Fact]
    public void A_source_component_added_to_a_documents_only_project_is_never_its_newer_version()
    {
        var docs = Import("import-docs", "Docs.zip", "2026-12-02T00:12:00Z", line: null);
        var source = Import("import-src", "Source.zip", "2026-12-02T00:20:00Z", "src");

        ManualTestingSourceBaseline.Of("import:import-docs", Lifecycle(docs, source))!.Warning.Should().BeNull("an import with a source line is a component, not a version of the documents");
    }

    [Fact]
    public void Not_an_import_or_unknown_import_shows_nothing()
    {
        ManualTestingSourceBaseline.Of("library", Lifecycle(M2lb)).Should().BeNull("a project that is not an import has no source version to show");
        ManualTestingSourceBaseline.Of("import:unknown", Lifecycle(M2lb)).Should().BeNull();
    }
}
