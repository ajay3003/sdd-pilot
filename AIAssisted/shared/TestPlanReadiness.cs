using System.Text.Json.Serialization;
using RE = BirkNext.Readiness;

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
    /// <summary>2026-12-13 (status honesty): every active case is approved and none has a hindrance, but something the details show still limits the
    /// run: an approved case with testability gaps (e.g. no approved Test Data), a case whose source changed, or scenarios without a test case.
    /// Never green: «Godkjent – ikke klar».</summary>
    ApprovedWithLimits,
}

/// <summary>
/// The plan's status, derived from its cases and never set by hand (a hand-set status goes stale when a case changes). Only active cases count:
/// «Utelatt» and «Erstattet» are left out. It changes no case and blocks nothing. Execution («Bestått», «Feilet») is a separate, later question.
/// 2026-12-13 (status honesty): the state is decided by the shared readiness engine from the same facts the plan's details show: a case not
/// approved, waiting for an answer or with a hindrance blocks; an approved case with testability gaps, a changed source or a scenario without a
/// test case is a limit («Godkjent – ikke klar»), so «Klar for kjøring» never sits next to them.
/// </summary>
public sealed record TestPlanReadiness(TestPlanReadinessState State, int Active, int Approved, int Waiting, int InProgress, int Hindered, string? Hindrance)
{
    /// <summary>Approved cases whose testability still has open items (no approved Test Data, verification method not identified …).</summary>
    public int NotTestable { get; init; }
    /// <summary>Active cases whose source changed or was removed since they were written.</summary>
    public int SourceChanged { get; init; }
    /// <summary>Scenarios planned in the testplan without a test case.</summary>
    public int PlannedOnly { get; init; }
    /// <summary>The limits in plain Norwegian, in the engine's order (what keeps an approved testplan from «Klar for kjøring»).</summary>
    public List<string> Limits { get; init; } = [];

    /// <param name="plannedOnly">Scenarios planned without a test case (they are not cases, so the caller counts them).</param>
    public static TestPlanReadiness Of(IEnumerable<TestCaseDraft> cases, int plannedOnly = 0)
    {
        var active = cases.Where(c => c.Review is not (TestCaseReviewState.Excluded or TestCaseReviewState.Superseded)).ToList();
        var approved = active.Count(c => c.Review == TestCaseReviewState.Accepted);
        var waiting = active.Count(c => c.Review == TestCaseReviewState.NeedsClarification);
        var inProgress = active.Count(c => c.Review is TestCaseReviewState.Generated or TestCaseReviewState.UnderReview);
        var blocked = active.Where(c => !string.IsNullOrWhiteSpace(c.Edits.BlockedBy)).ToList();
        // The hindrance named is the one most cases share (a plan's own hindrance is usually on all of them).
        var hindrance = blocked.GroupBy(c => c.Edits.BlockedBy!.Trim(), StringComparer.Ordinal).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        var notTestable = active.Where(c => c.Review == TestCaseReviewState.Accepted && !c.Testability.Ready).ToList();
        var sourceChanged = active.Count(c => c.SourceState is CaseSourceState.Changed or CaseSourceState.Removed);
        plannedOnly = Math.Max(0, plannedOnly);

        var facts = new List<RE.ReadinessFact>();
        if (waiting > 0) facts.Add(RE.ReadinessFact.Blocker("review", $"{waiting} {Cases(waiting)} venter på svar"));
        if (inProgress > 0) facts.Add(RE.ReadinessFact.Blocker("review", $"{inProgress} {Cases(inProgress)} er ikke godkjent"));
        if (blocked.Count > 0) facts.Add(RE.ReadinessFact.Blocker("hindrance", $"{blocked.Count} {Cases(blocked.Count)} har en hindring", hindrance));
        if (notTestable.Count > 0)
        {
            var first = notTestable.SelectMany(c => c.Testability.Blockers).FirstOrDefault(b => !string.IsNullOrWhiteSpace(b));
            facts.Add(RE.ReadinessFact.Limit(RE.ReadinessAreas.Evidence, $"{notTestable.Count} godkjente {Cases(notTestable.Count)} mangler noe for å kjøres", first));
        }
        if (sourceChanged > 0) facts.Add(RE.ReadinessFact.Limit(RE.ReadinessAreas.Sources, $"{sourceChanged} {Cases(sourceChanged)} med kildeendring"));
        if (plannedOnly > 0) facts.Add(RE.ReadinessFact.Limit(RE.ReadinessAreas.Scope, $"{plannedOnly} {(plannedOnly == 1 ? "scenario" : "scenarioer")} uten testtilfelle"));
        var evaluation = RE.ReadinessEngine.Evaluate(facts);

        // The engine decides whether the testplan can run; which «not ready» wording is shown keeps the order a tester acts in.
        var state = active.Count == 0 ? TestPlanReadinessState.Empty
            : evaluation.State == RE.ReadinessState.NotReady
                ? waiting > 0 ? TestPlanReadinessState.WaitingForAnswer : inProgress > 0 ? TestPlanReadinessState.InProgress : TestPlanReadinessState.Hindered
            : evaluation.State == RE.ReadinessState.ReadyWithLimits ? TestPlanReadinessState.ApprovedWithLimits
            : TestPlanReadinessState.ReadyToRun;
        return new(state, active.Count, approved, waiting, inProgress, blocked.Count, hindrance)
        {
            NotTestable = notTestable.Count, SourceChanged = sourceChanged, PlannedOnly = plannedOnly,
            Limits = [.. evaluation.Limits.Select(f => f.Text)],
        };
    }

    private static string Cases(int n) => n == 1 ? "testtilfelle" : "testtilfeller";
}
