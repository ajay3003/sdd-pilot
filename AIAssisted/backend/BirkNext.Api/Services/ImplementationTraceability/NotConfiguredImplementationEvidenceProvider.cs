namespace BirkNext.Api.Services.ImplementationTraceability;

/// <summary>
/// Change Traceability without Azure DevOps: no evidence at all, and the state says so. Demo evidence is never returned here — it would read
/// as the project's own work items, pull requests and commits. (Developer demo evidence requires the explicit AzureDevOps:DemoEvidence flag; 2026-12-15 also used when the shared connection resolves to nothing.)
/// </summary>
public sealed class NotConfiguredImplementationEvidenceProvider : IImplementationEvidenceProvider
{
    public const string Message = "Azure DevOps is not configured for this project. Add the organization in System Settings › Azure DevOps › Connection to trace Work Item → Pull Request → Commit → Changed Files.";

    public Task<ImplementationTraceabilityReport> FetchAsync(IReadOnlyList<int> workItemIds, string? repositoryId, string? branch, CancellationToken ct = default) =>
        Task.FromResult(new ImplementationTraceabilityReport { Source = "NotConfigured", StatusMessage = Message });
}
