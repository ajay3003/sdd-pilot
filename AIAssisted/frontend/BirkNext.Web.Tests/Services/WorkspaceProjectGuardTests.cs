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

    [Fact]
    public async Task Without_a_projection_every_change_reloads()
    {
        var guard = new WorkspaceProjectGuard(null);
        await guard.RememberAsync();
        (await guard.OtherProjectAsync()).Should().BeTrue();
    }
}
