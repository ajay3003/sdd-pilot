namespace BirkNext.Api.Tests.TestInfrastructure;

/// <summary>
/// The real M2LB source archive for measurement tests over the real discovery producers (E2E ownership review, suggested test plans, 2026-11-30).
/// <c>AIAssisted/testdata/</c> is git-ignored, so a clean clone, CI or another worktree has no archive: the archive comes from
/// <see cref="RealArchiveTestGate.EnvironmentVariableName"/> (the repository's real-archive convention), else from the repository's own
/// <c>AIAssisted/testdata/M2LB.zip</c> when that file is present. Without it the tests are reported as SKIPPED with the reason — never as failed,
/// never as passed. Every behaviour they measure is also covered by synthetic tests the repository owns.
/// </summary>
public static class M2lbArchive
{
    public const string FileName = "M2LB.zip";

    /// <summary>The archive's SHA-256 (lower-case hex): the identity of the source version a measured count belongs to.</summary>
    public static string Sha256()
    {
        using var stream = File.OpenRead(Path() ?? throw new InvalidOperationException($"{FileName} is not available."));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>The archive's path, or null when it is not available here.</summary>
    public static string? Path(string here = "") =>
        RealArchiveTestGate.Path(FileName) ?? Repository(here);

    private static string? Repository(string here)
    {
        foreach (var start in new[] { AppContext.BaseDirectory, System.IO.Path.GetDirectoryName(here) ?? "", System.IO.Path.GetDirectoryName(SourceFile()) ?? "" })
            for (var dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = System.IO.Path.Combine(dir.FullName, "AIAssisted", "testdata", FileName);
                if (File.Exists(candidate)) return candidate;
                candidate = System.IO.Path.Combine(dir.FullName, "testdata", FileName);
                if (File.Exists(candidate)) return candidate;
            }
        return null;
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}

/// <summary>A fact that runs only when <see cref="M2lbArchive"/> finds the real archive; otherwise it is skipped with the reason.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class M2lbArchiveFactAttribute : FactAttribute
{
    public M2lbArchiveFactAttribute([System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null, [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1) : base(sourceFilePath, sourceLineNumber)
    {
        if (M2lbArchive.Path() is null)
            Skip = $"Real-archive measurement: {M2lbArchive.FileName} is not available (AIAssisted/testdata/ is git-ignored). Set {RealArchiveTestGate.EnvironmentVariableName} " +
                   $"to a folder holding it, or place it in AIAssisted/testdata/. Synthetic tests cover the behaviour.";
    }
}
