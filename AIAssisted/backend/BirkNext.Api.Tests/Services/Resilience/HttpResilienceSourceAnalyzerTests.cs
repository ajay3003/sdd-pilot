using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.Resilience;
using BirkNext.Resilience;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.Resilience;

/// <summary>
/// 2026-12-14 (Resilience overview): the HTTP layer read from source — the forms of HttpClient resilience BirkNext recognises, the mapping of a
/// client to the service it calls (by its base address key, else its host), and that production never reaches the evidence. Synthetic sources
/// only (example.test hosts).
/// </summary>
public sealed class HttpResilienceSourceAnalyzerTests
{
    private static SourceFile F(string path, string content) => new(path, content);

    private static readonly SourceFile[] Projects =
    [
        F("OrderService/OrderService.Api/OrderService.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\" />"),
        F("PaymentService/PaymentService.Api/PaymentService.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\" />"),
        F("StockService/StockService.Api/StockService.Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk.Web\" />"),
    ];

    private static HttpResilienceEvidence Analyze(string program, params SourceFile[] configuration) =>
        HttpResilienceSourceAnalyzer.Analyze([.. Projects, F("OrderService/OrderService.Api/Program.cs", program)], configuration)!;

    [Fact]
    public void A_standard_handler_with_an_options_lambda_reads_the_values_it_sets_and_says_the_others_are_defaults()
    {
        var evidence = Analyze("""
            builder.Services.AddHttpClient("PaymentApi", c => c.BaseAddress = new Uri(builder.Configuration["PaymentApi:BaseUrl"]!))
                .AddStandardResilienceHandler(o =>
                {
                    o.Retry.MaxRetryAttempts = 2;
                    o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                    o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(20);
                });
            """);

        var fact = evidence.Facts.Should().ContainSingle(f => f.Mechanism.Contains("PaymentApi")).Subject;
        fact.Service.Should().Be("OrderService");
        fact.DependencyService.Should().Be("PaymentService", "the base address key PaymentApi:BaseUrl names the PaymentService");
        fact.StandardHandler.Should().BeTrue();
        fact.Retries.Should().Be(2);
        fact.AttemptTimeout.Should().Be(TimeSpan.FromSeconds(3));
        fact.TotalTimeout.Should().Be(TimeSpan.FromSeconds(20));
        fact.Has(ResilienceAspect.CircuitBreaker).Should().BeTrue("the circuit breaker is the standard handler's default, which BirkNext does not show");
        ResilienceText.CircuitBreaker(fact).Should().Contain(ResilienceText.StandardDefaults);
        fact.Evidence.Should().NotBeEmpty();
        fact.Evidence[0].File.Should().EndWith("Program.cs");
    }

    [Fact]
    public void A_custom_pipeline_reads_retry_timeout_and_circuit_breaker_from_an_options_class_per_environment()
    {
        var evidence = HttpResilienceSourceAnalyzer.Analyze(
        [
            .. Projects,
            F("OrderService/OrderService.Api/ResilienceOptions.cs", """
                public sealed class ResilienceOptions
                {
                    public int RetryCount { get; set; } = 3;
                    public int TimeoutSeconds { get; set; } = 10;
                }
                """),
            F("OrderService/OrderService.Api/Program.cs", """
                builder.Services.Configure<ResilienceOptions>(builder.Configuration.GetSection("Resilience"));
                builder.Services.AddHttpClient<StockClient>(client => client.BaseAddress = new Uri(builder.Configuration["StockApi:BaseUrl"]!))
                    .AddResilienceHandler("stock", (pipeline, context) =>
                    {
                        var options = context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value;
                        pipeline.AddRetry(new HttpRetryStrategyOptions
                        {
                            MaxRetryAttempts = options.RetryCount,
                            BackoffType = DelayBackoffType.Exponential,
                            Delay = TimeSpan.FromMilliseconds(200),
                        });
                        pipeline.AddTimeout(TimeSpan.FromSeconds(options.TimeoutSeconds));
                        pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions { FailureRatio = 0.5, BreakDuration = TimeSpan.FromSeconds(30) });
                    });
                """),
        ],
        [
            F("OrderService/OrderService.Api/appsettings.json", """{ "StockApi": { "BaseUrl": "http://stock.example.test" }, "Resilience": { "RetryCount": 2, "TimeoutSeconds": 5 } }"""),
            F("OrderService/OrderService.Api/appsettings.QA.json", """{ "Resilience": { "RetryCount": 4 } }"""),
        ])!;

        var qa = evidence.Facts.Should().ContainSingle(f => f.Environment == "QA").Subject;
        qa.DependencyService.Should().Be("StockService");
        qa.Retries.Should().Be(4, "appsettings.QA.json overrides the base value");
        qa.AttemptTimeout.Should().Be(TimeSpan.FromSeconds(5), "a timeout added after the retry is per try");
        qa.Backoff!.Kind.Should().Be(ResilienceBackoffKind.Exponential);
        qa.Backoff.Delay.Should().Be(TimeSpan.FromMilliseconds(200));
        qa.CircuitBreaker!.FailureRatio.Should().Be(0.5);
        qa.CircuitBreaker.BreakDuration.Should().Be(TimeSpan.FromSeconds(30));
        evidence.Facts.Should().ContainSingle(f => f.Environment == ResilienceText.Default).Which.Retries.Should().Be(2);
        evidence.Environments.Should().StartWith("QA");
    }

    [Fact]
    public void Polly_v7_policies_and_HttpClient_Timeout_are_read()
    {
        var evidence = Analyze("""
            builder.Services.AddHttpClient("PaymentApi", client =>
                {
                    client.BaseAddress = new Uri("http://payment.example.test");
                    client.Timeout = TimeSpan.FromSeconds(30);
                })
                .AddPolicyHandler(HttpPolicyExtensions.HandleTransientHttpError()
                    .WaitAndRetryAsync(3, attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt))))
                .AddPolicyHandler(Policy.TimeoutAsync<HttpResponseMessage>(5));
            """);

        var fact = evidence.Facts.Should().ContainSingle().Subject;
        fact.DependencyService.Should().Be("PaymentService", "the host payment.example.test names the PaymentService");
        fact.Retries.Should().Be(3);
        fact.Backoff!.Delays.Should().Equal(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
        fact.AttemptTimeout.Should().Be(TimeSpan.FromSeconds(5), "Polly v7 TimeoutAsync(int) is seconds, and after the retry it is per try");
        fact.ClientTimeout.Should().Be(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void A_client_without_any_resilience_has_no_timeout_and_no_retries()
    {
        var evidence = Analyze("""builder.Services.AddHttpClient("StockApi", c => c.BaseAddress = new Uri(builder.Configuration["StockApi:BaseUrl"]!));""");

        var fact = evidence.Facts.Should().ContainSingle().Subject;
        fact.Retries.Should().BeNull();
        fact.AttemptTimeout.Should().BeNull();
        fact.ClientTimeout.Should().BeNull();
        ResilienceText.Timeout(fact).Should().Be(ResilienceText.NotConfigured);
    }

    [Theory]
    [InlineData("PersonApi", "PersonApi:BaseUrl", null, "PersonService")]
    [InlineData("client", "Services:Stock:BaseUrl", null, "StockService")]
    [InlineData("client", null, "https://payment-api.example.test/", "PaymentService")]
    [InlineData("Unknown", "Other:BaseUrl", "https://elsewhere.example.test", null)]
    public void A_client_maps_to_a_service_by_its_base_address_key_or_its_host(string name, string? key, string? address, string? expected) =>
        HttpResilienceSourceAnalyzer.MapService(name, key, address, ["OrderService", "PaymentService", "PersonService", "StockService"], "OrderService")
            .Should().Be(expected);

    [Fact]
    public void Production_configuration_is_never_read_and_is_counted()
    {
        var evidence = Analyze("""
            builder.Services.AddHttpClient("PaymentApi", c => c.BaseAddress = new Uri(builder.Configuration["PaymentApi:BaseUrl"]!))
                .AddStandardResilienceHandler(o => o.Retry.MaxRetryAttempts = builder.Configuration.GetValue<int>("Retries"));
            """,
            F("OrderService/OrderService.Api/appsettings.json", """{ "PaymentApi": { "BaseUrl": "http://payment.example.test" }, "Retries": 1 }"""),
            F("OrderService/OrderService.Api/appsettings.QA.json", """{ "Retries": 2 }"""),
            F("OrderService/OrderService.Api/appsettings.Production.json", """{ "PaymentApi": { "BaseUrl": "https://payment.prod.example.test" }, "Retries": 9 }"""));

        evidence.ProductionHidden.Should().Be(1);
        evidence.Environments.Should().NotContain(e => e.Contains("Prod", StringComparison.OrdinalIgnoreCase));
        evidence.Facts.Should().NotContain(f => f.Retries == 9 || (f.Address ?? "").Contains("prod"));
        evidence.Facts.Single(f => f.Environment == "QA").Retries.Should().Be(2);
    }

    [Fact]
    public void Test_projects_are_not_read()
    {
        var evidence = HttpResilienceSourceAnalyzer.Analyze(
            [.. Projects, F("OrderService/OrderService.Tests/Program.cs", """builder.Services.AddHttpClient("PaymentApi").AddStandardResilienceHandler();""")], []);
        (evidence?.Facts ?? []).Should().BeEmpty("a source without HttpClient registrations outside its tests has no HTTP layer");
    }
}
