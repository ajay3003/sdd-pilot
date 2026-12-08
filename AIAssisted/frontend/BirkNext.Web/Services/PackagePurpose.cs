using BirkNext.Dependencies;

namespace BirkNext.Web.Services;

/// <summary>
/// 2026-12-08 (user: «Add small info icon on each nuget package to know what it's used for», then «get its info online and add to BirkNext so
/// that we don't need to google. In simple language … not technical»): what a package is for, in plain words, without AI and without looking
/// anything up while the page shows it. Sources, in order: a package a reviewed source publishes says who publishes it; BirkNext's own
/// plain-language list (written by hand); else the author's own description from the local copy of nuget.org (System Settings → Package
/// descriptions), marked as the author's words because it is often technical; else «not known yet».
/// </summary>
public static class PackagePurpose
{
    public enum PurposeSource { OwnPackage, BirkNextList, Author, NotKnown }

    public sealed record Purpose(string Text, bool Known)
    {
        public PurposeSource Source { get; init; } = PurposeSource.NotKnown;
    }

    public const string ListSource = "Written in plain words by BirkNext (not looked up online).";

    // Longest prefix wins. A prefix matches the whole name or a dotted/slashed continuation of it. Plain words: what it does for the app.
    private static readonly (string Prefix, string Text)[] WellKnown =
    [
        ("Serilog", "Writes down what the app is doing (log messages), so problems can be found later"),
        ("NLog", "Writes down what the app is doing (log messages), so problems can be found later"),
        ("log4net", "Writes down what the app is doing (log messages), so problems can be found later"),
        ("Microsoft.Extensions.Logging", "The common way .NET apps write log messages"),
        ("Polly", "Tries again when a call to another system fails, and stops trying when that system is down"),
        ("Microsoft.Extensions.Http.Resilience", "Tries calls to other systems again when they fail, and gives up in time"),
        ("Microsoft.Extensions.Http", "Lets the app call other systems over the web in a safe, reusable way"),
        ("Newtonsoft.Json", "Turns data into text (JSON) and back, for example when talking to other systems"),
        ("System.Text.Json", "Turns data into text (JSON) and back, for example when talking to other systems"),
        ("AutoMapper", "Copies data from one shape to another, so the code does not have to do it field by field"),
        ("Mapster", "Copies data from one shape to another, so the code does not have to do it field by field"),
        ("MediatR", "Passes requests inside the app to the piece of code that handles them"),
        ("FluentValidation", "Checks that input is correct (required fields, formats) before the app uses it"),
        ("Swashbuckle", "Makes the API's documentation page (Swagger), where you can see and try its calls"),
        ("NSwag", "Makes the API's documentation page and code to call it"),
        ("Microsoft.AspNetCore.OpenApi", "Describes the API so a documentation page can show its calls"),
        ("Microsoft.EntityFrameworkCore", "Reads and saves the app's data in the database"),
        ("Npgsql", "Lets the app talk to a PostgreSQL database"),
        ("Microsoft.Data.SqlClient", "Lets the app talk to a SQL Server database"),
        ("Dapper", "Runs database queries and turns the answers into data the app can use"),
        ("StackExchange.Redis", "Keeps data in a fast shared memory (Redis cache) so the app does not have to fetch it again"),
        ("Azure.Identity", "Signs the app in to Azure services without passwords in the code"),
        ("Azure.Storage", "Saves and reads files and messages in Azure Storage"),
        ("Azure.Messaging.ServiceBus", "Sends and receives messages between systems through Azure Service Bus"),
        ("Azure.Security.KeyVault", "Reads secrets (passwords, keys, certificates) from Azure Key Vault"),
        ("Azure.Data.AppConfiguration", "Reads the app's settings from Azure App Configuration"),
        ("Microsoft.Identity.Web", "Handles sign-in with Microsoft accounts (Entra ID) for the app and its API"),
        ("Microsoft.Identity.Client", "Gets sign-in tokens from Microsoft (Entra ID)"),
        ("Microsoft.AspNetCore.Authentication.JwtBearer", "Checks the sign-in token on every call to the API"),
        ("Microsoft.ApplicationInsights", "Sends information about how the app runs (errors, speed) to Application Insights"),
        ("OpenTelemetry", "Collects information about how the app runs (calls, speed, errors) for monitoring"),
        ("Refit", "Makes calling another system's API as simple as calling a normal method"),
        ("RestSharp", "Calls other systems over the web"),
        ("Grpc", "Calls other systems with gRPC, a fast way of talking between services"),
        ("HotChocolate", "Runs a GraphQL API, where callers ask for exactly the data they need"),
        ("StrawberryShake", "Calls a GraphQL API"),
        ("GraphQL", "Works with GraphQL APIs, where callers ask for exactly the data they need"),
        ("Hangfire", "Runs jobs in the background or on a schedule"),
        ("Quartz", "Runs jobs on a schedule"),
        ("MassTransit", "Sends and receives messages between systems through a message queue"),
        ("WolverineFx", "Sends and handles messages and commands between parts of the system"),
        ("NServiceBus", "Sends and receives messages between systems through a message queue"),
        ("Microsoft.FeatureManagement", "Switches features on and off without a new release (feature flags)"),
        ("Scrutor", "Finds and registers the app's services automatically at startup"),
        ("Microsoft.Extensions", "Basic building blocks every .NET app uses: settings, startup and services"),
        ("Microsoft.AspNetCore.Components", "Builds the web pages (Blazor)"),
        ("Microsoft.AspNetCore", "The web framework the app runs on"),
        ("xunit", "Runs the automatic tests (xUnit)"),
        ("NUnit", "Runs the automatic tests (NUnit)"),
        ("MSTest", "Runs the automatic tests (MSTest)"),
        ("Microsoft.NET.Test.Sdk", "Lets the build run the automatic tests"),
        ("coverlet", "Measures how much of the code the tests run (test coverage)"),
        ("Moq", "Makes stand-ins for other parts of the system in tests"),
        ("NSubstitute", "Makes stand-ins for other parts of the system in tests"),
        ("FakeItEasy", "Makes stand-ins for other parts of the system in tests"),
        ("FluentAssertions", "Makes test checks read like plain sentences"),
        ("Shouldly", "Makes test checks read like plain sentences"),
        ("bunit", "Tests the web pages' building blocks (Blazor components)"),
        ("Microsoft.Playwright", "Tests the app in a real browser"),
        ("WireMock", "Pretends to be another system in tests"),
        ("Testcontainers", "Starts real databases or queues in containers while tests run"),
        ("Bogus", "Makes realistic made-up test data"),
        ("AutoFixture", "Makes test data automatically"),
        ("StyleCop.Analyzers", "Checks the code style while building"),
        ("SonarAnalyzer", "Checks the code for quality problems while building"),
        ("Roslynator", "Checks the code for improvements while building"),
        ("Microsoft.CodeAnalysis", "Reads or checks C# code (compiler tools)"),
        ("mcr.microsoft.com/dotnet/aspnet", "The ready-made box (Docker image) the web app runs in"),
        ("mcr.microsoft.com/dotnet/sdk", "The ready-made box (Docker image) used to build the app"),
        ("mcr.microsoft.com/dotnet/runtime", "The ready-made box (Docker image) the app runs in"),
        ("postgres", "A ready-made PostgreSQL database box (Docker image)"),
        // 2026-12-08 (real-data check): the local stand-ins an Aspire/compose setup starts for development and tests.
        ("mcr.microsoft.com/mssql/server", "A ready-made SQL Server database box (Docker image), usually for development and tests"),
        ("mcr.microsoft.com/azure-sql-edge", "A small SQL Server database box (Docker image), usually for development and tests"),
        ("mcr.microsoft.com/azure-storage/azurite", "A stand-in for Azure Storage that runs on your own computer (Docker image), for development and tests"),
        ("mcr.microsoft.com/azure-messaging/servicebus-emulator", "A stand-in for Azure Service Bus that runs on your own computer (Docker image), for development and tests"),
        ("mcr.microsoft.com/azure-messaging/eventhubs-emulator", "A stand-in for Azure Event Hubs that runs on your own computer (Docker image), for development and tests"),
        ("mcr.microsoft.com/azure-cosmosdb", "A stand-in for Azure Cosmos DB that runs on your own computer (Docker image), for development and tests"),
        ("redis", "A ready-made Redis cache box (Docker image)"),
        ("rabbitmq", "A ready-made RabbitMQ message queue box (Docker image)"),
        ("nginx", "A ready-made web server box (Docker image) that serves pages or passes calls on"),
        ("Aspire.Hosting", "Starts the app together with its helpers (databases, queues, emulators) on a developer's computer (.NET Aspire)"),
        ("Azure.Messaging.EventHubs", "Sends and receives streams of events through Azure Event Hubs"),
        ("node", "A ready-made Node.js box (Docker image)"),
        ("hashicorp/azurerm", "Lets Terraform create and change things in Azure"),
        ("hashicorp/azuread", "Lets Terraform create users, groups and app sign-ins in Entra ID"),
        ("hashicorp/random", "Lets Terraform make random names and passwords"),
    ];

    public static Purpose For(string packageName, DependencyReviewResult? result = null, PackageInfo? info = null)
    {
        if (result?.PublishedPackages.FirstOrDefault(p => string.Equals(p.PackageId, packageName, StringComparison.OrdinalIgnoreCase)) is { } own)
            return new($"Published by {own.Repository} ({own.Project}) — one of the reviewed sources.", true) { Source = PurposeSource.OwnPackage };
        var match = WellKnown.Where(w => Matches(packageName, w.Prefix)).OrderByDescending(w => w.Prefix.Length).Select(w => w.Text).FirstOrDefault();
        if (match is not null) return new($"{match}.", true) { Source = PurposeSource.BirkNextList };
        if (AuthorText(info) is { } author) return new(author, true) { Source = PurposeSource.Author };
        return new("Not known yet. Get the description from nuget.org to see what the author says.", false);
    }

    /// <summary>The author's summary (or the first two sentences of the description), shortened.</summary>
    public static string? AuthorText(PackageInfo? info)
    {
        var text = info?.Summary is { Length: > 0 } summary ? summary : info?.Description;
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").Trim();
        var sentences = System.Text.RegularExpressions.Regex.Split(text, @"(?<=[.!?])\s+").Take(2);
        var shortText = string.Join(" ", sentences);
        return shortText.Length > 280 ? shortText[..277] + "…" : shortText;
    }

    // ── License ────────────────────────────────────────────────────────────────────────────────────────────────

    public enum LicenseKind { Free, Conditions, Check, Unknown }

    public sealed record LicenseBadge(LicenseKind Kind, string Label, string Text);

    /// <summary>A plain badge for the author's license. Guidance, not legal advice; the lists come from System Settings.</summary>
    public static LicenseBadge License(PackageInfo? info, PackageInfoSettings? settings = null)
    {
        settings ??= new PackageInfoSettings();
        if (info is null) return new(LicenseKind.Unknown, "License not known yet", "Get the description from nuget.org to see the license.");
        if (info.LicenseExpression is not { Length: > 0 } expression)
            return info.LicenseUrl is not null
                ? new(LicenseKind.Check, "Check the license", "The author gives the license only as a link or file. Open it and check what it allows.")
                : new(LicenseKind.Check, "Check the license", "nuget.org shows no license for it. Ask before using it in a product.");
        var ids = System.Text.RegularExpressions.Regex.Split(expression, @"\s+(?:AND|OR|WITH)\s+|[()]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(i => i.Trim()).Where(i => i.Length > 0).ToList();
        var any = expression.Contains(" OR ", StringComparison.OrdinalIgnoreCase);
        bool Free(string id) => settings.FreeLicenses.Any(f => string.Equals(f, id, StringComparison.OrdinalIgnoreCase));
        bool Conditions(string id) => settings.ConditionLicenses.Any(c => id.StartsWith(c, StringComparison.OrdinalIgnoreCase));
        if (any ? ids.Any(Free) : ids.All(Free))
            return new(LicenseKind.Free, $"Free to use · {expression}", $"{expression}: a common open license that lets you use the package, also in products. Guidance, not legal advice.");
        if (ids.Any(Conditions))
            return new(LicenseKind.Conditions, $"Conditions apply · {expression}", $"{expression}: you may have to share your own code or changes, or keep notices, when you ship it. Ask before using it in a product. Guidance, not legal advice.");
        return new(LicenseKind.Check, $"Check the license · {expression}", $"{expression}: not on BirkNext's lists (System Settings → Package descriptions). Check what it allows.");
    }

    /// <summary>2026-12-08 (real-data check): for an own package, the version a reviewed source publishes (never asked from nuget.org).</summary>
    public static ReviewedPublishedPackage? Published(string packageName, DependencyReviewResult? result) =>
        result?.PublishedPackages.FirstOrDefault(p => string.Equals(p.PackageId, packageName, StringComparison.OrdinalIgnoreCase));

    /// <summary>«Your own source publishes a newer version» — same rule as <see cref="NewerVersion"/>, against the published version.</summary>
    public static string? NewerOwnVersion(string? declared, ReviewedPublishedPackage? published)
    {
        if (published?.Version is not { } version || declared is null || declared.IndexOfAny(['[', '(', ',', '*', ' ', '$']) >= 0 || version.Contains('$')) return null;
        return Compare(version, declared) > 0 ? version : null;
    }

    // ── New version vs replaced ────────────────────────────────────────────────────────────────────────────────

    /// <summary>«A newer version exists» — only when the declared value is one exact version and nuget.org's latest is higher.</summary>
    public static string? NewerVersion(string? declared, PackageInfo? info)
    {
        if (info?.LatestVersion is not { } latest || declared is null || declared.IndexOfAny(['[', '(', ',', '*', ' ']) >= 0) return null;
        return Compare(latest, declared) > 0 ? latest : null;
    }

    /// <summary>The author's deprecation note in plain words, or null when the package is not marked.</summary>
    public static string? Replaced(PackageInfo? info)
    {
        if (info?.Replacement is not { } r) return null;
        var why = r.Reasons.Select(x => x switch { "Legacy" => "it is no longer maintained", "CriticalBugs" => "it has critical bugs", _ => null }).OfType<string>().ToList();
        var reason = why.Count > 0 ? $" because {string.Join(" and ", why)}" : "";
        return r.AlternatePackage is { } alt
            ? $"The author says: stop using this package{reason} — use {alt}{(r.AlternateRange is { } range ? $" ({range})" : "")} instead."
            : $"The author marked this package as deprecated{reason}, without naming a replacement.";
    }

    private static int Compare(string a, string b)
    {
        static (Version V, bool Pre) Parse(string s)
        {
            var core = s.Split(['-', '+'], 2)[0];
            var parts = core.Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).Concat([0, 0, 0, 0]).Take(4).ToArray();
            return (new Version(parts[0], parts[1], parts[2], parts[3]), s.Contains('-'));
        }
        var (va, pa) = Parse(a);
        var (vb, pb) = Parse(b);
        var c = va.CompareTo(vb);
        return c != 0 ? c : pa == pb ? 0 : pa ? -1 : 1;
    }

    // ── Where it is used ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One plain line per project; empty when not known (an older import).</summary>
    public static IReadOnlyList<string> WhereUsed(string packageName, RepositoryDependencyReview? repo)
    {
        if (repo?.CodeUse is not { } uses) return [];
        return [.. uses.Where(u => string.Equals(u.PackageId, packageName, StringComparison.OrdinalIgnoreCase)).Select(u =>
        {
            var project = System.IO.Path.GetFileNameWithoutExtension(u.Project);
            if (u.Files == 0) return $"{project}: no direct use found in the code — it may work in the background (set up by another package) or only when building or testing.";
            var where = new List<string>();
            if (u.StartupFiles > 0) where.Add("when the app starts");
            if (u.EndpointFiles > 0) where.Add($"in {u.EndpointFiles} web endpoint file{(u.EndpointFiles == 1 ? "" : "s")}");
            var rest = u.Files - u.StartupFiles - u.EndpointFiles;
            if (rest > 0) where.Add($"in {rest} other file{(rest == 1 ? "" : "s")}");
            return $"{project}{(u.TestProject ? " (tests)" : "")}: used {string.Join(", ", where)}.";
        })];
    }

    private static bool Matches(string name, string prefix) =>
        name.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && name.Length > prefix.Length && name[prefix.Length] is '.' or '/' or ':' or '-');
}
