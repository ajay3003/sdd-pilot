namespace BirkNext.SourceControl;

// 2026-12-15 (user: «System Settings > Azure DevOps (Change Traceability) — this also looks duplicate and OLD?? Maybe remove and change the feature
// to use the new.»): one source-control/work-item connection for every feature. Provider-neutral so a GitHub adapter can be added next; Azure DevOps
// is the first (and today the only) provider. Names only: a credential never crosses this contract.

/// <summary>The kind of source-control/work-item system a connection reaches. Azure DevOps today; GitHub is planned.</summary>
public enum SourceControlProvider { AzureDevOps }

/// <summary>
/// System Settings › Azure DevOps › Connection › «Work items and code»: what Change Traceability, Pipeline Review, Dependency Review and Story
/// closure read through the shared connection. Every value is optional: an empty connection means the Test Plans default connection (else the
/// first one), an empty project means the Test Plans default destination's project, an empty branch means «main». Names only — never a token.
/// </summary>
public sealed record SourceControlDefaults
{
    public Guid? ConnectionId { get; init; }
    public string? Project { get; init; }
    public string? Repository { get; init; }
    public string? Branch { get; init; }
}

/// <summary>
/// What the shared connection resolves to now. <see cref="Configured"/> is true only when a connection with a readable token and a project are
/// known; otherwise <see cref="Reason"/> says what is missing («Not configured: …»). Never green without both.
/// </summary>
public sealed record SourceControlStatus
{
    public bool Configured { get; init; }
    public SourceControlProvider Provider { get; init; } = SourceControlProvider.AzureDevOps;
    public Guid? ConnectionId { get; init; }
    public string? ConnectionName { get; init; }
    public string? Organization { get; init; }
    public string? Project { get; init; }
    /// <summary>Where the project comes from: «Work items and code» or «Test Plans default destination».</summary>
    public string? ProjectOrigin { get; init; }
    public string? Repository { get; init; }
    public string Branch { get; init; } = "main";
    public string? Reason { get; init; }
    public SourceControlDefaults Defaults { get; init; } = new();
    /// <summary>The connections that can be chosen (names only).</summary>
    public List<SourceControlConnectionChoice> Connections { get; init; } = [];
}

/// <summary>A stored connection as a choice (no credential; only whether one is stored).</summary>
public sealed record SourceControlConnectionChoice(Guid Id, SourceControlProvider Provider, string DisplayName, string Organization, bool CredentialConfigured);
