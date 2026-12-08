namespace BirkNext.Web.Tests.UiTemplate;

/// <summary>Where the «UI Template» tests find the kit and the app's markup in the repository.</summary>
internal static class UiTemplatePaths
{
    public static string RepositoryRoot
    {
        get
        {
            for (var directory = new DirectoryInfo(TestPaths.SourceDirectory); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "azure-pipelines.yml"))) return directory.FullName;
            throw new DirectoryNotFoundException("Could not locate the BirkNext repository root for the UI Template tests.");
        }
    }

    public static string Frontend => Path.Combine(RepositoryRoot, "AIAssisted", "frontend");
    public static string Kit => Path.Combine(Frontend, "BirkNext.Ui");
    public static string Web => Path.Combine(Frontend, "BirkNext.Web");
    public static string Baseline => Path.Combine(Frontend, "BirkNext.Web.Tests", "UiTemplate", "ui-template-baseline.json");
}
