using BirkNext.Integrations;
using BirkNext.MessagingReview;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Services.MessagingReview;

/// <summary>
/// Messaging Review's review (2026-12-14): derived deterministically from one snapshot's <see cref="MessagingSourceEvidence"/> plus, when one is
/// available, the Terraform Service Bus declarations of the same or another snapshot (production removed first). Nothing here reads files or the
/// network; the same inputs give the same review.
/// </summary>
public static class MessagingReviewBuilder
{
    public static MessagingReviewResult Build(IqrSourceSnapshot snapshot, IqrSourceSnapshot? infrastructure = null)
    {
        var head = new MessagingReviewResult
        {
            SourceSnapshotId = snapshot.Id, ArchiveName = snapshot.Archive.FileName, SourceFingerprint = snapshot.Archive.Sha256, SourceAnalyzedAt = snapshot.AnalyzedAt,
        };
        var evidence = snapshot.MessagingEvidence;
        if (evidence is null || evidence.AnalyzerVersion < MessagingReviewText.RequiredAnalyzerVersion)
            return head with
            {
                State = MessagingReviewText.NeedsReanalysis, Title = "not analysed yet",
                StateReason = "This snapshot was analysed before Messaging Review existed. Analyse the source again in Source Analysis to review its messaging.",
            };
        var frameworks = evidence.Frameworks;
        var title = MessagingReviewText.Title(frameworks, evidence.Broker);
        // 2026-12-15: the generic checks (M-PBC, M-NOC) run whatever framework sends or listens.
        var generic = GenericFindings(evidence).ToList();
        var genericGaps = GenericGaps(evidence);
        if (frameworks.Count == 0 && generic.Count == 0)
            return head with
            {
                State = MessagingReviewText.NoMessaging, Title = "no messaging found", Limitations = evidence.Limitations,
                StateReason = "No messaging framework was found in this source (Wolverine, MassTransit, NServiceBus, the Azure Service Bus SDK or Azure Functions Service Bus triggers).",
            };
        var findings = new List<MessagingFinding>(generic);
        foreach (var f in frameworks.Where(f => f.Support == MessagingFrameworkSupport.DetectedNotReviewed))
            findings.Add(new($"not-reviewed:{f.Kind}", MessagingFindingKind.DetectedNotReviewed, MessagingFindingSeverity.Info, $"{f.Name}: {MessagingReviewText.DetectedNotReviewed}",
                $"{f.Name} was found ({f.Basis}). Messaging Review reads Wolverine only; review its routes, retries and dead-lettering by hand.", f.Name, f.Evidence));
        if (frameworks.All(f => f.Support == MessagingFrameworkSupport.DetectedNotReviewed))
            return head with
            {
                State = MessagingReviewText.NotReviewed, Title = title, Frameworks = frameworks, Broker = evidence.Broker, Findings = findings, Limitations = evidence.Limitations,
                PublishBeforeCommit = evidence.PublishBeforeCommit, DeclaredEntities = evidence.DeclaredEntities,
                NotChecked = [.. FrameworkGaps(frameworks), .. genericGaps],
                StateReason = frameworks.Count == 0 ? "No messaging framework was found; only the generic checks ran."
                    : $"Only frameworks Messaging Review does not review were found: {string.Join(", ", frameworks.Select(f => f.Name))}.",
            };

        var handlers = new List<MessagingHandlerReview>();
        var endpoints = new List<MessagingEndpointReview>();
        foreach (var s in evidence.Services)
        {
            foreach (var e in s.Endpoints)
            {
                var policy = e.Direction == MessagingDirection.Listen ? Effective([], e.Rules, s.Rules) : null;
                endpoints.Add(new MessagingEndpointReview
                {
                    Id = e.Id, Service = s.Service, Direction = e.Direction, Type = e.Type, Name = e.Display, EntityName = e.Name, Topic = e.Topic, MessageType = e.MessageType,
                    Policy = policy, DurableInbox = e.DurableInbox || (e.Direction == MessagingDirection.Listen && s.Durability.DurableInboxAll),
                    DurableOutbox = e.DurableOutbox || (e.Direction == MessagingDirection.Send && s.Durability.DurableOutboxAll),
                    Concurrency = e.Concurrency ?? (e.Direction == MessagingDirection.Listen ? "framework default" : "framework default"),
                    Expiration = e.Expiration, Condition = e.Condition, Evidence = e.Evidence,
                });
            }
            foreach (var h in s.Handlers)
            {
                var listener = s.Endpoints.FirstOrDefault(e => e.Direction == MessagingDirection.Listen && e.MessageType is { } t && Same(t, h.MessageType));
                var policy = Effective(h.Rules, listener?.Rules ?? [], s.Rules);
                var inbox = listener is not null && (listener.DurableInbox || s.Durability.DurableInboxAll);
                handlers.Add(new MessagingHandlerReview
                {
                    Id = h.Id, Service = s.Service, Class = h.Class, Method = h.Method, MessageType = h.MessageType, Endpoint = listener?.Id, Policy = policy,
                    Outbox = h.Sends.Count == 0 ? "Sends nothing"
                        : h.Transactional && s.Durability.MessageStore is not null ? "Transactional outbox"
                        : s.Durability.DurableOutboxAll && h.Transactional ? "Durable outbox"
                        : "No outbox",
                    Concurrency = listener?.Concurrency ?? (listener is null ? "local queue (framework default)" : "framework default"),
                    Timeout = h.Timeout ?? s.DefaultTimeout,
                    Idempotency = !h.WritesData ? "Changes nothing" : h.HasIdempotencyGuard ? $"Reads first ({string.Join(", ", h.GuardCalls.Take(3))})"
                        : inbox ? "Durable inbox (a redelivered message id is handled once)" : MessagingReviewText.CheckRunTwice,
                    Evidence = h.Evidence,
                });
            }
        }

        var services = evidence.Services.Select(s => s.Service).ToList();
        var sendSites = evidence.Services.SelectMany(s => s.SendSites).ToList();
        var durability = evidence.Services.ToDictionary(s => s.Service, s => s.Durability, StringComparer.Ordinal);
        var broker = BrokerMatch(evidence, snapshot, infrastructure);
        var pbcLines = evidence.PublishBeforeCommit.SelectMany(p => p.Publishes).Select(e => e.Display).ToHashSet(StringComparer.Ordinal);
        var consumed = evidence.ConsumerNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        findings.AddRange(Findings(evidence, handlers, endpoints, broker)
            // One problem, one finding: a send M-PBC already reports is not reported again as «without an outbox».
            .Where(f => !(f.Kind == MessagingFindingKind.SendWithoutOutbox && f.Evidence.Any(e => pbcLines.Contains(e.Display))))
            // A Terraform subscription or topic nobody consumes is M-NOC (below), not «not used in code».
            .Where(f => !(f.Kind == MessagingFindingKind.NotUsedInCode && NoConsumerRow(broker, f.Subject, consumed) is not null)));
        findings.AddRange(TerraformNoConsumer(evidence, broker, consumed));
        var gaps = new List<MessagingCoverageGap>(FrameworkGaps(frameworks));
        gaps.AddRange(genericGaps);
        if (!broker.TerraformAvailable && endpoints.Any(e => e.Type != MessagingEndpointType.LocalQueue))
            gaps.Add(new("Queues and topics against Terraform", "no Terraform Service Bus was analysed", MessagingReviewText.RuleTerraform));
        foreach (var s in evidence.Services.Where(s => s.UnresolvedRegistrations.Count > 0))
            gaps.Add(new($"Part of the {s.Service} configuration", "it is registered through a library that is not in the archive"));
        var limitations = new List<string>(evidence.Limitations);
        foreach (var s in evidence.Services.Where(s => s.UnresolvedRegistrations.Count > 0))
            limitations.Add($"{s.Service} registers Wolverine through {string.Join(", ", s.UnresolvedRegistrations)}, whose source is not in the archive{(s.WrapperPackages.Count > 0 ? $" (package {string.Join(", ", s.WrapperPackages)})" : "")}: policies set there are not seen.");
        limitations.Add("Declared in source only: nothing here shows that a message was ever sent, retried or dead-lettered in a real environment.");
        return head with
        {
            State = MessagingReviewText.Reviewed, Title = title, Frameworks = frameworks, Broker = evidence.Broker, Services = services,
            Messages = Map(evidence, handlers, sendSites),
            Handlers = handlers.OrderBy(h => h.Service, StringComparer.Ordinal).ThenBy(h => h.Name, StringComparer.Ordinal).ToList(),
            Endpoints = endpoints.OrderBy(e => e.Service, StringComparer.Ordinal).ThenBy(e => e.Direction).ThenBy(e => e.Name, StringComparer.Ordinal).ToList(),
            SendSites = sendSites, Durability = durability, BrokerMatch = broker,
            PublishBeforeCommit = evidence.PublishBeforeCommit, DeclaredEntities = evidence.DeclaredEntities, NotChecked = gaps,
            Findings = findings.OrderBy(f => f.Severity).ThenBy(f => f.Kind).ThenBy(f => f.Subject, StringComparer.Ordinal).ToList(),
            WrapperPackages = evidence.Services.SelectMany(s => s.WrapperPackages).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            UnresolvedRegistrations = evidence.Services.SelectMany(s => s.UnresolvedRegistrations).Distinct(StringComparer.Ordinal).ToList(),
            Limitations = limitations.Distinct().ToList(),
        };
    }

    // ── Generic checks (2026-12-15) and coverage ───────────────────────────────────────────────────────────────────

    /// <summary>A detected framework this review does not read is a coverage gap: «no findings» is then never green.</summary>
    private static IEnumerable<MessagingCoverageGap> FrameworkGaps(IEnumerable<MessagingFrameworkFact> frameworks) =>
        frameworks.Where(f => f.Support == MessagingFrameworkSupport.DetectedNotReviewed)
            .Select(f => new MessagingCoverageGap(f.Name, $"{MessagingReviewText.DetectedNotReviewed}: its routes, retries and dead-lettering are not read"));

    /// <summary>A snapshot analysed before the generic checks existed: they did not run (analyse the source again).</summary>
    private static List<MessagingCoverageGap> GenericGaps(MessagingSourceEvidence evidence) =>
        evidence.AnalyzerVersion >= MessagingReviewText.GenericChecksAnalyzerVersion ? []
            : [new(MessagingReviewText.RulePublishBeforeCommit, "analysed before this check existed: analyse the source again", MessagingReviewText.RulePublishBeforeCommit),
               new(MessagingReviewText.RuleConsumer, "analysed before this check existed: analyse the source again", MessagingReviewText.RuleConsumer)];

    /// <summary>The source set is partial for M-NOC when some consumer's entity name is decided at run time.</summary>
    internal static bool PartialConsumers(MessagingSourceEvidence evidence) => evidence.ComputedConsumers.Count > 0;

    /// <summary>M-PBC (High) and M-NOC (Medium) from the analysed source.</summary>
    internal static IEnumerable<MessagingFinding> GenericFindings(MessagingSourceEvidence evidence)
    {
        foreach (var p in evidence.PublishBeforeCommit)
            yield return new($"publish-before-commit:{p.Service}:{p.Name}:{p.Save.Line}", MessagingFindingKind.PublishBeforeCommit, MessagingFindingSeverity.High,
                $"{p.Name}: sends before the data is saved",
                $"{MessagingReviewText.PublishBeforeCommitText} {p.Name} calls {p.Publisher} {(p.Destination is { } d ? $"(to «{d}») " : "")}before {p.Save.Note ?? "saving"}{(p.InTransaction ? " inside its transaction" : "")}, and no transactional outbox holds the message. Fix: {MessagingReviewText.PublishBeforeCommitFix.ToLowerInvariant()}.",
                p.Name, [.. p.Publishes, p.Save]);
        var partial = PartialConsumers(evidence);
        foreach (var d in evidence.DeclaredEntities.Where(d => d.ConsumedBy is null))
            yield return NoConsumer($"no-consumer:{d.Type}:{d.Display}", d.Type, d.Display, d.Evidence, partial, evidence.ComputedConsumers.Count);
    }

    private static MessagingFinding NoConsumer(string id, MessagingEndpointType type, string display, MessagingEvidenceRef where, bool partial, int computed) =>
        new(id, MessagingFindingKind.NoConsumer, MessagingFindingSeverity.Medium, $"{display}: no consumer found in the analysed code",
            $"No consumer found in the analysed code ({where.Display}). The {MessagingReviewText.Label(type).ToLowerInvariant()} «{display}» is declared, but no listener, processor, receiver or trigger in this source reads it; {MessagingReviewText.NoConsumerLimit}."
            + (partial ? $" Limit: the source set is partial ({computed} consumer{(computed == 1 ? "" : "s")} with a name decided at run time may be this one)." : ""),
            display, [where]);

    private static BrokerMatchRow? NoConsumerRow(BrokerMatchReview broker, string entity, HashSet<string> consumed) =>
        broker.Rows.FirstOrDefault(r => r.State == BrokerMatchState.InTerraformNotInCode && r.Entity == entity && r.Type is MessagingEndpointType.Subscription or MessagingEndpointType.Topic
            && !consumed.Contains(r.Entity.Split('/').Last()));

    /// <summary>M-NOC for Terraform: a subscription or topic Terraform declares (production removed) that no analysed consumer reads.</summary>
    private static IEnumerable<MessagingFinding> TerraformNoConsumer(MessagingSourceEvidence evidence, BrokerMatchReview broker, HashSet<string> consumed)
    {
        var declared = evidence.DeclaredEntities.Select(d => d.Display).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var row in broker.Rows.Where(r => NoConsumerRow(broker, r.Entity, consumed) == r && !declared.Contains(r.Entity)))
            yield return NoConsumer($"no-consumer:{row.Type}:{row.Entity}", row.Type, row.Entity, row.Evidence.FirstOrDefault() ?? new("", 0), PartialConsumers(evidence), evidence.ComputedConsumers.Count);
    }

    internal static bool Same(string a, string b) => string.Equals(MessagingSourceAnalyzer.SimpleType(a), MessagingSourceAnalyzer.SimpleType(b), StringComparison.Ordinal);

    // ── Effective policy ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The most specific declaration wins: the handler's own rules, else the endpoint's, else the service's.</summary>
    public static EffectiveMessagingPolicy Effective(IReadOnlyList<MessagingPolicyRule> handler, IReadOnlyList<MessagingPolicyRule> endpoint, IReadOnlyList<MessagingPolicyRule> service)
    {
        var (rules, basis) = handler.Count > 0 ? (handler, "handler") : endpoint.Count > 0 ? (endpoint, "endpoint") : service.Count > 0 ? (service, "service") : (handler, "none");
        if (rules.Count == 0) return new EffectiveMessagingPolicy();
        var unbounded = rules.Any(r => r.Unbounded);
        var max = unbounded ? null : rules.Select(r => r.MaxAttempts).Where(m => m is not null).DefaultIfEmpty(null).Max();
        var after = rules.Any(r => r.FinalAction == "DeadLetter") ? MessagingReviewText.DeadLetterQueue
            : rules.Any(r => r.FinalAction == "Discard") ? "Discarded"
            : rules.Any(r => r.FinalAction == "Requeue") ? "Requeued"
            : MessagingReviewText.DefaultPolicy;
        var cooldowns = rules.OrderByDescending(r => r.Cooldowns.Count).First().Cooldowns;
        var attempts = unbounded ? "retries without limit" : max is { } m ? $"{m} attempt{(m == 1 ? "" : "s")}" : "attempts not stated";
        var summary = $"{attempts}{(cooldowns.Count > 0 ? $" ({string.Join(", ", cooldowns)})" : "")} → {after}";
        if (rules.Count > 1) summary += $" · {rules.Count} rules";
        return new EffectiveMessagingPolicy
        {
            Configured = true, MaxAttempts = max, Unbounded = unbounded, Cooldowns = cooldowns, AfterFailures = after, Basis = basis, Summary = summary, Rules = [.. rules],
        };
    }

    // ── Message map ─────────────────────────────────────────────────────────────────────────────────────────────────

    private static List<MessageMapRow> Map(MessagingSourceEvidence evidence, List<MessagingHandlerReview> handlers, List<MessagingSendSite> sends)
    {
        var types = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var s in evidence.Services)
        {
            foreach (var e in s.Endpoints.Where(e => e.MessageType is not null)) types.Add(MessagingSourceAnalyzer.SimpleType(e.MessageType!));
            foreach (var h in s.Handlers) types.Add(h.MessageType);
        }
        foreach (var s in sends.Where(s => !s.MessageType.StartsWith('('))) types.Add(s.MessageType);
        var rows = new List<MessageMapRow>();
        foreach (var t in types)
        {
            var senders = sends.Where(s => Same(s.MessageType, t)).Select(s => new MessageParty(s.Service, s.Name, s.Evidence)).ToList();
            var routes = evidence.Services.SelectMany(s => s.Endpoints.Where(e => e.MessageType is { } m && Same(m, t))
                .Select(e => $"{(e.Direction == MessagingDirection.Send ? "→" : "←")} {MessagingReviewText.Label(e.Type).ToLowerInvariant()} {e.Display} ({s.Service})")).Distinct().ToList();
            var handling = handlers.Where(h => Same(h.MessageType, t)).Select(h => new MessageParty(h.Service, h.Name, h.Evidence)).ToList();
            rows.Add(new MessageMapRow(t, senders, routes, handling));
        }
        return rows.Take(400).ToList();
    }

    // ── Findings ────────────────────────────────────────────────────────────────────────────────────────────────────

    private static IEnumerable<MessagingFinding> Findings(MessagingSourceEvidence evidence, List<MessagingHandlerReview> handlers, List<MessagingEndpointReview> endpoints, BrokerMatchReview broker)
    {
        var services = evidence.Services.ToDictionary(s => s.Service, StringComparer.Ordinal);
        foreach (var h in handlers.Where(h => !h.Policy.Configured))
        {
            var unresolved = services.TryGetValue(h.Service, out var s) && s.UnresolvedRegistrations.Count > 0
                ? $" Policies set inside {string.Join(", ", s.UnresolvedRegistrations)} (not in the archive) are not seen." : "";
            yield return new($"no-policy:{h.Id}", MessagingFindingKind.NoErrorPolicy, MessagingFindingSeverity.Medium, $"{h.Name}: handler without an error policy",
                $"No OnException rule, retry attribute or Configure method applies to {h.Name} ({h.MessageType}). On failure it gets the {MessagingReviewText.DefaultPolicy}.{unresolved}",
                h.Name, [h.Evidence]);
        }
        foreach (var site in evidence.Services.SelectMany(s => s.SendSites).Where(x => x.ChangesDatabase && !x.Transactional))
            yield return new($"no-outbox:{site.Service}:{site.Name}:{site.Evidence.Line}", MessagingFindingKind.SendWithoutOutbox, MessagingFindingSeverity.High,
                $"{site.Name}: message sent while changing the database without an outbox",
                $"{site.Name} calls {string.Join(", ", site.DatabaseCalls.Take(3))} and {site.Call} ({site.MessageType}) without a transactional outbox. If the database change fails after the send, the message has left anyway; if the send fails after the change, the message is lost.",
                site.Name, [site.Evidence]);
        foreach (var h in handlers.Where(h => h.Idempotency == MessagingReviewText.CheckRunTwice))
            yield return new($"run-twice:{h.Id}", MessagingFindingKind.NotIdempotent, MessagingFindingSeverity.Medium, $"{h.Name}: {MessagingReviewText.CheckRunTwice.ToLowerInvariant()}",
                $"{h.Name} changes data and does not read first, and its queue has no durable inbox. A message delivered twice (a retry after a timeout, a redelivery) may change data twice. {MessagingReviewText.CheckRunTwice}.",
                h.Name, [h.Evidence]);
        foreach (var e in endpoints.Where(e => e.Direction == MessagingDirection.Listen && services.TryGetValue(e.Service, out var s)
                     && s.Endpoints.FirstOrDefault(x => x.Id == e.Id)?.DeadLetter == "Disabled"))
            yield return new($"no-dlq:{e.Id}", MessagingFindingKind.NoDeadLetter, MessagingFindingSeverity.High, $"{e.Name}: dead-lettering turned off",
                $"The listener on {e.Name} turns the dead-letter queue off: a message that keeps failing is not kept anywhere.", e.Name, [e.Evidence]);
        foreach (var h in handlers.Where(h => h.Policy.Configured && h.Policy.AfterFailures == "Discarded"))
            yield return new($"discard:{h.Id}", MessagingFindingKind.NoDeadLetter, MessagingFindingSeverity.Medium, $"{h.Name}: failing messages are discarded",
                $"The error policy for {h.Name} ends with Discard: a message that keeps failing is thrown away, not dead-lettered.", h.Name, [h.Evidence, .. h.Policy.Rules.Select(r => r.Evidence)]);
        foreach (var s in evidence.Services)
            foreach (var r in s.Rules.Concat(s.Handlers.SelectMany(h => h.Rules)).Concat(s.Endpoints.SelectMany(e => e.Rules)).Where(r => r.Unbounded))
                yield return new($"unbounded:{s.Service}:{r.Evidence.Display}", MessagingFindingKind.UnboundedRetry, MessagingFindingSeverity.High, $"{s.Service}: retry without limit",
                    $"{r.Text} retries without a limit: a message that always fails is never dead-lettered and keeps the listener busy.", s.Service, [r.Evidence]);
        foreach (var row in broker.Rows.Where(r => r.State == BrokerMatchState.InCodeNotInTerraform))
            yield return new($"not-in-terraform:{row.Type}:{row.Entity}", MessagingFindingKind.NotInTerraform, MessagingFindingSeverity.Medium, $"{row.Entity}: in code, not in Terraform",
                $"{row.Detail} Missing in: {string.Join(", ", row.Environments.Where(c => c.State == BrokerMatchState.InCodeNotInTerraform).Select(c => c.Environment))}.", row.Entity, row.Evidence);
        foreach (var row in broker.Rows.Where(r => r.State == BrokerMatchState.InTerraformNotInCode))
            yield return new($"not-in-code:{row.Type}:{row.Entity}", MessagingFindingKind.NotUsedInCode, MessagingFindingSeverity.Low, $"{row.Entity}: in Terraform, not used in code",
                row.Detail, row.Entity, row.Evidence);
        foreach (var s in evidence.Services.Where(s => s.UnresolvedRegistrations.Count > 0))
            yield return new($"not-analysed:{s.Service}", MessagingFindingKind.PolicyNotAnalysed, MessagingFindingSeverity.Info, $"{s.Service}: part of the configuration is not analysed",
                $"{s.Service} registers Wolverine through {string.Join(", ", s.UnresolvedRegistrations)}{(s.WrapperPackages.Count > 0 ? $" from {string.Join(", ", s.WrapperPackages)}" : "")}, whose source is not in the archive. Policies, transport settings and dead-letter handling set there are not seen.",
                s.Service, s.RegistrationEvidence);
    }

    // ── Broker match ────────────────────────────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, MessagingEndpointType> ServiceBusTypes = new(StringComparer.Ordinal)
    {
        ["azurerm_servicebus_queue"] = MessagingEndpointType.Queue,
        ["azurerm_servicebus_topic"] = MessagingEndpointType.Topic,
        ["azurerm_servicebus_subscription"] = MessagingEndpointType.Subscription,
    };

    /// <summary>The environments shown: QA, test (TT02 …), dev, local and staging. Production is never shown; any other label is hidden too.</summary>
    internal static string? Shown(SourceEnvironmentLabel label) => label.Kind switch
    {
        SourceEnvironmentKind.QA or SourceEnvironmentKind.Test or SourceEnvironmentKind.Staging => label.Raw.ToUpperInvariant(),
        SourceEnvironmentKind.Development or SourceEnvironmentKind.Local => label.Raw.ToLowerInvariant(),
        _ => null,
    };

    private static int Order(string environment) => environment.ToLowerInvariant() switch
    {
        var e when e.StartsWith("local", StringComparison.Ordinal) => 0,
        var e when e.StartsWith("dev", StringComparison.Ordinal) => 1,
        var e when e.StartsWith("t", StringComparison.Ordinal) || e.StartsWith("at", StringComparison.Ordinal) => 2,
        var e when e.StartsWith("qa", StringComparison.Ordinal) || e == "uat" => 3,
        _ => 4,
    };

    private sealed record Declared(InfrastructureResource Resource, MessagingEndpointType Type, Dictionary<string, string> Names, string? Topic);

    public static BrokerMatchReview BrokerMatch(MessagingSourceEvidence evidence, IqrSourceSnapshot snapshot, IqrSourceSnapshot? infrastructure)
    {
        var own = snapshot.EvidenceDomains?.Infrastructure;
        var (source, infra) = own is not null && own.Resources.Any(r => ServiceBusTypes.ContainsKey(r.ResourceType)) ? (snapshot, own)
            : infrastructure?.EvidenceDomains?.Infrastructure is { } other ? (infrastructure, other) : (null, null);
        var code = evidence.Services.SelectMany(s => s.Endpoints.Where(e => e.Type != MessagingEndpointType.LocalQueue).Select(e => (Service: s.Service, Endpoint: e))).ToList();
        if (infra is null || source is null)
            return new BrokerMatchReview
            {
                TerraformAvailable = false,
                Note = code.Count == 0 ? "No Service Bus queue or topic in code." : "No Terraform Service Bus declarations in this or another analysed snapshot: queues and topics cannot be compared.",
            };
        var allBus = infra.Resources.Count(r => r.Kind == "resource" && ServiceBusTypes.ContainsKey(r.ResourceType));
        var visible = InfrastructureProduction.Hide(infra);
        var bus = visible.Resources.Where(r => r.Kind == "resource" && ServiceBusTypes.ContainsKey(r.ResourceType)).ToList();
        var productionHidden = allBus - bus.Count;
        // Environments: every label the Service Bus declarations or the environment files name, shown or hidden.
        var labels = bus.SelectMany(r => r.EnvironmentNames.Select(n => n.Environment)).Concat(visible.Environments.Select(e => e.Label))
            .Where(l => l.Kind != SourceEnvironmentKind.Default && !InfrastructureProduction.IsProduction(l)).ToList();
        var environments = labels.Select(Shown).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Order).ThenBy(e => e, StringComparer.Ordinal).ToList();
        var unknownHidden = labels.Where(l => Shown(l) is null).Select(l => l.Raw).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var columns = environments.Count > 0 ? environments : ["All environments"];

        var declared = bus.Select(r =>
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in columns)
            {
                var specific = r.EnvironmentNames.FirstOrDefault(n => string.Equals(Shown(n.Environment), column, StringComparison.OrdinalIgnoreCase));
                if (specific is not null) names[column] = specific.Name;
                else if (r.DeclaredNameResolved && r.DeclaredName is { } d) names[column] = d;
            }
            var topicRef = r.Settings.FirstOrDefault(s => s.Key == "topic_id")?.Value;
            var topic = topicRef is null ? null : bus.FirstOrDefault(t => t.ResourceType == "azurerm_servicebus_topic" && topicRef.Contains($"{t.ResourceType}.{t.LogicalName}", StringComparison.Ordinal))?.DeclaredName;
            return new Declared(r, ServiceBusTypes[r.ResourceType], names, topic);
        }).ToList();

        var rows = new List<BrokerMatchRow>();
        var matched = new HashSet<InfrastructureResource>();
        foreach (var group in code.GroupBy(c => (c.Endpoint.Type == MessagingEndpointType.Subscription ? "s" : c.Endpoint.Type.ToString(), c.Endpoint.Name ?? $"?{c.Endpoint.Expression}", c.Endpoint.Topic)))
        {
            var first = group.First().Endpoint;
            var evidenceRefs = group.Select(g => g.Endpoint.Evidence).DistinctBy(e => e.Display).ToList();
            var services = group.Select(g => g.Service).Distinct().ToList();
            var display = first.Display;
            if (first.Name is null)
            {
                rows.Add(new BrokerMatchRow
                {
                    Entity = display, Type = first.Type, Topic = first.Topic, State = BrokerMatchState.Computed, Services = services, Evidence = evidenceRefs,
                    Environments = [.. columns.Select(c => new BrokerEnvironmentCell(c, BrokerMatchState.Computed, null, null))],
                    Detail = $"The name comes from {first.NameSource ?? first.Expression} and is decided at run time; it cannot be compared with Terraform.",
                });
                continue;
            }
            var cells = new List<BrokerEnvironmentCell>();
            foreach (var column in columns)
            {
                var hit = declared.FirstOrDefault(d => d.Type == first.Type && d.Names.TryGetValue(column, out var n) && string.Equals(n, first.Name, StringComparison.OrdinalIgnoreCase)
                    && (first.Type != MessagingEndpointType.Subscription || first.Topic is null || d.Topic is null || string.Equals(d.Topic, first.Topic, StringComparison.OrdinalIgnoreCase)));
                // A topic Wolverine publishes to may be declared by its subscriptions' topic only when the topic itself is a resource; the type must match.
                if (hit is not null) { matched.Add(hit.Resource); cells.Add(new(column, BrokerMatchState.Matches, hit.Names[column], $"{hit.Resource.File}:{hit.Resource.Line}")); }
                else cells.Add(new(column, BrokerMatchState.InCodeNotInTerraform, null, null));
            }
            var allMatch = cells.All(c => c.State == BrokerMatchState.Matches);
            rows.Add(new BrokerMatchRow
            {
                Entity = display, Type = first.Type, Topic = first.Topic, State = allMatch ? BrokerMatchState.Matches : BrokerMatchState.InCodeNotInTerraform,
                Services = services, Evidence = evidenceRefs, Environments = cells,
                Detail = allMatch
                    ? $"{MessagingReviewText.Label(first.Type)} «{first.Name}» ({first.NameSource}) is declared in Terraform for every environment shown."
                    : $"{MessagingReviewText.Label(first.Type)} «{first.Name}» ({first.NameSource}) has no Terraform {MessagingReviewText.Label(first.Type).ToLowerInvariant()} with that name in some environments.",
            });
        }
        var computedTypes = rows.Where(r => r.State == BrokerMatchState.Computed).Select(r => r.Type).ToHashSet();
        foreach (var d in declared.Where(d => !matched.Contains(d.Resource)))
        {
            var name = d.Names.Values.FirstOrDefault() ?? d.Resource.LogicalName;
            rows.Add(new BrokerMatchRow
            {
                Entity = d.Type == MessagingEndpointType.Subscription && d.Topic is { } t ? $"{t}/{name}" : name, Type = d.Type, Topic = d.Topic, State = BrokerMatchState.InTerraformNotInCode,
                Evidence = [new MessagingEvidenceRef(d.Resource.File, d.Resource.Line)],
                Environments = [.. columns.Select(c => new BrokerEnvironmentCell(c, d.Names.ContainsKey(c) ? BrokerMatchState.InTerraformNotInCode : BrokerMatchState.Computed, d.Names.GetValueOrDefault(c), null))],
                Detail = $"Terraform declares {MessagingReviewText.Label(d.Type).ToLowerInvariant()} «{name}» ({d.Resource.ResourceType}.{d.Resource.LogicalName}), and no analysed service sends to or listens on it."
                    + (computedTypes.Contains(d.Type) ? " A name computed at run time in code may be this one." : ""),
            });
        }
        var hiddenNotes = new List<string>();
        if (productionHidden > 0) hiddenNotes.Add($"{MessagingReviewText.ProductionHidden} {InfrastructureProduction.HiddenNote(productionHidden)}");
        else hiddenNotes.Add(MessagingReviewText.ProductionHidden);
        if (unknownHidden > 0) hiddenNotes.Add($"{unknownHidden} environment{(unknownHidden == 1 ? "" : "s")} BirkNext cannot recognise {(unknownHidden == 1 ? "is" : "are")} hidden.");
        return new BrokerMatchReview
        {
            TerraformAvailable = true, InfrastructureSnapshotId = source.Id, InfrastructureSource = source.Archive.FileName, Environments = columns,
            Rows = rows.OrderBy(r => r.State).ThenBy(r => r.Type).ThenBy(r => r.Entity, StringComparer.Ordinal).ToList(),
            ProductionHidden = productionHidden, UnknownEnvironmentHidden = unknownHidden, Note = string.Join(" ", hiddenNotes),
        };
    }

    // ── Changes since the previous import ───────────────────────────────────────────────────────────────────────────

    public static MessagingReviewComparison Compare(MessagingReviewResult previous, MessagingReviewResult current)
    {
        var changes = new List<MessagingReviewChange>();
        var before = previous.Handlers.ToDictionary(h => h.Id, StringComparer.Ordinal);
        var after = current.Handlers.ToDictionary(h => h.Id, StringComparer.Ordinal);
        foreach (var h in current.Handlers.Where(h => !before.ContainsKey(h.Id))) changes.Add(new("Handler added", h.Name, $"{h.MessageType} · {h.Policy.Summary} · {h.Evidence.Display}"));
        foreach (var h in previous.Handlers.Where(h => !after.ContainsKey(h.Id))) changes.Add(new("Handler removed", h.Name, h.MessageType));
        foreach (var h in current.Handlers.Where(h => before.TryGetValue(h.Id, out var b) && b.Policy.Summary != h.Policy.Summary))
            changes.Add(new("Error policy changed", h.Name, $"{before[h.Id].Policy.Summary} → {h.Policy.Summary}"));
        foreach (var h in current.Handlers.Where(h => before.TryGetValue(h.Id, out var b) && b.Outbox != h.Outbox))
            changes.Add(new("Outbox changed", h.Name, $"{before[h.Id].Outbox} → {h.Outbox}"));
        var endpointsBefore = previous.Endpoints.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var endpointsAfter = current.Endpoints.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var e in current.Endpoints.Where(e => !endpointsBefore.Contains(e.Id))) changes.Add(new("Route added", e.Name, $"{e.Direction} · {MessagingReviewText.Label(e.Type)} · {e.Service}"));
        foreach (var e in previous.Endpoints.Where(e => !endpointsAfter.Contains(e.Id))) changes.Add(new("Route removed", e.Name, $"{e.Direction} · {MessagingReviewText.Label(e.Type)} · {e.Service}"));
        foreach (var (service, d) in current.Durability)
            if (previous.Durability.TryGetValue(service, out var p) && p.Outbox != d.Outbox) changes.Add(new("Outbox changed", service, d.Outbox ? "Outbox turned on" : "Outbox turned off"));
        var findingsBefore = previous.Findings.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var findingsAfter = current.Findings.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var f in current.Findings.Where(f => !findingsBefore.Contains(f.Id) && f.Kind != MessagingFindingKind.DetectedNotReviewed)) changes.Add(new("New finding", f.Subject, f.Title));
        foreach (var f in previous.Findings.Where(f => !findingsAfter.Contains(f.Id) && f.Kind != MessagingFindingKind.DetectedNotReviewed)) changes.Add(new("Finding resolved", f.Subject, f.Title));
        return new MessagingReviewComparison(previous.SourceSnapshotId, current.SourceSnapshotId, previous.ArchiveName, previous.SourceAnalyzedAt, changes);
    }
}
