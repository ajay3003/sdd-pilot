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
    private string? _shown;
    private bool _known;

    /// <summary>Remembers the project selected now (call when the page starts).</summary>
    public async Task RememberAsync()
    {
        if (await SelectedAsync() is var (ok, key) && ok) (_shown, _known) = (key, true);
    }

    /// <summary>True when the selected project is another than the one shown (then it is remembered); false for any other workspace change.
    /// Unknown (no projection, unreadable) counts as another project, so a page never keeps showing a project that is gone.</summary>
    public async Task<bool> OtherProjectAsync()
    {
        var (ok, key) = await SelectedAsync();
        if (!ok) return true;
        if (_known && string.Equals(_shown, key, StringComparison.Ordinal)) return false;
        (_shown, _known) = (key, true);
        return true;
    }

    private async Task<(bool Ok, string? Key)> SelectedAsync()
    {
        if (projection is null) return (false, null);
        try
        {
            var w = await projection.GetAsync();
            // The workspace too: restoring another saved workspace of the same project brings other data.
            return (true, $"{w.WorkspaceId}|{(string.IsNullOrWhiteSpace(w.ProjectSlug) ? "" : w.ProjectSlug)}");
        }
        catch (Exception e) when (e is InvalidOperationException or HttpRequestException or TaskCanceledException) { return (false, null); }
    }
}
