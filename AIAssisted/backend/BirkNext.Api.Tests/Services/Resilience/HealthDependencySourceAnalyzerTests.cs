using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.Api.Services.Integrations.SourceEvidence;
using BirkNext.Api.Services.Resilience;
using BirkNext.Integrations;
using BirkNext.Resilience;
using FluentAssertions;

namespace BirkNext.Api.Tests.Services.Resilience;

public sealed class HealthDependencySourceAnalyzerTests
{
    private static SourceFile F(string path, string content) => new(path, content);

    private static IReadOnlyList<HealthDependencyEvidence> Analyze(params SourceFile[] files) =>
        HealthDependencySourceAnalyzer.Analyze(new IqrSourceArchiveReader.Workspace(
            new SourceArchive("sample.zip", "synthetic", files.Length), [.. files], []));

    [Fact]
    public void Ready_endpoint_that_checks_none_of_its_registered_dependencies_is_reported()
    {
        var evidence = Analyze(
            F("Order/Order.csproj", "<Project />"),
            F("Order/Program.cs", "builder.Services.AddDbContext<OrderDbContext>(); builder.Services.AddSingleton<ServiceBusClient>(); builder.Services.AddHealthChecks(); app.MapHealthChecks(\"/health/ready\");"));

        evidence.Should().ContainSingle();
        evidence[0].DependenciesNotChecked.Should().BeEquivalentTo("database", "Service Bus");
        evidence[0].File.Should().Be("Order/Program.cs");
        evidence[0].Line.Should().Be(1);
    }

    [Fact]
    public void Ready_endpoint_with_matching_dependency_checks_is_not_reported()
    {
        Analyze(
            F("Order/Order.csproj", "<Project />"),
            F("Order/Program.cs", "builder.Services.AddDbContextCheck<OrderDbContext>(); builder.Services.AddAzureServiceBus(); builder.Services.AddDbContext<OrderDbContext>(); builder.Services.AddSingleton<ServiceBusClient>(); app.MapHealthChecks(\"/health/ready\");"))
            .Should().BeEmpty();
    }

    [Fact]
    public void A_ready_endpoint_with_only_partial_dependency_checks_is_not_reported()
    {
        Analyze(
            F("Order/Order.csproj", "<Project />"),
            F("Order/Program.cs", "builder.Services.AddDbContextCheck<OrderDbContext>(); builder.Services.AddDbContext<OrderDbContext>(); builder.Services.AddSingleton<ServiceBusClient>(); app.MapHealthChecks(\"/health/ready\");"))
            .Should().BeEmpty("the check covers at least one dependency");
    }
    [Fact]
    public void A_host_with_no_detected_dependencies_is_not_reported()
    {
        Analyze(F("Order/Order.csproj", "<Project />"), F("Order/Program.cs", "builder.Services.AddHealthChecks(); app.MapHealthChecks(\"/health/ready\");"))
            .Should().BeEmpty();
    }

    [Fact]
    public void A_documented_intentional_exclusion_is_returned_as_a_limit()
    {
        var evidence = Analyze(
            F("Worker/Worker.csproj", "<Project />"),
            F("Worker/Program.cs", "builder.Services.AddSingleton<ServiceBusClient>(); builder.Services.AddHealthChecks(); app.MapHealthChecks(\"/health/ready\");"),
            F("Worker/README.md", "The readiness check deliberately excludes the queue because the listener pauses on outage and monitoring alerts operators."));

        evidence.Should().ContainSingle().Which.DeliberateLimit.Should().NotBeNullOrWhiteSpace();
    }
}
