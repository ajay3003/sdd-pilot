using BirkNext.MessagingReview;
using BirkNext.Reviews;
using BirkNext.Ui;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-15 (Messaging Review redesign, «REVIEW TEMPLATE»): Messaging Review's adapter onto the shared review model, like
/// <see cref="DependencyReviewFindings"/>. A review result becomes ReviewFinding cards (a plain short title per kind; the code names, file and line in
/// «Where this comes from»; the service as the area, so identical findings in one service are ONE card), a ReviewCoverage (the rules of
/// <see cref="MessagingReviewText.Rules"/>; frameworks detected but not reviewed, unread configuration and rules that could not run are «not checked:
/// why», so «no findings» is never green while something was not read), the evidence badges («Wolverine», «Azure Service Bus», «2 handlers») and the
/// message-flow diagram (sender → message → queue/topic → handler; declared entities with no consumer on the broker lane). The page builds none of this.
/// </summary>
public static class MessagingReviewFindings
{
    public static ReviewSeverity Severity(MessagingFindingSeverity severity) => severity switch
    {
        MessagingFindingSeverity.High => ReviewSeverity.High,
        MessagingFindingSeverity.Medium => ReviewSeverity.Medium,
        MessagingFindingSeverity.Low => ReviewSeverity.Low,
        _ => ReviewSeverity.Info,
    };

    /// <summary>The card title (at most 6 words, plain; the subject is evidence).</summary>
    public static string Title(MessagingFindingKind kind) => kind switch
    {
        MessagingFindingKind.NoErrorPolicy => "Handler without an error policy",
        MessagingFindingKind.SendWithoutOutbox => "Sends while saving, no outbox",
        MessagingFindingKind.NotIdempotent => "May change data twice",
        MessagingFindingKind.NoDeadLetter => "Failing messages are not kept",
        MessagingFindingKind.UnboundedRetry => "Retries without a limit",
        MessagingFindingKind.NotInTerraform => "In code, not in Terraform",
        MessagingFindingKind.NotUsedInCode => "Declared, not used in code",
        MessagingFindingKind.DetectedNotReviewed => "Framework detected, not reviewed",
        MessagingFindingKind.PolicyNotAnalysed => "Configuration not in the source",
        MessagingFindingKind.PublishBeforeCommit => "Sends before the data is saved",
        MessagingFindingKind.NoConsumer => "No consumer found in the code",
        _ => kind.ToString(),
    };

    /// <summary>The one-line «What to do».</summary>
    public static string Fix(MessagingFindingKind kind) => kind switch
    {
        MessagingFindingKind.NoErrorPolicy => "Ask for an explicit retry and dead-letter policy",
        MessagingFindingKind.SendWithoutOutbox => "Use an outbox so data and message commit together",
        MessagingFindingKind.NotIdempotent => "Check that a repeated message changes nothing",
        MessagingFindingKind.NoDeadLetter => "Keep failing messages in a dead-letter queue",
        MessagingFindingKind.UnboundedRetry => "Limit the retries, then dead-letter",
        MessagingFindingKind.NotInTerraform => "Declare it in Terraform for every environment",
        MessagingFindingKind.NotUsedInCode => "Check whether it is still needed",
        MessagingFindingKind.DetectedNotReviewed => "Review its retries and dead-lettering by hand",
        MessagingFindingKind.PolicyNotAnalysed => "Import the library that registers it",
        MessagingFindingKind.PublishBeforeCommit => MessagingReviewText.PublishBeforeCommitFix,
        MessagingFindingKind.NoConsumer => "Confirm who consumes it; another repository may",
        _ => "Look at it with a developer",
    };

    private static string Area(MessagingFinding finding, MessagingReviewResult result) =>
        result.Handlers.FirstOrDefault(h => h.Name == finding.Subject)?.Service
        ?? result.PublishBeforeCommit.FirstOrDefault(p => p.Name == finding.Subject)?.Service
        ?? result.SendSites.FirstOrDefault(s => s.Name == finding.Subject)?.Service
        ?? (result.Services.Contains(finding.Subject) ? finding.Subject
            : finding.Kind is MessagingFindingKind.NotInTerraform or MessagingFindingKind.NotUsedInCode or MessagingFindingKind.NoConsumer ? "Queues and topics"
            : finding.Kind == MessagingFindingKind.DetectedNotReviewed ? "Frameworks" : "");

    /// <summary>The findings as kit cards. Identical kinds in one service merge into one card whose evidence lists every place.</summary>
    public static IReadOnlyList<ReviewFinding> Findings(MessagingReviewResult result) =>
        [.. result.Findings.Select(f => new ReviewFinding(f.Id, Title(f.Kind), Severity(f.Severity), Area(f, result))
        {
            Fix = Fix(f.Kind),
            Tip = f.Detail,
            Nodes = [.. NodesOf(f, result)],
            Evidence = [new ReviewEvidence(f.Subject), .. f.Evidence.Where(e => e.File.Length > 0).Select(e => new ReviewEvidence(e.Note ?? f.Subject, e.File, e.Line))],
        })];

    /// <summary>The diagram nodes a finding concerns (a click on the node filters the cards).</summary>
    private static IEnumerable<string> NodesOf(MessagingFinding f, MessagingReviewResult result)
    {
        foreach (var h in result.Handlers.Where(h => h.Name == f.Subject)) yield return HandlerNode(h);
        foreach (var p in result.PublishBeforeCommit.Where(p => p.Name == f.Subject))
        {
            yield return SenderNode(p.Service);
            if (p.Destination is { } d) yield return EntityNode(d);
        }
        foreach (var s in result.SendSites.Where(s => s.Name == f.Subject)) yield return SenderNode(s.Service);
        if (f.Kind is MessagingFindingKind.NoConsumer or MessagingFindingKind.NotInTerraform or MessagingFindingKind.NotUsedInCode) yield return EntityNode(f.Subject);
        foreach (var e in result.Endpoints.Where(e => e.Name == f.Subject)) yield return EntityNode(e.Name);
    }

    /// <summary>The rules checked of those the review applies; what could not be read is «not checked: why».</summary>
    public static ReviewCoverage Coverage(MessagingReviewResult result)
    {
        var rulesNotRun = result.NotChecked.Where(g => g.Rule is not null).Select(g => g.Rule!).Distinct(StringComparer.Ordinal).Count();
        var total = MessagingReviewText.Rules.Count;
        return new ReviewCoverage(Math.Max(0, total - rulesNotRun), total) { Unit = "rules", NotChecked = [.. result.NotChecked.Select(g => new ReviewNotChecked(g.What, g.Why))] };
    }

    /// <summary>What was detected: the reviewed frameworks, the broker, and the counts («1 handler», «1 message type»).</summary>
    public static IReadOnlyList<string> Evidence(MessagingReviewResult result)
    {
        var found = result.Frameworks.Where(f => f.Support == MessagingFrameworkSupport.Reviewed).Select(f => f.Name).ToList();
        if (result.Broker is { Length: > 0 } broker && broker != "Local queues" && !found.Contains(broker)) found.Add(broker);
        if (result.State == MessagingReviewText.Reviewed)
        {
            found.Add(Count(result.Handlers.Count, "handler"));
            found.Add(Count(result.Messages.Count, "message type"));
        }
        return found;
    }

    /// <summary>Frameworks found but not read by this review: a limit badge each.</summary>
    public static IReadOnlyList<string> EvidenceLimits(MessagingReviewResult result) =>
        [.. result.Frameworks.Where(f => f.Support == MessagingFrameworkSupport.DetectedNotReviewed).Select(f => f.Name).Distinct()];

    public static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";

    // ── The message-flow diagram ──────────────────────────────────────────────────────────────────────────────────────

    public static string SenderNode(string service) => $"send:{service}";
    public static string MessageNode(string type) => $"msg:{type}";
    public static string EntityNode(string name) => $"bus:{name}";
    public static string HandlerNode(MessagingHandlerReview h) => $"handler:{h.Id}";

    /// <summary>Sender → message type → queue/topic → handler, from the same review as the cards; never production (the review holds none).</summary>
    public static IReadOnlyList<Diagram.DiagramNode> Nodes(MessagingReviewResult result) => Graph(result).Nodes;

    public static IReadOnlyList<Diagram.DiagramEdge> Edges(MessagingReviewResult result) => Graph(result).Edges;

    private static (List<Diagram.DiagramNode> Nodes, List<Diagram.DiagramEdge> Edges) Graph(MessagingReviewResult result)
    {
        var nodes = new Dictionary<string, Diagram.DiagramNode>(StringComparer.Ordinal);
        var edges = new HashSet<Diagram.DiagramEdge>();
        void Node(Diagram.DiagramNode n) => nodes.TryAdd(n.Id, n);
        void Edge(string from, string to, string? label = null) { if (from != to) edges.Add(new(from, to, label)); }

        foreach (var row in result.Messages)
        {
            var msg = MessageNode(row.MessageType);
            Node(new(msg, row.MessageType, "message", row.Senders.Count == 0 ? "No sender in source" : $"Sent by {string.Join(", ", row.Senders.Select(s => s.Service).Distinct())}",
                row.Senders.Count == 0 ? UiColor.Warning : null));
            foreach (var service in row.Senders.Select(s => s.Service).Distinct())
            {
                Node(new(SenderNode(service), service, "sender", "Sends messages"));
                Edge(SenderNode(service), msg, "sends");
            }
            var endpoints = result.Endpoints.Where(e => e.MessageType is { } t && Same(t, row.MessageType)).ToList();
            foreach (var e in endpoints)
            {
                Node(new(EntityNode(e.Name), e.Name, MessagingReviewText.Label(e.Type).ToLowerInvariant(), EntityTip(e)));
                Edge(msg, EntityNode(e.Name));
            }
            foreach (var h in result.Handlers.Where(h => Same(h.MessageType, row.MessageType)))
            {
                Node(new(HandlerNode(h), h.Class, "handler", HandlerTip(h), HandlerColor(h)));
                var listener = endpoints.FirstOrDefault(e => e.Id == h.Endpoint) ?? endpoints.FirstOrDefault(e => e.Direction == MessagingDirection.Listen && e.Service == h.Service);
                if (listener is not null) Edge(EntityNode(listener.Name), HandlerNode(h), "handled by");
                else Edge(msg, HandlerNode(h), "local queue");
            }
        }
        foreach (var p in result.PublishBeforeCommit)
        {
            Node(new(SenderNode(p.Service), p.Service, "sender", "Sends messages"));
            if (p.Destination is { } d)
            {
                Node(new(EntityNode(d), d, "topic or queue", "Named by the code that sends"));
                Edge(SenderNode(p.Service), EntityNode(d), "publishes");
            }
        }
        // The broker lane: declared topics and subscriptions with no consumer in the code (attention).
        foreach (var d in result.DeclaredEntities.Where(d => d.ConsumedBy is null))
        {
            var topic = d.Topic is { } t ? EntityNode(t) : null;
            Node(new(EntityNode(d.Display), d.Display, MessagingReviewText.Label(d.Type).ToLowerInvariant(), "No consumer found in the analysed code", UiColor.Warning));
            if (topic is not null && nodes.ContainsKey(topic)) Edge(topic, EntityNode(d.Display), "subscription");
        }
        foreach (var row in result.BrokerMatch.Rows.Where(r => r.State == BrokerMatchState.InTerraformNotInCode))
            Node(new(EntityNode(row.Entity), row.Entity, $"{MessagingReviewText.Label(row.Type).ToLowerInvariant()} in Terraform", "Declared, not used in the analysed code", UiColor.Warning));
        return ([.. nodes.Values], [.. edges]);
    }

    private static bool Same(string a, string b) => string.Equals(a.Split('.').Last().Split('<')[0], b.Split('.').Last().Split('<')[0], StringComparison.Ordinal);

    private static string EntityTip(MessagingEndpointReview e) =>
        $"{MessagingReviewText.Label(e.Type)} · {(e.Direction == MessagingDirection.Send ? "sent to" : "listened on")} by {e.Service}{(e.DurableInbox ? " · durable inbox" : "")}{(e.DurableOutbox ? " · durable outbox" : "")}";

    /// <summary>The handler's badges in one line: error policy, outbox, duplicate handling.</summary>
    public static string HandlerTip(MessagingHandlerReview h) =>
        $"{(h.Policy.Configured ? h.Policy.Summary : MessagingReviewText.DefaultPolicy)} · {h.Outbox} · {RunsTwice(h).Text}";

    public static UiColor? HandlerColor(MessagingHandlerReview h) =>
        !h.Policy.Configured || h.Idempotency == MessagingReviewText.CheckRunTwice || h.Outbox == "No outbox" ? UiColor.Warning : null;

    // ── Handler badges ────────────────────────────────────────────────────────────────────────────────────────────────

    public sealed record Badge(string Text, UiColor Color, string Tip);

    public static Badge Policy(MessagingHandlerReview h) => !h.Policy.Configured
        ? new("No error policy", UiColor.Warning, $"{MessagingReviewText.DefaultPolicy}: the source sets none, so the framework's default applies.")
        : new(h.Policy.Unbounded ? "Retries without limit" : h.Policy.MaxAttempts is { } m ? $"{m} tries" : "Retries", h.Policy.Unbounded ? UiColor.Danger : UiColor.Neutral,
            $"Error policy ({h.Policy.Basis}): {h.Policy.Summary}");

    public static Badge DeadLetter(MessagingHandlerReview h) => h.Policy.DeadLetters
        ? new("Dead-letter", UiColor.Success, "After the last try the message is kept in the dead-letter queue.")
        : h.Policy.AfterFailures == "Discarded" ? new("Discarded", UiColor.Danger, "After the last try the message is thrown away.")
        : new("No dead-letter rule", UiColor.Neutral, "The source does not say where a failing message goes.");

    public static Badge Outbox(MessagingHandlerReview h) => h.Outbox switch
    {
        "No outbox" => new("No outbox", UiColor.Warning, "It sends messages without an outbox: data and message may not commit together."),
        "Sends nothing" => new("Sends nothing", UiColor.Neutral, "The handler sends no message."),
        var o => new(o, UiColor.Success, "Messages it sends wait for the data to commit."),
    };

    public static Badge RunsTwice(MessagingHandlerReview h) => h.Idempotency == MessagingReviewText.CheckRunTwice
        ? new("May change data twice", UiColor.Warning, "It changes data without reading first and has no durable inbox: a repeated message may change data twice.")
        : new("Runs twice safely", UiColor.Success, h.Idempotency);
}
