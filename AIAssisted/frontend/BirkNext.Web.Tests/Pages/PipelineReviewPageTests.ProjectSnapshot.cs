using BirkNext.Web.Models;
using BirkNext.Web.Services;
using BirkNext.Web.Services.Explorers;
using BirkNext.Web.Services.ProjectEvidence;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace BirkNext.Web.Tests.Pages;

/// <summary>
/// 2026-12-14 (full Playwright run, one shared database): with a Target Environment that has no Project evidence, Pipeline Review chose the newest
/// snapshot with pipelines of ANY project — another journey's synthetic import — and «Record in testplans» judged M2LB's testplan against it.
/// The selected project's own snapshot (the import the workspace shows) comes first; the newest snapshot is only the fallback.
/// </summary>
public sealed partial class PipelineReviewPageTests
{
    private void ShowImport(string importId, Guid? snapshot)
    {
        var package = new ProjectEvidencePackage(importId, "M2LB", "M2LB.zip", new string('a', 64), DateTimeOffset.UnixEpoch, snapshot, [],
            new Dictionary<WorkspaceArtifactType, int>(), 1, [], [], [], null);
        var evidence = new Mock<IProjectEvidenceService>();
        evidence.Setup(e => e.Peek(It.IsAny<string?>())).Returns(new ProjectEvidenceView("shop-dev", "Shop DEV", null, null, [], [], [package], []));
        var explorer = new Mock<IArtifactExplorerContext>();
        explorer.SetupGet(e => e.CurrentScope).Returns($"import:{importId}");
        Services.AddSingleton(evidence.Object);
        Services.AddSingleton(explorer.Object);
    }

    [Fact]
    public void The_selected_projects_own_snapshot_is_reviewed_not_the_newest_snapshot_of_another_project()
    {
        ShowImport("import-m2lb", PreviousId); // the older snapshot is the shown project's; the newest (the default) is another project's
        var page = Page();
        page.WaitForAssertion(() => _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), PreviousId, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce()));
        _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), SnapshotId, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void A_shown_project_without_pipelines_falls_back_to_the_newest_snapshot_with_pipelines()
    {
        var own = Guid.Parse("5a0b0000-0000-0000-0000-000000000003");
        _sources = _sources with { Snapshots = [.. _sources.Snapshots, new(own, "docs-only.zip", "ghi", DateTimeOffset.Parse("2026-10-03T10:00:00Z"), 2, 0, 0, "docs")] };
        ShowImport("import-docs", own);
        var page = Page();
        page.WaitForAssertion(() => _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), SnapshotId, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce()));
        _api.Verify(a => a.ReviewAsync(It.IsAny<string>(), own, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
