using BirkNext.Dependencies;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-08 (user: «Add small info icon on each nuget package to know what it's used for»): a one-line purpose for a declared package, from local
/// data only — a package a reviewed source publishes says who publishes it; well-known packages come from BirkNext's own short, hand-written list;
/// anything else says it is not known. Nothing is looked up online (no registry, no Azure DevOps).
/// </summary>
public static class PackagePurpose
{
    public sealed record Purpose(string Text, bool Known);

    public const string ListSource = "From BirkNext's built-in list of well-known packages (not looked up online).";

    // Longest prefix wins. A prefix matches the whole name or a dotted/slashed continuation of it.
    private static readonly (string Prefix, string Text)[] WellKnown =
    [
        ("Serilog", "Logging: structured log events and where they are written"),
        ("NLog", "Logging"), ("log4net", "Logging"),
        ("Microsoft.Extensions.Logging", "Logging abstractions used by .NET hosting"),
        ("Polly", "Resilience: retries, timeouts and circuit breakers around calls"),
        ("Microsoft.Extensions.Http.Resilience", "Resilience for HttpClient calls (retries, timeouts)"),
        ("Microsoft.Extensions.Http", "HttpClient factory: configured, reusable HTTP clients"),
        ("Newtonsoft.Json", "JSON serialisation"), ("System.Text.Json", "JSON serialisation"),
        ("AutoMapper", "Mapping objects between types"), ("Mapster", "Mapping objects between types"),
        ("MediatR", "In-process messaging: commands, queries and handlers"),
        ("FluentValidation", "Validation rules for input"),
        ("Swashbuckle", "API documentation (OpenAPI/Swagger)"), ("NSwag", "API documentation and generated clients (OpenAPI)"),
        ("Microsoft.AspNetCore.OpenApi", "API documentation (OpenAPI)"),
        ("Microsoft.EntityFrameworkCore", "Database access with Entity Framework Core"),
        ("Npgsql", "PostgreSQL database driver"), ("Microsoft.Data.SqlClient", "SQL Server database driver"), ("Dapper", "Lightweight SQL queries to objects"),
        ("StackExchange.Redis", "Redis cache client"),
        ("Azure.Identity", "Sign-in to Azure services (managed identity, developer credentials)"),
        ("Azure.Storage", "Azure Storage (blobs, queues, files)"), ("Azure.Messaging.ServiceBus", "Azure Service Bus messaging"),
        ("Azure.Security.KeyVault", "Azure Key Vault secrets, keys and certificates"), ("Azure.Data.AppConfiguration", "Azure App Configuration settings"),
        ("Microsoft.Identity.Web", "Microsoft Entra ID sign-in for web apps and APIs"), ("Microsoft.Identity.Client", "Microsoft Entra ID tokens (MSAL)"),
        ("Microsoft.AspNetCore.Authentication.JwtBearer", "Validates JWT access tokens on API calls"),
        ("Microsoft.ApplicationInsights", "Telemetry to Application Insights"), ("OpenTelemetry", "Traces, metrics and logs (OpenTelemetry)"),
        ("Refit", "Typed HTTP clients from interfaces"), ("RestSharp", "HTTP client"), ("Grpc", "gRPC calls"),
        ("HotChocolate", "GraphQL server"), ("StrawberryShake", "GraphQL client"), ("GraphQL", "GraphQL"),
        ("Hangfire", "Background and scheduled jobs"), ("Quartz", "Scheduled jobs"),
        ("MassTransit", "Messaging over a message broker"), ("WolverineFx", "Messaging and command handling"), ("NServiceBus", "Messaging over a message broker"),
        ("Microsoft.FeatureManagement", "Feature flags"), ("Scrutor", "Registers services by scanning assemblies"),
        ("Microsoft.Extensions", ".NET building blocks: configuration, dependency injection, hosting"),
        ("Microsoft.AspNetCore.Components", "Blazor UI components"), ("Microsoft.AspNetCore", "ASP.NET Core web framework"),
        ("xunit", "Test framework (xUnit)"), ("NUnit", "Test framework (NUnit)"), ("MSTest", "Test framework (MSTest)"),
        ("Microsoft.NET.Test.Sdk", "Runs tests in the build (test host)"), ("coverlet", "Test coverage"),
        ("Moq", "Test doubles (mocks)"), ("NSubstitute", "Test doubles (substitutes)"), ("FakeItEasy", "Test doubles (fakes)"),
        ("FluentAssertions", "Readable test assertions"), ("Shouldly", "Readable test assertions"),
        ("bunit", "Blazor component tests"), ("Microsoft.Playwright", "Browser tests"), ("WireMock", "Fake HTTP services in tests"),
        ("Testcontainers", "Real dependencies (databases, brokers) in containers during tests"), ("Bogus", "Generated test data"), ("AutoFixture", "Generated test data"),
        ("StyleCop.Analyzers", "Code style analysis in the build"), ("SonarAnalyzer", "Code quality analysis in the build"), ("Roslynator", "Code analysis in the build"),
        ("Microsoft.CodeAnalysis", "C# compiler APIs or analyzers"),
        ("mcr.microsoft.com/dotnet/aspnet", "Docker image: .NET runtime for web apps"), ("mcr.microsoft.com/dotnet/sdk", "Docker image: .NET SDK to build"),
        ("mcr.microsoft.com/dotnet/runtime", "Docker image: .NET runtime"), ("postgres", "Docker image: PostgreSQL database"), ("node", "Docker image: Node.js"),
        ("hashicorp/azurerm", "Terraform provider: Azure resources"), ("hashicorp/azuread", "Terraform provider: Microsoft Entra ID objects"),
        ("hashicorp/random", "Terraform provider: random values"),
    ];

    public static Purpose For(string packageName, DependencyReviewResult? result = null)
    {
        if (result?.PublishedPackages.FirstOrDefault(p => string.Equals(p.PackageId, packageName, StringComparison.OrdinalIgnoreCase)) is { } own)
            return new($"Published by {own.Repository} ({own.Project}) — one of the reviewed sources.", true);
        var match = WellKnown.Where(w => Matches(packageName, w.Prefix)).OrderByDescending(w => w.Prefix.Length).Select(w => w.Text).FirstOrDefault();
        return match is null ? new("Purpose not known from local files.", false) : new($"{match}. {ListSource}", true);
    }

    private static bool Matches(string name, string prefix) =>
        name.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length && name[prefix.Length] is '.' or '/' or ':' or '-');
}
