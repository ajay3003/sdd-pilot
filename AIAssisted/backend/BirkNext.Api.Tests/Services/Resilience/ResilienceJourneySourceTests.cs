using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.Resilience;
using BirkNext.Resilience;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.Resilience;

/// <summary>
/// 2026-12-14: the synthetic shop source of the Resilience journey (journey-data/resilience-overview/source) read without a browser, so the
/// values the Playwright journey expects are pinned here too: QA first, production hidden, the four forms read, and the findings it shows.
/// </summary>
public sealed class ResilienceJourneySourceTests
{
    private static string SourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "journey-data", "resilience-overview", "source"))) return Path.Combine(dir.FullName, "journey-data", "resilience-overview", "source");
        throw new DirectoryNotFoundException("journey-data/resilience-overview/source not found.");
    }

    private static HttpResilienceEvidence Read()
    {
        var root = SourceFolder();
        var all = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => new SourceFile(Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f))).ToList();
        return HttpResilienceSourceAnalyzer.Analyze(all.Where(f => !f.Path.EndsWith(".json", StringComparison.Ordinal)).ToList(),
            all.Where(f => f.Path.EndsWith(".json", StringComparison.Ordinal)).ToList())!;
    }

    [Fact]
    public void The_journey_source_gives_the_values_the_journey_expects()
    {
        var evidence = Read();
        evidence.ProductionHidden.Should().Be(1);
        evidence.Environments.Should().Equal("QA", ResilienceText.Default);
        evidence.Services.Should().Contain(["OrderService", "PaymentService", "StockService", "BankService", "Proxy"]);

        var qa = evidence.Facts.Where(f => f.AppliesTo("QA")).ToList();
        var payment = qa.Single(f => f.Service == "OrderService" && f.DependencyService == "PaymentService");
        payment.Retries.Should().Be(3);
        payment.AttemptTimeout.Should().Be(TimeSpan.FromSeconds(8));
        payment.Methods.Should().Contain("POST");
        var stock = qa.Single(f => f.Service == "OrderService" && f.DependencyService == "StockService");
        stock.Retries.Should().BeNull();
        stock.AttemptTimeout.Should().BeNull();
        var bank = qa.Single(f => f.Service == "PaymentService" && f.DependencyService == "BankService");
        bank.StandardHandler.Should().BeTrue();
        bank.Retries.Should().Be(4);
        bank.ClientTimeout.Should().Be(TimeSpan.FromSeconds(20));
        var polly = qa.Single(f => f.Service == "StockService" && f.DependencyService == "BankService");
        polly.Retries.Should().Be(2);
        polly.AttemptTimeout.Should().Be(TimeSpan.FromSeconds(3));
        evidence.Facts.Where(f => f.AppliesTo(ResilienceText.Default)).Single(f => f.Service == "OrderService" && f.DependencyService == "PaymentService").Retries.Should().Be(2);
        evidence.Facts.Should().NotContain(f => f.Retries == 99 || f.Retries == 7, "neither the test project nor production is read");
    }

    [Fact]
    public void The_journey_source_shows_every_finding_kind_the_journey_checks()
    {
        var evidence = Read();
        var http = new HttpResilienceFactSource().Read(new BirkNext.Integrations.IqrSourceSnapshot { HttpResilienceEvidence = evidence });
        var overview = ResilienceOverviewBuilder.Build([new GatewayResilienceFactSourceStub().Read(null), http, new MessagingResilienceFactSourceStub().Read(null)], services: evidence.Services);
        overview.Environment.Should().Be("QA");
        overview.Findings.Select(f => f.Kind).Should().Contain([ResilienceFindingKind.RetryAmplification, ResilienceFindingKind.TimeoutOrder,
            ResilienceFindingKind.NoTimeout, ResilienceFindingKind.RetryOnPost]);
        overview.Chains.Should().Contain(c => !c.WorstCase.Known, "the standard handler's defaults make some paths uncomputable");
        overview.Services.SelectMany(s => s.Dependencies).Single(d => d.Fact.Service == "PaymentService").CircuitBreaker.Should().Contain(ResilienceText.StandardDefaults);
    }
}
