using BirkNext.Api.Services.SourceControl;
using BirkNext.SourceControl;

namespace BirkNext.Api.Tests.TestInfrastructure;

/// <summary>A stand-in for the shared connection (System Settings › Azure DevOps › Connection): a fixed organization address, project and token,
/// or «Not configured». Never a real Azure DevOps — the address is whatever the test's stub handler answers.</summary>
public sealed class FixedSourceControlConnections(SourceControlAccess? access, string reason = AzureDevOpsSourceControlConnections.NoConnection) : ISourceControlConnections
{
    public static FixedSourceControlConnections NotConfigured() => new(null);

    public static FixedSourceControlConnections Of(string organizationUrl, string project, string pat, string? repository = null) =>
        new(new SourceControlAccess(SourceControlProvider.AzureDevOps, Guid.NewGuid(), "stand-in", organizationUrl.TrimEnd('/').Split('/')[^1], organizationUrl,
            project, AzureDevOpsSourceControlConnections.WorkItemsOrigin, repository, "main", pat));

    public SourceControlResolution Resolve(string? project = null) =>
        access is null ? SourceControlResolution.NotConfigured(reason)
            : new(project is { Length: > 0 } p ? new SourceControlAccess(access.Provider, access.ConnectionId, access.ConnectionName, access.Organization, access.OrganizationUrl,
                p, "Request", access.Repository, access.Branch, PatOf(access)) : access, null, access.ConnectionName);

    // The stand-in keeps its own token: the access never exposes it except as a header.
    private static string PatOf(SourceControlAccess a) =>
        System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(a.Authorization().Parameter!))[1..];

    public SourceControlStatus Status() => new() { Configured = access is not null, Organization = access?.Organization, Project = access?.Project, Reason = access is null ? reason : null };
}
