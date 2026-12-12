using BirkNext.Api.Data;
using BirkNext.Api.Models;
using BirkNext.FindingDecisions;
using Microsoft.EntityFrameworkCore;

namespace BirkNext.Api.Services.FindingDecisions;

/// <summary>
/// 2026-12-12: the stored accept / dismiss decisions of Dependency Review and Pipeline Review findings, per tool and project (scope). One row per
/// finding key: deciding again replaces the decision (with who and when), undo removes it. Whether a decision still applies is decided by
/// <see cref="FindingDecisionRules.Evaluate"/> against the finding's current fingerprint — the store keeps the fingerprint it was given.
/// Writes nothing else: no test result, no testplan.
/// </summary>
public sealed class FindingDecisionStore(AppDbContext db, TimeProvider? clock = null)
{
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>The decisions of one tool and project, newest first.</summary>
    public async Task<List<FindingDecisionRecordView>> ListAsync(string tool, string scope, CancellationToken ct = default)
    {
        var key = FindingDecisionRules.Scope(scope);
        if (!FindingDecisionTools.Known(tool) || key.Length == 0) return [];
        var rows = await db.FindingDecisions.AsNoTracking().Where(r => r.Tool == tool && r.Scope == key).ToListAsync(ct);
        return [.. rows.OrderByDescending(r => r.DecidedAt).Select(View)];
    }

    /// <summary>Stores (or replaces) the decision on one finding. Throws <see cref="ArgumentException"/> when the request is not valid.</summary>
    public async Task<FindingDecisionRecordView> DecideAsync(FindingDecisionRequest request, string decidedBy, CancellationToken ct = default)
    {
        if (FindingDecisionRules.Validate(request) is { } problem) throw new ArgumentException(problem);
        var scope = FindingDecisionRules.Scope(request.Scope);
        var row = await db.FindingDecisions.FirstOrDefaultAsync(r => r.Tool == request.Tool && r.Scope == scope && r.FindingKey == request.FindingKey, ct);
        if (row is null)
        {
            row = new FindingDecisionRecord { Id = Guid.NewGuid(), Tool = request.Tool, Scope = scope, FindingKey = request.FindingKey };
            db.FindingDecisions.Add(row);
        }
        row.Fingerprint = request.Fingerprint.Trim();
        row.Decision = request.Decision.ToString();
        row.Reason = request.Decision == FindingDecisionKind.Dismissed ? request.Reason?.ToString() : null;
        row.Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        row.Title = request.Title is { Length: > 0 } title ? (title.Length > 500 ? title[..500] : title) : null;
        row.DecidedBy = string.IsNullOrWhiteSpace(decidedBy) ? "Local user (this PC)" : decidedBy.Trim();
        row.DecidedAt = Now;
        await db.SaveChangesAsync(ct);
        return View(row);
    }

    /// <summary>Removes the decision on one finding (it is open again). False when there was none.</summary>
    public async Task<bool> UndoAsync(FindingDecisionUndoRequest request, CancellationToken ct = default)
    {
        var scope = FindingDecisionRules.Scope(request.Scope);
        var row = await db.FindingDecisions.FirstOrDefaultAsync(r => r.Tool == request.Tool && r.Scope == scope && r.FindingKey == request.FindingKey, ct);
        if (row is null) return false;
        db.FindingDecisions.Remove(row);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static FindingDecisionRecordView View(FindingDecisionRecord r) => new(r.Tool, r.Scope, r.FindingKey, r.Fingerprint,
        Enum.TryParse<FindingDecisionKind>(r.Decision, out var d) ? d : FindingDecisionKind.Accepted,
        Enum.TryParse<FindingDismissReason>(r.Reason, out var reason) ? reason : null, r.Comment, r.Title, r.DecidedBy, r.DecidedAt);
}
