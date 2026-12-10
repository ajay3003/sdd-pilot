using System.Text.Json.Serialization;

namespace BirkNext.ProjectImport;

// ── Project Sources (2026-12-09) ─────────────────────────────────────────────────────────────────────────────────────
// What a project is made of before anything is imported: the project's own source, its components and its infrastructure, each with the
// ZIP file that holds it in one folder (seeded for M2LB: I:\Direktoratet\LU\M2LB\Test-packages). System Settings → Target Environments → Project shows and
// edits it; Project Sources offers the ZIP files in the folder as suggestions and imports the chosen ones in one go, the project first.
// Seeds are applied once and only add what is missing; everything stays editable.

/// <summary>Which tab of the import a source belongs to. The project is imported first, then components, then infrastructure.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectSourceKind { Project, Component, Infrastructure }

/// <summary>The specification format a source is read with. <see cref="None"/>: the source has no specification (a component or IaC).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProjectSourceSpecFormat { None, SpecKit, OpenSpec, Mixed }

/// <summary>One source of a project: a name, its kind, the ZIP file name in the project's folder, its roles and its specification format.</summary>
public sealed record ProjectSourceDefinition
{
    public string Name { get; init; } = "";
    public ProjectSourceKind Kind { get; init; }
    /// <summary>The ZIP file name in the project's folder (a plain file name, never a path).</summary>
    public string ZipFile { get; init; } = "";
    /// <summary>Package roles as the import names them (PrimaryApplicationSource, RelatedApplicationSource, SupportingSource, Contracts, Infrastructure …).</summary>
    public List<string> Roles { get; init; } = [];
    public ProjectSourceSpecFormat SpecFormat { get; init; }
    public string? Description { get; init; }
}

/// <summary>A project's sources and the folder their ZIP files are in.</summary>
public sealed record ProjectSourcesDefinition
{
    public string Key { get; init; } = "";
    public string ProjectName { get; init; } = "";
    public string Folder { get; init; } = "";
    public List<ProjectSourceDefinition> Sources { get; init; } = [];
    /// <summary>The seed this project came from (null when made by hand). Informational: a seed only ever adds what is missing.</summary>
    public string? SeededFrom { get; init; }
}

/// <summary>A ZIP file found in a project's folder.</summary>
public sealed record ProjectSourceFile(string FileName, long Bytes, DateTimeOffset ModifiedAt);

/// <summary>A project's sources as System Settings and the import show them: each with whether its ZIP file is in the folder.</summary>
public sealed record ProjectSourcesView
{
    public ProjectSourcesDefinition Project { get; init; } = new();
    /// <summary>«ok», «missing» (folder not found or not connected), «invalid» (not a usable folder path).</summary>
    public string FolderState { get; init; } = "ok";
    public string? FolderProblem { get; init; }
    /// <summary>Every ZIP file in the folder (at most <c>200</c>), newest first: the import's suggestions.</summary>
    public List<ProjectSourceFile> Files { get; init; } = [];
}

public sealed record SaveProjectSourcesRequest(ProjectSourcesDefinition Project);

/// <summary>2026-12-09: one folder in the folder browser of System Settings → Project sources («Browse…»), with how many ZIP files it holds.</summary>
public sealed record ProjectSourcesFolderEntry(string Name, string Path, int ZipFiles);

/// <summary>2026-12-09: the folders the BirkNext backend on this computer can see in <see cref="Path"/> (null = the drives). Names only; nothing
/// is read inside the files and nothing is written.</summary>
public sealed record ProjectSourcesFolderListing
{
    public string? Path { get; init; }
    public string? Parent { get; init; }
    public int ZipFiles { get; init; }
    public List<ProjectSourcesFolderEntry> Folders { get; init; } = [];
    public bool Truncated { get; init; }
    public string? Problem { get; init; }
}
