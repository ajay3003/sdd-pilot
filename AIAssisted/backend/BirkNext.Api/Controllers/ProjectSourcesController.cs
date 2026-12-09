using BirkNext.Api.Services.ActiveEventTesting;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.ProjectSources;
using BirkNext.ProjectImport;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

/// <summary>
/// Project Sources (2026-12-09): a project's sources and the folder their ZIP files are in (System Settings → Target Environments → Project), and
/// one ZIP file of that folder read for an import. The archive is streamed to the frontend, which sends it through the ordinary
/// <c>api/project-import/preview</c>, so a ZIP from the folder is validated exactly like one chosen in the browser.
/// </summary>
[ApiController]
[Route("api/project-sources")]
public sealed class ProjectSourcesController(ProjectSourcesStore store) : ControllerBase
{
    [HttpGet]
    public ActionResult<IReadOnlyList<ProjectSourcesView>> All() => Ok(store.All().Select(ProjectSourcesStore.Describe).ToList());

    /// <summary>2026-12-09: folder names for «Browse…» (the drives when <paramref name="path"/> is empty). Choosing a folder is configuration, so it
    /// needs the configuration-write permission like saving.</summary>
    [HttpGet("browse")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult<ProjectSourcesFolderListing> Browse([FromQuery] string? path) => Ok(ProjectSourcesStore.Browse(path));

    [HttpGet("{key}")]
    public ActionResult<ProjectSourcesView> One(string key) => store.View(key) is { } view ? Ok(view) : NotFound(new { code = "project-sources-unknown", message = "The project is not set up in Project Sources." });

    [HttpPut("{key}")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult<ProjectSourcesView> Save(string key, [FromBody] SaveProjectSourcesRequest request)
    {
        if (!string.Equals(request.Project.Key, key, StringComparison.OrdinalIgnoreCase)) return BadRequest(new { code = "project-sources-key", message = "The project key does not match the address." });
        return store.Save(request.Project) is { } problem
            ? BadRequest(new { code = "project-sources-invalid", message = problem })
            : Ok(store.View(key));
    }

    /// <summary>2026-12-09: the seeded sources that were removed come back as shipped; nothing else changes.</summary>
    [HttpPost("{key}/restore-seed")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult<ProjectSourcesView> RestoreSeed(string key) =>
        store.RestoreSeed(key) is null
            ? NotFound(new { code = "project-sources-no-seed", message = "BirkNext has no seeded sources for this project." })
            : Ok(store.View(key));

    /// <summary>2026-12-09: «Reset to default»: the project becomes BirkNext's seed again (confirmed in the page).</summary>
    [HttpPost("{key}/reset-seed")]
    [Authorize(Policy = BirkNextPermissions.IntegrationConfigurationWritePolicy)]
    public ActionResult<ProjectSourcesView> ResetSeed(string key) =>
        store.ResetSeed(key) ? Ok(store.View(key)) : NotFound(new { code = "project-sources-no-seed", message = "BirkNext has no seeded sources for this project." });

    /// <summary>One ZIP file of the project's folder, by its plain file name. Never a path; never a file over the import limit.</summary>
    [HttpGet("{key}/archive")]
    public ActionResult Archive(string key, [FromQuery] string file)
    {
        var (stream, problem) = store.Open(key, file ?? "", IqrSourceArchiveReader.MaxArchiveBytes);
        if (stream is null) return NotFound(new { code = "project-source-file", message = problem });
        return File(stream, "application/zip", file);
    }
}
