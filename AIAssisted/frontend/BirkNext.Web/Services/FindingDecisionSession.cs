using BirkNext.FindingDecisions;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-12: one page's accept / dismiss state for one tool — the decisions of the project shown, the finding being saved and the last error.
/// Without the decision service (not registered) the page shows no decision controls.
/// </summary>
public sealed class FindingDecisionSession(IFindingDecisionApiService? api, string tool)
{
    public bool Available => api is not null;
    public FindingDecisionBook? Book { get; private set; }
    /// <summary>The project the decisions are loaded for (null before the first load).</summary>
    public string? Scope { get; private set; }
    /// <summary>The finding being saved (its buttons are busy).</summary>
    public string? BusyKey { get; private set; }
    public string? Error { get; private set; }
    private bool _loadFailed;

    /// <summary>Why the decision buttons are disabled, or null when they can be used.</summary>
    public string? DisabledWhy =>
        Scope is not { Length: > 0 } ? "This review has no project to store a decision under."
        : _loadFailed ? "The stored decisions could not be read, so no decision can be changed now. Reload the page to try again."
        : BusyKey is not null ? "Saving the previous decision…"
        : null;

    /// <summary>Loads the decisions of <paramref name="scope"/> unless they are already loaded. True when it loaded.</summary>
    public async Task<bool> EnsureAsync(string scope, bool force = false)
    {
        if (api is null || (!force && Scope == scope && Book is not null)) return false;
        Scope = scope;
        Error = null;
        if (scope.Length == 0) { Book = new FindingDecisionBook(tool, scope, []); _loadFailed = false; return true; }
        var (decisions, error) = await api.ListAsync(tool, scope);
        _loadFailed = decisions is null;
        Error = error;
        Book = new FindingDecisionBook(tool, scope, decisions ?? []);
        return true;
    }

    public FindingDecisionView View(string key, string fingerprint) => Book?.View(key, fingerprint) ?? FindingDecisionView.None;

    public Task AcceptAsync(string key, string fingerprint, string title) =>
        DecideAsync(key, new FindingDecisionRequest { Tool = tool, Scope = Scope ?? "", FindingKey = key, Fingerprint = fingerprint, Decision = FindingDecisionKind.Accepted, Title = title });

    public Task DismissAsync(string key, string fingerprint, string title, FindingDismissal dismissal) =>
        DecideAsync(key, new FindingDecisionRequest
        {
            Tool = tool, Scope = Scope ?? "", FindingKey = key, Fingerprint = fingerprint, Decision = FindingDecisionKind.Dismissed, Reason = dismissal.Reason,
            Comment = dismissal.Comment, Title = title,
        });

    public async Task UndoAsync(string key)
    {
        if (api is null || Book is null || DisabledWhy is not null) return;
        BusyKey = key;
        Error = null;
        try
        {
            if (await api.UndoAsync(new FindingDecisionUndoRequest(tool, Scope ?? "", key)) is { } error) Error = error;
            else Book = Book.Without(key);
        }
        finally { BusyKey = null; }
    }

    private async Task DecideAsync(string key, FindingDecisionRequest request)
    {
        if (api is null || Book is null || DisabledWhy is not null) return;
        BusyKey = key;
        Error = null;
        try
        {
            var (decision, error) = await api.DecideAsync(request);
            if (decision is not null) Book = Book.With(decision);
            else Error = error ?? "The decision was not saved.";
        }
        finally { BusyKey = null; }
    }
}
