using BirkNext.ProjectImport;
using BirkNext.Web.Models;
using BirkNext.Web.Services.ProjectImport;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// V4 round 6 (2026-11-29) — explicit import versioning per source line. Only an explicit «Ny versjon» replaces an earlier import, and only within
/// its own source line; supplementary sources stay; unknown relations keep today's behaviour; other applications are never involved.
/// </summary>
public sealed class ImportVersioningTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);

    private static SddProjectImportRecord Add(SddLifecycleState lifecycle, string id, int minutes, ProjectImportApplicationOutcome? outcome, bool joinedExisting = true)
    {
        var record = new SddProjectImportRecord { ImportId = id, ImportedAt = T0.AddMinutes(minutes) };
        lifecycle.ProjectImports.Add(record);
        ImportVersioning.Record(lifecycle, record, outcome, joinedExisting);
        return record;
    }

    private static ProjectImportApplicationOutcome New(string key, bool explicitChoice = true) =>
        new() { Mode = ProjectImportApplicationMode.NewApplication, ApplicationKey = key, Explicit = explicitChoice };

    private static ProjectImportApplicationOutcome Version(string key) =>
        new() { Mode = ProjectImportApplicationMode.NewVersion, ApplicationKey = key, Explicit = true };

    [Fact]
    public void C07_C08_a_new_version_replaces_only_the_earlier_version_of_its_own_source_line()
    {
        var lifecycle = new SddLifecycleState();
        var m2lbV1 = Add(lifecycle, "m2lb-v1", 0, New("m2lb", explicitChoice: false), joinedExisting: false);  // the first import: no choice is asked
        var common = Add(lifecycle, "m2lb-common", 1, New("m2lb.common"));       // supplementary source of the same project
        var m2lbV2 = Add(lifecycle, "m2lb-v2", 2, Version("m2lb"));

        (m2lbV1.Relation, m2lbV1.SourceLineKey).Should().Be(((ImportRelation?)null, "m2lb"), "the first import of a line has no relation, only its line");
        common.Relation.Should().Be(ImportRelation.Supplementary);
        (m2lbV2.Relation, m2lbV2.SupersedesImportId).Should().Be((ImportRelation.NewVersion, "m2lb-v1"));

        ImportVersioning.VersionLine(lifecycle, "m2lb-v2").Should().BeEquivalentTo(["m2lb-v1", "m2lb-v2"]);
        ImportVersioning.IsOtherVersion(lifecycle, "m2lb-v2", "m2lb-v1").Should().BeTrue("C07: the current version hides the earlier version's documents");
        ImportVersioning.IsOtherVersion(lifecycle, "m2lb-v2", "m2lb-common").Should().BeFalse("a supplementary source stays visible next to the new version");
        // C08: viewing the earlier version explicitly makes it the current one: then the NEWER version is the other version, the earlier is shown.
        ImportVersioning.IsOtherVersion(lifecycle, "m2lb-v1", "m2lb-v2").Should().BeTrue();
        ImportVersioning.IsOtherVersion(lifecycle, "m2lb-v1", "m2lb-v1").Should().BeFalse();
    }

    [Fact]
    public void A_chain_of_versions_is_one_line_and_each_replaces_only_its_predecessor()
    {
        var lifecycle = new SddLifecycleState();
        Add(lifecycle, "v1", 0, New("app"), joinedExisting: false);
        var v2 = Add(lifecycle, "v2", 1, Version("app"));
        var v3 = Add(lifecycle, "v3", 2, Version("app"));
        (v2.SupersedesImportId, v3.SupersedesImportId).Should().Be(("v1", "v2"));
        ImportVersioning.VersionLine(lifecycle, "v3").Should().BeEquivalentTo(["v1", "v2", "v3"]);
        ImportVersioning.VersionLine(lifecycle, "v2").Should().BeEquivalentTo(["v1", "v2", "v3"], "a version in the middle is in the same line");
    }

    [Fact]
    public void Unknown_relations_are_never_read_as_a_new_version()
    {
        var lifecycle = new SddLifecycleState();
        var legacy = Add(lifecycle, "legacy", 0, null);                              // imported before relations existed: no line, no relation
        var version = Add(lifecycle, "v2", 1, Version("app"));                      // no earlier import of line «app» is KNOWN

        (legacy.Relation, legacy.SourceLineKey).Should().Be(((ImportRelation?)null, (string?)null));
        version.SupersedesImportId.Should().BeNull("the legacy import's line is unknown: nothing is replaced (today's behaviour)");
        ImportVersioning.VersionLine(lifecycle, "v2").Should().BeEquivalentTo(["v2"]);
        ImportVersioning.IsOtherVersion(lifecycle, "v2", "legacy").Should().BeFalse();
    }

    [Fact]
    public void An_import_without_an_explicit_choice_records_only_its_source_line_and_never_replaces_anything()
    {
        var lifecycle = new SddLifecycleState();
        var first = Add(lifecycle, "first", 0, New("app", explicitChoice: false), joinedExisting: false);  // the first import: no choice is asked
        var again = Add(lifecycle, "again", 1, Version("app") with { Explicit = false });                // same identity, no explicit choice

        (first.Relation, first.SourceLineKey).Should().Be(((ImportRelation?)null, "app"), "the line is the server's fact; the relation stays unknown");
        (again.Relation, again.SupersedesImportId).Should().Be(((ImportRelation?)null, (string?)null), "an implicit «new version» is never read as one");
        ImportVersioning.VersionLine(lifecycle, "again").Should().BeEquivalentTo(["again"]);

        // Only the tester's explicit «Ny versjon» of line «app» replaces — the newest earlier import of that line.
        var v3 = Add(lifecycle, "v3", 2, Version("app"));
        (v3.Relation, v3.SupersedesImportId).Should().Be((ImportRelation.NewVersion, "again"));
        ImportVersioning.IsOtherVersion(lifecycle, "v3", "again").Should().BeTrue();
        ImportVersioning.IsOtherVersion(lifecycle, "v3", "first").Should().BeFalse("«again» did not replace «first»: their relation is unknown");
    }

    [Fact]
    public void C10_another_applications_source_line_is_never_replaced()
    {
        var lifecycle = new SddLifecycleState();
        Add(lifecycle, "aurora-v1", 0, New("aurora"), joinedExisting: false);
        Add(lifecycle, "borealis-v1", 1, New("borealis"), joinedExisting: false);
        var borealisV2 = Add(lifecycle, "borealis-v2", 2, Version("borealis"));
        borealisV2.SupersedesImportId.Should().Be("borealis-v1");
        ImportVersioning.IsOtherVersion(lifecycle, "borealis-v2", "aurora-v1").Should().BeFalse();
        ImportVersioning.VersionLine(lifecycle, "aurora-v1").Should().BeEquivalentTo(["aurora-v1"]);
    }

    [Fact]
    public void Importing_the_same_bytes_again_without_a_new_choice_keeps_the_recorded_relation()
    {
        var lifecycle = new SddLifecycleState();
        Add(lifecycle, "v1", 0, New("app"), joinedExisting: false);
        var v2 = Add(lifecycle, "v2", 1, Version("app"));
        ImportVersioning.Record(lifecycle, v2, outcome: null, joinedExistingProject: true);
        (v2.Relation, v2.SupersedesImportId).Should().Be((ImportRelation.NewVersion, "v1"));
    }
}
