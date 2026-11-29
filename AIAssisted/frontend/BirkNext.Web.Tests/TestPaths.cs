using System.Reflection;

namespace BirkNext.Web.Tests;

/// <summary>
/// Where the repository's sources are, wherever the tests were built and whatever the working directory is. Source-level tests (stylesheets,
/// pages, xsd, fixtures) used to derive this from <see cref="AppContext.BaseDirectory"/> — four folders up from <c>bin/Debug/net8.0</c>, or an
/// upward search for a marker — which only works when the build output sits inside the test project. With an artifacts path (an isolated build,
/// a CI layout) the output is elsewhere and every such test failed. Resolution, in order:
/// <list type="number">
/// <item>the test project folder recorded at build time (<c>BirkNext.TestProjectDirectory</c>, from MSBuild — never a path in source);</item>
/// <item>an upward search for <c>BirkNext.Web.Tests.csproj</c> from the output folder, then from the working directory (also as a child
/// folder, for a working directory at <c>frontend</c>).</item>
/// </list>
/// Fails loudly when none applies: a source-level test never passes without reading its sources.
/// </summary>
internal static class TestPaths
{
    private const string ProjectFile = "BirkNext.Web.Tests.csproj";

    /// <summary>The test project folder: <c>…/AIAssisted/frontend/BirkNext.Web.Tests</c>.</summary>
    public static string SourceDirectory { get; } = Resolve();

    /// <summary><c>…/AIAssisted/frontend</c> (holds <c>BirkNext.Web</c>).</summary>
    public static string FrontendDirectory => Parent(SourceDirectory);

    /// <summary><c>…/AIAssisted</c>.</summary>
    public static string AIAssistedDirectory => Parent(FrontendDirectory);

    private static string Resolve()
    {
        var recorded = typeof(TestPaths).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "BirkNext.TestProjectDirectory")?.Value;
        if (IsProject(recorded)) return Path.GetFullPath(recorded!);
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                if (IsProject(directory.FullName)) return directory.FullName;
                var child = Path.Combine(directory.FullName, "BirkNext.Web.Tests");
                if (IsProject(child)) return child;
            }
        throw new DirectoryNotFoundException(
            $"The BirkNext.Web.Tests sources were not found (recorded: «{recorded ?? "none"}», output: {AppContext.BaseDirectory}, working directory: {Directory.GetCurrentDirectory()}).");
    }

    private static bool IsProject(string? directory) => !string.IsNullOrWhiteSpace(directory) && File.Exists(Path.Combine(directory, ProjectFile));

    private static string Parent(string directory) => Directory.GetParent(directory)?.FullName ?? throw new DirectoryNotFoundException($"{directory} has no parent folder.");
}
