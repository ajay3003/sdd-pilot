namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (header context bar): a page that needs another test environment (Headless E2E needs QA) points the tester to the bar instead of
/// to Target Environments: «Velg i toppen» asks the bar to open its environment menu. The bar keeps no state here; it only listens.
/// </summary>
public sealed class ContextBarRequests
{
    /// <summary>Raised when a page asks the bar to open its environment menu.</summary>
    public event Func<Task>? EnvironmentMenuRequested;

    /// <summary>True while a bar listens (the layout renders it); a page without one links to Target Environments instead.</summary>
    public bool HasListener => EnvironmentMenuRequested is not null;

    public Task OpenEnvironmentMenuAsync() => EnvironmentMenuRequested?.Invoke() ?? Task.CompletedTask;
}
