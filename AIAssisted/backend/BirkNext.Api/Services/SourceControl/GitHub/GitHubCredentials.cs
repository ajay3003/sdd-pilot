using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using BirkNext.SourceControl;

namespace BirkNext.Api.Services.SourceControl.GitHub;

/// <summary>Asks the person's Git credential helper for a github.com credential. Faked in tests: never a real helper there.</summary>
public interface IGitCredentialFill
{
    /// <summary>The password/token Git's credential helper returns for https://github.com, or why there is none. Never logged.</summary>
    Task<(string? Token, string? Problem)> FillAsync(CancellationToken ct);
}

/// <summary>
/// «git credential fill» for protocol=https host=github.com through the person's own Git configuration — Git Credential Manager signs in with
/// GitHub in its own window when it has no credential yet (GCM_INTERACTIVE=auto), exactly as a manual «git fetch» would. No terminal prompt
/// (GIT_TERMINAL_PROMPT=0), bounded time, the process tree killed on cancel. The token is read from standard output into memory only: BirkNext
/// never writes it to disk, a log or a response. Not used by Headless E2E, whose Git layer still refuses «credential fill».
/// </summary>
public sealed class GitCredentialManagerFill(ILogger<GitCredentialManagerFill>? logger = null, string? executable = null, TimeSpan? timeout = null) : IGitCredentialFill
{
    public const string Host = "github.com";

    public async Task<(string? Token, string? Problem)> FillAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo(executable ?? "git")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "-c", "credential.interactive=auto", "credential", "fill" }) psi.ArgumentList.Add(arg);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GCM_INTERACTIVE"] = "auto";
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (Win32Exception) { return (null, "Git was not found. Install Git for Windows (it includes Git Credential Manager), or use a personal access token."); }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
        try
        {
            await process.StandardInput.WriteAsync($"protocol=https\nhost={Host}\n\n");
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            var token = Parse(await output);
            if (process.ExitCode != 0 || token is null)
            {
                // The helper's own message can name an account; only its length is logged.
                logger?.LogInformation("git credential fill for {Host} returned no credential (exit {Exit}, {Length} characters of error output).", Host, process.ExitCode, (await error).Length);
                return (null, "Git Credential Manager has no GitHub sign-in. Sign in once (for example «git fetch» from a GitHub repository), or use a personal access token.");
            }
            return (token, null);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            return (null, "Git Credential Manager did not answer in time. Finish its GitHub sign-in window and retry.");
        }
    }

    /// <summary>The «password=» line of git credential output (key=value lines); null without one.</summary>
    public static string? Parse(string output)
    {
        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.StartsWith("password=", StringComparison.Ordinal) && trimmed.Length > "password=".Length) return trimmed["password=".Length..];
        }
        return null;
    }
}

/// <summary>The token for a GitHub call: Git Credential Manager or the stored PAT, as the connection says. Never cached on disk.</summary>
public sealed class GitHubTokenSource(GitHubConnectionStore store, IGitCredentialFill fill)
{
    /// <summary>The configured source without asking for a token (Git Credential Manager when nothing is saved).</summary>
    public GitHubCredentialSource ConfiguredSource => store.Get()?.CredentialSource ?? GitHubCredentialSource.GitCredentialManager;

    public async Task<(string? Token, GitHubCredentialSource Source, string? Problem)> GetAsync(CancellationToken ct)
    {
        if (store.Get() is not { } connection) return (null, GitHubCredentialSource.GitCredentialManager, GitHubSourceControlConnections.NoConnection);
        if (connection.CredentialSource == GitHubCredentialSource.PersonalAccessToken)
            return store.Pat() is { } pat ? (pat, connection.CredentialSource, null)
                : (null, connection.CredentialSource, "The stored GitHub token could not be read. Enter it again in System Settings › Source control & work items › GitHub.");
        var (token, problem) = await fill.FillAsync(ct);
        return (token, connection.CredentialSource, problem);
    }
}
