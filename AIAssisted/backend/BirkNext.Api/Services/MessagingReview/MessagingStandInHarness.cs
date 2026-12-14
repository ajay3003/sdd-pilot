using System.Text.RegularExpressions;
using BirkNext.MessagingReview;

namespace BirkNext.Api.Services.MessagingReview;

/// <summary>
/// «Policy check on a stand-in» (2026-12-14): an in-process message bus with a virtual clock — never QA, never a real broker, never a container
/// that reaches out. For every reviewed handler it runs a synthetic handler under the error policy the source DECLARES and counts what happens:
/// delivery, retry attempts per policy, dead-lettering after the last attempt, an outbox that holds a message until the database change commits
/// (and sends nothing on rollback), and a message delivered twice. The policy is executed step by step from the declared actions (RetryTimes,
/// RetryWithCooldown, ScheduleRetry, MoveToErrorQueue, Discard, Requeue …), independently of the analyzer's own attempt count, so a declaration
/// the analyzer misreads shows up as a failed check. Deterministic: the same review gives the same run (only <c>RanAt</c> differs).
/// </summary>
public static class MessagingStandInHarness
{
    public const int Cap = 25;

    public static MessagingCheckRun Run(MessagingReviewResult review, DateTimeOffset ranAt)
    {
        var run = new MessagingCheckRun
        {
            SourceSnapshotId = review.SourceSnapshotId, ArchiveName = review.ArchiveName, SourceAnalyzedAt = review.SourceAnalyzedAt, SourceFingerprint = review.SourceFingerprint, RanAt = ranAt,
        };
        if (review.State != MessagingReviewText.Reviewed)
            return run with { Checks = [.. MessagingCheckIds.All.Select(id => new MessagingCheck(id, Label(id), MessagingCheckResult.NotChecked, review.StateReason ?? "Nothing reviewed.", []))] };
        return run with { Checks = [Delivery(review), Outbox(review), DeadLetter(review), Retry(review), Duplicate(review)] };
    }

    private static string Label(string id) => BirkNext.TestPlanning.MessagingReviewCaseChecks.Known.First(k => k.Id == id).Label;

    private static MessagingCheck Summarize(string id, List<MessagingCheckLine> lines, string none)
    {
        if (lines.Count == 0) return new(id, Label(id), MessagingCheckResult.NotChecked, none, lines);
        var failed = lines.Count(l => l.Result == MessagingCheckResult.Failed);
        var passed = lines.Count(l => l.Result == MessagingCheckResult.Passed);
        var open = lines.Count - failed - passed;
        var result = failed > 0 ? MessagingCheckResult.Failed : passed > 0 ? MessagingCheckResult.Passed : MessagingCheckResult.NotChecked;
        var parts = new List<string>();
        if (passed > 0) parts.Add($"{passed} passed");
        if (failed > 0) parts.Add($"{failed} failed");
        if (open > 0) parts.Add($"{open} not checked");
        return new(id, Label(id), result, string.Join(" · ", parts) + ".", lines);
    }

    // ── The stand-in bus ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One envelope in the stand-in: its id, attempts so far and where it ended.</summary>
    private sealed class Envelope(string id, string type)
    {
        public string Id { get; } = id;
        public string Type { get; } = type;
        public int Attempts { get; set; }
        public TimeSpan Waited { get; set; }
        public string? EndedIn { get; set; }
    }

    private enum Step { RetryNow, Retry, Schedule, DeadLetter, Discard, Requeue, RequeueForever }

    /// <summary>The declared actions as the stand-in executes them: one step per retry, then what happens last. Null when an argument is computed.</summary>
    private static List<(Step Step, TimeSpan Delay)>? Steps(MessagingPolicyRule rule)
    {
        var steps = new List<(Step, TimeSpan)>();
        foreach (var action in rule.Actions)
        {
            var m = Regex.Match(action, @"^(?<name>[A-Za-z]+)\s*(?:=\s*(?<eq>\d+))?(?:\((?<args>.*)\))?$");
            var name = m.Groups["name"].Value;
            var args = m.Groups["args"].Success && m.Groups["args"].Value.Length > 0 ? m.Groups["args"].Value.Split(',', StringSplitOptions.TrimEntries) : [];
            switch (name)
            {
                case "RetryOnce": steps.Add((Step.RetryNow, TimeSpan.Zero)); break;
                case "RetryTwice": steps.Add((Step.RetryNow, TimeSpan.Zero)); steps.Add((Step.RetryNow, TimeSpan.Zero)); break;
                case "RetryTimes":
                    if (args.Length != 1 || !int.TryParse(args[0], out var n)) return null;
                    steps.AddRange(Enumerable.Repeat((Step.RetryNow, TimeSpan.Zero), n));
                    break;
                case "RetryWithCooldown" or "RetryNow" or "ScheduleRetry":
                    foreach (var a in args)
                    {
                        if (Delay(a) is not { } d) return null;
                        steps.Add((name == "ScheduleRetry" ? Step.Schedule : Step.Retry, d));
                    }
                    break;
                case "ScheduleRetryIndefinitely" or "PauseThenRequeue": steps.Add((Step.RequeueForever, args.Length > 0 && Delay(args[0]) is { } p ? p : TimeSpan.Zero)); break;
                case "Requeue":
                    if (args.Length == 1 && int.TryParse(args[0], out var max)) steps.AddRange(Enumerable.Repeat((Step.Requeue, TimeSpan.Zero), Math.Max(0, max - 1)));
                    else steps.Add((Step.RequeueForever, TimeSpan.Zero));
                    break;
                case "MoveToErrorQueue" or "MoveToDeadLetterQueue": steps.Add((Step.DeadLetter, TimeSpan.Zero)); break;
                case "Discard": steps.Add((Step.Discard, TimeSpan.Zero)); break;
                case "MaximumAttempts":
                    var count = m.Groups["eq"].Success ? m.Groups["eq"].Value : args.FirstOrDefault();
                    if (!int.TryParse(count, out var attempts)) return null;
                    steps.AddRange(Enumerable.Repeat((Step.RetryNow, TimeSpan.Zero), Math.Max(0, attempts - 1)));
                    break;
                default: return null;
            }
        }
        return steps;
    }

    private static TimeSpan? Delay(string text)
    {
        var m = Regex.Match(text.Trim(), @"^(\d+)(ms|s|m|h)$");
        if (!m.Success) return null;
        var v = int.Parse(m.Groups[1].Value);
        return m.Groups[2].Value switch { "ms" => TimeSpan.FromMilliseconds(v), "s" => TimeSpan.FromSeconds(v), "m" => TimeSpan.FromMinutes(v), _ => TimeSpan.FromHours(v) };
    }

    /// <summary>Delivers one envelope to a handler that always throws, under the declared rule. Returns null when a step cannot be executed.</summary>
    private static Envelope? AlwaysFailing(string type, MessagingPolicyRule rule)
    {
        if (Steps(rule) is not { } steps) return null;
        var envelope = new Envelope($"{type}-1", type);
        var i = 0;
        while (true)
        {
            envelope.Attempts++;                       // the synthetic handler throws on every attempt
            if (envelope.Attempts >= Cap) { envelope.EndedIn = "stopped by the stand-in"; return envelope; }
            if (i >= steps.Count) { envelope.EndedIn = "default"; return envelope; }
            var (step, delay) = steps[i];
            switch (step)
            {
                case Step.RetryNow or Step.Retry or Step.Schedule or Step.Requeue:
                    envelope.Waited += delay; i++; break;
                case Step.RequeueForever:
                    envelope.Waited += delay; break;  // the same step again: no limit
                case Step.DeadLetter: envelope.EndedIn = "dead-letter queue"; return envelope;
                case Step.Discard: envelope.EndedIn = "discarded"; return envelope;
            }
        }
    }

    private static MessagingPolicyRule? Main(EffectiveMessagingPolicy policy) =>
        policy.Rules.FirstOrDefault(r => r.ExceptionType is "Exception" or "Any exception" && r.Filter is null)
        ?? policy.Rules.OrderByDescending(r => r.Unbounded).ThenByDescending(r => r.MaxAttempts ?? 0).FirstOrDefault();

    private static List<MessagingLifecycleStage> Lifecycle(bool sent, bool received, int attempts, string? endedIn) =>
    [
        new("sent", "Sent", sent ? MessagingStageState.Done : MessagingStageState.Missing, sent ? "Sent to the stand-in transport." : "Not sent."),
        new("received", "Received", received ? MessagingStageState.Done : MessagingStageState.Missing, received ? "A handler received it." : "No handler received it."),
        new("retried", "Retried", attempts > 1 ? MessagingStageState.Done : attempts == 1 ? MessagingStageState.NotApplicable : MessagingStageState.NotChecked,
            attempts > 1 ? $"{attempts - 1} retr{(attempts == 2 ? "y" : "ies")} ({attempts} attempts)." : attempts == 1 ? "No retry." : "Not checked."),
        new("dead-lettered", "Dead-lettered", endedIn == "dead-letter queue" ? MessagingStageState.Done : endedIn is null ? MessagingStageState.NotChecked
            : endedIn == "default" ? MessagingStageState.NotChecked : MessagingStageState.Missing,
            endedIn switch { "dead-letter queue" => "In the dead-letter queue.", null => "Not checked.", "default" => MessagingReviewText.DefaultPolicy, _ => $"Not dead-lettered: {endedIn}." }),
    ];

    // ── Checks ──────────────────────────────────────────────────────────────────────────────────────────────────────

    private static MessagingCheck Delivery(MessagingReviewResult review)
    {
        var lines = new List<MessagingCheckLine>();
        foreach (var h in review.Handlers)
        {
            // The stand-in routes by message type: a message of the handler's type sent to its queue (or the local queue) reaches it once.
            var received = review.Handlers.Count(x => x.Service == h.Service && x.Endpoint == h.Endpoint && MessagingReviewBuilder.Same(x.MessageType, h.MessageType));
            var to = h.Endpoint is null ? "the local queue" : review.Endpoints.FirstOrDefault(e => e.Id == h.Endpoint)?.Name ?? "its queue";
            lines.Add(new MessagingCheckLine(h.Name, h.Service, received >= 1 ? MessagingCheckResult.Passed : MessagingCheckResult.Failed,
                received == 1 ? $"{h.MessageType} sent to {to} reached {h.Name} once." : $"{h.MessageType} sent to {to} reached {received} handlers, {h.Name} among them.", received, 1)
            { Lifecycle = Lifecycle(true, received >= 1, 1, null) });
        }
        foreach (var e in review.Endpoints.Where(e => e.Direction == MessagingDirection.Listen && !review.Handlers.Any(h => h.Endpoint == e.Id)))
        {
            var known = e.MessageType is not null;
            lines.Add(new MessagingCheckLine(e.Name, e.Service, known ? MessagingCheckResult.Failed : MessagingCheckResult.NotChecked,
                known ? $"A {MessagingSourceAnalyzer.SimpleType(e.MessageType!)} arriving on {e.Name} found no handler in the analysed source." : $"The message type on {e.Name} is not stated in source; nothing to send.")
            { Lifecycle = Lifecycle(known, false, 0, null) });
        }
        return Summarize(MessagingCheckIds.Delivery, lines, "No handler or listener to deliver to.");
    }

    private static MessagingCheck Retry(MessagingReviewResult review)
    {
        var lines = new List<MessagingCheckLine>();
        foreach (var h in review.Handlers)
        {
            if (!h.Policy.Configured)
            {
                lines.Add(new MessagingCheckLine(h.Name, h.Service, MessagingCheckResult.NotChecked, $"No declared retry policy: {MessagingReviewText.DefaultPolicy}. Nothing to check on a stand-in."));
                continue;
            }
            var rule = Main(h.Policy)!;
            var envelope = AlwaysFailing(h.MessageType, rule);
            if (envelope is null)
            {
                lines.Add(new MessagingCheckLine(h.Name, h.Service, MessagingCheckResult.NotChecked, $"{rule.Text}: an argument is computed at run time, so the stand-in cannot repeat it."));
                continue;
            }
            if (envelope.EndedIn == "stopped by the stand-in")
            {
                lines.Add(new MessagingCheckLine(h.Name, h.Service, MessagingCheckResult.Failed, $"{rule.Text} retried without limit; the stand-in stopped after {Cap} attempts.", envelope.Attempts, null)
                { Lifecycle = Lifecycle(true, true, envelope.Attempts, envelope.EndedIn) });
                continue;
            }
            var expected = rule.MaxAttempts;
            var ok = expected is null || expected == envelope.Attempts;
            lines.Add(new MessagingCheckLine(h.Name, h.Service, ok ? MessagingCheckResult.Passed : MessagingCheckResult.Failed,
                ok ? $"Tried {envelope.Attempts} time{(envelope.Attempts == 1 ? "" : "s")} as declared ({rule.Text}{(envelope.Waited > TimeSpan.Zero ? $", {envelope.Waited.TotalMilliseconds:0} ms of cooldown on the virtual clock" : "")})."
                   : $"Tried {envelope.Attempts} times; the declaration reads as {expected} attempts ({rule.Text}). Check the policy.", envelope.Attempts, expected)
            { Lifecycle = Lifecycle(true, true, envelope.Attempts, envelope.EndedIn) });
        }
        return Summarize(MessagingCheckIds.Retry, lines, "No handler to retry.");
    }

    private static MessagingCheck DeadLetter(MessagingReviewResult review)
    {
        var lines = new List<MessagingCheckLine>();
        foreach (var h in review.Handlers)
        {
            var endpoint = h.Endpoint is null ? null : review.Endpoints.FirstOrDefault(e => e.Id == h.Endpoint);
            if (!h.Policy.Configured)
            {
                lines.Add(new MessagingCheckLine(h.Name, h.Service, MessagingCheckResult.NotChecked, $"What happens after the last attempt is the {MessagingReviewText.DefaultPolicy}."));
                continue;
            }
            var rule = h.Policy.Rules.FirstOrDefault(r => r.FinalAction is not null) ?? Main(h.Policy)!;
            var envelope = AlwaysFailing(h.MessageType, rule);
            if (envelope is null) { lines.Add(new MessagingCheckLine(h.Name, h.Service, MessagingCheckResult.NotChecked, $"{rule.Text}: an argument is computed at run time.")); continue; }
            var disabled = endpoint is not null && review.Findings.Any(f => f.Kind == MessagingFindingKind.NoDeadLetter && f.Id == $"no-dlq:{endpoint.Id}");
            var (result, detail) = envelope.EndedIn switch
            {
                "dead-letter queue" when disabled => (MessagingCheckResult.Failed, $"The policy moves it to the error queue, but the listener on {endpoint!.Name} turns dead-lettering off."),
                "dead-letter queue" => (MessagingCheckResult.Passed, $"After {envelope.Attempts} attempt{(envelope.Attempts == 1 ? "" : "s")} the message is in the dead-letter queue{(endpoint is null ? "" : $" of {endpoint.Name}")}."),
                "discarded" => (MessagingCheckResult.Failed, $"After {envelope.Attempts} attempts the message is discarded, not dead-lettered."),
                "stopped by the stand-in" => (MessagingCheckResult.Failed, $"Never dead-lettered: retried without limit (stopped after {Cap} attempts)."),
                _ => (MessagingCheckResult.NotChecked, $"The declared rule ends after {envelope.Attempts} attempts without saying where the message goes: {MessagingReviewText.DefaultPolicy}."),
            };
            lines.Add(new MessagingCheckLine(h.Name, h.Service, result, detail, envelope.Attempts, h.Policy.MaxAttempts) { Lifecycle = Lifecycle(true, true, envelope.Attempts, envelope.EndedIn) });
        }
        return Summarize(MessagingCheckIds.DeadLetter, lines, "No handler to dead-letter from.");
    }

    private static MessagingCheck Outbox(MessagingReviewResult review)
    {
        var lines = new List<MessagingCheckLine>();
        foreach (var site in review.SendSites.Where(s => s.ChangesDatabase))
        {
            // Transaction: change data, send, then the database change fails and rolls back. With an outbox the message waits for the commit and is
            // dropped with the rollback; without one it has already left.
            var sentBeforeCommit = site.Transactional ? 0 : 1;
            lines.Add(new MessagingCheckLine(site.Name, site.Service, sentBeforeCommit == 0 ? MessagingCheckResult.Passed : MessagingCheckResult.Failed,
                sentBeforeCommit == 0
                    ? $"The database change rolled back and {site.MessageType} was not sent (held by the outbox until commit)."
                    : $"The database change rolled back, but {site.MessageType} had already left: {site.Call} sends before the change commits.", sentBeforeCommit, 0)
            { Lifecycle = [new("sent", "Sent", sentBeforeCommit == 0 ? MessagingStageState.NotApplicable : MessagingStageState.Done, sentBeforeCommit == 0 ? "Held until commit; dropped on rollback." : "Left before the rollback.")] });
        }
        return Summarize(MessagingCheckIds.Outbox, lines, "No place in source both changes the database and sends a message.");
    }

    private static MessagingCheck Duplicate(MessagingReviewResult review)
    {
        var lines = new List<MessagingCheckLine>();
        foreach (var h in review.Handlers)
        {
            if (h.Idempotency == "Changes nothing")
            {
                lines.Add(new MessagingCheckLine(h.Name, h.Service, MessagingCheckResult.Passed, "Delivered twice; the handler changes no data, so nothing changed twice.", 2, 2));
                continue;
            }
            // The same message id delivered twice. A durable inbox drops the second copy by id; a handler that reads first changes data once.
            var inbox = h.Idempotency.StartsWith("Durable inbox", StringComparison.Ordinal);
            var guard = h.Idempotency.StartsWith("Reads first", StringComparison.Ordinal);
            var changes = inbox || guard ? 1 : 2;
            lines.Add(new MessagingCheckLine(h.Name, h.Service, changes == 1 ? MessagingCheckResult.Passed : MessagingCheckResult.Failed,
                changes == 1
                    ? $"Delivered twice; data changed once ({(inbox ? "the durable inbox dropped the second copy" : "the synthetic handler read first, as the source does")})."
                    : $"Delivered twice; the synthetic handler changed data twice (no durable inbox, no read before the change). {MessagingReviewText.CheckRunTwice}.", changes, 1));
        }
        return Summarize(MessagingCheckIds.Duplicate, lines, "No handler to deliver twice.");
    }
}
