using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.MessagingReview;
using BirkNext.Api.Services.Resilience;
using BirkNext.Integrations;
using BirkNext.MessagingReview;
using BirkNext.Resilience;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Xunit;
using F = BirkNext.Api.Tests.Services.MessagingReview.MessagingReviewFixture;

namespace BirkNext.Api.Tests.Services.Resilience;

/// <summary>
/// 2026-12-14: the Resilience overview's Messaging layer from Messaging Review (the synthetic shop of MessagingReviewFixture): a retry policy
/// becomes retries and cooldowns, dead-letter and requeue become what happens after the last try, the outbox is a note, a handler's own policy
/// wins over the service's, and production is never shown. Declared in source only; nothing is called.
/// </summary>
public sealed class MessagingResilienceFactSourceTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    private static IqrSourceSnapshot Snapshot(IReadOnlyList<SourceFile> files) => new()
    {
        Id = Guid.Parse("3e550000-0000-0000-0000-000000000001"),
        Archive = new SourceArchive("shop.zip", new string('a', 64), 10, "shop.zip"), AnalyzedAt = At,
        MessagingEvidence = MessagingSourceAnalyzer.Analyze(files),
    };

    private static ResilienceFactSet Read(IReadOnlyList<SourceFile>? files = null) => new MessagingResilienceFactSource().Read(Snapshot(files ?? F.Shop()));

    private static ResilienceFact Fact(ResilienceFactSet set, string service, string dependency) =>
        set.Facts.Single(f => f.Service == service && f.Dependency == dependency);

    [Fact]
    public void A_retry_policy_becomes_retries_with_its_cooldowns_and_file_and_line()
    {
        var set = Read();

        set.Layer.Should().Be(ResilienceLayer.Messaging);
        set.State.Should().Be(ResilienceSourceState.Reviewed);
        set.Read.Should().BeTrue();
        set.Tool.Should().Be(new ResilienceToolLink("Messaging Review", "messaging-review", true));
        set.Limitations.Should().Contain(MessagingResilienceFactSet.DeclaredBasis);
        var payments = Fact(set, "OrderService", "payments");
        payments.Layer.Should().Be(ResilienceLayer.Messaging);
        payments.Environment.Should().Be("*", "a declared policy is the same in every environment");
        payments.Mechanism.Should().Be("Wolverine listener on queue «payments»");
        payments.Retries.Should().Be(2, "RetryWithCooldown(100ms, 1s) = three tries: two retries");
        payments.Backoff.Should().Be(payments.Backoff! with { Kind = ResilienceBackoffKind.Explicit });
        payments.Backoff!.Delays.Should().Equal(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(1));
        payments.Evidence.Should().Contain(e => e.File == F.ShopFile("order-program") && e.Line > 0);
        set.Facts.Should().OnlyContain(f => f.Evidence.Count > 0);
    }

    [Fact]
    public void Dead_letter_and_requeue_say_what_happens_after_the_last_try()
    {
        var set = Read();

        var payments = Fact(set, "OrderService", "payments");
        payments.DeadLetter.Should().Be("the dead-letter queue");
        ResilienceText.Fallback(payments).Should().Be("the dead-letter queue");

        var billing = Fact(set, "BillingService", "billing-commands");
        billing.Retries.Should().BeNull();
        billing.GapReason(ResilienceAspect.Retries).Should().Be(MessagingResilienceFactSource.Unbounded, "[RequeueOn] retries without a limit");
        billing.Fallback.Should().Be("the message is put back on the queue");
        billing.DeadLetter.Should().BeNull();

        var invoices = Fact(set, "BillingService", "invoices");
        invoices.GapReason(ResilienceAspect.Fallback).Should().NotBeNull("nothing declares where a failing message goes: the default policy applies");
    }

    [Fact]
    public void The_outbox_is_a_note_on_senders_and_a_send_without_one_says_so()
    {
        var review = MessagingReviewBuilder.Build(Snapshot(F.Shop()));
        var declared = MessagingResilienceFacts.From(review).Facts;
        var set = MessagingResilienceFactSource.FromReview(review);

        var orderEvents = Fact(set, "OrderService", "order-events");
        var outbox = declared.Single(f => f.Service == "OrderService" && f.Endpoint == "order-events").Outbox;
        outbox.Should().NotBe("No outbox", "OrderService persists messages and applies transactions automatically");
        orderEvents.Notes.Should().Contain($"Outbox: {outbox}");
        orderEvents.Mechanism.Should().StartWith("Wolverine sender to topic");

        Fact(set, "BillingService", "invoices").Notes.Should().Contain("Outbox: No outbox");
        Fact(set, "OrderService", "payments").Notes.Should().NotContain(n => n.StartsWith("Outbox", StringComparison.Ordinal), "a listener has no outbox");
    }

    [Fact]
    public void A_handlers_own_policy_wins_over_the_service_policy()
    {
        var review = MessagingReviewBuilder.Build(Snapshot(F.Shop()));
        var handler = review.Handlers.Single(h => h.Name == "StockReservedHandler.Handle");
        var endpoint = review.Endpoints.Single(e => e.Id == handler.Endpoint);

        var stock = Fact(MessagingResilienceFactSource.FromReview(review), "OrderService", endpoint.Name);
        stock.Retries.Should().Be(3, "the handler's Configure method says RetryTimes(3); the service policy's two retries do not apply");
        stock.Evidence.Should().Contain(e => e.File == F.ShopFile("order-handlers"));
    }

    [Fact]
    public void Production_is_never_shown_and_the_layer_says_how_many_endpoints_were_left_out()
    {
        var files = F.Shop().Select(f => f.Path.EndsWith("OrderService.Api/Program.cs", StringComparison.Ordinal)
            ? f with { Content = f.Content.Replace("opts.ListenToAzureServiceBusQueue(\"payments\")",
                "opts.ListenToAzureServiceBusQueue(\"reconcile-prod\").DefaultIncomingMessage<OrderPlaced>();\n    opts.ListenToAzureServiceBusQueue(\"payments\")", StringComparison.Ordinal) }
            : f).ToList();
        var set = Read(files);

        set.Facts.Should().NotContain(f => f.Dependency.Contains("prod", StringComparison.OrdinalIgnoreCase) || f.Mechanism.Contains("prod", StringComparison.OrdinalIgnoreCase));
        set.Facts.Should().Contain(f => f.Dependency == "payments", "the other endpoints stay");
        set.Note.Should().Be(MessagingResilienceFactSource.HiddenNote(1));
        set.Limitations.Should().Contain(MessagingResilienceFactSource.HiddenNote(1));
        set.Facts.Should().OnlyContain(f => f.Environment == "*");

        var settings = new MessagingResilienceFact("OrderService", "orders", "Queue", "Listen", "Wolverine", 3, false, [], MessagingReviewText.DeadLetterQueue, "Not applicable",
            null, true, [new("OrderService/appsettings.Production.json", 4)]);
        MessagingResilienceFactSource.MayBeProduction(settings).Should().BeTrue("the name comes from a production settings file");
        MessagingResilienceFactSource.MayBeProduction(settings with { Evidence = [new("OrderService/Program.cs", 4)] }).Should().BeFalse();

        var result = ResilienceReviewService.Read(Snapshot(files), [new HttpResilienceFactSource(), new MessagingResilienceFactSource()]);
        var overview = ResilienceOverviewBuilder.Build(result.Layers, "Production");
        overview.Environment.Should().NotBe("Production");
        overview.Services.SelectMany(s => s.Dependencies).Should().NotContain(d => d.Fact.Dependency.Contains("prod", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_overview_shows_messaging_rows_with_a_plain_sentence_and_no_wait()
    {
        var overview = ResilienceOverviewBuilder.Build([new GatewayResilienceFactSourceStub().Read(null), new HttpResilienceFactSource().Read(null), Read()]);

        var payments = overview.Services.Single(s => s.Service == "OrderService").Dependencies.Single(d => d.Fact.Dependency == "payments");
        payments.Retries.Should().StartWith("2×");
        payments.Fallback.Should().Be("the dead-letter queue");
        payments.Summary.Should().Contain("retries 2×").And.Contain("then the message goes to the dead-letter queue").And.Contain("Nobody waits for a message");
        overview.Chains.Should().BeEmpty("messaging is not a request path");
        ResilienceOverviewBuilder.Readiness(overview, true).Should().Contain(f => f.Label == "Messaging layer read");
    }

    [Fact]
    public void Without_messaging_or_on_an_old_snapshot_the_layer_says_so()
    {
        var none = Read([new("Api/src/Api/Program.cs", "var app = WebApplication.Create(); app.Run();")]);
        none.State.Should().Be(ResilienceSourceState.NothingFound);
        none.Note.Should().Be(MessagingResilienceFactSource.NothingFound);
        none.Tool!.Available.Should().BeTrue();

        var old = new MessagingResilienceFactSource().Read(new IqrSourceSnapshot { Archive = new SourceArchive("old.zip", new string('b', 64), 1, "old.zip"), AnalyzedAt = At });
        old.State.Should().Be(ResilienceSourceState.NotAnalysed);
        old.Note.Should().Contain("Analyse the source again");
    }

    [Fact]
    public void The_review_is_shared_with_Messaging_Review_through_the_cache()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var snapshot = Snapshot(F.Shop());
        new MessagingResilienceFactSource(cache).Read(snapshot).Facts.Should().NotBeEmpty();
        cache.TryGetValue(MessagingReviewService.ReviewCacheKey(snapshot.Id, null), out MessagingReviewResult? cached).Should().BeTrue();
        cached!.SourceSnapshotId.Should().Be(snapshot.Id);
    }

    [Theory]
    [InlineData("100ms", 100)]
    [InlineData("2s", 2000)]
    [InlineData("1.5s", 1500)]
    [InlineData("5m", 300000)]
    public void Durations_as_Messaging_Review_writes_them_are_read(string text, double ms) =>
        MessagingResilienceFactSource.Duration(text).Should().Be(TimeSpan.FromMilliseconds(ms));

    [Fact]
    public void A_duration_that_is_not_fixed_is_a_gap_never_a_guess()
    {
        MessagingResilienceFactSource.Duration("options.Cooldown").Should().BeNull();
        var fact = MessagingResilienceFactSource.Map(new("S", "q", "Queue", "Listen", "Wolverine", 3, false, ["100ms", "options.Cooldown"], "Discarded", "Not applicable",
            "settings.Timeout", true, [new("S/Program.cs", 3)]));
        fact.Backoff.Should().BeNull();
        fact.GapReason(ResilienceAspect.Backoff).Should().Contain(MessagingResilienceFactSource.NotParsed);
        fact.AttemptTimeout.Should().BeNull();
        fact.GapReason(ResilienceAspect.AttemptTimeout).Should().Contain(MessagingResilienceFactSource.NotParsed);
        fact.Fallback.Should().Be("the message is discarded after the last try");
    }
}
