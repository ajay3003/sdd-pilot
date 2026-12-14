using System.Diagnostics;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>The compile check before «Godkjenn og send»: the generated repository builds (tests project and the copied library).</summary>
public interface IHeadlessE2eCompiler
{
    /// <summary>Builds <paramref name="files"/> in a throw-away folder. Ok, or the first errors in plain text (no secret is ever in the files).</summary>
    Task<(bool Ok, string Text)> CompileAsync(IReadOnlyDictionary<string, string> files, string repository, CancellationToken ct);
}

/// <summary>
/// Writes the generated files to App_Data/headless-e2e/compile/&lt;id&gt; and runs <c>dotnet build tests/&lt;repo&gt;.csproj</c> (restore from the
/// configured NuGet feeds; no environment is called and no test runs). The folder is removed afterwards.
/// </summary>
public sealed class HeadlessE2eDotnetCompiler(string root) : IHeadlessE2eCompiler
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    /// <summary>Missing things 3.8: dotnet is not on this machine (said plainly; before, Process.Start threw and the check failed without a reason).</summary>
    public const string DotnetMissing = "dotnet er ikke funnet på denne maskinen. Sjekken bygger de genererte testene med .NET SDK 8; installer den og start BirkNext på nytt.";

    /// <summary>Missing things 3.8: the packages could not be fetched (NuGet not reachable or the package not found in the configured feeds).</summary>
    public const string NuGetUnreachable = "Pakkene kunne ikke hentes fra NuGet, så testene ble ikke bygget. Det gjelder maskinen, ikke testflyten: sjekk at denne maskinen når nuget.org (eller pakkekilden i NuGet-oppsettet) og prøv igjen.";

    /// <summary>Whether the compile text is about this machine (dotnet or NuGet), not about the generated tests.</summary>
    public static bool IsMachineProblem(string text) => text.StartsWith(DotnetMissing, StringComparison.Ordinal) || text.StartsWith(NuGetUnreachable, StringComparison.Ordinal);

    /// <summary>The text for a failed build: a NuGet restore error (NU1101, NU1102, NU1301) is explained first, then the error lines as dotnet wrote them.</summary>
    internal static string FailureText(string errors, int exitCode)
    {
        if (errors.Contains("NU1301", StringComparison.Ordinal) || errors.Contains("NU1101", StringComparison.Ordinal) || errors.Contains("NU1102", StringComparison.Ordinal))
            return NuGetUnreachable + "\n" + errors;
        return errors.Length > 0 ? errors : $"dotnet build stoppet (kode {exitCode}).";
    }

    public async Task<(bool Ok, string Text)> CompileAsync(IReadOnlyDictionary<string, string> files, string repository, CancellationToken ct)
    {
        var folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var (path, content) in files)
            {
                var full = Path.GetFullPath(Path.Combine(folder, path));
                if (!full.StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) return (false, $"Filen {path} ligger utenfor repoet.");
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllTextAsync(full, content, ct);
            }
            var start = new ProcessStartInfo("dotnet", ["build", Path.Combine(folder, "tests", repository + ".csproj"), "-nologo", "-v", "q", "-clp:ErrorsOnly"])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder,
            };
            Process? started;
            try { started = Process.Start(start); }
            catch (System.ComponentModel.Win32Exception) { started = null; }
            using var process = started;
            if (process is null) return (false, DotnetMissing);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                return (false, "Kompileringen ble ikke ferdig på 5 minutter.");
            }
            var text = string.Join("\n", ((await output) + "\n" + (await error)).Split('\n').Select(l => l.Trim())
                .Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)).Select(l => l.Replace(folder, "", StringComparison.OrdinalIgnoreCase)).Distinct().Take(5));
            return process.ExitCode == 0 ? (true, "De genererte testene kompilerer.") : (false, FailureText(text, process.ExitCode));
        }
        finally
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
