using System.Text;
using BirkNext.E2E.Generator;
using BirkNext.HeadlessE2E;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.HeadlessE2E;

/// <summary>A prepared generation waiting for «Godkjenn og send»: the working clone holds it staged.</summary>
public sealed record HeadlessE2ePrepared(string Id, string RepositoryUrl, string TargetBranch, string Branch, bool UpdatesOpenBranch, HeadlessE2eGeneratedRepository Generated,
    IReadOnlyList<HeadlessE2eDrift> Drift, IReadOnlyList<HeadlessE2eFlowChange> Flows, IReadOnlyList<HeadlessE2eFileChange> Files, string BirkNextVersion);

/// <summary>
/// 2026-12-14 Headless E2E: Git writing to the configured repository (design section 10, user decision «no PAT»). «Generer og gjennomgå» clones or
/// fetches the repository into BirkNext's working folder, starts from the target branch (or from BirkNext's earlier branch while it is not merged
/// yet, so an open pull request is updated instead of a second one), writes the generated files, removes files of removed flows, stages
/// everything and shows the diff. «Godkjenn og send» commits and pushes that branch only — never the target branch, never forced. The pull
/// request is opened by the tester from Azure DevOps' prefilled create page.
/// </summary>
public sealed class HeadlessE2eRepositoryWriter(IHeadlessE2eGit git, HeadlessE2eStore store, TimeProvider clock)
{
    public const int MaxDiffChars = 60_000;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private HeadlessE2ePrepared? _prepared;

    public HeadlessE2ePrepared? Prepared => _prepared;

    /// <summary>The preview whose check before «Godkjenn og send» passed (all items Ok); null after a new preview or a send.</summary>
    public string? CheckedPreviewId { get; set; }

    public async Task<(HeadlessE2ePrepared? Prepared, IReadOnlyList<HeadlessE2eFileDiff> Diffs, string? Problem)> PrepareAsync(
        string repositoryUrl, string targetBranch, HeadlessE2eGeneratorInput input, CancellationToken ct)
    {
        if (git.GitPath is null) return (null, [], "Git ble ikke funnet på denne maskinen. Installer Git for Windows (med Git Credential Manager) og start BirkNext på nytt.");
        await Gate.WaitAsync(ct);
        try
        {
            _prepared = null;
            var folder = store.WorkingFolder;
            if (await CloneOrFetchAsync(repositoryUrl, folder, ct) is { } cloneProblem) return (null, [], cloneProblem);

            var remoteTarget = await RemoteBranchExistsAsync(folder, targetBranch, ct);
            var last = store.Read().LastSend;
            var reuse = last is not null && await RemoteBranchExistsAsync(folder, last.Branch, ct)
                && remoteTarget && !(await git.RunAsync(folder, ["merge-base", "--is-ancestor", $"origin/{last.Branch}", $"origin/{targetBranch}"], ct)).Ok;
            var start = reuse ? $"origin/{last!.Branch}" : remoteTarget ? $"origin/{targetBranch}" : null;
            var checkout = start is null
                ? await git.RunAsync(folder, ["checkout", "--orphan", "birknext-work"], ct)
                : await git.RunAsync(folder, ["checkout", "--no-track", "-B", "birknext-work", start], ct);
            if (!checkout.Ok && start is null)
                checkout = await git.RunAsync(folder, ["checkout", "-B", "birknext-work"], ct);
            if (!checkout.Ok) return (null, [], HeadlessE2eGit.Explain(checkout, "Kunne ikke hente grunnlaget fra repoet"));
            if (start is not null) await git.RunAsync(folder, ["reset", "--hard", start], ct);
            else await git.RunAsync(folder, ["rm", "-r", "-q", "--cached", "--ignore-unmatch", "."], ct);
            await git.RunAsync(folder, ["clean", "-fdx", "-q"], ct);

            var repository = ReadFiles(folder);
            var previous = HeadlessE2eLock.Parse(repository.GetValueOrDefault(HeadlessE2eLock.FileName));
            var generated = HeadlessE2eGenerator.Generate(input);
            var drift = HeadlessE2eChanges.Drift(repository, previous);
            var flows = HeadlessE2eChanges.Flows(previous, generated.Lock);
            var files = HeadlessE2eChanges.Files(repository, previous, generated.Files);

            foreach (var change in files.Where(f => f.Kind == HeadlessE2eChangeKind.Removed))
            {
                var path = Full(folder, change.Path);
                if (File.Exists(path)) File.Delete(path);
            }
            foreach (var (path, content) in generated.Files)
            {
                var full = Full(folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                await File.WriteAllBytesAsync(full, Encoding.UTF8.GetBytes(content), ct);
            }
            var add = await git.RunAsync(folder, ["add", "-A", "."], ct);
            if (!add.Ok) return (null, [], HeadlessE2eGit.Explain(add, "Kunne ikke legge filene klar"));

            var diffs = new List<HeadlessE2eFileDiff>();
            foreach (var change in files.Where(f => f.Kind != HeadlessE2eChangeKind.Unchanged))
            {
                var diff = await git.RunAsync(folder, ["diff", "--cached", "--no-color", "--no-ext-diff", "--", change.Path], ct);
                var text = diff.StdOut.Replace("\r\n", "\n");
                diffs.Add(new(change.Path, (HeadlessE2eFileChangeKind)(int)change.Kind, change.InLibrary,
                    text.Length > MaxDiffChars ? text[..MaxDiffChars] : text, text.Length > MaxDiffChars));
            }
            var branch = reuse ? last!.Branch : HeadlessE2eNames.BranchPrefix + clock.GetLocalNow().ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);
            CheckedPreviewId = null;
            _prepared = new HeadlessE2ePrepared(Guid.NewGuid().ToString("N"), repositoryUrl, targetBranch, branch, reuse, generated, drift, flows, files, input.Settings.BirkNextVersion);
            return (_prepared, diffs, null);
        }
        finally { Gate.Release(); }
    }

    /// <summary>Commits the prepared generation and pushes its branch. Refuses when the preview is not the latest, when nothing changed, or when
    /// files were changed outside BirkNext and the tester has not confirmed overwriting them.</summary>
    public async Task<HeadlessE2eSendResult> SendAsync(HeadlessE2eSendRequest request, CancellationToken ct)
    {
        if (_prepared is not { } prepared || prepared.Id != request.PreviewId)
            return new() { Message = "Forhåndsvisningen er ikke lenger den siste. Klikk «Generer på nytt» og gå gjennom endringene igjen." };
        if (string.IsNullOrWhiteSpace(request.ApprovedBy)) return new() { Message = "Skriv hvem som godkjenner." };
        if (prepared.Drift.Count > 0 && !request.ConfirmOverwrite)
            return new() { Message = $"{prepared.Drift.Count} fil(er) er endret utenfor BirkNext. Bekreft at de skal overskrives før du sender." };
        if (string.Equals(prepared.Branch, prepared.TargetBranch, StringComparison.Ordinal) || !prepared.Branch.StartsWith(HeadlessE2eNames.BranchPrefix, StringComparison.Ordinal))
            return new() { Message = "BirkNext sender bare til en egen birknext/headless-e2e/-gren, aldri til målgrenen." };

        await Gate.WaitAsync(ct);
        try
        {
            var folder = store.WorkingFolder;
            var changed = prepared.Flows.Count(f => f.Kind != HeadlessE2eChangeKind.Unchanged);
            var title = HeadlessE2eChanges.PullRequestTitle(changed, prepared.BirkNextVersion);
            var description = HeadlessE2eChanges.PullRequestDescription(prepared.Flows, prepared.Generated.Lock, prepared.Drift, prepared.Files, request.ApprovedBy.Trim());
            var staged = await git.RunAsync(folder, ["diff", "--cached", "--quiet"], ct);
            if (staged.Ok) return new() { Message = "Ingen endringer å sende: repoet har allerede det BirkNext ville skrive." };

            var commit = await git.RunAsync(folder,
                ["-c", "user.name=BirkNext", "-c", "user.email=birknext@users.noreply.local", "commit", "-q", "-m", title, "-m", description], ct);
            if (!commit.Ok) return new() { Message = HeadlessE2eGit.Explain(commit, "Kunne ikke lage commit") };
            var head = (await git.RunAsync(folder, ["rev-parse", "HEAD"], ct)).StdOut.Trim();

            var push = await git.RunAsync(folder, ["push", "origin", $"HEAD:refs/heads/{prepared.Branch}"], ct, TimeSpan.FromMinutes(10));
            if (!push.Ok)
            {
                await git.RunAsync(folder, ["reset", "--soft", "HEAD~1"], ct);
                return new() { Message = HeadlessE2eGit.Explain(push, "Kunne ikke sende grenen") };
            }

            var now = clock.GetUtcNow();
            var url = HeadlessE2eNames.PullRequestCreateUrl(prepared.RepositoryUrl, prepared.Branch, prepared.TargetBranch);
            var last = new HeadlessE2eLastSend(prepared.Branch, head, now, request.ApprovedBy.Trim(), url, title, description);
            store.Update(s => s with
            {
                LastSend = last,
                FirstPushAt = s.FirstPushAt is not null && s.FirstPushRepository == prepared.RepositoryUrl ? s.FirstPushAt : now,
                FirstPushRepository = prepared.RepositoryUrl,
            });
            _prepared = null;
            return new()
            {
                Sent = true, Branch = prepared.Branch, Commit = head, PullRequestCreateUrl = url, PullRequestTitle = title, PullRequestDescription = description, SentAt = now,
                Message = prepared.UpdatesOpenBranch
                    ? $"Grenen {prepared.Branch} er oppdatert. En åpen pull request for grenen viser endringen av seg selv."
                    : url is null ? $"Grenen {prepared.Branch} er sendt. Repoet er ikke i Azure DevOps, så det finnes ingen side for å opprette pull request."
                    : $"Grenen {prepared.Branch} er sendt. Opprett pull request i Azure DevOps.",
            };
        }
        finally { Gate.Release(); }
    }

    private async Task<string?> CloneOrFetchAsync(string repositoryUrl, string folder, CancellationToken ct)
    {
        if (Directory.Exists(Path.Combine(folder, ".git")))
        {
            var origin = await git.RunAsync(folder, ["remote", "get-url", "origin"], ct);
            if (origin.Ok && string.Equals(origin.StdOut.Trim(), repositoryUrl, StringComparison.Ordinal))
            {
                var fetch = await git.RunAsync(folder, ["fetch", "--prune", "--no-tags", "origin"], ct, TimeSpan.FromMinutes(10));
                return fetch.Ok ? null : HeadlessE2eGit.Explain(fetch, "Kunne ikke hente repoet");
            }
            DeleteFolder(folder);
        }
        else if (Directory.Exists(folder)) DeleteFolder(folder);
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        var clone = await git.RunAsync(Path.GetDirectoryName(folder)!, ["clone", "--no-tags", "--quiet", repositoryUrl, Path.GetFileName(folder)], ct, TimeSpan.FromMinutes(10));
        return clone.Ok ? null : HeadlessE2eGit.Explain(clone, "Kunne ikke klone repoet");
    }

    private async Task<bool> RemoteBranchExistsAsync(string folder, string branch, CancellationToken ct) =>
        (await git.RunAsync(folder, ["rev-parse", "--verify", "--quiet", $"refs/remotes/origin/{branch}"], ct)).Ok;

    /// <summary>The checked-out files (path with «/» → text), without .git.</summary>
    internal static Dictionary<string, string> ReadFiles(string folder)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/');
            if (relative.StartsWith(".git/", StringComparison.Ordinal) || relative == ".git") continue;
            if (new FileInfo(file).Length > 5_000_000) continue;
            files[relative] = File.ReadAllText(file, Encoding.UTF8);
        }
        return files;
    }

    private static string Full(string folder, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A generated path left the working folder.");
        return full;
    }

    /// <summary>
    /// 2026-12-14 (missing things 3.2): the Headless E2E part of a local data reset, by the same rules as the other areas. Every reset removes the
    /// project content: the testflyter (BirkNext's own come back as missing seeds the next time they are read), their history, the imported
    /// results, the project the testflyter read and the waiting preview. «Reset project data, keep settings» keeps Oppsett (repository, branch,
    /// variable group, test account, QA environment, integration child and reporter, identities, pipeline and first push, the last send) and the
    /// git working folder, like Git Sources and their clones; the other scopes remove them too (the next «Generer og gjennomgå» clones again).
    /// Nothing in the remote repository or Azure DevOps is touched. Waits for a generation or send in progress.
    /// </summary>
    public async Task ClearForLocalDataResetAsync(bool keepSettings, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            _prepared = null;
            CheckedPreviewId = null;
            store.ClearForLocalDataReset(keepSettings);
            if (keepSettings) return;
            foreach (var folder in new[] { store.WorkingFolder, Path.Combine(store.Folder, "compile") })
                if (Directory.Exists(folder)) DeleteFolder(folder);
        }
        finally { Gate.Release(); }
    }

    private static void DeleteFolder(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, true);
    }
}
