using BirkNext.Web.Services;
using FluentAssertions;
using Moq;
using Xunit;

namespace BirkNext.Web.Tests.Services;

/// <summary>2026-12-07 (user: «Planlegg og klargjør page flimmer»): a workspace change that is not another project never reloads a testing page.</summary>
public sealed class WorkspaceProjectGuardTests
{
    private static CurrentWorkspaceSnapshot Snapshot(Guid workspace, string? project, long version) =>
        CurrentWorkspaceSnapshot.None(version) with { WorkspaceId = workspace, ProjectSlug = project, State = CurrentWorkspaceState.Loaded };

    [Fact]
    public async Task Only_another_project_or_workspace_counts_as_a_change()
    {
        var workspace = Guid.NewGuid();
        var current = Snapshot(workspace, "m2lb", 1);
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.Setup(p => p.GetAsync()).ReturnsAsync(() => current);
        var guard = new WorkspaceProjectGuard(projection.Object);
        await guard.RememberAsync();

        current = Snapshot(workspace, "m2lb", 2); // documents loaded in the background, a save, the review context rebuilt
        (await guard.OtherProjectAsync()).Should().BeFalse("the page shows this project already: reading it again only makes it flicker");

        current = Snapshot(workspace, "tiltak2", 3);
        (await guard.OtherProjectAsync()).Should().BeTrue();
        (await guard.OtherProjectAsync()).Should().BeFalse("the new project is remembered");

        current = Snapshot(Guid.NewGuid(), "tiltak2", 4);
        (await guard.OtherProjectAsync()).Should().BeTrue("another saved workspace of the same project holds other data");
    }

    private static CurrentWorkspaceSnapshot Unsaved(string? project, long version) =>
        CurrentWorkspaceSnapshot.None(version) with { WorkspaceId = null, ProjectSlug = project, State = CurrentWorkspaceState.Loaded };

    /// <summary>2026-12-15 (request burst): the session's workspace gets its id when it is saved (the auto-save after an import), and a
    /// computation that could not read the backend's current state has none — neither is another workspace of the project.</summary>
    [Fact]
    public async Task A_workspace_id_that_appears_or_is_not_read_this_time_is_not_another_workspace()
    {
        var current = Unsaved("m2lb", 1);
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.Setup(p => p.GetAsync()).ReturnsAsync(() => current);
        var guard = new WorkspaceProjectGuard(projection.Object);
        await guard.RememberAsync();

        var saved = Guid.NewGuid();
        current = Snapshot(saved, "m2lb", 2);
        (await guard.OtherProjectAsync()).Should().BeFalse("the shown workspace was saved: the same project, the same data");
        current = Unsaved("m2lb", 3);
        (await guard.OtherProjectAsync()).Should().BeFalse("the current state could not be read this time: nothing says another workspace");
        current = Snapshot(saved, "m2lb", 4);
        (await guard.OtherProjectAsync()).Should().BeFalse("the same saved workspace again");

        current = Snapshot(Guid.NewGuid(), "m2lb", 5);
        (await guard.OtherProjectAsync()).Should().BeTrue("a known other workspace id is another workspace");
        current = Unsaved("tiltak2", 6);
        (await guard.OtherProjectAsync()).Should().BeTrue("another project, whatever the workspace id");
    }

    [Fact]
    public async Task A_check_while_the_project_is_still_being_remembered_waits_for_it()
    {
        var first = new TaskCompletionSource<CurrentWorkspaceSnapshot>();
        var projection = new Mock<ICurrentWorkspaceProjection>();
        projection.SetupSequence(p => p.GetAsync()).Returns(first.Task).ReturnsAsync(Unsaved("m2lb", 2));
        var guard = new WorkspaceProjectGuard(projection.Object);
        var remembering = guard.RememberAsync();

        var check = guard.OtherProjectAsync(); // a workspace change raised before the page's first read answered
        check.IsCompleted.Should().BeFalse();
        first.SetResult(Unsaved("m2lb", 1));
        await remembering;
        (await check).Should().BeFalse("the same project: before the fix the check compared against nothing and reloaded the page");
    }

    [Fact]
    public async Task Without_a_projection_every_change_reloads()
    {
        var guard = new WorkspaceProjectGuard(null);
        await guard.RememberAsync();
        (await guard.OtherProjectAsync()).Should().BeTrue();
    }
}
