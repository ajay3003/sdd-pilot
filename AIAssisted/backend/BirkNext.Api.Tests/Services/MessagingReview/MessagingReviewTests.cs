using System.IO.Compression;
using System.Text;
using System.Text.Json;
using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.MessagingReview;
using BirkNext.Api.Services.TestPlanning;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using BirkNext.TestPlanning;
using FluentAssertions;
using Xunit;
using F = BirkNext.Api.Tests.Services.MessagingReview.MessagingReviewFixture;

namespace BirkNext.Api.Tests.Services.MessagingReview;

/// <summary>
/// Messaging Review (2026-12-14): detection, policy parsing (fluent, attributes, a handler's Configure), the message map, the outbox, the broker
/// match against Terraform (production and unknown environments hidden), the findings, changes between imports, the deterministic stand-in
/// harness, the seeded «Meldinger røyktest» definition, the closure hook and the resilience facts. Synthetic sources only.
/// </summary>
public sealed class MessagingReviewTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static IqrSourceSnapshot Snapshot(MessagingSourceEvidence evidence, bool terraform = true, string archive = "shop.zip") => new()
    {
        Archive = new SourceArchive(archive, new string('a', 64), 10, archive), AnalyzedAt = At, MessagingEvidence = evidence,
        EvidenceDomains = terraform ? F.Terraform() : null,
    };

    private static MessagingReviewResult Review(bool terraform = true) => MessagingReviewBuilder.Build(Snapshot(MessagingSourceAnalyzer.Analyze(F.Shop()), terraform));

    private static MessagingHandlerReview Handler(MessagingReviewResult r, string name) => r.Handlers.Single(h => h.Name == name);

    // ── Detection ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Wolverine_over_Azure_Service_Bus_is_detected_and_reviewed_per_service()
    {
        var evidence = MessagingSourceAnalyzer.Analyze(F.Shop());

        evidence.AnalyzerVersion.Should().Be(MessagingSourceAnalyzer.Version);
        evidence.Frameworks.Should().ContainSingle().Which.Should().Match<MessagingFrameworkFact>(f => f.Kind == MessagingFrameworkKind.Wolverine && f.Support == MessagingFrameworkSupport.Reviewed);
        evidence.Broker.Should().Be("Azure Service Bus");
        evidence.Services.Select(s => s.Service).Should().BeEquivalentTo("OrderService", "BillingService");
        MessagingReviewText.Title(evidence.Frameworks, evidence.Broker).Should().Be("Wolverine + Azure Service Bus");
    }

    [Theory]
    [InlineData("MassTransit", MessagingFrameworkKind.MassTransit)]
    [InlineData("NServiceBus", MessagingFrameworkKind.NServiceBus)]
    [InlineData("Microsoft.Azure.Functions.Worker.Extensions.ServiceBus", MessagingFrameworkKind.AzureFunctionsServiceBus)]
    public void Other_frameworks_are_detected_not_reviewed(string package, MessagingFrameworkKind kind)
    {
        var evidence = MessagingSourceAnalyzer.Analyze([new("App/src/App.Api/App.Api.csproj", F.Csproj(package)), new("App/src/App.Api/Program.cs", "var x = 1;")]);

        evidence.Frameworks.Should().ContainSingle().Which.Should().Match<MessagingFrameworkFact>(f => f.Kind == kind && f.Support == MessagingFrameworkSupport.DetectedNotReviewed);
        var review = MessagingReviewBuilder.Build(Snapshot(evidence, terraform: false));
        review.State.Should().Be(MessagingReviewText.NotReviewed);
        review.Findings.Should().ContainSingle(f => f.Kind == MessagingFindingKind.DetectedNotReviewed).Which.Title.Should().Contain(MessagingReviewText.DetectedNotReviewed);
    }

    [Fact]
    public void The_Service_Bus_SDK_used_directly_is_detected_not_reviewed()
    {
        var evidence = MessagingSourceAnalyzer.Analyze([new("App/src/App.Api/App.Api.csproj", F.Csproj("Azure.Messaging.ServiceBus")),
            new("App/src/App.Api/Program.cs", "using Azure.Messaging.ServiceBus;\nvar client = new ServiceBusClient(\"x\");\nvar sender = client.CreateSender(\"q\");")]);

        evidence.Frameworks.Should().ContainSingle().Which.Kind.Should().Be(MessagingFrameworkKind.AzureServiceBusSdk);
        evidence.Frameworks[0].Evidence.Should().NotBeEmpty().And.OnlyContain(e => e.File == "App/src/App.Api/Program.cs" && e.Line > 0);
    }

    [Fact]
    public void Source_without_messaging_says_so_and_an_old_snapshot_needs_reanalysis()
    {
        var none = MessagingReviewBuilder.Build(Snapshot(MessagingSourceAnalyzer.Analyze([new("App/App.csproj", F.Csproj("Serilog")), new("App/Program.cs", "var x = 1;")]), terraform: false));
        none.State.Should().Be(MessagingReviewText.NoMessaging);

        var old = MessagingReviewBuilder.Build(new IqrSourceSnapshot { Archive = new SourceArchive("old.zip", "f", 1, "old.zip"), AnalyzedAt = At });
        old.State.Should().Be(MessagingReviewText.NeedsReanalysis);
    }

    [Fact]
    public void Extract_reads_a_zip_and_never_throws_on_garbage()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            foreach (var f in F.Shop())
            {
                using var w = new StreamWriter(zip.CreateEntry("shop/" + f.Path).Open(), Encoding.UTF8);
                w.Write(f.Content);
            }
        MessagingSourceAnalyzer.Extract("shop.zip", stream.ToArray())!.Services.Should().HaveCount(2);
        MessagingSourceAnalyzer.Extract("broken.zip", [1, 2, 3])!.Limitations.Should().NotBeEmpty();
    }

    // ── Policies ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_fluent_service_policy_applies_to_handlers_without_their_own()
    {
        var policy = Handler(Review(), "PaymentReceivedHandler.Handle").Policy;

        policy.Configured.Should().BeTrue();
        policy.Basis.Should().Be("service");
        policy.MaxAttempts.Should().Be(3, "RetryWithCooldown(100ms, 1s) = two retries after the first attempt");
        policy.Cooldowns.Should().Equal("100ms", "1s");
        policy.AfterFailures.Should().Be(MessagingReviewText.DeadLetterQueue);
        policy.Rules.Single().Evidence.Display.Should().StartWith(F.ShopFile("order-program") + ":");
    }

    [Fact]
    public void Attribute_policies_are_read_with_file_and_line()
    {
        var policy = Handler(Review(), "OrderPlacedAuditHandler.Handle").Policy;

        policy.Basis.Should().Be("handler");
        policy.MaxAttempts.Should().Be(3, "[ScheduleRetry(typeof(IOException), 5, 30)] = two scheduled retries");
        policy.AfterFailures.Should().Be(MessagingReviewText.DeadLetterQueue, "[MoveToErrorQueueOn] dead-letters");
        policy.Rules.Should().OnlyContain(r => r.Source == "attribute" && r.Evidence.File == F.ShopFile("order-handlers") && r.Evidence.Line > 0);
    }

    [Fact]
    public void A_handlers_own_Configure_method_is_read()
    {
        var policy = Handler(Review(), "StockReservedHandler.Handle").Policy;

        policy.Basis.Should().Be("handler");
        policy.Rules.Should().ContainSingle(r => r.Source == "Configure").Which.MaxAttempts.Should().Be(4, "RetryTimes(3)");
        policy.AfterFailures.Should().Be(MessagingReviewText.DefaultPolicy, "the rule does not say where the message goes last");
    }

    [Fact]
    public void A_handler_without_any_policy_gets_the_default_policy_text_never_a_guess()
    {
        var handler = Handler(Review(), "InvoiceCreatedHandler.Handle");

        handler.Policy.Configured.Should().BeFalse();
        handler.Service.Should().Be("BillingService");
    }

    [Fact]
    public void Effective_policy_order_is_handler_then_endpoint_then_service()
    {
        MessagingPolicyRule R(string scope, int max) => new() { Scope = scope, ExceptionType = "Exception", MaxAttempts = max, Source = "fluent", Evidence = new("x.cs", 1) };

        MessagingReviewBuilder.Effective([R("handler", 2)], [R("endpoint", 5)], [R("service", 9)]).MaxAttempts.Should().Be(2);
        MessagingReviewBuilder.Effective([], [R("endpoint", 5)], [R("service", 9)]).Basis.Should().Be("endpoint");
        MessagingReviewBuilder.Effective([], [], []).Configured.Should().BeFalse();
    }

    // ── Message map, routes, outbox ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_message_map_joins_senders_routes_and_handlers()
    {
        var review = Review();

        var ship = review.Messages.Single(m => m.MessageType == "ShipOrder");
        ship.Senders.Should().ContainSingle(s => s.Name == "PaymentReceivedHandler.Handle");
        ship.Endpoints.Should().ContainSingle().Which.Should().Contain("shipping-orders");
        var placed = review.Messages.Single(m => m.MessageType == "OrderPlaced");
        placed.Handlers.Should().ContainSingle(h => h.Name == "OrderPlacedAuditHandler.Handle");
        placed.Endpoints.Should().HaveCount(2, "published to the topic and received from the subscription");
    }

    [Fact]
    public void Queue_names_are_resolved_from_literals_and_appsettings_and_a_computed_name_says_so()
    {
        var endpoints = Review().Endpoints;

        endpoints.Single(e => e.EntityName == "shipping-orders").Direction.Should().Be(MessagingDirection.Send);
        var evidence = MessagingSourceAnalyzer.Analyze(F.Shop());
        evidence.Services.SelectMany(s => s.Endpoints).Single(e => e.Name == "shipping-orders").NameSource.Should().Contain("appsettings.json");
        evidence.Services.SelectMany(s => s.Endpoints).Should().Contain(e => e.Name == null && e.MessageType == "StockReserved");
        endpoints.Single(e => e.EntityName == "payments").Concurrency.Should().Be("Sequential");
    }

    [Fact]
    public void Outbox_is_transactional_with_a_message_store_and_auto_transactions_and_missing_outside_a_handler()
    {
        var review = Review();

        Handler(review, "PaymentReceivedHandler.Handle").Outbox.Should().Be("Transactional outbox");
        review.Durability["OrderService"].MessageStore.Should().Be("SQL Server");
        review.SendSites.Single(s => s.Name == "InvoiceController.Post").Should().Match<MessagingSendSite>(s => s.ChangesDatabase && !s.Transactional);
    }

    // ── Findings ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_findings_name_what_a_developer_should_look_at_with_file_and_line()
    {
        var findings = Review().Findings;

        findings.Should().Contain(f => f.Kind == MessagingFindingKind.NoErrorPolicy && f.Subject == "InvoiceCreatedHandler.Handle" && f.Detail.Contains(MessagingReviewText.DefaultPolicy));
        findings.Should().Contain(f => f.Kind == MessagingFindingKind.SendWithoutOutbox && f.Subject == "InvoiceController.Post" && f.Severity == MessagingFindingSeverity.High);
        findings.Should().Contain(f => f.Kind == MessagingFindingKind.NotIdempotent && f.Subject == "OrderPlacedAuditHandler.Handle" && f.Detail.Contains(MessagingReviewText.CheckRunTwice));
        findings.Should().NotContain(f => f.Kind == MessagingFindingKind.NotIdempotent && f.Subject == "PaymentReceivedHandler.Handle", "it reads first (FindAsync)");
        findings.Should().Contain(f => f.Kind == MessagingFindingKind.NoDeadLetter && f.Subject.Contains("billing-commands"));
        findings.Should().Contain(f => f.Kind == MessagingFindingKind.UnboundedRetry && f.Subject == "BillingService");
        findings.Should().OnlyContain(f => f.Evidence.Count > 0 && f.Evidence.All(e => e.File.Length > 0));
        findings.Select(f => f.Id).Should().OnlyHaveUniqueItems();
    }

    // ── Broker match ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Queues_and_topics_are_matched_with_Terraform_per_environment_and_production_is_never_shown()
    {
        var broker = Review().BrokerMatch;

        broker.TerraformAvailable.Should().BeTrue();
        broker.Environments.Should().Equal("TT02", "QA");
        broker.ProductionHidden.Should().Be(1);
        broker.UnknownEnvironmentHidden.Should().Be(1, "«sandbox» is not an environment BirkNext recognises");
        broker.Note.Should().Contain(MessagingReviewText.ProductionHidden);
        broker.Rows.SelectMany(r => r.Environments).Select(c => c.Environment).Distinct().Should().BeEquivalentTo("TT02", "QA");
        JsonSerializer.Serialize(broker.Rows).Should().NotContainEquivalentOf("prod").And.NotContain("reconcile").And.NotContain("sandbox");

        State(broker, "payments").Should().Be(BrokerMatchState.Matches);
        State(broker, "order-events").Should().Be(BrokerMatchState.Matches);
        broker.Rows.Single(r => r.Type == MessagingEndpointType.Subscription).State.Should().Be(BrokerMatchState.Matches, "the subscription's topic is the declared topic");
        State(broker, "shipping-orders").Should().Be(BrokerMatchState.InCodeNotInTerraform);
        var invoices = broker.Rows.Single(r => r.Entity.Contains("invoices"));
        invoices.State.Should().Be(BrokerMatchState.InCodeNotInTerraform);
        invoices.Environments.Single(c => c.Environment == "QA").State.Should().Be(BrokerMatchState.Matches);
        invoices.Environments.Single(c => c.Environment == "TT02").State.Should().Be(BrokerMatchState.InCodeNotInTerraform);
        State(broker, "legacy-export").Should().Be(BrokerMatchState.InTerraformNotInCode);
        broker.Rows.Should().Contain(r => r.State == BrokerMatchState.Computed);
    }

    private static BrokerMatchState State(BrokerMatchReview broker, string entity) => broker.Rows.Single(r => r.Entity.Contains(entity) && r.Type != MessagingEndpointType.Subscription).State;

    [Fact]
    public void Without_Terraform_the_match_says_it_cannot_compare()
    {
        var broker = Review(terraform: false).BrokerMatch;
        broker.TerraformAvailable.Should().BeFalse();
        broker.Rows.Should().BeEmpty();
        broker.Note.Should().Contain("cannot be compared");
    }

    // ── Changes since the previous import ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Changes_between_two_imports_name_added_and_removed_handlers_and_changed_policies()
    {
        var before = Review();
        var files = F.Shop();
        var i = files.FindIndex(f => f.Path.EndsWith("Billing.cs", StringComparison.Ordinal));
        files[i] = files[i] with
        {
            Content = files[i].Content.Replace("public void Handle(InvoiceCreated message) { }", "", StringComparison.Ordinal)
                .Replace("[RequeueOn(typeof(HttpRequestException))]", "[RequeueOn(typeof(HttpRequestException), 4)]", StringComparison.Ordinal),
        };
        var after = MessagingReviewBuilder.Build(Snapshot(MessagingSourceAnalyzer.Analyze(files), archive: "shop-v2.zip"));

        var changes = MessagingReviewBuilder.Compare(before, after).Changes;
        changes.Should().Contain(c => c.Subject.Contains("InvoiceCreatedHandler"));
        changes.Should().Contain(c => c.Subject.Contains("ChargeCustomerHandler"));
        MessagingReviewBuilder.Compare(before, Review()).Changes.Should().BeEmpty("the same source has no changes");
    }

    // ── Stand-in harness ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_stand_in_runs_the_declared_policies_and_is_deterministic()
    {
        var review = Review();
        var run = MessagingStandInHarness.Run(review, At);

        run.Basis.Should().Be(MessagingReviewText.StandInBasis);
        run.Checks.Select(c => c.Id).Should().Equal(MessagingCheckIds.All);
        JsonSerializer.Serialize(MessagingStandInHarness.Run(review, At)).Should().Be(JsonSerializer.Serialize(run), "the same snapshot gives the same run");

        var retry = run.Checks.Single(c => c.Id == MessagingCheckIds.Retry);
        retry.Lines.Single(l => l.Target == "ChargeCustomerHandler.Handle").Should().Match<MessagingCheckLine>(l => l.Result == MessagingCheckResult.Failed && l.Attempts == MessagingStandInHarness.Cap);
        retry.Lines.Single(l => l.Target == "InvoiceCreatedHandler.Handle").Result.Should().Be(MessagingCheckResult.NotChecked, "no declared policy is never a pass");
        retry.Lines.Where(l => l.Result == MessagingCheckResult.Passed).Should().NotBeEmpty().And.OnlyContain(l => l.Attempts == l.ExpectedAttempts);

        var outbox = run.Checks.Single(c => c.Id == MessagingCheckIds.Outbox);
        outbox.Lines.Single(l => l.Target == "InvoiceController.Post").Result.Should().Be(MessagingCheckResult.Failed);
        outbox.Lines.Single(l => l.Target == "PaymentReceivedHandler.Handle").Result.Should().Be(MessagingCheckResult.Passed);

        run.Checks.Single(c => c.Id == MessagingCheckIds.Duplicate).Lines.Single(l => l.Target == "OrderPlacedAuditHandler.Handle").Result.Should().Be(MessagingCheckResult.Failed);
        run.Checks.Single(c => c.Id == MessagingCheckIds.DeadLetter).Result.Should().Be(MessagingCheckResult.Failed, "billing-commands turns dead-lettering off and ChargeCustomer never ends");
        run.Checks.SelectMany(c => c.Lines).Where(l => l.Lifecycle.Count > 0).Should().NotBeEmpty();
    }

    [Fact]
    public void Nothing_reviewed_checks_nothing()
    {
        var run = MessagingStandInHarness.Run(MessagingReviewBuilder.Build(new IqrSourceSnapshot { Archive = new("old.zip", "f", 1, "old.zip"), AnalyzedAt = At }), At);
        run.Checks.Should().OnlyContain(c => c.Result == MessagingCheckResult.NotChecked);
        run.Passed.Should().Be(0);
    }

    [Fact]
    public void A_case_is_judged_only_on_the_checks_it_names()
    {
        var run = MessagingStandInHarness.Run(Review(), At);
        MessagingReviewCaseChecks.Judge([MessagingCheckIds.Outbox], run).Kind.Should().Be(ReviewCaseVerdictKind.Failed);
        MessagingReviewCaseChecks.Judge([MessagingCheckIds.Delivery], null).Kind.Should().NotBe(ReviewCaseVerdictKind.Passed, "not run is never passed");
        MessagingReviewCaseChecks.Parse("Delivery; Outbox; nonsense").Unknown.Should().ContainSingle().Which.Should().Be("nonsense");
    }

    // ── «Meldinger røyktest» ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_seeded_plan_is_valid_editable_and_keyed_per_application()
    {
        var plan = MessagingTestPlans.Definition("shop");

        plan.Key.Should().Be("meldinger-royktest:shop");
        plan.PlanName.Should().Be("Meldinger røyktest");
        plan.Protected.Should().BeFalse("a seeded plan is the testers' to change");
        plan.Tools.Should().Equal(CaseTools.MessagingReview);
        plan.Cases.Select(c => c.Id).Should().OnlyHaveUniqueItems().And.HaveCount(8);
        MessagingTestPlans.ByKey("meldinger-royktest:shop")!.Key.Should().Be(plan.Key);
        MessagingTestPlans.ByKey("m2lb-common-renovate").Should().BeNull();
        MessagingTestPlans.Applies(MessagingSourceAnalyzer.Analyze(F.Shop())).Should().BeTrue();
        MessagingTestPlans.Applies(MessagingSourceAnalyzer.Analyze([new("App/App.csproj", F.Csproj("MassTransit"))])).Should().BeFalse("detected, not reviewed seeds nothing");
        MessagingTestPlans.Applies(null).Should().BeFalse();
    }

    // ── Facts for other tools ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_closure_hook_advises_the_smoke_test_when_a_story_changes_a_handler_or_Wolverine()
    {
        var review = Review();
        var latest = MessagingStandInHarness.Run(review, At);

        var advice = MessagingClosureHook.Evaluate([F.ShopFile("billing")], [], review, latest);
        advice.Applies.Should().BeTrue();
        advice.PlanName.Should().Be("Meldinger røyktest");
        advice.LatestOutcome.Should().Be(MessagingCheckResult.Failed);
        MessagingClosureHook.Evaluate([], ["WolverineFx.AzureServiceBus"], null, null).Applies.Should().BeTrue();
        MessagingClosureHook.Evaluate(["docs/readme.md"], ["Serilog"], review, latest).Applies.Should().BeFalse();
    }

    [Fact]
    public void Resilience_facts_are_declared_per_listener_and_empty_without_a_review()
    {
        var facts = MessagingResilienceFacts.From(Review());

        facts.Basis.Should().Be(MessagingResilienceFactSet.DeclaredBasis);
        facts.Facts.Should().Contain(f => f.Service == "BillingService" && f.Unbounded);
        facts.Facts.Should().OnlyContain(f => f.Evidence.Count > 0);
        MessagingResilienceFacts.From(null).Facts.Should().BeEmpty();
    }
}
