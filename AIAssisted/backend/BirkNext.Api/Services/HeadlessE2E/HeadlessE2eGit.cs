using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>The outcome of one git process. Output is bounded and never logged (it may name addresses).</summary>
public sealed record HeadlessE2eGitResult(int ExitCode, string StdOut, string StdErr, bool TimedOut)
{
    public bool Ok => ExitCode == 0 && !TimedOut;
}

public interface IHeadlessE2eGit
{
    /// <summary>The git executable found on this machine, or null.</summary>
    string? GitPath { get; }
    Task<HeadlessE2eGitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, CancellationToken ct, TimeSpan? timeout = null);
}

/// <summary>
/// 2026-12-14 (Headless E2E, user decision «no PAT»): the machine's own git, with the person's own configuration — Git Credential Manager signs in
/// as for a manual <c>git push</c>. BirkNext never reads, stores or logs a credential. Writing is limited to what Headless E2E needs in its own
/// working folder (clone, fetch, checkout, add, commit, push of a branch). Repository hooks are switched off, no terminal prompt is shown
/// (GCM's own window still appears when it needs one), and a push is never forced (<c>--force</c> is refused before a process starts).
/// Separate from Git Sources' read-only <c>GitCli</c>, whose allow-list stays read-only.
/// </summary>
public sealed class HeadlessE2eGit(string? gitPath, string hooksDirectory) : IHeadlessE2eGit
{
    public static readonly IReadOnlySet<string> Allowed = new HashSet<string>(StringComparer.Ordinal)
    {
        "clone", "fetch", "checkout", "reset", "clean", "add", "commit", "push", "diff", "rev-parse", "ls-files", "merge-base", "remote", "rm", "status", "branch",
    };

    public string? GitPath { get; } = gitPath;

    public async Task<HeadlessE2eGitResult> RunAsync(string workingDirectory, IReadOnlyList<string> args, CancellationToken ct, TimeSpan? timeout = null)
    {
        var sub = Subcommand(args);
        if (!Allowed.Contains(sub)) throw new InvalidOperationException($"git {sub} is not allowed for Headless E2E.");
        if (args.Any(a => a is "--force" or "-f" or "--force-with-lease" or "--mirror" or "--delete" or "--all") && sub == "push")
            throw new InvalidOperationException("Headless E2E never force-pushes or deletes a branch.");
        if (GitPath is null) throw new InvalidOperationException("git was not found.");
        Directory.CreateDirectory(hooksDirectory);
        var psi = new ProcessStartInfo(GitPath)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = workingDirectory,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-c", $"core.hooksPath={hooksDirectory}", "-c", "core.fsmonitor=false", "-c", "core.autocrlf=false", "-c", "core.quotepath=false",
                     "-c", "protocol.ext.allow=never", "-c", "credential.interactive=auto" })
            psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GCM_INTERACTIVE"] = "auto";
        psi.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
        psi.Environment.Remove("GIT_DIR");
        psi.Environment.Remove("GIT_WORK_TREE");
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return new(-1, "", "git could not be started.", false); }
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? TimeSpan.FromMinutes(5));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            return new(-1, "", "", true);
        }
        return new(process.ExitCode, Bound(await stdout), Bound(await stderr), false);
    }

    /// <summary>The subcommand: the first argument that is not an option or the value of a «-c name=value» pair.</summary>
    internal static string Subcommand(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "-c") { i++; continue; }
            if (!args[i].StartsWith('-')) return args[i];
        }
        return "";
    }

    private static string Bound(string text) => text.Length > 2_000_000 ? text[..2_000_000] : text;

    /// <summary>git on PATH or in the usual Git for Windows folders; null when not found.</summary>
    public static string? Locate()
    {
        var name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var candidate = Path.Combine(dir.Trim('"'), name); if (File.Exists(candidate)) return candidate; }
            catch (ArgumentException) { }
        }
        if (!OperatingSystem.IsWindows()) return null;
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "\\Programs" })
        {
            var candidate = Path.Combine(root, "Git", "cmd", "git.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// A failed git network operation in plain Norwegian with what to do. Sign-in problems → «Logg inn med git én gang på denne maskinen»;
    /// a refused push to a protected branch → «main er beskyttet – riktig».
    /// </summary>
    public static string Explain(HeadlessE2eGitResult result, string what)
    {
        if (result.TimedOut) return $"{what}: git ble ikke ferdig i tide. Prøv igjen; sjekk nettverket hvis det gjentar seg.";
        var e = result.StdErr;
        bool Has(params string[] words) => words.Any(w => e.Contains(w, StringComparison.OrdinalIgnoreCase));
        if (Has("TF402455", "protected branch", "pushes to this branch are not permitted", "GH006", "branch policy"))
            return $"{what}: main er beskyttet – riktig. BirkNext sender bare til en egen gren og åpner aldri noe rett mot main.";
        if (Has("does not appear to be a git repository", "repository not found", "TF401019", "Repository not found"))
            return $"{what}: repoet finnes ikke på adressen under System Settings › Git Sources, eller du har ikke tilgang til det.";
        if (Has("TF401027", " 403", "permission", "not authorized", "You need the Git 'GenericContribute' permission"))
            return $"{what}: kontoen din har ikke skrivetilgang (Contribute) til M2lbE2eTests. Be eieren av repoet om tilgang.";
        if (Has("Authentication failed", "could not read Username", "terminal prompts disabled", " 401", "Unauthorized", "logon failed"))
            return $"{what}: git er ikke logget inn mot Azure DevOps. Logg inn med git én gang på denne maskinen (for eksempel «git clone» av M2lbE2eTests i et terminalvindu), så husker Git Credential Manager påloggingen.";
        if (Has("Could not resolve host", "unable to access", "Failed to connect", "Connection timed out"))
            return $"{what}: fant ikke repoet fra denne maskinen (nettverk eller adresse). Sjekk adressen under System Settings › Git Sources.";
        if (Has("non-fast-forward", "fetch first", "rejected"))
            return $"{what}: grenen har endringer BirkNext ikke kjenner. Klikk «Generer på nytt» og send igjen.";
        return $"{what}: git stoppet (kode {result.ExitCode}).";
    }
}
