using BirkNext.FindingDecisions;
using BirkNext.Web.Services;

namespace BirkNext.Web.Tests.Pages;

/// <summary>2026-12-12: an in-memory api/finding-decisions for the Dependency Review and Pipeline Review decision tests (same validation as the server).</summary>
internal sealed class FakeFindingDecisionApi : IFindingDecisionApiService
{
    public List<FindingDecisionRecordView> Stored { get; } = [];
    public List<FindingDecisionRequest> Requests { get; } = [];
    public List<(string Tool, string Scope)> Lists { get; } = [];
    public DateTimeOffset Now { get; set; } = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    public string? ListError { get; set; }

    public Task<(List<FindingDecisionRecordView>? Decisions, string? Error)> ListAsync(string tool, string scope, CancellationToken ct = default)
    {
        Lists.Add((tool, scope));
        return Task.FromResult<(List<FindingDecisionRecordView>?, string?)>(ListError is { } error ? (null, error)
            : ([.. Stored.Where(d => d.Tool == tool && d.Scope == FindingDecisionRules.Scope(scope))], null));
    }

    public Task<(FindingDecisionRecordView? Decision, string? Error)> DecideAsync(FindingDecisionRequest request, CancellationToken ct = default)
    {
        Requests.Add(request);
        if (FindingDecisionRules.Validate(request) is { } problem) return Task.FromResult<(FindingDecisionRecordView?, string?)>((null, problem));
        var view = new FindingDecisionRecordView(request.Tool, FindingDecisionRules.Scope(request.Scope), request.FindingKey, request.Fingerprint, request.Decision,
            request.Decision == FindingDecisionKind.Dismissed ? request.Reason : null, request.Comment, request.Title, "tester@birk.no", Now);
        Stored.RemoveAll(d => d.Tool == view.Tool && d.Scope == view.Scope && d.FindingKey == view.FindingKey);
        Stored.Add(view);
        return Task.FromResult<(FindingDecisionRecordView?, string?)>((view, null));
    }

    public Task<string?> UndoAsync(FindingDecisionUndoRequest request, CancellationToken ct = default)
    {
        Stored.RemoveAll(d => d.Tool == request.Tool && d.Scope == FindingDecisionRules.Scope(request.Scope) && d.FindingKey == request.FindingKey);
        return Task.FromResult<string?>(null);
    }
}
