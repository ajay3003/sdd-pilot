using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.SourceControl;
using Microsoft.AspNetCore.DataProtection;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.SourceControl.GitHub;

/// <summary>The stored GitHub connection: names, the credential source and (fallback only) the PAT encrypted with Data Protection.</summary>
internal sealed record StoredGitHubConnection
{
    public string Owner { get; init; } = "";
    public string? DefaultRepository { get; init; }
    public string? DefaultBranch { get; init; }
    public GitHubCredentialSource CredentialSource { get; init; } = GitHubCredentialSource.GitCredentialManager;
    public string? ProtectedPat { get; init; }
    public string? LastValidationStatus { get; init; }
    public DateTimeOffset? LastValidatedAt { get; init; }
    public string? SignedInAs { get; init; }
}

/// <summary>
/// The GitHub connection (2026-12-15): machine-local (App_Data/github/connection.json), one per BirkNext. Git Credential Manager first: BirkNext
/// stores no token and asks GCM («git credential fill» for https://github.com) when it calls GitHub. Fallback: a fine-grained personal access
/// token, encrypted at rest with ASP.NET Core Data Protection (DPAPI-protected keys on Windows) like the Azure DevOps PAT — never returned, never
/// logged, never shown; only «stored» is. Read-only scopes: Contents, Metadata, Pull requests, Issues, Actions.
/// </summary>
public sealed partial class GitHubConnectionStore
{
    public const string ProtectionPurpose = "BirkNext.SourceControl.GitHub.Pat.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly IDataProtector _protector;
    private readonly object _gate = new();

    // GitHub logins and organization names: letters, digits and single hyphens, at most 39 characters.
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$")] private static partial Regex OwnerPattern();
    // Repository names: letters, digits, '.', '-', '_' (at most 100), never «.» or «..».
    [GeneratedRegex(@"^(?!\.{1,2}$)[A-Za-z0-9._-]{1,100}$")] private static partial Regex RepositoryPattern();
    [GeneratedRegex(@"^(?!/)(?!.*//)(?!.*\.\.)[^\\:*?""<>|~^\s\p{C}]{1,250}(?<!/)$")] private static partial Regex BranchPattern();

    public GitHubConnectionStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "connection.json");
        var provider = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "keys")), builder =>
        {
            builder.SetApplicationName("BirkNext.SourceControl.GitHub");
            if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi();
        });
        _protector = provider.CreateProtector(ProtectionPurpose);
    }

    public static string DefaultDirectory(IHostEnvironment environment) => Path.Combine(AppDataLocation.Root(environment), "github");

    public static bool ValidOwner(string? owner) => owner is not null && OwnerPattern().IsMatch(owner);
    public static bool ValidRepository(string? repository) => repository is not null && RepositoryPattern().IsMatch(repository);
    public static bool ValidBranch(string? branch) => branch is not null && BranchPattern().IsMatch(branch);

    /// <summary>«octo-org», «https://github.com/octo-org» or «https://github.com/octo-org/repo» → the owner (and the repository when given).</summary>
    public static (string? Owner, string? Repository) Parse(string? input)
    {
        var value = (input ?? "").Trim().TrimEnd('/');
        foreach (var prefix in new[] { "https://github.com/", "http://github.com/", "github.com/" })
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) value = value[prefix.Length..];
        var parts = value.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var owner = parts.Length > 0 && ValidOwner(parts[0]) ? parts[0] : null;
        var repository = parts.Length > 1 ? parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1] : null;
        return (owner, repository is not null && ValidRepository(repository) ? repository : null);
    }

    private StoredGitHubConnection? Read()
    {
        if (!File.Exists(_path)) return null;
        try { return JsonSerializer.Deserialize<StoredGitHubConnection>(File.ReadAllText(_path), Json); }
        catch (JsonException) { return null; }
    }

    private void Write(StoredGitHubConnection? value)
    {
        if (value is null) { if (File.Exists(_path)) File.Delete(_path); return; }
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, _path, overwrite: true);
    }

    private static GitHubConnectionView View(StoredGitHubConnection c) =>
        new(c.Owner, c.DefaultRepository, string.IsNullOrWhiteSpace(c.DefaultBranch) ? "main" : c.DefaultBranch, c.CredentialSource, c.ProtectedPat is not null,
            c.LastValidationStatus, c.LastValidatedAt, c.SignedInAs);

    public GitHubConnectionView? Get() { lock (_gate) return Read() is { } c ? View(c) : null; }

    public (GitHubConnectionView? Connection, string? Error) Save(GitHubConnectionRequest request)
    {
        var (owner, repoFromUrl) = Parse(request.Owner);
        if (owner is null) return (null, "Enter the GitHub owner: the user or organization name, as in https://github.com/<owner>.");
        var repository = string.IsNullOrWhiteSpace(request.DefaultRepository) ? repoFromUrl : request.DefaultRepository.Trim();
        if (repository is not null && !ValidRepository(repository)) return (null, "Enter the repository name (letters, digits, '.', '-' or '_').");
        var branch = string.IsNullOrWhiteSpace(request.DefaultBranch) ? null : request.DefaultBranch.Trim().Replace("refs/heads/", "", StringComparison.Ordinal);
        if (branch is not null && !ValidBranch(branch)) return (null, "Enter a branch name such as main or release/1.0.");
        var pat = request.Pat?.Trim();
        if (pat is { Length: > 0 } && (pat.Length > 255 || pat.Any(char.IsWhiteSpace))) return (null, "The personal access token is not valid.");
        lock (_gate)
        {
            var existing = Read();
            if (request.CredentialSource == GitHubCredentialSource.PersonalAccessToken && pat is not { Length: > 0 } && existing?.ProtectedPat is null)
                return (null, "Enter a fine-grained personal access token with read-only access, or use Git Credential Manager.");
            var changed = existing is null || existing.Owner != owner || existing.CredentialSource != request.CredentialSource || pat is { Length: > 0 };
            var record = (existing ?? new StoredGitHubConnection()) with
            {
                Owner = owner, DefaultRepository = repository, DefaultBranch = branch, CredentialSource = request.CredentialSource,
                // A new token replaces the stored one; an empty field keeps it. Switching to Git Credential Manager removes it (nothing kept unused).
                ProtectedPat = request.CredentialSource == GitHubCredentialSource.GitCredentialManager ? null
                    : pat is { Length: > 0 } ? _protector.Protect(pat) : existing?.ProtectedPat,
                LastValidationStatus = changed ? null : existing!.LastValidationStatus,
                LastValidatedAt = changed ? null : existing!.LastValidatedAt,
                SignedInAs = changed ? null : existing!.SignedInAs,
            };
            Write(record);
            return (View(record), null);
        }
    }

    public bool Delete()
    {
        lock (_gate)
        {
            if (Read() is null) return false;
            Write(null);
            return true;
        }
    }

    public void RecordValidation(string status, DateTimeOffset at, string? signedInAs)
    {
        lock (_gate)
        {
            if (Read() is not { } c) return;
            Write(c with { LastValidationStatus = status, LastValidatedAt = at, SignedInAs = signedInAs });
        }
    }

    /// <summary>The decrypted PAT for the GitHub client only; null when none is stored or it cannot be read.</summary>
    internal string? Pat()
    {
        lock (_gate)
        {
            if (Read() is not { ProtectedPat: { } protectedPat }) return null;
            try { return _protector.Unprotect(protectedPat); }
            catch (System.Security.Cryptography.CryptographicException) { return null; }
        }
    }
}
