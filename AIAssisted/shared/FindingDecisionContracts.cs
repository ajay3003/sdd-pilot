using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace BirkNext.FindingDecisions;

// ── Finding decisions (2026-12-12): a tester accepts or dismisses one review finding on Dependency Review or Pipeline Review ─────────────
// A decision is stored per tool + scope (the project/application the review is about) + the finding's stable key, with a fingerprint of the
// finding's content. Accept = the finding is real and will be followed up (it stays open). Dismiss = it no longer counts as open (reason
// required). When a later review produces the same finding with different content (another fingerprint), the decision no longer applies: the
// finding is open again and the page says why. A decision never writes test results and never touches testplans.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FindingDecisionKind { Accepted, Dismissed }

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FindingDismissReason { AcceptedRisk, NotRelevant, FalsePositive }

/// <summary>A finding's state on the page once its stored decision is applied.</summary>
public enum FindingDecisionState { Open, Accepted, Dismissed }

/// <summary>Which findings a Findings view shows. The default shows open and accepted findings; dismissed ones are one click away.</summary>
public enum FindingDecisionFilter { OpenAndAccepted, Open, Accepted, Dismissed, All }

/// <summary>The tools that store decisions (the <c>tool</c> of a decision).</summary>
public static class FindingDecisionTools
{
    public const string DependencyReview = "dependency-review";
    public const string PipelineReview = "pipeline-review";
    public static bool Known(string? tool) => tool is DependencyReview or PipelineReview;
}

/// <summary>Accept or dismiss one finding. <see cref="Reason"/> is required to dismiss and not allowed to accept.</summary>
public sealed record FindingDecisionRequest
{
    public string Tool { get; init; } = "";
    /// <summary>The project/application the review is about (normalized with <see cref="FindingDecisionRules.Scope"/>).</summary>
    public string Scope { get; init; } = "";
    /// <summary>The finding's stable identity within the tool and scope (the same finding in a later review has the same key).</summary>
    public string FindingKey { get; init; } = "";
    /// <summary>A hash of the finding's content when the decision was made (<see cref="FindingDecisionRules.Fingerprint"/>).</summary>
    public string Fingerprint { get; init; } = "";
    public FindingDecisionKind Decision { get; init; }
    public FindingDismissReason? Reason { get; init; }
    public string? Comment { get; init; }
    /// <summary>The finding's title as shown when deciding (kept with the decision for reading it later).</summary>
    public string? Title { get; init; }
}

/// <summary>Undo a decision: the finding is open again.</summary>
public sealed record FindingDecisionUndoRequest(string Tool, string Scope, string FindingKey);

/// <summary>One stored decision.</summary>
public sealed record FindingDecisionRecordView(string Tool, string Scope, string FindingKey, string Fingerprint, FindingDecisionKind Decision, FindingDismissReason? Reason,
    string? Comment, string? Title, string DecidedBy, DateTimeOffset DecidedAt);

/// <summary>A finding's decision as applied to its current content: <see cref="Stale"/> = a decision exists, but the finding has changed since,
/// so it does not apply (the state is Open).</summary>
public sealed record FindingDecisionView(FindingDecisionState State, FindingDecisionRecordView? Decision, bool Stale)
{
    public static readonly FindingDecisionView None = new(FindingDecisionState.Open, null, false);
    /// <summary>Counts as open (open or accepted): everything but a dismissed finding.</summary>
    public bool CountsAsOpen => State != FindingDecisionState.Dismissed;
}

public static class FindingDecisionRules
{
    public const int MaxComment = 1000;
    public const int MaxKey = 400;
    public const int MaxScope = 200;

    public static readonly IReadOnlyList<FindingDismissReason> Reasons = [FindingDismissReason.AcceptedRisk, FindingDismissReason.NotRelevant, FindingDismissReason.FalsePositive];

    /// <summary>The scope a decision is stored under: the project/application name, trimmed and lower-case («M2LB» and «m2lb» are one scope).</summary>
    public static string Scope(string? value) => (value ?? "").Trim().ToLowerInvariant();

    /// <summary>A short, stable hash of a finding's content parts (order matters; null counts as empty).</summary>
    public static string Fingerprint(IEnumerable<string?> parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", parts.Select(p => (p ?? "").Trim()))))).ToLowerInvariant()[..20];

    /// <summary>Why a request cannot be stored, or null when it can.</summary>
    public static string? Validate(FindingDecisionRequest request)
    {
        if (!FindingDecisionTools.Known(request.Tool)) return "Unknown tool.";
        if (Scope(request.Scope) is not { Length: > 0 } scope) return "Choose a project first.";
        if (scope.Length > MaxScope) return "The project name is too long.";
        if (string.IsNullOrWhiteSpace(request.FindingKey) || request.FindingKey.Length > MaxKey) return "The finding is not identified.";
        if (string.IsNullOrWhiteSpace(request.Fingerprint) || request.Fingerprint.Length > 64) return "The finding's content is not identified.";
        if (!Enum.IsDefined(request.Decision)) return "Unknown decision.";
        if (request.Decision == FindingDecisionKind.Dismissed && request.Reason is null) return "Choose why the finding is dismissed.";
        if (request.Reason is { } reason && !Enum.IsDefined(reason)) return "Unknown reason.";
        if (request.Decision == FindingDecisionKind.Accepted && request.Reason is not null) return "A reason is only given when dismissing.";
        if (request.Comment is { Length: > MaxComment }) return $"The comment can be at most {MaxComment} characters.";
        return null;
    }

    /// <summary>The decision applied to the finding's current content: the same fingerprint → the decision carries over; another fingerprint →
    /// open again (stale).</summary>
    public static FindingDecisionView Evaluate(FindingDecisionRecordView? decision, string fingerprint)
    {
        if (decision is null) return FindingDecisionView.None;
        if (!string.Equals(decision.Fingerprint, fingerprint, StringComparison.Ordinal)) return new(FindingDecisionState.Open, decision, true);
        return new(decision.Decision == FindingDecisionKind.Dismissed ? FindingDecisionState.Dismissed : FindingDecisionState.Accepted, decision, false);
    }

    public static bool Matches(FindingDecisionFilter filter, FindingDecisionState state) => filter switch
    {
        FindingDecisionFilter.Open => state == FindingDecisionState.Open,
        FindingDecisionFilter.Accepted => state == FindingDecisionState.Accepted,
        FindingDecisionFilter.Dismissed => state == FindingDecisionState.Dismissed,
        FindingDecisionFilter.All => true,
        _ => state != FindingDecisionState.Dismissed,
    };

    public static string ReasonLabel(FindingDismissReason reason) => reason switch
    {
        FindingDismissReason.AcceptedRisk => "Accepted risk",
        FindingDismissReason.NotRelevant => "Not relevant",
        FindingDismissReason.FalsePositive => "False positive",
        _ => reason.ToString(),
    };

    public static string StateLabel(FindingDecisionState state) => state switch
    {
        FindingDecisionState.Accepted => "Accepted",
        FindingDecisionState.Dismissed => "Dismissed",
        _ => "Open",
    };

    public static string When(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm") + " UTC";

    /// <summary>"Dismissed (Accepted risk) on 2026-12-12 10:00 UTC by Local user (this PC)".</summary>
    public static string Summary(FindingDecisionRecordView d) =>
        $"{(d.Decision == FindingDecisionKind.Dismissed ? $"Dismissed ({(d.Reason is { } r ? ReasonLabel(r) : "no reason")})" : "Accepted")} on {When(d.DecidedAt)} by {d.DecidedBy}";

    /// <summary>Why a decided finding is open again: "Changed since it was dismissed on … by …".</summary>
    public static string ChangedSince(FindingDecisionRecordView d) =>
        $"Changed since it was {(d.Decision == FindingDecisionKind.Dismissed ? "dismissed" : "accepted")} on {When(d.DecidedAt)} by {d.DecidedBy}: the earlier decision no longer applies, so it is open again.";
}
