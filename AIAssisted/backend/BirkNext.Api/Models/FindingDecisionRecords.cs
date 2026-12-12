namespace BirkNext.Api.Models;

/// <summary>
/// 2026-12-12 (accept / dismiss findings on Dependency Review and Pipeline Review): one tester decision on one review finding (table
/// <c>finding_decisions</c>; key: tool + scope + finding key, one row each — deciding again replaces it, undo deletes it). <see cref="Fingerprint"/>
/// is the finding's content when it was decided: a later review with the same key but another fingerprint makes the finding open again.
/// Never a test result, never part of a testplan.
/// </summary>
public sealed class FindingDecisionRecord
{
    public Guid Id { get; set; }
    /// <summary><see cref="BirkNext.FindingDecisions.FindingDecisionTools"/>: «dependency-review» or «pipeline-review».</summary>
    public string Tool { get; set; } = "";
    /// <summary>The project/application the review is about, normalized (lower-case), e.g. «m2lb».</summary>
    public string Scope { get; set; } = "";
    public string FindingKey { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    /// <summary><see cref="BirkNext.FindingDecisions.FindingDecisionKind"/> as text.</summary>
    public string Decision { get; set; } = "";
    /// <summary><see cref="BirkNext.FindingDecisions.FindingDismissReason"/> as text; null when accepted.</summary>
    public string? Reason { get; set; }
    public string? Comment { get; set; }
    public string? Title { get; set; }
    public string DecidedBy { get; set; } = "";
    public DateTimeOffset DecidedAt { get; set; }
}
