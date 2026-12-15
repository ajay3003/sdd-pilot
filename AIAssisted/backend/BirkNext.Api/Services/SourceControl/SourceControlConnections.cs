using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BirkNext.Api.Services.DeliveryReporting.AzureDevOps;
using BirkNext.SourceControl;
using Path = System.IO.Path;

namespace BirkNext.Api.Services.SourceControl;

/// <summary>
/// The project's source-control/work-item connection (2026-12-15: one connection for every feature). Change Traceability, Pipeline Review,
/// Dependency Review (Renovate runs) and Story closure ask this instead of reading appsettings: the organization and the token come from the
/// stored connections (System Settings › Azure DevOps › Connection, the token encrypted at rest), the project from «Work items and code» or the
/// Test Plans default destination. Provider-neutral: Azure DevOps is the first implementation; a GitHub adapter can be added beside it.
/// </summary>
public interface ISourceControlConnections
{
    /// <summary>The connection to use now. <paramref name="project"/> overrides the configured project (e.g. the project a request names).</summary>
    SourceControlResolution Resolve(string? project = null);

    /// <summary>The same resolution for System Settings, with the saved defaults and the connections to choose from (names only).</summary>
    SourceControlStatus Status();

    /// <summary>2026-12-15: where this project's code lives. <see cref="Resolve"/> stays the Azure DevOps connection (work items, Test Plans,
    /// pipelines metadata); GitHub code is read through <see cref="GitHub.GitHubSourceControlConnections"/>.</summary>
    SourceControlProvider CodeProvider => SourceControlProvider.AzureDevOps;
}

/// <summary>A resolved connection, or why there is none. «Not configured» is never a pass.</summary>
public sealed record SourceControlResolution(SourceControlAccess? Access, string? Reason, string? ConnectionName = null)
{
    public bool Configured => Access is not null;

    public static SourceControlResolution NotConfigured(string reason, string? connectionName = null) => new(null, reason, connectionName);
}

/// <summary>
/// Everything a consumer needs to call the provider: the organization address, project, default repository and branch, and an Authorization
/// header. The credential never leaves this object except as that header; <see cref="ToString"/> never includes it.
/// </summary>
public sealed class SourceControlAccess(SourceControlProvider provider, Guid connectionId, string connectionName, string organization, string organizationUrl,
    string project, string projectOrigin, string? repository, string branch, string credential)
{
    public SourceControlProvider Provider { get; } = provider;
    public Guid ConnectionId { get; } = connectionId;
    public string ConnectionName { get; } = connectionName;
    public string Organization { get; } = organization;
    /// <summary>The organization's address without a trailing slash (https://dev.azure.com/{organization}, or the local stand-in).</summary>
    public string OrganizationUrl { get; } = organizationUrl.TrimEnd('/');
    public string Project { get; } = project;
    public string ProjectOrigin { get; } = projectOrigin;
    public string? Repository { get; } = string.IsNullOrWhiteSpace(repository) ? null : repository.Trim();
    public string Branch { get; } = string.IsNullOrWhiteSpace(branch) ? "main" : branch.Trim();

    /// <summary>The organization's address with a trailing slash, for relative requests.</summary>
    public Uri Root => new(OrganizationUrl + "/");

    /// <summary>Basic authentication with an empty user name and the personal access token.</summary>
    public AuthenticationHeaderValue Authorization() => new("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + credential)));

    public override string ToString() => $"{Provider} {Organization}/{Project}";
}

/// <summary>
/// «Work items and code» defaults, machine-local beside the stored connections (App_Data/azure-devops/source-control.json). Names only — never a
/// credential. Like the connections, they are kept by every data reset.
/// </summary>
public sealed partial class SourceControlDefaultsStore
{
    public const int MaxNameLength = 128;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _path;
    private readonly object _gate = new();

    // Azure DevOps project and repository names: no slashes, quotes or control characters; a branch may hold slashes (feature/x).
    [GeneratedRegex(@"^[^/\\:*?""<>|#%\p{C}]{1,128}$")] private static partial Regex NamePattern();
    [GeneratedRegex(@"^(?!/)(?!.*//)[^\\:*?""<>|~^\s\p{C}]{1,250}(?<!/)$")] private static partial Regex BranchPattern();

    public SourceControlDefaultsStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "source-control.json");
    }

    public SourceControlDefaults Get()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return new();
            try { return JsonSerializer.Deserialize<SourceControlDefaults>(File.ReadAllText(_path), Json) ?? new(); }
            catch (JsonException) { return new(); }
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>2026-12-15: where this project's code lives; the other defaults stay as they are.</summary>
    public void SetCodeProvider(SourceControlProvider provider)
    {
        lock (_gate)
        {
            var current = Get() with { CodeProvider = provider == SourceControlProvider.GitHub ? SourceControlProvider.GitHub : null };
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(current, Json));
            File.Move(temp, _path, overwrite: true);
        }
    }

    /// <summary>Validates and saves; empty values mean «use the default». Returns the saved values or why they were refused.</summary>
    public (SourceControlDefaults? Saved, string? Error) Save(SourceControlDefaults defaults)
    {
        var clean = new SourceControlDefaults
        {
            ConnectionId = defaults.ConnectionId, Project = Clean(defaults.Project), Repository = Clean(defaults.Repository),
            Branch = Clean(defaults.Branch)?.Replace("refs/heads/", "", StringComparison.Ordinal),
            // Null keeps the saved choice (the «Work items and code» card does not send it); Azure DevOps clears it; GitHub sets it.
            CodeProvider = defaults.CodeProvider switch
            {
                SourceControlProvider.GitHub => SourceControlProvider.GitHub,
                SourceControlProvider.AzureDevOps => null,
                _ => Get().CodeProvider,
            },
        };
        if (clean.Project is { } p && !NamePattern().IsMatch(p)) return (null, "Enter the Azure DevOps project name (no slashes, at most 128 characters).");
        if (clean.Repository is { } r && !NamePattern().IsMatch(r)) return (null, "Enter the repository name or id (no slashes, at most 128 characters).");
        if (clean.Branch is { } b && !BranchPattern().IsMatch(b)) return (null, "Enter a branch name such as main or release/1.0.");
        lock (_gate)
        {
            var temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(clean, Json));
            File.Move(temp, _path, overwrite: true);
        }
        return (clean, null);
    }
}

/// <summary>
/// The Azure DevOps implementation over the stored connections. Resolution: the connection chosen in «Work items and code», else the Test Plans
/// default destination's connection, else the first connection with a token; the project from the request, else «Work items and code», else
/// the Test Plans default destination (when it uses the same connection). Reads local files only; never contacts Azure DevOps.
/// </summary>
public sealed class AzureDevOpsSourceControlConnections(AzureDevOpsConnectionStore connections, AzureDevOpsTestPlanSettingsStore testPlans,
    SourceControlDefaultsStore defaults, Func<string, Uri>? baseUri = null, GitHub.GitHubConnectionStore? gitHub = null) : ISourceControlConnections
{
    public const string NoConnection = "Not configured: add the organization in System Settings › Azure DevOps.";
    public const string NoProject = "Not configured: choose the Azure DevOps project in System Settings › Azure DevOps › Connection (Work items and code), or save a Test Plans default destination.";
    public const string WorkItemsOrigin = "Work items and code";
    public const string TestPlansOrigin = "Test Plans default destination";

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Unreadable(string name) =>
        $"Not configured: the stored token of «{name}» could not be read. Add the connection again in System Settings › Azure DevOps › Connection.";

    public SourceControlResolution Resolve(string? project = null) => Build(project).Resolution;

    /// <summary>Where this project's code lives: GitHub only when chosen AND a GitHub connection is saved (never a half-configured switch).</summary>
    public SourceControlProvider CodeProvider =>
        defaults.Get().CodeProvider is SourceControlProvider.GitHub && gitHub?.Get() is not null ? SourceControlProvider.GitHub : SourceControlProvider.AzureDevOps;

    public SourceControlStatus Status()
    {
        var (resolution, saved, choices, chosen, origin) = Build(null);
        var a = resolution.Access;
        return new SourceControlStatus
        {
            Configured = a is not null, ConnectionId = chosen?.Id, ConnectionName = chosen?.DisplayName, Organization = chosen?.Organization,
            Project = a?.Project ?? origin.Project, ProjectOrigin = a?.ProjectOrigin ?? origin.Origin, Repository = Clean(saved.Repository),
            Branch = Clean(saved.Branch) ?? "main", Reason = resolution.Reason, Defaults = saved,
            Connections = [.. choices.Select(c => new SourceControlConnectionChoice(c.Id, SourceControlProvider.AzureDevOps, c.DisplayName, c.Organization, c.CredentialConfigured))],
            // 2026-12-15: the second provider. Names only; whether GitHub answers is checked only by an explicit validation.
            CodeProvider = CodeProvider, GitHub = gitHub?.Get(),
        };
    }

    private (SourceControlResolution Resolution, SourceControlDefaults Saved, IReadOnlyList<BirkNext.DeliveryReporting.AzureDevOpsConnectionView> Choices,
        BirkNext.DeliveryReporting.AzureDevOpsConnectionView? Chosen, (string? Project, string? Origin) Origin) Build(string? requested)
    {
        var saved = defaults.Get();
        var all = connections.List();
        var usable = all.Where(c => c.CredentialConfigured).ToList();
        if (usable.Count == 0) return (SourceControlResolution.NotConfigured(NoConnection), saved, all, null, (null, null));
        var destination = testPlans.SystemDefault()?.Destination;
        var chosen = usable.FirstOrDefault(c => c.Id == saved.ConnectionId) ?? usable.FirstOrDefault(c => c.Id == destination?.ConnectionId) ?? usable[0];
        (string? Project, string? Origin) origin = Clean(requested) is { } r ? (r, "Request")
            : Clean(saved.Project) is { } p ? (p, WorkItemsOrigin)
            : destination?.ConnectionId == chosen.Id && Clean(destination.Project) is { } t ? (t, TestPlansOrigin)
            : (null, null);
        if (origin.Project is null) return (SourceControlResolution.NotConfigured(NoProject, chosen.DisplayName), saved, all, chosen, origin);
        if (connections.Credential(chosen.Id) is not { } credential)
            return (SourceControlResolution.NotConfigured(Unreadable(chosen.DisplayName), chosen.DisplayName), saved, all, chosen, origin);
        var root = baseUri?.Invoke(credential.Organization) ?? new Uri($"https://dev.azure.com/{Uri.EscapeDataString(credential.Organization)}/");
        var access = new SourceControlAccess(SourceControlProvider.AzureDevOps, chosen.Id, chosen.DisplayName, credential.Organization, root.ToString(),
            origin.Project, origin.Origin!, saved.Repository, Clean(saved.Branch) ?? "main", credential.Pat);
        return (new SourceControlResolution(access, null, chosen.DisplayName), saved, all, chosen, origin);
    }
}

/// <summary>
/// One-time import of the old appsettings Azure DevOps settings (section «AzureDevOps» with the PAT from ADO_PAT or AzureDevOps:Pat): when a token
/// and a valid organization are set and no stored connection has that organization, the connection is added to the encrypted store, and the old
/// project, repository and branch become the «Work items and code» defaults when none are saved. Idempotent: a second start changes nothing.
/// Logged without the token. After this the old settings are not read (except the explicit developer switch AzureDevOps:DemoEvidence).
/// </summary>
public static class LegacyAzureDevOpsSettingsImport
{
    public enum Outcome { NothingToImport, AlreadyStored, Imported, Refused }

    public static Outcome Run(IConfiguration configuration, string? environmentPat, AzureDevOpsConnectionStore connections, SourceControlDefaultsStore defaults, ILogger logger)
    {
        var pat = !string.IsNullOrWhiteSpace(environmentPat) ? environmentPat.Trim() : configuration["AzureDevOps:Pat"]?.Trim();
        var organization = AzureDevOpsConnectionStore.Organization(configuration["AzureDevOps:OrganizationUrl"]);
        if (string.IsNullOrWhiteSpace(pat) || organization is null) return Outcome.NothingToImport;
        if (connections.List().Any(c => string.Equals(c.Organization, organization, StringComparison.OrdinalIgnoreCase))) return Outcome.AlreadyStored;
        var (connection, error) = connections.Save(null, new BirkNext.DeliveryReporting.AzureDevOpsConnectionRequest(organization, organization, pat));
        if (connection is null)
        {
            logger.LogWarning("The old Azure DevOps settings for {Organization} were not imported: {Reason}", organization, error);
            return Outcome.Refused;
        }
        var current = defaults.Get();
        if (current.Project is null && current.Repository is null && current.ConnectionId is null)
        {
            // Placeholders such as {project} in the shipped appsettings.json are refused by the name rules and stay empty.
            static string? Real(string? v) => string.IsNullOrWhiteSpace(v) || v.Contains('{') ? null : v.Trim();
            var (saved, _) = defaults.Save(new SourceControlDefaults
            {
                ConnectionId = connection.Id, Project = Real(configuration["AzureDevOps:Project"]), Repository = Real(configuration["AzureDevOps:RepositoryId"]),
                Branch = Real(configuration["AzureDevOps:DefaultBranch"]),
            });
            if (saved is null) defaults.Save(new SourceControlDefaults { ConnectionId = connection.Id });
        }
        logger.LogInformation("Imported the Azure DevOps connection for {Organization} from the old AzureDevOps settings once (token stored encrypted, not logged). Manage it in System Settings › Azure DevOps › Connection.", organization);
        return Outcome.Imported;
    }
}
