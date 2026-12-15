using System.Text.Json.Serialization;
using BirkNext.MessagingReview;

namespace BirkNext.MessagingReview
{
    // ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
    // 2026-12-14 (user: «Build a new Verktøy tool, Messaging Review … Messaging failures are silent»): a project's asynchronous messaging, read
    // from source (no network) and checked as DECLARED on a local stand-in — never against QA or any real broker (sending a message to QA changes
    // data). Wolverine is reviewed; MassTransit, NServiceBus, the Azure Service Bus SDK used directly and Azure Functions Service Bus triggers are
    // detected and said to be «detected, not reviewed». Every fact carries file:line. Pure contracts: the backend (BirkNext.Api) and the frontend
    // (BirkNext.Web) compile the same file. Design: AIAssisted/docs/testing/messaging-review-2026-12-14.md.
    // ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The messaging frameworks Messaging Review can detect. Only <see cref="Wolverine"/> is reviewed today.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingFrameworkKind { Wolverine, MassTransit, NServiceBus, AzureServiceBusSdk, AzureFunctionsServiceBus }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingFrameworkSupport { Reviewed, DetectedNotReviewed }

    /// <summary>Where a fact is written: a file and line of the analysed source (never the source text).</summary>
    public sealed record MessagingEvidenceRef(string File, int Line, string? Note = null)
    {
        public string Display => Line > 0 ? $"{File}:{Line}" : File;
        /// <summary>The file name and line only («OrderHandler.cs:12»), for narrow places; <see cref="Display"/> is the tooltip.</summary>
        public string Short => $"{File.Split('/').Last()}{(Line > 0 ? $":{Line}" : "")}";
    }

    /// <summary>A detected framework: what it is, whether Messaging Review reviews it, and why it was detected.</summary>
    public sealed record MessagingFrameworkFact(MessagingFrameworkKind Kind, string Name, MessagingFrameworkSupport Support, string Basis, List<MessagingEvidenceRef> Evidence);

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingEndpointType { Queue, Topic, Subscription, LocalQueue }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingDirection { Send, Listen }

    /// <summary>An error rule as declared (fluent OnException, an attribute or a handler's Configure method). Declared policy only — never
    /// evidence that a retry happened. <see cref="MaxAttempts"/>: every try including the first; null when the rule does not bound it.</summary>
    public sealed record MessagingPolicyRule
    {
        /// <summary>«service», «endpoint» or «handler».</summary>
        public string Scope { get; init; } = "service";
        public string ExceptionType { get; init; } = "Exception";
        public string? Filter { get; init; }
        public List<string> Actions { get; init; } = [];
        public List<string> Cooldowns { get; init; } = [];
        public int? MaxAttempts { get; init; }
        /// <summary>The rule retries without a limit (ScheduleRetryIndefinitely, Requeue or PauseThenRequeue as the last action).</summary>
        public bool Unbounded { get; init; }
        /// <summary>«DeadLetter», «Discard», «Requeue» or null (the rule ends with retries; what then happens is the default policy).</summary>
        public string? FinalAction { get; init; }
        /// <summary>«fluent», «attribute» or «Configure».</summary>
        public string Source { get; init; } = "fluent";
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
        public string Text => $"{ExceptionType}{(Filter is { Length: > 0 } f ? $" when {f}" : "")} → {string.Join(" → ", Actions)}";
    }

    /// <summary>A queue, topic, subscription or local queue the source routes to or listens on.</summary>
    public sealed record MessagingEndpointFact
    {
        public string Id { get; init; } = "";
        public MessagingDirection Direction { get; init; }
        public MessagingEndpointType Type { get; init; }
        /// <summary>The name as written (a literal, a constant, «configuration ServiceBus:QueueName»).</summary>
        public string Expression { get; init; } = "";
        /// <summary>The entity name when source establishes one (literal, constant, base appsettings.json); null = computed at run time.</summary>
        public string? Name { get; init; }
        public string? NameSource { get; init; }
        public string? Topic { get; init; }
        public string? MessageType { get; init; }
        public string? MessageTypeBasis { get; init; }
        /// <summary>The route is inside a condition («when enableServiceBus»).</summary>
        public string? Condition { get; init; }
        /// <summary>«Sequential», «Parallel (n)», «Inline», «Buffered» or null (the framework's default).</summary>
        public string? Concurrency { get; init; }
        public bool DurableInbox { get; init; }
        public bool DurableOutbox { get; init; }
        /// <summary>«Disabled» when source turns the native dead-letter queue off; a name when it configures one; null = not configured here.</summary>
        public string? DeadLetter { get; init; }
        /// <summary>Message expiration or delivery deadline as written (DeliverWithin, TimeToLive), or null.</summary>
        public string? Expiration { get; init; }
        public List<MessagingPolicyRule> Rules { get; init; } = [];
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
        public string Display => Type == MessagingEndpointType.Subscription && Topic is { Length: > 0 } t ? $"{t}/{Name ?? Expression}" : Name ?? Expression;
    }

    /// <summary>A message handler found in source (Wolverine's naming rules, [WolverineHandler] or IWolverineHandler).</summary>
    public sealed record MessagingHandlerFact
    {
        public string Id { get; init; } = "";
        public string Service { get; init; } = "";
        public string Class { get; init; } = "";
        public string Method { get; init; } = "";
        public string MessageType { get; init; } = "";
        /// <summary>[Transactional] on the handler or AutoApplyTransactions for the service: database changes and outgoing messages commit together.</summary>
        public bool Transactional { get; init; }
        public string? TransactionalBasis { get; init; }
        public List<MessagingPolicyRule> Rules { get; init; } = [];
        public string? Timeout { get; init; }
        /// <summary>The handler changes data (database or repository writes, inserts, saves).</summary>
        public bool WritesData { get; init; }
        /// <summary>The handler reads first what it is about to change (exists/any/find/processed checks, upserts) — an idempotency hint, not proof.</summary>
        public bool HasIdempotencyGuard { get; init; }
        public List<string> WriteCalls { get; init; } = [];
        public List<string> GuardCalls { get; init; } = [];
        /// <summary>Message types the handler sends or publishes.</summary>
        public List<string> Sends { get; init; } = [];
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
        public string Name => $"{Class}.{Method}";
    }

    /// <summary>A place where source sends or publishes a message through the framework's bus.</summary>
    public sealed record MessagingSendSite
    {
        public string Service { get; init; } = "";
        public string Class { get; init; } = "";
        public string Method { get; init; } = "";
        public string MessageType { get; init; } = "";
        public string Call { get; init; } = "";
        public bool InHandler { get; init; }
        public bool ChangesDatabase { get; init; }
        public List<string> DatabaseCalls { get; init; } = [];
        /// <summary>The send commits with the database change: a transactional handler, or the method runs inside a transaction source opens.</summary>
        public bool Transactional { get; init; }
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
        public string Name => $"{Class}.{Method}";
    }

    /// <summary>What a service declares about durable messaging (inbox, outbox, message store, transactions).</summary>
    public sealed record MessagingDurability
    {
        public string? MessageStore { get; init; }
        public bool DurableOutboxAll { get; init; }
        public bool DurableInboxAll { get; init; }
        public bool DurableLocalQueues { get; init; }
        public bool EfTransactions { get; init; }
        public bool AutoApplyTransactions { get; init; }
        public List<MessagingEvidenceRef> Evidence { get; init; } = [];
        /// <summary>An outbox that holds a message until the database change commits: a message store plus a durable outbox (all senders or
        /// the endpoint) or transactional handlers.</summary>
        public bool Outbox => MessageStore is not null && (DurableOutboxAll || EfTransactions || AutoApplyTransactions);
    }

    /// <summary>One service (an application with a Program entry point) and its messaging facts.</summary>
    public sealed record MessagingServiceFacts
    {
        public string Service { get; init; } = "";
        public string? Project { get; init; }
        public bool UsesWolverine { get; init; }
        public List<MessagingEndpointFact> Endpoints { get; init; } = [];
        public List<MessagingHandlerFact> Handlers { get; init; } = [];
        public List<MessagingSendSite> SendSites { get; init; } = [];
        public List<MessagingPolicyRule> Rules { get; init; } = [];
        public MessagingDurability Durability { get; init; } = new();
        /// <summary>Registration methods the service calls whose source is not analysed (e.g. a private library's «Add…Wolverine»): policies they set are not seen.</summary>
        public List<string> UnresolvedRegistrations { get; init; } = [];
        /// <summary>Packages that may wrap the framework, referenced by the service but not analysed (a private messaging library).</summary>
        public List<string> WrapperPackages { get; init; } = [];
        public string? DefaultTimeout { get; init; }
        public List<MessagingEvidenceRef> RegistrationEvidence { get; init; } = [];
    }

    /// <summary>
    /// 2026-12-15 (check M-PBC «Publish before commit», user-approved from the SCIM adapter findings): a method that sends a message (a Service Bus
    /// sender, an event publisher, a Wolverine bus outside its outbox) BEFORE it saves or commits its data, with no transactional outbox for that
    /// publisher. Generic: read in every analysed service, whatever framework sends.
    /// </summary>
    public sealed record MessagingPublishBeforeCommit
    {
        public string Service { get; init; } = "";
        public string Class { get; init; } = "";
        public string Method { get; init; } = "";
        /// <summary>The publisher's declared type («IEventPublisher», «ServiceBusSender», «IMessageBus»).</summary>
        public string Publisher { get; init; } = "";
        /// <summary>The queue or topic the publish names, when source establishes it (a literal or a constant); null otherwise.</summary>
        public string? Destination { get; init; }
        /// <summary>The method opens a database transaction (BeginTransaction) around the publish.</summary>
        public bool InTransaction { get; init; }
        /// <summary>Every publish line before the save, and the save or commit line after them.</summary>
        public List<MessagingEvidenceRef> Publishes { get; init; } = [];
        public MessagingEvidenceRef Save { get; init; } = new("", 0);
        public string Name => $"{Class}.{Method}";
    }

    /// <summary>
    /// 2026-12-15 (check M-NOC): a topic, subscription or queue declared outside the code (a Service Bus emulator config such as
    /// servicebus-config.json, or Aspire AddServiceBusTopic/AddServiceBusSubscription), and whether the analysed code consumes it.
    /// </summary>
    public sealed record MessagingDeclaredEntity
    {
        public MessagingEndpointType Type { get; init; }
        public string Name { get; init; } = "";
        /// <summary>The topic of a subscription.</summary>
        public string? Topic { get; init; }
        /// <summary>«emulator config» or «Aspire».</summary>
        public string Source { get; init; } = "";
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
        /// <summary>Where the analysed code consumes it (a listener, processor, receiver or trigger); null = no consumer found.</summary>
        public MessagingEvidenceRef? ConsumedBy { get; init; }
        public string Display => Type == MessagingEndpointType.Subscription && Topic is { Length: > 0 } t ? $"{t}/{Name}" : Name;
    }

    /// <summary>Something Messaging Review could not check in this result, and why (the review's coverage; <see cref="Rule"/> = one of
    /// <see cref="MessagingReviewText.Rules"/> when a whole rule could not run).</summary>
    public sealed record MessagingCoverageGap(string What, string Why, string? Rule = null);

    /// <summary>Messaging Review's source facts of one Source Analysis snapshot, captured once at upload (the source text is never stored).</summary>
    public sealed record MessagingSourceEvidence
    {
        public int AnalyzerVersion { get; init; }
        public List<MessagingFrameworkFact> Frameworks { get; init; } = [];
        /// <summary>«Azure Service Bus», «RabbitMQ», «Local queues» … or null when no transport is configured in source.</summary>
        public string? Broker { get; init; }
        public List<MessagingServiceFacts> Services { get; init; } = [];
        public List<string> Limitations { get; init; } = [];
        /// <summary>M-PBC sites (analyzer version 2 and later).</summary>
        public List<MessagingPublishBeforeCommit> PublishBeforeCommit { get; init; } = [];
        /// <summary>Topics, subscriptions and queues declared outside the code (analyzer version 2 and later).</summary>
        public List<MessagingDeclaredEntity> DeclaredEntities { get; init; } = [];
        /// <summary>Entity names the analysed code consumes (listeners, processors, receivers, triggers), resolved from literals, constants or base settings.</summary>
        public List<string> ConsumerNames { get; init; } = [];
        /// <summary>Consumers whose entity name is decided at run time: a declared entity may be one of them (the source set is partial for M-NOC).</summary>
        public List<MessagingEvidenceRef> ComputedConsumers { get; init; } = [];
    }

    // ── The review ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The policy that applies to one handler or endpoint, from the most specific declaration (handler, then endpoint, then service).</summary>
    public sealed record EffectiveMessagingPolicy
    {
        public bool Configured { get; init; }
        public int? MaxAttempts { get; init; }
        public bool Unbounded { get; init; }
        public List<string> Cooldowns { get; init; } = [];
        /// <summary>«Dead-letter queue», «Discarded», «Requeued» or <see cref="MessagingReviewText.DefaultPolicy"/>.</summary>
        public string AfterFailures { get; init; } = MessagingReviewText.DefaultPolicy;
        public bool DeadLetters => AfterFailures == MessagingReviewText.DeadLetterQueue;
        /// <summary>«handler», «endpoint», «service» or «none».</summary>
        public string Basis { get; init; } = "none";
        public string Summary { get; init; } = MessagingReviewText.DefaultPolicy;
        public List<MessagingPolicyRule> Rules { get; init; } = [];
    }

    public sealed record MessagingHandlerReview
    {
        public string Id { get; init; } = "";
        public string Service { get; init; } = "";
        public string Class { get; init; } = "";
        public string Method { get; init; } = "";
        public string MessageType { get; init; } = "";
        public string? Endpoint { get; init; }
        public EffectiveMessagingPolicy Policy { get; init; } = new();
        /// <summary>«Transactional outbox», «Durable outbox», «No outbox» or «Sends nothing».</summary>
        public string Outbox { get; init; } = "";
        public string Concurrency { get; init; } = "";
        public string? Timeout { get; init; }
        /// <summary>«Reads first», «Changes nothing», or <see cref="MessagingReviewText.CheckRunTwice"/>.</summary>
        public string Idempotency { get; init; } = "";
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
        public string Name => $"{Class}.{Method}";
    }

    public sealed record MessagingEndpointReview
    {
        public string Id { get; init; } = "";
        public string Service { get; init; } = "";
        public MessagingDirection Direction { get; init; }
        public MessagingEndpointType Type { get; init; }
        public string Name { get; init; } = "";
        public string? EntityName { get; init; }
        public string? Topic { get; init; }
        public string? MessageType { get; init; }
        public EffectiveMessagingPolicy? Policy { get; init; }
        public bool DurableInbox { get; init; }
        public bool DurableOutbox { get; init; }
        public string Concurrency { get; init; } = "";
        public string? Expiration { get; init; }
        public string? Condition { get; init; }
        public MessagingEvidenceRef Evidence { get; init; } = new("", 0);
    }

    /// <summary>Who takes part in one message type: a sender (class.method) or a handler, in a service, with where it is written.</summary>
    public sealed record MessageParty(string Service, string Name, MessagingEvidenceRef Evidence);

    /// <summary>One row of the message map: a message type, who sends it, where it goes, who handles it.</summary>
    public sealed record MessageMapRow(string MessageType, List<MessageParty> Senders, List<string> Endpoints, List<MessageParty> Handlers);

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum BrokerMatchState { Matches, InCodeNotInTerraform, InTerraformNotInCode, Computed }

    /// <summary>One environment of a broker-match row: the state there and the Terraform name, when Terraform declares one.</summary>
    public sealed record BrokerEnvironmentCell(string Environment, BrokerMatchState State, string? TerraformName, string? Detail);

    public sealed record BrokerMatchRow
    {
        public string Entity { get; init; } = "";
        public MessagingEndpointType Type { get; init; }
        public string? Topic { get; init; }
        public BrokerMatchState State { get; init; }
        public List<string> Services { get; init; } = [];
        public List<BrokerEnvironmentCell> Environments { get; init; } = [];
        public List<MessagingEvidenceRef> Evidence { get; init; } = [];
        public string Detail { get; init; } = "";
    }

    /// <summary>Queues and topics in code against Terraform's Service Bus, per environment (QA, TT02, dev). Production is never shown, and an
    /// environment that cannot be recognised is hidden too.</summary>
    public sealed record BrokerMatchReview
    {
        public bool TerraformAvailable { get; init; }
        public Guid? InfrastructureSnapshotId { get; init; }
        public string? InfrastructureSource { get; init; }
        public List<string> Environments { get; init; } = [];
        public List<BrokerMatchRow> Rows { get; init; } = [];
        public int ProductionHidden { get; init; }
        public int UnknownEnvironmentHidden { get; init; }
        public string Note { get; init; } = "";
    }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingFindingKind { NoErrorPolicy, SendWithoutOutbox, NotIdempotent, NoDeadLetter, UnboundedRetry, NotInTerraform, NotUsedInCode, DetectedNotReviewed, PolicyNotAnalysed, PublishBeforeCommit, NoConsumer }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingFindingSeverity { High, Medium, Low, Info }

    /// <summary>An honest observation from source, with where it is written. Not a defect until a person confirms it.</summary>
    public sealed record MessagingFinding(string Id, MessagingFindingKind Kind, MessagingFindingSeverity Severity, string Title, string Detail, string Subject, List<MessagingEvidenceRef> Evidence);

    public sealed record MessagingReviewResult
    {
        public Guid SourceSnapshotId { get; init; }
        public string ArchiveName { get; init; } = "";
        public string SourceFingerprint { get; init; } = "";
        public DateTimeOffset SourceAnalyzedAt { get; init; }
        public int RulesVersion { get; init; } = MessagingReviewText.RulesVersion;
        /// <summary>«Reviewed», «NeedsReanalysis» (snapshot older than the messaging evidence), «NoMessaging» or «NotReviewed» (only frameworks
        /// Messaging Review does not review).</summary>
        public string State { get; init; } = MessagingReviewText.Reviewed;
        public string? StateReason { get; init; }
        /// <summary>«Wolverine + Azure Service Bus».</summary>
        public string Title { get; init; } = "";
        public List<MessagingFrameworkFact> Frameworks { get; init; } = [];
        public string? Broker { get; init; }
        public List<string> Services { get; init; } = [];
        public List<MessageMapRow> Messages { get; init; } = [];
        public List<MessagingHandlerReview> Handlers { get; init; } = [];
        public List<MessagingEndpointReview> Endpoints { get; init; } = [];
        public List<MessagingSendSite> SendSites { get; init; } = [];
        public Dictionary<string, MessagingDurability> Durability { get; init; } = [];
        public BrokerMatchReview BrokerMatch { get; init; } = new();
        public List<MessagingFinding> Findings { get; init; } = [];
        /// <summary>Packages that may wrap the framework and are not analysed (the closure hook names them: a change there may change policies).</summary>
        public List<string> WrapperPackages { get; init; } = [];
        public List<string> UnresolvedRegistrations { get; init; } = [];
        public List<string> Limitations { get; init; } = [];
        /// <summary>M-PBC sites (also when no framework is reviewed: the check is generic).</summary>
        public List<MessagingPublishBeforeCommit> PublishBeforeCommit { get; init; } = [];
        /// <summary>Topics, subscriptions and queues declared outside the code, with their consumer (M-NOC).</summary>
        public List<MessagingDeclaredEntity> DeclaredEntities { get; init; } = [];
        /// <summary>What the review could not check, and why: the coverage («checked X of Y rules», never green while a gap is open).</summary>
        public List<MessagingCoverageGap> NotChecked { get; init; } = [];
        public int HandlersWithoutPolicy => Handlers.Count(h => !h.Policy.Configured);
    }

    public sealed record MessagingReviewChange(string Kind, string Subject, string Detail);

    /// <summary>What changed in messaging since the previous import of the same source.</summary>
    public sealed record MessagingReviewComparison(Guid PreviousSnapshotId, Guid CurrentSnapshotId, string? PreviousArchive, DateTimeOffset PreviousAnalyzedAt, List<MessagingReviewChange> Changes);

    /// <summary>One snapshot Messaging Review can read.</summary>
    public sealed record MessagingReviewSource(Guid Id, string ArchiveName, string Fingerprint, DateTimeOffset AnalyzedAt, string? Repository, bool HasMessagingEvidence,
        int Handlers, int ServiceBusResources, string? Framework);

    public sealed record MessagingReviewSources(bool SourceAnalysisEnabled, List<MessagingReviewSource> Snapshots, Guid? DefaultSnapshotId, Guid? DefaultInfrastructureSnapshotId);

    // ── Stand-in checks ───────────────────────────────────────────────────────────────────────────────────────────────

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingCheckResult { Passed, Failed, NotChecked }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum MessagingStageState { Done, Missing, NotChecked, NotApplicable }

    /// <summary>One step of a message's life in the stand-in: sent → received → retried → dead-lettered.</summary>
    public sealed record MessagingLifecycleStage(string Key, string Name, MessagingStageState State, string Text);

    /// <summary>What the stand-in showed for one handler or endpoint.</summary>
    public sealed record MessagingCheckLine(string Target, string Service, MessagingCheckResult Result, string Detail, int? Attempts = null, int? ExpectedAttempts = null)
    {
        public List<MessagingLifecycleStage> Lifecycle { get; init; } = [];
    }

    public sealed record MessagingCheck(string Id, string Label, MessagingCheckResult Result, string Summary, List<MessagingCheckLine> Lines);

    /// <summary>One run of the stand-in checks for a reviewed snapshot. Deterministic: the same snapshot gives the same run.</summary>
    public sealed record MessagingCheckRun
    {
        public Guid SourceSnapshotId { get; init; }
        public string ArchiveName { get; init; } = "";
        public DateTimeOffset SourceAnalyzedAt { get; init; }
        public string SourceFingerprint { get; init; } = "";
        public DateTimeOffset RanAt { get; init; }
        public int HarnessVersion { get; init; } = MessagingReviewText.HarnessVersion;
        public string Basis { get; init; } = MessagingReviewText.StandInBasis;
        public List<MessagingCheck> Checks { get; init; } = [];
        public int Passed => Checks.Count(c => c.Result == MessagingCheckResult.Passed);
        public int Failed => Checks.Count(c => c.Result == MessagingCheckResult.Failed);
        public int NotChecked => Checks.Count(c => c.Result == MessagingCheckResult.NotChecked);
        public string Summary => $"{Passed} passed · {Failed} failed · {NotChecked} not checked ({Basis.ToLowerInvariant()})";
    }

    public static class MessagingCheckIds
    {
        public const string Delivery = "msg-delivery";
        public const string Retry = "msg-retry";
        public const string DeadLetter = "msg-dead-letter";
        public const string Outbox = "msg-outbox";
        public const string Duplicate = "msg-duplicate";
        public static readonly IReadOnlyList<string> All = [Delivery, Outbox, DeadLetter, Retry, Duplicate];
    }

    public static class MessagingReviewText
    {
        /// <summary>2 (2026-12-15): the M-PBC and M-NOC rules and the coverage gaps.</summary>
        public const int RulesVersion = 2;
        public const int HarnessVersion = 1;
        public const int RequiredAnalyzerVersion = 1;
        /// <summary>The analyzer version that captures the M-PBC and M-NOC facts; an older snapshot is reviewed without them (a coverage gap).</summary>
        public const int GenericChecksAnalyzerVersion = 2;
        public const string RulePolicy = "Error policy", RuleOutbox = "Outbox", RuleRunTwice = "Runs twice safely", RuleDeadLetter = "Dead-lettering",
            RuleRetry = "Retry limit", RuleTerraform = "Queues match Terraform", RulePublishBeforeCommit = "Publish before commit", RuleConsumer = "Consumer for every topic";
        /// <summary>The rules one review applies (the coverage counts them).</summary>
        public static readonly IReadOnlyList<string> Rules = [RulePolicy, RuleOutbox, RuleRunTwice, RuleDeadLetter, RuleRetry, RuleTerraform, RulePublishBeforeCommit, RuleConsumer];
        public const string PublishBeforeCommitText = "Sends the message before the data is saved: a failed save leaves a message with no data, and a retry sends it twice.";
        public const string PublishBeforeCommitFix = "Publish after commit or use an outbox";
        public const string NoConsumerLimit = "another repository may consume it";
        public const string Reviewed = "Reviewed", NeedsReanalysis = "NeedsReanalysis", NoMessaging = "NoMessaging", NotReviewed = "NotReviewed";
        public const string DefaultPolicy = "default policy, not configured here";
        public const string DeadLetterQueue = "Dead-letter queue";
        public const string CheckRunTwice = "Check whether it is safe to run twice";
        public const string StandInBasis = "Policy check on a stand-in";
        public const string DetectedNotReviewed = "detected, not reviewed";
        public const string NeverQa = "Checks run only on a local stand-in inside BirkNext. Nothing is sent to QA or any real broker: a message sent to QA changes data.";
        public const string StandInHonesty = "This checks the policy as declared in source, run in a harness with synthetic handlers. It is not the real service.";
        public const string ProductionHidden = "Production is not shown.";

        public static string Label(BrokerMatchState state) => state switch
        {
            BrokerMatchState.Matches => "Matches",
            BrokerMatchState.InCodeNotInTerraform => "In code, not in Terraform",
            BrokerMatchState.InTerraformNotInCode => "In Terraform, not used in code",
            _ => "Computed",
        };

        public static string Label(MessagingEndpointType type) => type switch
        {
            MessagingEndpointType.LocalQueue => "Local queue",
            _ => type.ToString(),
        };

        public static string Label(MessagingFrameworkKind kind) => kind switch
        {
            MessagingFrameworkKind.AzureServiceBusSdk => "Azure Service Bus SDK (used directly)",
            MessagingFrameworkKind.AzureFunctionsServiceBus => "Azure Functions Service Bus trigger",
            _ => kind.ToString(),
        };

        public static string Label(MessagingCheckResult result) => result switch
        {
            MessagingCheckResult.NotChecked => "Not checked",
            _ => result.ToString(),
        };

        /// <summary>«Messaging Review · Wolverine + Azure Service Bus»: the reviewed framework and broker, or what was detected.</summary>
        public static string Title(IReadOnlyList<MessagingFrameworkFact> frameworks, string? broker)
        {
            var reviewed = frameworks.Where(f => f.Support == MessagingFrameworkSupport.Reviewed).Select(f => f.Name).ToList();
            var names = reviewed.Count > 0 ? reviewed : frameworks.Select(f => f.Name).ToList();
            var parts = names.Distinct().ToList();
            if (broker is { Length: > 0 } b && !parts.Contains(b)) parts.Add(b);
            return string.Join(" + ", parts);
        }
    }
}

namespace BirkNext.TestPlanning
{
    /// <summary>A stand-in check a testplan case can name in «Sjekk i Messaging Review».</summary>
    public sealed record MessagingReviewCheckName(string Id, string Label, IReadOnlyList<string> Aliases, string Description);

    /// <summary>
    /// 2026-12-14: ONE rule for testplan cases proved by Messaging Review's stand-in checks (like PipelineReviewCaseChecks). The case names the
    /// checks in «Sjekk i Messaging Review»; «Record in testplans» writes Bestått / Feilet once per case and snapshot. Not checked is never written.
    /// A result says what it is: a policy check on a stand-in, not a run against QA.
    /// </summary>
    public static class MessagingReviewCaseChecks
    {
        public const string Key = "messaging-review-checks";
        public const string By = "Messaging Review";
        /// <summary>Evidence marker of the snapshot and harness version a result came from: one result per case and snapshot.</summary>
        public const string SnapshotMarker = "messaging-review-standin:";
        /// <summary>The seeded automated testplan («Meldinger røyktest»).</summary>
        public const string PlanName = "Meldinger røyktest";
        public const string PlanKeyPrefix = "meldinger-royktest";

        public static readonly IReadOnlyList<MessagingReviewCheckName> Known =
        [
            new(MessagingCheckIds.Delivery, "Message arrives", ["delivery", "levering", "melding kommer fram", "message is delivered", "arrives"],
                "A message sent to an endpoint reaches its handler (stand-in transport)."),
            new(MessagingCheckIds.Outbox, "Nothing sent when the database change fails", ["outbox", "no loss", "ingen tap", "rollback", "tilbakerulling"],
                "With the declared outbox, a rolled-back transaction sends nothing; without one, the stand-in shows the message leaving anyway."),
            new(MessagingCheckIds.DeadLetter, "Repeated failure goes to the dead-letter queue", ["dead-letter", "dead letter", "dlq", "feilkø", "error queue"],
                "After the declared maximum attempts the message is in the dead-letter or error queue."),
            new(MessagingCheckIds.Retry, "Failure is retried per policy", ["retry", "retries", "nytt forsøk", "prøves på nytt"],
                "A failing handler is tried as many times as the declared policy says (the attempts are counted)."),
            new(MessagingCheckIds.Duplicate, "Duplicate delivery is handled", ["duplicate", "duplikat", "idempotent", "run twice", "kjøres to ganger"],
                "The same message delivered twice changes data once (durable inbox or a handler that reads first)."),
        ];

        public static (IReadOnlyList<MessagingReviewCheckName> Checks, IReadOnlyList<string> Unknown) Parse(string? value)
        {
            var checks = new List<MessagingReviewCheckName>();
            var unknown = new List<string>();
            foreach (var part in (value ?? "").Split([';', ',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var hit = Known.FirstOrDefault(k => string.Equals(k.Id, part, StringComparison.OrdinalIgnoreCase) || string.Equals(k.Label, part, StringComparison.OrdinalIgnoreCase)
                    || k.Aliases.Contains(part, StringComparer.OrdinalIgnoreCase));
                if (hit is null) unknown.Add(part);
                else if (!checks.Contains(hit)) checks.Add(hit);
            }
            return (checks, unknown);
        }

        public static IReadOnlyList<MessagingReviewCheckName> ChecksOf(TestCaseEdits edits) => Parse(TechnicalCaseTemplates.Value(edits, Key)).Checks;

        public static bool IsReviewChecked(TestCaseEdits edits) => ChecksOf(edits).Count > 0;

        public static bool PlanIsReviewChecked(TestPlanDraft plan) => plan.Cases.Any(c => ToolTestPlans.Active(c) && IsReviewChecked(c.Edits));

        /// <summary>
        /// The case's verdict from one stand-in run: Failed when any named check failed; Passed only when every named check passed; partly checked
        /// when some passed and others could not be checked (no policy declared, no handler); not checked when none could be checked.
        /// </summary>
        public static ReviewCaseVerdict Judge(IReadOnlyList<string> checkIds, MessagingCheckRun? run)
        {
            var names = Known.Where(k => checkIds.Contains(k.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            if (names.Count == 0) return new(ReviewCaseVerdictKind.NotChecked, "The case names no check of Messaging Review.", []);
            if (run is null) return new(ReviewCaseVerdictKind.NotChecked, "The stand-in checks have not run for this snapshot.", []);
            var lines = new List<ReviewCaseLine>();
            var judged = new List<(MessagingReviewCheckName Name, MessagingCheckResult Result, string Summary)>();
            foreach (var name in names)
            {
                var check = run.Checks.FirstOrDefault(c => string.Equals(c.Id, name.Id, StringComparison.OrdinalIgnoreCase));
                if (check is null) { judged.Add((name, MessagingCheckResult.NotChecked, "Not part of this run.")); continue; }
                judged.Add((name, check.Result, check.Summary));
                lines.AddRange(check.Lines.Select(l => new ReviewCaseLine($"{l.Target} ({l.Service})", name.Label, MessagingReviewText.Label(l.Result), l.Detail)));
            }
            var on = $" ({MessagingReviewText.StandInBasis.ToLowerInvariant()}, {run.ArchiveName})";
            var failed = judged.Where(j => j.Result == MessagingCheckResult.Failed).ToList();
            if (failed.Count > 0)
                return new(ReviewCaseVerdictKind.Failed, $"Failed{on}: {string.Join(" ", failed.Select(f => $"{f.Name.Label} — {f.Summary}"))}", lines);
            if (judged.All(j => j.Result == MessagingCheckResult.Passed))
                return new(ReviewCaseVerdictKind.Passed, $"Passed{on}: {string.Join(" ", judged.Select(j => $"{j.Name.Label} — {j.Summary}"))}", lines);
            var open = judged.Where(j => j.Result == MessagingCheckResult.NotChecked).Select(j => j.Name.Label).ToList();
            return judged.Any(j => j.Result == MessagingCheckResult.Passed)
                ? new(ReviewCaseVerdictKind.PartlyChecked, $"Partly checked{on}: not checked — {string.Join(", ", open)}. Not recorded.", lines)
                : new(ReviewCaseVerdictKind.NotChecked, $"Not checked{on}: {string.Join(", ", open)}.", lines);
        }
    }

    /// <summary>One case in Messaging Review's «Testplans» tab: the checks it names, its latest result in the plan's current round and what the
    /// stand-in run of the shown snapshot says for it now.</summary>
    public sealed record MessagingCheckedCaseView(string CaseId, string StableId, string Title, IReadOnlyList<string> Checks, IReadOnlyList<string> Unknown)
    {
        public ScenarioExecutionEvent? Recorded { get; init; }
        public ReviewCaseVerdict? Now { get; init; }
    }

    public sealed record MessagingCheckedPlanView(Guid PlanId, string PlanName, string? SeedKey, bool Archived, string? Kind, IReadOnlyList<MessagingCheckedCaseView> Cases);

    /// <summary>The project's plans with Messaging Review cases, judged against one snapshot's stand-in run.</summary>
    public sealed record MessagingTestplansView(IReadOnlyList<MessagingCheckedPlanView> Plans, Guid? SnapshotId, string? Source, MessagingCheckRun? Run, bool SeedApplies, string? SeedNote);

    public sealed record MessagingRecordRequest(string? ProjectKey, string? EnvironmentId, Guid SnapshotId);
}

namespace BirkNext.MessagingReview
{
    /// <summary>
    /// SHARED CONTRACT for the «Story closure check» (Implementation Traceability): when a story changes a message handler, the messaging
    /// configuration, WolverineFx or the private messaging library, the story is not closed before «Meldinger røyktest» has run — with the latest
    /// stand-in result. Pure: the closure check passes the story's changed files and packages; nothing here reads the closure's own data.
    /// </summary>
    public sealed record MessagingClosureAdvice(bool Applies, string PlanName, string Href, IReadOnlyList<string> Reasons, string? LatestResult, MessagingCheckResult? LatestOutcome);

    public static class MessagingClosureHook
    {
        public const string Href = "/messaging-review?view=testplans";

        /// <param name="changedFiles">Repository paths the story changed.</param>
        /// <param name="changedPackages">Package ids whose version or reference the story changed.</param>
        /// <param name="review">The latest Messaging Review of the application (null = not reviewed yet: only package rules apply).</param>
        /// <param name="latest">The latest stand-in run (null = not run).</param>
        public static MessagingClosureAdvice Evaluate(IEnumerable<string>? changedFiles, IEnumerable<string>? changedPackages, MessagingReviewResult? review, MessagingCheckRun? latest)
        {
            var reasons = new List<string>();
            var files = (changedFiles ?? []).Select(f => f.Replace('\\', '/').TrimStart('/')).Where(f => f.Length > 0).ToList();
            var packages = (changedPackages ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
            static bool Same(string a, string b) => a.EndsWith(b, StringComparison.OrdinalIgnoreCase) || b.EndsWith(a, StringComparison.OrdinalIgnoreCase);
            foreach (var h in review?.Handlers ?? [])
                if (files.Any(f => Same(f, h.Evidence.File))) reasons.Add($"changes the handler {h.Name} ({h.Evidence.Short})");
            foreach (var e in review?.Endpoints ?? [])
                if (files.Any(f => Same(f, e.Evidence.File)) && !reasons.Any(r => r.Contains(e.Evidence.Short, StringComparison.Ordinal)))
                    reasons.Add($"changes the messaging configuration ({e.Evidence.Short})");
            foreach (var p in packages)
            {
                if (p.StartsWith("WolverineFx", StringComparison.OrdinalIgnoreCase)) reasons.Add($"changes the package {p}");
                else if ((review?.WrapperPackages ?? []).Contains(p, StringComparer.OrdinalIgnoreCase)) reasons.Add($"changes {p}, the messaging library the services register through");
            }
            var latestText = latest is null ? null : $"{latest.Summary} — {latest.ArchiveName}, {latest.RanAt.UtcDateTime:yyyy-MM-dd HH:mm} UTC";
            var outcome = latest is null ? (MessagingCheckResult?)null
                : latest.Failed > 0 ? MessagingCheckResult.Failed : latest.Passed > 0 ? MessagingCheckResult.Passed : MessagingCheckResult.NotChecked;
            return new(reasons.Count > 0, BirkNext.TestPlanning.MessagingReviewCaseChecks.PlanName, Href, reasons.Distinct().ToList(), latestText, outcome);
        }
    }
}
