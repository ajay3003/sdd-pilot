namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-07 (user: «Planlegg og klargjør page flimmer»): <see cref="ICurrentWorkspaceProjection.Changed"/> is raised for every change of the
/// workspace — the saved documents finishing their background load, the review context being rebuilt, a save — not only for another project.
/// The testing pages treated every one as «another project was selected»: they blanked to the spinner and read everything again, several times
/// in the first seconds after opening. A page keeps one guard: it remembers the project it shows and says whether the selected one is another.
/// (Finn og forstå has done the same comparison since 2026-11-24.)
/// </summary>
public sealed class WorkspaceProjectGuard(ICurrentWorkspaceProjection? projection)
{
    private string? _project;
    private Guid? _workspace;
    private bool _known;
    private Task? _remembering;

    /// <summary>Remembers the project selected now (call when the page starts; a check made before it has finished waits for it).</summary>
    public Task RememberAsync() => _remembering = RememberCoreAsync();

    private async Task RememberCoreAsync()
    {
        if (await SelectedAsync() is var (ok, project, workspace) && ok) (_project, _workspace, _known) = (project, workspace, true);
    }

    /// <summary>True when the selected project is another than the one shown (then it is remembered); false for any other workspace change.
    /// Unknown (no projection, unreadable) counts as another project, so a page never keeps showing a project that is gone.</summary>
    /// <remarks>
    /// 2026-12-15 (request burst in the 14 Dec journey: <c>e2e-plan-counts</c>, <c>availability</c>, <c>discover/last</c> repeated within one
    /// second; reproduced by ManualTestingRequestBurstTests): the workspace id was compared as part of the key, and it is null until the session's
    /// workspace is saved — and null again whenever the backend's current state could not be read for one computation. So the auto-save after an
    /// import, or one unanswered <c>current-state</c>, made the page read EVERYTHING again for the same project, while its first load was still
    /// running. Another workspace is now only a KNOWN id that differs from the known one; an id that is not known (yet, or this time) says nothing
    /// about another workspace. And a check that arrives while the page is still remembering its project waits for that first (it used to compare
    /// against nothing and count as «another project»).
    /// </remarks>
    public async Task<bool> OtherProjectAsync()
    {
        // A failed first read leaves nothing remembered: the change then counts as another project (the safe side), as before.
        if (_remembering is { } remembering) try { await remembering; } catch (Exception e) when (e is not OperationCanceledException) { }
        var (ok, project, workspace) = await SelectedAsync();
        if (!ok) return true;
        if (_known && string.Equals(_project, project, StringComparison.Ordinal) && (workspace is null || _workspace is null || workspace == _workspace))
        {
            _workspace ??= workspace;
            return false;
        }
        (_project, _workspace, _known) = (project, workspace, true);
        return true;
    }

    private async Task<(bool Ok, string Project, Guid? Workspace)> SelectedAsync()
    {
        if (projection is null) return (false, "", null);
        try
        {
            var w = await projection.GetAsync();
            // The workspace too: restoring another saved workspace of the same project brings other data.
            return (true, string.IsNullOrWhiteSpace(w.ProjectSlug) ? "" : w.ProjectSlug, w.WorkspaceId);
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or TaskCanceledException) { return (false, "", null); }
    }
}
