using System.Diagnostics;
using BirkNext.Api.Services.HeadlessE2E;
using BirkNext.Api.Services.TestData;
using BirkNext.HeadlessE2E;

namespace BirkNext.Api.Tests.HeadlessE2E;

/// <summary>
/// A Headless E2E setup on disk for tests: App_Data folder, Test Data with the real «qa-testbarn» seed (B022-0059), and a LOCAL bare repository
/// as M2lbE2eTests (a folder, never Azure DevOps) with a protected-main hook like Azure DevOps' branch policy. Uses the machine's real git.
/// </summary>
public sealed class HeadlessE2eFixture : IDisposable
{
    public HeadlessE2eFixture(bool seedTestData = true, bool protectMain = true)
    {
        Root = Path.Combine(Path.GetTempPath(), "birknext-hle2e-" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
        Clock = new HeadlessE2eClock(new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero));
        Store = new HeadlessE2eStore(Path.Combine(Root, "app-data", "headless-e2e"));
        TestData = new AuthoredTestDataStore(Path.Combine(Root, "app-data", "test-data"));
        if (seedTestData)
            foreach (var draft in AuthoredTestDataSeeds.Load().Single(s => s.Key == "qa-testbarn").Resources) TestData.Create(draft);
        GitPath = HeadlessE2eGit.Locate() ?? throw new InvalidOperationException("These tests need git on PATH.");
        Git = new HeadlessE2eGit(GitPath, Store.HooksFolder);
        Writer = new HeadlessE2eRepositoryWriter(Git, Store, Clock);
        Remote = Path.Combine(Root, "remote", "M2lbE2eTests.git");
        CreateRemote(protectMain);
        SavedCalls = new BirkNext.Api.Services.LocalHttpsProxy.SavedCallStore(Path.Combine(Root, "app-data", "api-quality"));
        Service = new HeadlessE2eService(Store, Writer, TestData, () => "testbruker01@example.no", () => new HeadlessE2eGitInstallation(true, "2.47.0", true), Clock, SavedCalls);
        Store.Update(s => s with
        {
            RepositoryUrl = Remote,
            Target = new HeadlessE2eTargetInput("qa", "M2LB QA", "QA", "https://m2lb-qa.example.no", "https://m2lb-qa.example.no"),
        });
    }

    public string Root { get; }
    public string Remote { get; }
    public string GitPath { get; }
    public HeadlessE2eClock Clock { get; }
    public HeadlessE2eStore Store { get; }
    public AuthoredTestDataStore TestData { get; }
    public HeadlessE2eGit Git { get; }
    public HeadlessE2eRepositoryWriter Writer { get; }
    public HeadlessE2eService Service { get; }
    /// <summary>Phase 2: AQR «Real calls» saved on this PC for the Target Environment «qa» (stand-in calls, nothing is sent).</summary>
    public BirkNext.Api.Services.LocalHttpsProxy.SavedCallStore SavedCalls { get; }

    private void CreateRemote(bool protectMain)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Remote)!);
        Run(Root, "init", "--bare", "-q", "-b", "main", Remote);
        var seed = Path.Combine(Root, "seed");
        Run(Root, "clone", "-q", Remote, seed);
        File.WriteAllText(Path.Combine(seed, "README.md"), "# M2lbE2eTests\n");
        Run(seed, "add", "-A");
        Run(seed, "-c", "user.name=Owner", "-c", "user.email=owner@example.no", "commit", "-q", "-m", "Initial");
        Run(seed, "push", "-q", "origin", "HEAD:refs/heads/main");
        if (protectMain)
        {
            // Like Azure DevOps' branch policy on main: a direct push to main is refused with TF402455.
            var hook = Path.Combine(Remote, "hooks", "pre-receive");
            File.WriteAllText(hook, "#!/bin/sh\nwhile read old new ref; do\n  if [ \"$ref\" = \"refs/heads/main\" ]; then echo \"TF402455: Pushes to this branch are not permitted; you must use a pull request to update this branch.\" >&2; exit 1; fi\ndone\nexit 0\n");
        }
    }

    /// <summary>A second person's clone of the remote, to look at or change what BirkNext pushed.</summary>
    public string Clone(string name)
    {
        var path = Path.Combine(Root, name);
        Run(Root, "clone", "-q", Remote, path);
        return path;
    }

    public string Run(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo(GitPath) { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.autocrlf=false");
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        return stdout;
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(Root, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>A settable clock in UTC (so branch names are the same on every machine).</summary>
public sealed class HeadlessE2eClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}
