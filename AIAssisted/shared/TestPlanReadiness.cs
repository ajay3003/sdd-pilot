using System.Text.Json.Serialization;

namespace BirkNext.TestPlanning;

/// <summary>A plan's preparation status (2026-12-07, user: «Maybe we should have auto status logic for testplans based on test cases status??»).</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestPlanReadinessState
{
    /// <summary>No active case.</summary>
    Empty,
    /// <summary>At least one active case is «Utkast» or «Klar for gjennomgang».</summary>
    InProgress,
    /// <summary>At least one active case is «Venter på svar» (someone else must act; wins over <see cref="InProgress"/>).</summary>
    WaitingForAnswer,
    /// <summary>Every active case is approved, but a case still has a hindrance.</summary>
    Hindered,
    /// <summary>Every active case is «Godkjent for kjøring» and none has a hindrance.</summary>
    ReadyToRun,
}

/// <summary>
/// The plan's status, derived from its cases and never set by hand (a hand-set status goes stale when a case changes). Only active cases count:
/// «Utelatt» and «Erstattet» are left out. It changes no case and blocks nothing. Execution («Bestått», «Feilet») is a separate, later question.
/// </summary>
public sealed record TestPlanReadiness(TestPlanReadinessState State, int Active, int Approved, int Waiting, int InProgress, int Hindered, string? Hindrance)
{
    public static TestPlanReadiness Of(IEnumerable<TestCaseDraft> cases)
    {
        var active = cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)).ToList();
        var approved = active.Count(c => c.Review == TestCaseReviewState.Accepted);
        var waiting = active.Count(c => c.Review == TestCaseReviewState.NeedsClarification);
        var inProgress = active.Count(c => c.Review is TestCaseReviewState.Generated or TestCaseReviewState.UnderReview);
        var blocked = active.Where(c => !string.IsNullOrWhiteSpace(c.Edits.BlockedBy)).ToList();
        // The hindrance named is the one most cases share (a plan's own hindrance is usually on all of them).
        var hindrance = blocked.GroupBy(c => c.Edits.BlockedBy!.Trim(), StringComparer.Ordinal).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        var state = active.Count == 0 ? TestPlanReadinessState.Empty
            : waiting > 0 ? TestPlanReadinessState.WaitingForAnswer
            : inProgress > 0 ? TestPlanReadinessState.InProgress
            : blocked.Count > 0 ? TestPlanReadinessState.Hindered
            : TestPlanReadinessState.ReadyToRun;
        return new(state, active.Count, approved, waiting, inProgress, blocked.Count, hindrance);
    }
}
