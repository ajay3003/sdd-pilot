using BirkNext.Api.Services.Resilience;
using BirkNext.Integrations;
using BirkNext.Resilience;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.Resilience;

/// <summary>
/// 2026-12-14 (Resilience overview): the overview built from the layers' facts — worst-case waits (and «can't compute»), the findings, readiness
/// (never greener than the details), the gateway stub and the messaging source without a snapshot, and production never shown.
/// </summary>
public sealed class ResilienceOverviewBuilderTests
{
    private static ResilienceFact Http(string service, string dependency, int? retries = null, double? attempt = null, double? total = null,
        double? client = null, ResilienceBackoff? backoff = null, string environment = "QA", bool post = false, bool idempotent = false,
        ResilienceCircuitBreaker? breaker = null, IReadOnlyList<ResilienceGap>? gaps = null) => new()
    {
        Layer = ResilienceLayer.Http,
        Service = service,
        Dependency = dependency,
        DependencyService = dependency,
        Mechanism = $"HttpClient «{dependency}Api»",
        Environment = environment,
        Retries = retries,
        AttemptTimeout = attempt is { } a ? TimeSpan.FromSeconds(a) : null,
        TotalTimeout = total is { } t ? TimeSpan.FromSeconds(t) : null,
        ClientTimeout = client is { } c ? TimeSpan.FromSeconds(c) : null,
        Backoff = backoff,
        Methods = post ? ["POST"] : [],
        IdempotencyKey = idempotent,
        CircuitBreaker = breaker,
        Gaps = gaps ?? [],
        Evidence = [new($"{service}/Program.cs", 10, "AddHttpClient")],
    };

    private static readonly ResilienceBackoff NoWait = new(ResilienceBackoffKind.Constant, TimeSpan.Zero);

    private static IReadOnlyList<ResilienceFactSet> Layers(params ResilienceFact[] http) =>
    [
        new GatewayResilienceFactSourceStub().Read(null),
        new(ResilienceLayer.Http, ResilienceSourceState.Reviewed, null, http, Environments: ["QA", "Default"]),
        new MessagingResilienceFactSource().Read(null),
    ];

    [Fact]
    public void The_worst_case_is_tries_times_the_timeout_per_try_plus_the_waits_cut_by_the_total_timeout()
    {
        ResilienceOverviewBuilder.Bound(Http("A", "B", retries: 2, attempt: 3, backoff: new(ResilienceBackoffKind.Constant, TimeSpan.FromSeconds(1))), null)
            .Value.Should().Be(TimeSpan.FromSeconds(3 * 3 + 2));
        ResilienceOverviewBuilder.Bound(Http("A", "B", retries: 2, attempt: 3, total: 5, backoff: NoWait), null).Value.Should().Be(TimeSpan.FromSeconds(5));
        ResilienceOverviewBuilder.Delays(new(ResilienceBackoffKind.Exponential, TimeSpan.FromMilliseconds(200)), 3).Should().Be(TimeSpan.FromMilliseconds(200 + 400 + 800));
    }

    [Fact]
    public void A_chain_computes_its_worst_case_when_every_hop_is_known()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(
            Http("OrderService", "PaymentService", retries: 1, attempt: 10, backoff: NoWait),
            Http("PaymentService", "BankService", retries: 0, attempt: 2)));

        var chain = overview.Chains.Should().ContainSingle(c => c.Title.Contains("OrderService") && c.Title.Contains("BankService")).Subject;
        chain.Steps.Select(s => s.Name).Should().ContainInOrder(ResilienceOverviewBuilder.Frontend, "OrderService", "PaymentService", "BankService");
        chain.WorstCase.Known.Should().BeFalse("the Proxy is not reviewed, so the whole wait is not known (never greener than the details)");
        chain.ServicePart!.Value.Should().Be(TimeSpan.FromSeconds(4), "PaymentService answers within 2 s, so each of OrderService's 2 tries takes at most 2 s");
        chain.Summary.Should().StartWith("Can't compute the whole wait").And.Contain("From OrderService on, the wait is at most 4 s");
        chain.Assumed.Should().BeTrue("Gateway Review is not available, so the entry points are assumed");
        chain.Steps.Should().Contain(s => s.State == ResilienceHopState.NotReviewed, "the Proxy is shown as not reviewed");
    }

    [Fact]
    public void With_a_reviewed_gateway_the_whole_wait_is_computed()
    {
        var gateway = Http("Proxy", "OrderService", retries: 0, attempt: 30) with { Layer = ResilienceLayer.Gateway };
        IReadOnlyList<ResilienceFactSet> sets =
        [
            new(ResilienceLayer.Gateway, ResilienceSourceState.Reviewed, null, [gateway]),
            new(ResilienceLayer.Http, ResilienceSourceState.Reviewed, null, [Http("OrderService", "PaymentService", retries: 1, attempt: 10, backoff: NoWait), Http("PaymentService", "BankService", retries: 0, attempt: 2)]),
            new MessagingResilienceFactSource().Read(null),
        ];
        var chain = ResilienceOverviewBuilder.Build(sets).Chains.Should().ContainSingle().Subject;
        chain.Assumed.Should().BeFalse();
        chain.WorstCase.Value.Should().Be(TimeSpan.FromSeconds(4), "the Proxy's 30 s are longer than OrderService's 2 × 2 s");
        chain.Summary.Should().StartWith("Worst case the user waits 4 s");
    }

    [Fact]
    public void A_chain_says_what_is_unknown_when_it_cannot_compute()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(
            Http("OrderService", "PaymentService", retries: 2, backoff: NoWait),
            Http("PaymentService", "BankService", gaps: [new(ResilienceAspect.AttemptTimeout, ResilienceText.StandardDefaults), new(ResilienceAspect.Retries, ResilienceText.StandardDefaults)])));

        var chain = overview.Chains.Single(c => c.Title.Contains("OrderService") && c.Title.Contains("BankService"));
        chain.WorstCase.Known.Should().BeFalse();
        chain.ServicePart!.Known.Should().BeFalse();
        chain.Summary.Should().StartWith("Can't compute:").And.Contain(ResilienceText.StandardDefaults);
    }

    [Fact]
    public void Retries_in_two_layers_of_one_path_are_a_retry_amplification_finding()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(
            Http("OrderService", "PaymentService", retries: 2, attempt: 30, backoff: NoWait),
            Http("PaymentService", "BankService", retries: 2, attempt: 2, backoff: NoWait)));

        var finding = overview.Findings.Should().ContainSingle(f => f.Kind == ResilienceFindingKind.RetryAmplification).Subject;
        finding.Title.Should().Contain("9 calls to BankService");
        finding.Warning.Should().BeTrue();
    }

    [Fact]
    public void An_inner_wait_longer_than_the_outer_timeout_is_a_timeout_order_finding()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(
            Http("OrderService", "PaymentService", retries: 0, attempt: 2),
            Http("PaymentService", "BankService", retries: 3, attempt: 5, backoff: NoWait)));

        overview.Findings.Should().Contain(f => f.Kind == ResilienceFindingKind.TimeoutOrder && f.Title.Contains("PaymentService may wait longer for BankService"));
    }

    [Fact]
    public void A_timeout_per_try_longer_than_the_total_is_a_timeout_order_finding()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(Http("OrderService", "PaymentService", retries: 1, attempt: 30, total: 10, backoff: NoWait)));
        overview.Findings.Should().Contain(f => f.Kind == ResilienceFindingKind.TimeoutOrder && f.Title.Contains("per try is longer"));
    }

    [Fact]
    public void No_timeout_retry_on_POST_and_fan_out_without_a_circuit_breaker_are_found()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(
            Http("OrderService", "StockService"),
            Http("OrderService", "PaymentService", retries: 2, attempt: 2, backoff: NoWait, post: true),
            Http("CartService", "PaymentService", retries: 2, attempt: 2, backoff: NoWait, post: true, idempotent: true),
            Http("RefundService", "PaymentService", retries: 0, attempt: 2, breaker: new(0.5, null, null, TimeSpan.FromSeconds(30), null))));

        overview.Findings.Should().Contain(f => f.Kind == ResilienceFindingKind.NoTimeout && f.Dependency == "StockService");
        overview.Findings.Should().Contain(f => f.Kind == ResilienceFindingKind.RetryOnPost && f.Service == "OrderService" && f.Warning);
        overview.Findings.Should().Contain(f => f.Kind == ResilienceFindingKind.RetryOnPost && f.Service == "CartService" && !f.Warning,
            "an Idempotency-Key makes a repeated POST recognisable");
        var fanOut = overview.Findings.Where(f => f.Kind == ResilienceFindingKind.CircuitBreakerFanOut).ToList();
        fanOut.Should().HaveCount(2).And.OnlyContain(f => !f.Warning && f.Title.StartsWith("Consider"));
        fanOut.Should().NotContain(f => f.Service == "RefundService", "RefundService already has a circuit breaker");
    }

    [Fact]
    public void Production_facts_and_environments_are_never_shown()
    {
        var sets = Layers(Http("OrderService", "PaymentService", retries: 1, attempt: 2, environment: "Production"), Http("OrderService", "PaymentService", retries: 1, attempt: 2));
        var overview = ResilienceOverviewBuilder.Build(sets, "Production");
        overview.Environment.Should().Be("QA");
        overview.Environments.Should().NotContain("Production");
        overview.Services.SelectMany(s => s.Dependencies).Should().OnlyContain(d => d.Fact.Environment == "QA");
    }

    [Fact]
    public void The_gateway_stub_says_the_review_is_not_available_and_the_messaging_source_never_counts_as_read_without_a_snapshot()
    {
        var gateway = new GatewayResilienceFactSourceStub().Read(null);
        gateway.Layer.Should().Be(ResilienceLayer.Gateway);
        gateway.Read.Should().BeFalse();
        gateway.Note.Should().Be("Not reviewed yet: Gateway Review not available.");
        gateway.Tool!.Available.Should().BeFalse();
        var messaging = new MessagingResilienceFactSource().Read(null);
        messaging.Layer.Should().Be(ResilienceLayer.Messaging);
        messaging.Read.Should().BeFalse();
        messaging.Note.Should().Be(MessagingResilienceFactSource.NoSnapshot);
        messaging.Facts.Should().BeEmpty();
        messaging.Tool!.Available.Should().BeTrue("Messaging Review exists; the page turns the link off only when it is hidden in Feature Visibility");
    }

    [Fact]
    public void The_HTTP_source_says_when_a_snapshot_was_analysed_before_resilience_was_read()
    {
        var source = new HttpResilienceFactSource();
        source.Read(new IqrSourceSnapshot()).State.Should().Be(ResilienceSourceState.NotAnalysed);
        source.Read(new IqrSourceSnapshot { HttpResilienceEvidence = new() }).State.Should().Be(ResilienceSourceState.NothingFound);
        var read = source.Read(new IqrSourceSnapshot
        {
            HttpResilienceEvidence = new() { Facts = [Http("A", "B", environment: "Production"), Http("A", "B")], Environments = ["QA", "Production"] },
        });
        read.State.Should().Be(ResilienceSourceState.Reviewed);
        read.Facts.Should().ContainSingle().Which.Environment.Should().Be("QA");
        read.Environments.Should().NotContain("Production");
    }

    [Fact]
    public void Readiness_is_never_ready_while_a_layer_is_not_reviewed_and_blocks_without_a_snapshot()
    {
        var overview = ResilienceOverviewBuilder.Build(Layers(Http("OrderService", "PaymentService", retries: 1, attempt: 2, backoff: NoWait)));
        // The shared engine: any Blocker → Not ready; any Limit → Ready with limits (BirkNext.Readiness is linked into both the API and the kit,
        // so the kinds are compared by name here).
        var kinds = ResilienceOverviewBuilder.Readiness(overview, snapshotSelected: true).Select(f => f.Kind.ToString()).ToList();
        kinds.Should().NotContain("Blocker").And.Contain("Limit", "Gateway and Messaging are not reviewed");

        ResilienceOverviewBuilder.Readiness(null, snapshotSelected: false).Select(f => f.Kind.ToString()).Should().Contain("Blocker");
    }

    [Fact]
    public void The_review_service_hides_production_even_when_an_adapter_returns_it()
    {
        var leaky = new LeakySource();
        var layers = ResilienceReviewService.Read(new IqrSourceSnapshot(), [leaky]);
        layers.Layers.Single().Facts.Should().ContainSingle().Which.Environment.Should().Be("QA");
        layers.Layers.Single().Environments.Should().NotContain("Production");
    }

    private sealed class LeakySource : IResilienceFactSource
    {
        public ResilienceLayer Layer => ResilienceLayer.Gateway;
        public ResilienceFactSet Read(IqrSourceSnapshot? snapshot) => new(ResilienceLayer.Gateway, ResilienceSourceState.Reviewed, null,
            [Http("Proxy", "OrderService", environment: "Production") with { Layer = ResilienceLayer.Gateway }, Http("Proxy", "OrderService") with { Layer = ResilienceLayer.Gateway }],
            Environments: ["QA", "Production"]);
    }
}
