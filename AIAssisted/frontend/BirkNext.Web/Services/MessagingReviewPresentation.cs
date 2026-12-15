using BirkNext.MessagingReview;
using BirkNext.Readiness;
using BirkNext.TestPlanning;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// Messaging Review's page rules (2026-12-14): its readiness (one shared engine; never greener than the details below it), the kit states its
/// findings, checks and broker match show in, and the plain texts the page and its tests share. English (a Verktøy page).
/// </summary>
public static class MessagingReviewPresentation
{
    public const string Route = "messaging-review";
    public const string ViewHandlers = "handlers", ViewChecks = "checks", ViewTestplans = "testplans", ViewQueues = "queues";
    public const string FeatureKey = "MessagingReview";
    public const string FeatureVisibilityHref = "/admin/system-settings?section=feature-visibility";
    public const string HiddenTitle = "Messaging Review is turned off";
    public const string HiddenMessage = "Messaging Review is hidden in System Settings › Feature Visibility, so this page shows nothing. Turn «Messaging Review» on there to use it.";
    /// <summary>2026-12-15 (text budget): the one purpose line (at most 15 words; ReviewPage checks it in DEBUG).</summary>
    public const string Purpose = "How services pass messages through queues, and what happens when a handler fails.";

    public static string Href(string view, Guid? snapshot = null) =>
        $"/{Route}?view={view}{(snapshot is { } s ? $"&snapshot={s}" : "")}";

    public static string View(string? requested) => requested is ViewChecks or ViewTestplans or ViewQueues ? requested : ViewHandlers;

    /// <summary>The empty state's title when nothing could be reviewed.</summary>
    public static string StateTitle(string state) => state switch
    {
        MessagingReviewText.NeedsReanalysis => "Analyse the source again",
        MessagingReviewText.NoMessaging => "No messaging found",
        _ => "Detected, not reviewed",
    };

    /// <summary>The review's extra tabs (ReviewPage): links, so the URL keeps the tab. The tip says what each holds.</summary>
    public static IReadOnlyList<Tabs.TabItem> Views(Guid? snapshot, MessagingReviewResult? review, MessagingCheckRun? run) =>
    [
        new(ViewHandlers, "Handlers", IconName.Branching, review?.State == MessagingReviewText.Reviewed ? review.Handlers.Count : null, Href(ViewHandlers, snapshot),
            Tip: "Each handler with its error policy, outbox and duplicate handling. Read from source; no network."),
        new(ViewChecks, "Checks", IconName.TestFlask, run?.Checks.Count, Href(ViewChecks, snapshot),
            Tip: "The stand-in checks' results. They run inside BirkNext, never in QA or a real broker."),
        new(ViewQueues, "Queues and topics", IconName.Inbox, review?.State == MessagingReviewText.Reviewed && review.BrokerMatch.Rows.Count > 0 ? review.BrokerMatch.Rows.Count : null, Href(ViewQueues, snapshot),
            Tip: "Queue and topic names in code against Terraform per environment. Production is never shown."),
        new(ViewTestplans, "Testplans", IconName.ClipboardCheckmark, null, Href(ViewTestplans, snapshot),
            Tip: $"«{MessagingReviewCaseChecks.PlanName}» and the cases its checks prove."),
    ];

    // ── Readiness ──────────────────────────────────────────────────────────────────────────────────────────────────

    public sealed record ReadinessInput(bool Loaded, bool SourceAnalysisEnabled, int Snapshots, MessagingReviewResult? Review, string? Error, MessagingCheckRun? Run,
        DateTimeOffset? CheckedAt);

    public static ReadinessReport Readiness(ReadinessInput i)
    {
        if (!i.Loaded) return ReadinessReport.Evaluate([], new(Checking: "Reading the analysed source …"), null, loading: true);
        return ReadinessReport.Evaluate(Facts(i), new(Ready: "Ready: the messaging is reviewed and the checks can run on the stand-in."), i.CheckedAt);
    }

    public static List<ReadinessFact> Facts(ReadinessInput i)
    {
        var facts = new List<ReadinessFact>();
        if (!i.SourceAnalysisEnabled)
        {
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "Source Analysis is turned off", "Messaging Review reads the messaging from Source Analysis snapshots",
                new("Open Feature Visibility", FeatureVisibilityHref)));
            return facts;
        }
        if (i.Snapshots == 0)
        {
            facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "No analysed source yet", "import the project or analyse its source first", new("Open Source Analysis", "/source-analysis")));
            return facts;
        }
        if (i.Error is { Length: > 0 } error) { facts.Add(ReadinessFact.Blocker(ReadinessAreas.Evidence, "The review could not be read", error)); return facts; }
        if (i.Review is not { } r) { facts.Add(ReadinessFact.Blocker(ReadinessAreas.Sources, "Choose an analysed source")); return facts; }
        switch (r.State)
        {
            case MessagingReviewText.NeedsReanalysis:
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Freshness, "Analyse the source again", "this snapshot was analysed before Messaging Review existed", new("Open Source Analysis", "/source-analysis")));
                return facts;
            case MessagingReviewText.NoMessaging:
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Evidence, "No messaging found in this source", "no Wolverine, MassTransit, NServiceBus or Azure Service Bus code"));
                return facts;
            case MessagingReviewText.NotReviewed:
                facts.Add(ReadinessFact.Blocker(ReadinessAreas.Engines, "Nothing Messaging Review can review",
                    $"{string.Join(", ", r.Frameworks.Select(f => f.Name))}: {MessagingReviewText.DetectedNotReviewed}"));
                return facts;
        }
        facts.Add(ReadinessFact.Ok(ReadinessAreas.Evidence, $"{r.Handlers.Count} handler{(r.Handlers.Count == 1 ? "" : "s")} in {r.Services.Count} service{(r.Services.Count == 1 ? "" : "s")}"));
        if (r.HandlersWithoutPolicy > 0)
            facts.Add(ReadinessFact.Limit(ReadinessAreas.Definition, $"{r.HandlersWithoutPolicy} handler{(r.HandlersWithoutPolicy == 1 ? "" : "s")} without an error policy",
                $"they get the {MessagingReviewText.DefaultPolicy}"));
        if (r.UnresolvedRegistrations.Count > 0)
            facts.Add(ReadinessFact.Limit(ReadinessAreas.Components, "part of the configuration is not analysed",
                $"{string.Join(", ", r.UnresolvedRegistrations)}{(r.WrapperPackages.Count > 0 ? $" ({string.Join(", ", r.WrapperPackages)})" : "")} is not in the archive"));
        foreach (var f in r.Frameworks.Where(f => f.Support == MessagingFrameworkSupport.DetectedNotReviewed))
            facts.Add(ReadinessFact.Limit(ReadinessAreas.Engines, $"{f.Name}: {MessagingReviewText.DetectedNotReviewed}"));
        if (!r.BrokerMatch.TerraformAvailable && r.Endpoints.Any(e => e.Type != MessagingEndpointType.LocalQueue))
            facts.Add(ReadinessFact.Limit(ReadinessAreas.Infrastructure, "no Terraform Service Bus to compare with", "analyse the infrastructure source to match queues and topics",
                new("Open Source Analysis", "/source-analysis")));
        facts.Add(ReadinessFact.Limit(ReadinessAreas.Scope, "checks run on a stand-in only", "QA is checked by hand with the testplan's QA cases; BirkNext never sends messages to QA"));
        if (i.Run is { Failed: > 0 } run)
            facts.Add(ReadinessFact.Info(ReadinessAreas.Evidence, $"Latest stand-in run: {run.Failed} check{(run.Failed == 1 ? "" : "s")} failed"));
        return facts;
    }

    public static string? Latest(MessagingCheckRun? run) => run is null ? null : $"Stand-in run {run.RanAt.ToLocalTime():dd.MM HH:mm} · {run.Passed} passed · {run.Failed} failed · {run.NotChecked} not checked";

    // ── Kit states ─────────────────────────────────────────────────────────────────────────────────────────────────

    public static CheckState State(MessagingCheckResult result) => result switch
    {
        MessagingCheckResult.Passed => CheckState.Passed,
        MessagingCheckResult.Failed => CheckState.Failed,
        _ => CheckState.NotRun,
    };

    public static CheckState State(MessagingFindingSeverity severity) => severity switch
    {
        MessagingFindingSeverity.High => CheckState.Failed,
        MessagingFindingSeverity.Medium => CheckState.Warning,
        _ => CheckState.Info,
    };

    public static string Text(MessagingFindingSeverity severity) => severity switch
    {
        MessagingFindingSeverity.High => "High", MessagingFindingSeverity.Medium => "Check", MessagingFindingSeverity.Low => "Low", _ => "Note",
    };

    public static UiColor Color(BrokerMatchState state) => state switch
    {
        BrokerMatchState.Matches => UiColor.Success,
        BrokerMatchState.InCodeNotInTerraform => UiColor.Danger,
        BrokerMatchState.InTerraformNotInCode => UiColor.Warning,
        _ => UiColor.Neutral,
    };

    public static string Tip(BrokerMatchState state) => state switch
    {
        BrokerMatchState.Matches => "Code and Terraform name the same entity in this environment.",
        BrokerMatchState.InCodeNotInTerraform => "The code sends to or listens on it, but Terraform declares no entity with that name here.",
        BrokerMatchState.InTerraformNotInCode => "Terraform declares it, but no analysed service sends to or listens on it.",
        _ => "The name is decided at run time (configuration, string building), so it cannot be compared with Terraform.",
    };

    public static StageState Stage(MessagingStageState state) => state switch
    {
        MessagingStageState.Done => StageState.Done,
        MessagingStageState.Missing => StageState.Missing,
        MessagingStageState.NotApplicable => StageState.NotApplicable,
        _ => StageState.NotChecked,
    };

    public static IReadOnlyList<StageChain.Stage> Stages(MessagingCheckLine line) =>
        [.. line.Lifecycle.Select(s => new StageChain.Stage(s.Key, s.Name, Stage(s.State), s.Text, $"{s.Name}: {s.Text}"))];

    /// <summary>The policy column: «3 attempts (100ms, 250ms) → Dead-letter queue», or the default-policy wording.</summary>
    public static string Policy(EffectiveMessagingPolicy policy) => policy.Configured ? policy.Summary : MessagingReviewText.DefaultPolicy;

    public static string PolicyTip(EffectiveMessagingPolicy policy) => policy.Configured
        ? $"Declared on the {policy.Basis}: {string.Join(" · ", policy.Rules.Select(r => r.Text))}"
        : "No OnException rule, retry attribute or Configure method applies here. The framework's default applies; BirkNext does not state it unless the repository documents it.";

    // ── Filters ────────────────────────────────────────────────────────────────────────────────────────────────────

    public static IReadOnlyList<MessagingHandlerReview> Filter(IReadOnlyList<MessagingHandlerReview> handlers, string? query, string? service)
    {
        var q = (query ?? "").Trim();
        return [.. handlers.Where(h => (string.IsNullOrEmpty(service) || h.Service == service)
            && (q.Length == 0 || h.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || h.MessageType.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (h.Endpoint ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)))];
    }

    public static IReadOnlyList<MessageMapRow> Filter(IReadOnlyList<MessageMapRow> rows, string? query)
    {
        var q = (query ?? "").Trim();
        return q.Length == 0 ? rows : [.. rows.Where(r => r.MessageType.Contains(q, StringComparison.OrdinalIgnoreCase)
            || r.Senders.Concat(r.Handlers).Any(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) || r.Endpoints.Any(e => e.Contains(q, StringComparison.OrdinalIgnoreCase)))];
    }

    public const int PageSize = 15;

    /// <summary>«Record in testplans» outcome in one line.</summary>
    public static string RecordSummary(IReadOnlyList<ReviewCaseWrite> writes)
    {
        var recorded = writes.Count(w => w.Recorded);
        var skipped = writes.Count - recorded;
        return recorded == 0 ? (writes.Count == 0 ? "No case names a Messaging Review check." : $"Nothing new to record ({skipped} case{(skipped == 1 ? "" : "s")} already recorded or not checked).")
            : $"Recorded {recorded} result{(recorded == 1 ? "" : "s")}{(skipped > 0 ? $"; {skipped} not recorded" : "")}.";
    }
}
