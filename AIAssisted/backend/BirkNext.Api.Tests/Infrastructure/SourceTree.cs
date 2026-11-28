using System.Runtime.CompilerServices;

namespace BirkNext.Api.Tests.Infrastructure;

/// <summary>
/// Locates repository source files for tests that read source text. Walks up from the test output folder to the first ancestor where the
/// requested file exists — the file itself, not a folder name — so stale or empty folders in the build output (for example an
/// <c>AIAssisted/</c> tree left inside <c>bin/</c> by an earlier run) can never stop the search early.
/// </summary>
/// <remarks>
/// V4 round 2 (2026-11-28): the build output need not lie inside the repository (<c>dotnet test --artifacts-path</c> elsewhere — needed while a
/// developer's instance runs from the default <c>bin</c>). Then the search falls back to the repository this file was compiled from
/// (<see cref="CallerFilePathAttribute"/>), so tests no longer depend on one fixed build depth. Before, 88 source-reading tests failed with
/// DirectoryNotFound in such a run although nothing was wrong with the code under test.
/// </remarks>
public static class SourceTree
{
    private const string Marker = "AIAssisted/backend/BirkNext.Api/BirkNext.Api.csproj";
    private static string? _repository;

    /// <param name="repositoryRelativePath">Path from the repository root, e.g. <c>AIAssisted/backend/BirkNext.Api/Program.cs</c>.</param>
    public static string File(string repositoryRelativePath)
    {
        var relative = repositoryRelativePath.Replace('/', Path.DirectorySeparatorChar);
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (System.IO.File.Exists(candidate)) return candidate;
        }
        var fromSource = Path.Combine(Repository, relative);
        if (System.IO.File.Exists(fromSource)) return fromSource;
        throw new FileNotFoundException($"Source file '{repositoryRelativePath}' was not found above {AppContext.BaseDirectory} nor in {Repository}.");
    }

    public static string ReadAllText(string repositoryRelativePath) => System.IO.File.ReadAllText(File(repositoryRelativePath));

    /// <summary>The repository root (the folder holding <c>AIAssisted/</c>): above the test output when it is there, otherwise the repository
    /// this test assembly was compiled from.</summary>
    public static string Repository => _repository ??= FindRepository();

    /// <summary>A path under <c>AIAssisted/</c>, e.g. <c>Ai("backend", "BirkNext.Api")</c> or <c>Ai("shared")</c>.</summary>
    public static string Ai(params string[] parts) => Path.Combine([Repository, "AIAssisted", .. parts]);

    /// <summary>Where a test that walks up looking for something should start: the test output when the repository is above it, otherwise the
    /// test project's own source folder (the same relative layout as the default <c>bin</c>).</summary>
    public static string SearchStart => UnderRepository(AppContext.BaseDirectory) ? AppContext.BaseDirectory : Ai("backend", "BirkNext.Api.Tests", "bin", "Debug", "net8.0");

    private static bool UnderRepository(string directory)
    {
        for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
            if (System.IO.File.Exists(Path.Combine(dir.FullName, Marker.Replace('/', Path.DirectorySeparatorChar)))) return true;
        return false;
    }

    private static string FindRepository()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(ThisFile())! })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (System.IO.File.Exists(Path.Combine(dir.FullName, Marker.Replace('/', Path.DirectorySeparatorChar)))) return dir.FullName;
        throw new DirectoryNotFoundException($"The repository ({Marker}) was found neither above {AppContext.BaseDirectory} nor above {ThisFile()}.");
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
