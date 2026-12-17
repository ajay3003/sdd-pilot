namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-12: small synthetic files that journey tests read, committed under <c>AIAssisted/testdata/journeys/&lt;purpose&gt;/</c> and listed in
/// that folder's README.md. Found by walking up from the working directory and the test assembly (the workflow runner publishes the tests to a
/// temp folder but runs them from the frontend folder), or from <c>BIRKNEXT_JOURNEY_TESTDATA</c>. A missing file fails with its name and where
/// it belongs — never a silent skip and never generated on the fly.
/// </summary>
public static class JourneyTestData
{
    public const string FolderVariable = "BIRKNEXT_JOURNEY_TESTDATA";

    public static string Folder()
    {
        if (Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } configured && Directory.Exists(configured)) return configured;
        if (Environment.GetEnvironmentVariable("BIRKNEXT_REPOSITORY_ROOT") is { Length: > 0 } repository
            && Directory.Exists(Path.Combine(repository, "AIAssisted", "testdata", "journeys")))
            return Path.Combine(repository, "AIAssisted", "testdata", "journeys");
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                foreach (var candidate in new[] { Path.Combine(dir.FullName, "testdata", "journeys"), Path.Combine(dir.FullName, "AIAssisted", "testdata", "journeys") })
                    if (Directory.Exists(candidate)) return candidate;
            }
        }
        // The real-M2LB archive variable points into AIAssisted/testdata when it is set.
        if (Environment.GetEnvironmentVariable(BirkNext.Web.PlaywrightTests.Tests.Workflows.RealM2lbManualTestingTests.ArchiveVariable) is { Length: > 0 } archive && Path.GetDirectoryName(archive) is { } testdata
            && Directory.Exists(Path.Combine(testdata, "journeys")))
            return Path.Combine(testdata, "journeys");
        throw new DirectoryNotFoundException($"The journey test data folder AIAssisted/testdata/journeys was not found from «{Directory.GetCurrentDirectory()}» or «{AppContext.BaseDirectory}». "
            + $"Run from the repository, or set {FolderVariable} to the folder.");
    }

    /// <summary>The absolute path of <paramref name="relative"/> (e.g. «dependency-review/personservice-image.build.cdx.json»); fails clearly when missing.</summary>
    public static string File(string relative)
    {
        var folder = Folder();
        var path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
        if (!System.IO.File.Exists(path))
            throw new FileNotFoundException($"Journey test data file missing: {path}. It belongs in AIAssisted/testdata/journeys/{relative} — see testdata/journeys/README.md for what it is and how it was made.", path);
        return path;
    }
}
