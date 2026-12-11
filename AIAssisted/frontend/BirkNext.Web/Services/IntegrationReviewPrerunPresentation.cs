using BirkNext.Integrations;

namespace BirkNext.Web.Services;

/// <summary>
/// Pure projection of the backend's <see cref="IntegrationReviewReadiness"/> for the Integration Quality Review pre-run: what limits the
/// review, where to fix it, and what can be reviewed. Presentation only — domain readiness, headline and Run gate stay the backend's.
/// Corrective actions deep-link to Target Environment → Integration Catalog; the pre-run never hosts configuration of its own.
/// </summary>
public static class IntegrationReviewPrerunPresentation
{
    // ── Views ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    public const string ReviewView = "review";
    public const string SetupView = "setup-evidence";
    /// <summary>The former Test &amp; Verify view (2026-12-11): its active tests and providers are part of Setup &amp; evidence; the name redirects there.</summary>
    public const string TestView = "test-verify";
    public const string LegacyExtensionsView = "extensions";
    /// <summary>The former Overview view: its run landing is now the top of Review, so ?view=overview opens Review.</summary>
    public const string LegacyOverviewView = "overview";

    /// <summary>The default view: Review (the run landing before a run, the review areas below it).</summary>
    public const string DefaultView = ReviewView;

    /// <summary>The top-level views, in order: Review first, then each registered pack tab (<see cref="IntegrationReviewPackTabs"/>), shown only when
    /// its pack applies to the project (<see cref="ViewsFor"/>).</summary>
    public static IReadOnlyList<(string Key, string Label)> Views =>
        [(ReviewView, "Review"), (SetupView, "Setup & evidence"), .. IntegrationReviewPackTabs.All.Select(tab => (tab.Key, tab.Label))];

    /// <summary>The views shown: a pack tab only when its pack applies to the project or it is the open view.</summary>
    public static IReadOnlyList<(string Key, string Label)> ViewsFor(Func<IntegrationReviewPackTab, bool> applies, string currentView) =>
        [.. Views.Where(v => IntegrationReviewPackTabs.Find(v.Key) is not { } tab || v.Key == currentView || applies(tab))];

    /// <summary>One-line tooltips of the views.</summary>
    public static string ViewTip(string key) => key switch
    {
        ReviewView => "Run the read-only review and read what each review area can assess.",
        SetupView => "What the review uses, from its owners (Integration Catalog, Connected Systems), and the active tests and providers. Nothing is edited here.",
        _ => IntegrationReviewPackTabs.Find(key)?.Tip ?? "",
    };

    /// <summary>A requested ?view= as one of the views. Older names keep working: overview, setup and coverage → Review; integrations, evidence
    /// and the former Test &amp; Verify (test-verify, active-tests, extensions, test-configuration) → Setup &amp; evidence; a pack tab's key or
    /// older name → that tab. Anything else is Review.</summary>
    public static string ResolveView(string? requested) => requested?.Trim().ToLowerInvariant() switch
    {
        SetupView or "integrations" or "evidence" => SetupView,
        TestView or "active-tests" or LegacyExtensionsView or "test-configuration" => SetupView,
        var other when IntegrationReviewPackTabs.Find(other) is { } tab => tab.Key,
        _ => ReviewView,
    };

    public static string CapabilityLabel(IntegrationReviewCapability capability) => capability switch
    {
        IntegrationReviewCapability.EventStream => "Event Hub",
        IntegrationReviewCapability.MessageBroker => "Service Bus",
        IntegrationReviewCapability.HttpApi => "HTTP/API",
        _ => "Configuration only",
    };

    public const string FocusMappings = "mappings";
    public const string FocusRuntime = "runtime";
    public const string FocusContracts = "contracts";

    public static string Href(string? profileId, string focus) => IntegrationReviewPresentation.IntegrationsHref(profileId) + "&focus=" + focus;

    public const string CannotRun = "Not reviewable";
    public const string CanRunWithLimitations = "Partially reviewable";
    public const string ReadyToRun = "Reviewable";

    /// <summary>The one review state, from the backend's Run gate and headline — review-scoped (Reviewable, Partially reviewable, Not
    /// reviewable), never "Ready", which reads as runtime or execution readiness. The run is read-only whatever the state.</summary>
    public static string ReadinessLabel(IntegrationReviewReadiness readiness) =>
        !readiness.CanRun ? CannotRun : readiness.Headline == "Ready" ? ReadyToRun : CanRunWithLimitations;

    /// <summary>The Run button text, only offered when the review can run: always "Run review" — a read-only review, never active execution.</summary>
    public static string RunLabel(IntegrationReviewReadiness readiness) => "Run review";

    /// <summary>No enabled integration: the review has nothing to assess until Target Environment → Integration Catalog has one.</summary>
    public static bool NoEnabledIntegrations(IntegrationReviewReadiness readiness) => readiness.EnabledIntegrations == 0 && readiness.Subjects.Count == 0;

    /// <summary>
    /// Why nothing can be reviewed, as the actual condition: configured but all disabled; systems registered but no integration configured;
    /// nothing registered while imported source evidence exists (detection possible); or nothing at all. Missing runtime setup never claims that
    /// source evidence is missing.
    /// </summary>
    public static IqrEmptyState EmptyState(IntegrationReviewReadiness r, string? profileId)
    {
        var catalog = IntegrationReviewPresentation.IntegrationsHref(profileId);
        var systems = ExternalIntegrationPresentation.ExternalHref(profileId ?? "");
        // Integrations are discovered from the evidence; the catalog is one source among several, never a prerequisite.
        if (r.Candidates.Where(c => c.State == IntegrationCandidateState.NeedsConfirmation).ToList() is { Count: > 0 } unconfirmed)
            return new("needs-confirmation", $"{unconfirmed.Count} integration{(unconfirmed.Count == 1 ? " is" : "s are")} discovered, but not established yet.",
                "The evidence states one side of the flow or a weak relationship only. Import or bind the missing source so Integration Topology can resolve it — or define it in the Integration Catalog.",
                "Open Integration Topology", IntegrationReviewDecisions.TopologyHref);
        if (r.ConfiguredIntegrations > 0)
            return new("disabled", $"{r.ConfiguredIntegrations} integration{(r.ConfiguredIntegrations == 1 ? " is" : "s are")} configured, but none is enabled.",
                "Integration Quality Review assesses enabled integrations only. Enable one in the Integration Catalog.", "Open Integration Catalog", catalog);
        if (r.AvailableSourceSnapshots.Count > 0)
            return new("detectable", "No integration is found in the imported evidence yet.",
                $"Imported source evidence is available ({r.AvailableSourceSnapshots.Count} snapshot{(r.AvailableSourceSnapshots.Count == 1 ? "" : "s")}), but Integration Topology establishes no producer → consumer flow from it. Register the systems this environment talks to, or import the other side's source.",
                "Open Connected Systems", systems);
        return new("nothing", "No integration evidence for this environment.",
            "Import the project's source or register Connected Systems; integrations are then discovered from that evidence — nothing has to be defined by hand.", "Open Connected Systems", systems);
    }

    public static string ReadinessTone(IntegrationReviewReadiness readiness) =>
        !readiness.CanRun ? "blocked" : readiness.Headline == "Ready" ? "ready" : "limited";

    /// <summary>Domains the backend marks anything but Not assessable (Ready, Available or Limited).</summary>
    public static int AssessableDomains(IntegrationReviewReadiness readiness) => readiness.Domains.Count(d => d.Readiness != IntegrationDomainReadiness.NotAssessable);

    /// <summary>Mappings without explicit confirmation: suggested plus unassigned/unconfirmed. Evidence strength never reduces this count.</summary>
    public static int UnconfirmedMappings(IntegrationReviewReadiness readiness) => readiness.Systems.Sum(s => s.ConsumersSuggested + s.ConsumersNeedingConfirmation);

    public static string Consumers(IntegrationSystemScope system) =>
        $"{system.ConsumersConfirmed} confirmed · {system.ConsumersSuggested} suggested · {system.ConsumersNeedingConfirmation} unconfirmed";

    public static string ConsumerGroups(IntegrationSystemScope system)
    {
        static string Topics(int n) => $"{n} topic{(n == 1 ? "" : "s")}";
        var parts = new List<string>();
        if (system.ConsumerGroupsAssumed > 0) parts.Add($"Expected {system.ExpectedConsumerGroup} for {Topics(system.ConsumerGroupsAssumed)} (configured assumption · Mapping: Needs confirmation)");
        if (system.ConsumerGroupsUnknown > 0) parts.Add($"Not configured for {Topics(system.ConsumerGroupsUnknown)}");
        return parts.Count == 0 ? "Configured for all topics" : string.Join("; ", parts);
    }

    public static string Contracts(IntegrationSystemScope system) =>
        system.ContractsConfigured == 0 ? "Not configured" : $"{system.ContractsConfigured} of {system.Topics} configured";

    // ── Runtime evidence ────────────────────────────────────────────────────────────────────────────────────────────────

    public sealed record RuntimeSource(string Name, string? Platform, IntegrationEvidenceState State, string Reason, DateTimeOffset CapturedAt);

    public static string SourceName(IntegrationEvidenceSource source) => source switch
    {
        IntegrationEvidenceSource.AzureMetadata => "Event Hub metadata",
        IntegrationEvidenceSource.AzureResourceManager => "Consumer groups",
        IntegrationEvidenceSource.CheckpointStore => "Checkpoints",
        IntegrationEvidenceSource.ApplicationInsights => "Application Insights",
        var other => IntegrationReviewLabels.Source(other),
    };

    public static IReadOnlyList<RuntimeSource> RuntimeSources(IntegrationReviewReadiness readiness)
    {
        var platforms = readiness.Systems.Select(s => s.PlatformName).Where(p => p is not null).Distinct().Count();
        return readiness.EvidenceAdapters.Select(a =>
        {
            // The backend labels each adapter "<adapter> · <platform>"; the platform is only worth repeating when there are several.
            var at = a.Adapter.LastIndexOf(" · ", StringComparison.Ordinal);
            var platform = platforms > 1 && at >= 0 ? a.Adapter[(at + 3)..] : null;
            return new RuntimeSource(SourceName(a.Source), platform, a.State, a.Reason, a.CapturedAt);
        }).ToList();
    }

    public static (int Available, int Total) RuntimeAvailability(IntegrationReviewReadiness readiness) =>
        (readiness.EvidenceAdapters.Count(a => a.State == IntegrationEvidenceState.Available), readiness.EvidenceAdapters.Count);

    /// <summary>The one reason shared by every unavailable source (typically the instance-level Azure gate), so it is stated once, not per source.</summary>
    public static string? CommonUnavailableReason(IntegrationReviewReadiness readiness)
    {
        var reasons = readiness.EvidenceAdapters.Where(a => a.State != IntegrationEvidenceState.Available).Select(a => a.Reason).Distinct().ToList();
        return reasons.Count == 1 ? reasons[0] : null;
    }

    /// <summary>Sources are configured but this instance does not call Azure: an instance setting, never an integration misconfiguration.</summary>
    public static bool AzureRuntimeOff(IntegrationReviewReadiness readiness) => !readiness.AzureRuntimeEnabled && readiness.RuntimeSourcesConfigured > 0;

    /// <summary>"Runtime evidence sources: Configured (4 of 4) · Azure runtime: Not configured".</summary>
    public static string AzureRuntimeLine(IntegrationReviewReadiness readiness) =>
        "Runtime evidence sources: " + (readiness.RuntimeSourcesConfigured == 0 ? "Not configured"
            : readiness.RuntimeSourcesConfigured == readiness.RuntimeSourcesTotal ? $"Configured ({readiness.RuntimeSourcesConfigured} of {readiness.RuntimeSourcesTotal})"
            : $"Partially configured ({readiness.RuntimeSourcesConfigured} of {readiness.RuntimeSourcesTotal})")
        + $" · Azure runtime: {(readiness.AzureRuntimeEnabled ? "Enabled" : "Not configured")}";

    // ── Needs attention ─────────────────────────────────────────────────────────────────────────────────────────────────

    public sealed record AttentionItem(string Key, string Label, string Value, string? ActionLabel, string? ActionHref);

    /// <summary>The few high-value limitations, each with the one place that fixes it. Only what currently limits the review is listed.</summary>
    public static IReadOnlyList<AttentionItem> NeedsAttention(IntegrationReviewReadiness readiness, string? profileId)
    {
        var items = new List<AttentionItem>();
        if (!readiness.CanRun) return items;
        var unconfirmed = UnconfirmedMappings(readiness);
        if (unconfirmed == 1)
            items.Add(new("mappings", "Consumer mapping", "Needs confirmation", "Confirm consumer mapping", Href(profileId, FocusMappings)));
        else if (unconfirmed > 1)
            items.Add(new("mappings", "Consumer mappings", $"{unconfirmed} need confirmation", "Review mappings", Href(profileId, FocusMappings)));
        var (available, total) = RuntimeAvailability(readiness);
        if (total > 0 && available < total)
            items.Add(AzureRuntimeOff(readiness)
                ? new("runtime", "Runtime evidence", $"Sources configured ({readiness.RuntimeSourcesConfigured} of {readiness.RuntimeSourcesTotal}) · Azure runtime not enabled for this instance", "View runtime evidence", Href(profileId, FocusRuntime))
                : new("runtime", "Runtime evidence", $"{available} of {total} available", "Configure runtime evidence", Href(profileId, FocusRuntime)));
        // An integration whose test pack knows its reference or source contract has contract evidence: it is never "Not configured".
        var covered = readiness.Subjects.Count(s => HasContractEvidence(s.Facts));
        var topics = readiness.Systems.Sum(s => s.Topics) - covered;
        var contracts = readiness.Systems.Sum(s => s.ContractsConfigured);
        if (topics > 0 && contracts < topics)
            items.Add(new("contracts", "Contracts", contracts == 0 ? "Not configured" : $"{contracts} of {topics} topics", "Manage contracts", Href(profileId, FocusContracts)));
        var groups = readiness.Systems.Where(s => s.Kind == IntegrationKind.EventHub).Sum(s => s.ConsumerGroupsUnknown);
        var assumed = readiness.Systems.Where(s => s.Kind == IntegrationKind.EventHub).Sum(s => s.ConsumerGroupsAssumed);
        if (groups > 0 || assumed > 0)
            items.Add(new("groups", "Consumer groups", string.Join("; ", new[]
            {
                assumed > 0 ? $"{readiness.Systems.First(s => s.ConsumerGroupsAssumed > 0).ExpectedConsumerGroup} assumed for {assumed} topic{(assumed == 1 ? "" : "s")} — needs confirmation" : null,
                groups > 0 ? $"Not configured for {groups} topic{(groups == 1 ? "" : "s")}" : null,
            }.OfType<string>()), null, null));
        // Service Bus is its own transport: its runtime metadata and route consistency are separate limitations (never Event Hub sources).
        foreach (var serviceBus in readiness.ServiceBus)
        {
            if (serviceBus.RoutesMismatched > 0)
                items.Add(new("servicebus-routes", "Service Bus routes", $"{serviceBus.RoutesMismatched} of {serviceBus.RoutesTotal} do not match the configured topology", "Review Service Bus", Href(profileId, ServiceBusPresentation.Focus)));
            if (serviceBus.RuntimeState != IntegrationEvidenceState.Available)
                items.Add(new("servicebus-runtime", "Service Bus runtime", IntegrationReviewLabels.EvidenceState(serviceBus.RuntimeState), "Configure Service Bus runtime evidence", Href(profileId, ServiceBusPresentation.Focus)));
        }
        return items;
    }

    // ── The integration under review (subject) ─────────────────────────────────────────────────────────────────────────

    public static bool HasContractEvidence(IntegrationReviewEvidenceFacts? facts) =>
        facts is not null && (facts.ContractReference.Count > 0 || facts.BoundArchive is not null || facts.SourceMatches > 0);

    /// <summary>The integration shown when the page opens: the selected one, else the first (a selector offers the others).</summary>
    public static IntegrationReviewSubject? Subject(IntegrationReviewReadiness readiness, string? selectedId) =>
        readiness.Subjects.FirstOrDefault(s => s.IntegrationId == selectedId) ?? readiness.Subjects.FirstOrDefault();

    /// <summary>"HTTP/API · Altinn → Meldingsutveksleren (MU)".</summary>
    public static string SubjectLine(IntegrationReviewSubject subject) =>
        IntegrationConfigurationRules.KindLabel(subject.Kind) + (subject.Producer is null && subject.Consumer is null ? "" : $" · {subject.Producer ?? "Producer not set"} → {subject.Consumer ?? "Consumer not set"}");

    public sealed record StateRow(string Key, string Label, string Value, string Tone);

    /// <summary>"Review scope: Skolenærvær – Altinn report intake · HTTP/API" — the plan below is for that integration only. The environment-wide
    /// review is an explicit choice and says so.</summary>
    public static string ReviewScope(IntegrationReviewReadiness readiness)
    {
        if (readiness.ScopeIntegrationId is { } id && readiness.Subjects.FirstOrDefault(s => s.IntegrationId == id) is { } subject)
            return $"Review scope: {subject.DisplayName} · {CapabilityLabel(subject.Capability)}. Only {CapabilityLabel(subject.Capability)} review areas apply; other integrations of this environment are not part of this plan.";
        var enabled = readiness.Subjects.Count;
        return $"Review scope: all {enabled} enabled integration{(enabled == 1 ? "" : "s")} (environment-wide review) · "
            + string.Join(" · ", readiness.Subjects.GroupBy(s => s.Capability).Select(g => $"{CapabilityLabel(g.Key)} ({g.Count()})")) + ". Each integration gets its own type's checks.";
    }

    /// <summary>Schema Studio on the exact consumer artifact with the pair (and the exact producer artifact as the comparison target); null when the
    /// consumer side is not an exact artifact — never a generic Schema Studio link that would open some other schema.</summary>
    public static string? SchemaStudioHref(BirkNext.ContractSchemaEvidence.ContractRelationshipReview pair, string environmentId)
    {
        if (pair.Consumer is not { } consumer) return null;
        var href = $"/schema-studio?snapshot={consumer.SnapshotId}&contract={Uri.EscapeDataString(consumer.Path)}&environment={Uri.EscapeDataString(environmentId)}&integration={Uri.EscapeDataString(pair.IntegrationId)}&from=iqr";
        return pair.Producer is { } producer && producer.Key != consumer.Key
            ? $"{href}&producerSnapshot={producer.SnapshotId}&producerContract={Uri.EscapeDataString(producer.Path)}" : href;
    }

    /// <summary>Bound ≠ resolved: whether the bound snapshot holds evidence that correlates with this integration.</summary>
    public static string CorrelationLabel(IntegrationSourceEvidenceScope? scope, bool bound) =>
        !bound ? "Not applicable — no source evidence is bound"
        : scope is null ? "Not assessed"
        : scope.EvidenceResolved ? $"Resolved through {string.Join("; ", scope.CorrelatedOn)}"
        : "Unresolved — source bound · integration-specific evidence not resolved";

    /// <summary>
    /// Separate states of one integration in the shared vocabulary: Configured (persisted by its owner), mapping, source evidence (Bound /
    /// Available · needs binding / Review required / Missing), contract/reference (Partial when reference or source evidence exists) and runtime
    /// evidence (Available only when a runtime source is). Active execution is a separate gate shown beside these, never one of them.
    /// </summary>
    public static IReadOnlyList<StateRow> SubjectStates(IntegrationReviewSubject subject, IntegrationReviewReadiness readiness, bool hasBinding)
    {
        var facts = subject.Facts;
        var source = facts?.SourceState is { } state ? ProjectImport.SourceSetupPresentation.StateLabel(state)
            : hasBinding ? "Bound" : readiness.AvailableSourceSnapshots.Count > 0 ? ProjectImport.SourceSetupPresentation.AvailableNeedsBinding : "Missing";
        var contract = HasContractEvidence(facts) ? "Partial" : "Not available";
        var (available, total) = RuntimeAvailability(readiness);
        var runtime = total == 0 ? "Not verified" : available == 0 ? "Not configured" : available < total ? "Partially available" : "Available";
        var configured = !string.IsNullOrWhiteSpace(subject.EndpointOrTopic);
        var confirmed = subject.MappingState == ConsumerMappingState.Confirmed;
        // A discovered integration's ends come from the evidence that established it; nothing waits for manual configuration.
        var discovered = subject.Origin == IntegrationRecordOrigin.Discovered;
        return
        [
            discovered ? new("configuration", "Origin", IntegrationReviewDecisions.OriginLabel(subject.Origin, subject.Sources), "ready")
                : new("configuration", "Configuration", configured ? "Configured" : "Needs configuration", configured ? "ready" : "attention"),
            discovered ? new("mapping", "Consumer", subject.Consumer is null ? "Not established" : "From evidence", subject.Consumer is null ? "attention" : "ready")
                : new("mapping", "Consumer mapping", confirmed ? "Confirmed" : "Needs confirmation", confirmed ? "ready" : "attention"),
            new("source", $"{facts?.SourceRole ?? "Source"} evidence", source, source == "Bound" ? "ready" : source == "Missing" ? "fail" : "attention"),
            new("contract", "Contract/reference", contract, contract == "Partial" ? "attention" : "muted"),
            new("runtime", "Runtime evidence", runtime, runtime == "Available" ? "ready" : "muted"),
        ];
    }

    public sealed record ContractBreakdown(IReadOnlyList<string> Available, IReadOnlyList<string> NotVerified);

    /// <summary>Contract/reference evidence of one integration, split into what is available (reference, source, schema candidate) and what is
    /// missing or not verified. Only items the facts support are listed; runtime contract validation is never claimed.</summary>
    public static ContractBreakdown Contract(IntegrationReviewSubject subject)
    {
        var facts = subject.Facts;
        var available = new List<string>();
        var notVerified = new List<string>();
        if (facts?.ContractReference.Count > 0)
            available.Add($"{facts.ReferenceTitle ?? "Test Pack reference"} (Test Pack reference): {string.Join(", ", facts.ContractReference.Select(f => $"{f.Label} {f.Value}"))}");
        if (facts?.BoundArchive is { } archive) available.Add($"{facts.SourceRole ?? "Source"} source contracts: {archive} (canonical binding)");
        else if (facts?.SourceMatches > 0) available.Add($"{facts.SourceRole ?? "Source"} source evidence available · needs binding");
        if (facts?.SchemaFiles.Count == 1) available.Add($"Schema candidate: {facts.SchemaFiles[0]}");
        else if (facts?.SchemaFiles.Count > 1) notVerified.Add($"Schema selection: {facts.SchemaFiles.Count} candidates — review required");
        if (facts is not null && facts.BoundArchive is null) notVerified.Add(facts.SourceMatches > 0 ? "Canonical source binding" : "Source evidence for the consumer");
        notVerified.Add("Runtime contract validation: not verified");
        return new(available, notVerified);
    }

    // ── Mapping evidence (session) ──────────────────────────────────────────────────────────────────────────────────────

    public sealed record MappingEvidenceSummary(int Unconfirmed, int Tested, int Strong, int Partial, int NoSupport, int NotTestable, int Error)
    {
        public int NotTested => Unconfirmed - Tested;
    }

    /// <summary>
    /// Session mapping checks for mappings that are still unconfirmed in the CURRENT catalog. A check of a mapping that was later confirmed
    /// (or deleted, or disabled) is no longer counted; Strong evidence stays "not confirmed". Null when nothing was tested.
    /// </summary>
    public static MappingEvidenceSummary? MappingEvidence(IntegrationCatalog? catalog, IReadOnlyDictionary<string, IntegrationMappingEvidenceCheck> checks)
    {
        if (catalog is null || checks.Count == 0) return null;
        var unconfirmed = catalog.Integrations.Where(i => i.Enabled && i.Consumer.MappingState != ConsumerMappingState.Confirmed).ToList();
        var tested = unconfirmed.Select(i => checks.TryGetValue(i.Id, out var c) ? c : null).Where(c => c is not null).Select(c => c!.OverallState).ToList();
        if (tested.Count == 0) return null;
        int Count(IntegrationMappingEvidenceState state) => tested.Count(s => s == state);
        return new(unconfirmed.Count, tested.Count, Count(IntegrationMappingEvidenceState.StrongEvidence), Count(IntegrationMappingEvidenceState.PartialEvidence),
            Count(IntegrationMappingEvidenceState.NoSupportingEvidence), Count(IntegrationMappingEvidenceState.NotTestable), Count(IntegrationMappingEvidenceState.Error));
    }

    // ── Domain actions ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The corrective action for a limited or not-assessable domain, when one exists in Integrations. Never changes the domain state.</summary>
    public static (string Label, string Href)? DomainAction(IntegrationDomainReadinessRow row, IntegrationReviewReadiness readiness, string? profileId)
    {
        if (row.Readiness is IntegrationDomainReadiness.Ready or IntegrationDomainReadiness.Available) return null;
        var (available, total) = RuntimeAvailability(readiness);
        var runtimeMissing = total > 0 && available < total;
        return row.Domain switch
        {
            IntegrationReviewDomain.Contract or IntegrationReviewDomain.DataQuality => ("Manage contracts", Href(profileId, FocusContracts)),
            IntegrationReviewDomain.Configuration => ("Open Integration Catalog", IntegrationReviewPresentation.IntegrationsHref(profileId)),
            IntegrationReviewDomain.Connectivity or IntegrationReviewDomain.MessageFlow or IntegrationReviewDomain.Reliability or IntegrationReviewDomain.ErrorHandling
                or IntegrationReviewDomain.Security or IntegrationReviewDomain.Observability or IntegrationReviewDomain.Performance when runtimeMissing
                => (AzureRuntimeOff(readiness) ? "View runtime evidence" : "Configure runtime evidence", Href(profileId, FocusRuntime)),
            _ => null,
        };
    }
}

/// <summary>The Integration Quality Review empty state: the actual condition, why, and the one action that changes it.</summary>
public sealed record IqrEmptyState(string Key, string Title, string Detail, string ActionLabel, string ActionHref);
