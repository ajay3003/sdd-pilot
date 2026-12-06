using BirkNext.TestPlanning;
using BirkNext.Web.Models;
using BirkNext.Web.Services;
using FluentAssertions;

namespace BirkNext.Web.Tests.Services;

/// <summary>
/// Change Review (2026-12-06): the document comparison is by section and by id, never by position; the first version of a document is its
/// silent baseline; an accepted reviewed version becomes the baseline.
/// </summary>
public sealed class ChangeReviewPresentationTests
{
    private const string V1 = """
        # Feature specification
        Intro text.

        ## Requirements
        - **FR-001**: The system MUST register a person.
        - **FR-002**: The system MUST show the person.

        ## Success criteria
        - SC-001: 95 % of registrations in under 2 minutes.
        """;

    private const string V2 = """
        # Feature specification
        Intro text.

        ## Requirements
        - **FR-001**: The system MUST register a person with a national id.
        - **FR-003**: The system MUST delete the person on request.

        ## Out of scope
        - Payments.
        """;

    [Fact]
    public void Sections_and_ids_that_were_added_removed_or_changed_are_listed()
    {
        var diff = DocumentChangeDiff.Compare(V1, V2);

        diff.Ids.Select(i => (i.Id, i.What)).Should().Equal(("FR-001", "changed"), ("FR-002", "removed"), ("FR-003", "added"), ("SC-001", "removed"));
        diff.Ids.Single(i => i.Id == "FR-001").After.Should().Contain("national id");
        diff.Sections.Select(s => (s.Heading, s.What)).Should().BeEquivalentTo(new[]
        {
            ("Requirements", "changed"), ("Out of scope", "added"), ("Success criteria", "removed"),
        });
        var requirements = diff.Sections.Single(s => s.Heading == "Requirements");
        requirements.Removed.Should().HaveCount(2);
        requirements.Added.Should().HaveCount(2);
        diff.LinesAdded.Should().Be(4);
        diff.LinesRemoved.Should().Be(4);
    }

    [Fact]
    public void Whitespace_and_moved_lines_are_not_changes()
    {
        var moved = V1.Replace("- **FR-001**: The system MUST register a person.\n- **FR-002**: The system MUST show the person.",
            "-   **FR-002**:   The system MUST show the person.\n- **FR-001**: The system MUST register a person.").Replace("\n", "\r\n");

        var diff = DocumentChangeDiff.Compare(V1, moved);

        diff.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Headings_inside_code_fences_are_not_sections()
    {
        var text = "## Setup\n```bash\n# install\nnpm i\n```\n";

        DocumentChangeDiff.Sections(text).Select(s => s.Heading).Should().Equal("Setup");
    }

    [Fact]
    public void Task_ids_are_read_but_dates_and_versions_are_not()
    {
        var diff = DocumentChangeDiff.Compare("- [ ] T001 Create project\nVersion 1.2.0, 2026-12-06", "- [x] T001 Create project\nVersion 1.3.0, 2026-12-07");

        diff.Ids.Select(i => i.Id).Should().Equal("T001");
    }

    private static SddLifecycleState State(params (string Path, string Content, int Day)[] revisions)
    {
        var state = new SddLifecycleState();
        var n = 0;
        foreach (var (path, content, day) in revisions)
            state.Revisions.Add(new SddArtifactRevision
            {
                Role = path.EndsWith("tasks.md", StringComparison.Ordinal) ? "Task" : "Specification", FileName = path, SourceReference = path, Content = content,
                Fingerprint = content.GetHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture), WorkspaceScope = "m2lb", Revision = ++n,
                CapturedAt = new DateTimeOffset(2026, 12, day, 8, 0, 0, TimeSpan.Zero),
            });
        return state;
    }

    [Fact]
    public void The_first_version_is_the_silent_baseline_and_only_later_changes_are_listed()
    {
        var state = State(("specs/001/spec.md", V1, 1), ("specs/001/tasks.md", "T001", 1), ("specs/001/spec.md", V2, 2), ("specs/001/tasks.md", "T001", 2));

        var items = ChangeReviewPresentation.Items(state, "M2LB", null);

        items.Should().HaveCount(2);
        items[0].Path.Should().Be("specs/001/spec.md");
        items[0].Changed.Should().BeTrue();
        ChangeReviewPresentation.VersionLine(items[0]).Should().Be("v1 → v2");
        items[1].Changed.Should().BeFalse("the tasks did not change");
        ChangeReviewPresentation.Items(state, "another", null).Should().BeEmpty("only the chosen project's documents are listed");
    }

    [Fact]
    public void An_accepted_version_becomes_the_baseline()
    {
        var state = State(("specs/001/spec.md", V1, 1), ("specs/001/spec.md", V2, 2));
        var item = ChangeReviewPresentation.Items(state, "m2lb", null).Single();

        var accepted = new ChangeReviewBaselines("m2lb", [new ReviewedDocument(item.Key, item.Current.Fingerprint, DateTimeOffset.UtcNow, "Tester")]);
        var after = ChangeReviewPresentation.Items(state, "m2lb", accepted).Single();

        after.Changed.Should().BeFalse();
        after.Reviewed!.ReviewedBy.Should().Be("Tester");

        state.Revisions.Add(new SddArtifactRevision
        {
            Role = "Specification", FileName = "specs/001/spec.md", SourceReference = "specs/001/spec.md", Content = V1, Fingerprint = V1.GetHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture),
            WorkspaceScope = "m2lb", Revision = 9, CapturedAt = new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero),
        });
        var reverted = ChangeReviewPresentation.Items(state, "m2lb", accepted).Single();
        reverted.Changed.Should().BeTrue("content that returns to an earlier version differs from the reviewed one");
        reverted.Baseline.Version.Should().Be(2);
        reverted.Current.Version.Should().Be(1);
    }
}
