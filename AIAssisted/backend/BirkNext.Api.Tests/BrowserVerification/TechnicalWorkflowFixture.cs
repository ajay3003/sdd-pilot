using System.IO.Compression;
using System.Text;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// V4 round 4 (2026-11-29) — deterministic fixture for the multi-document specification scope and the technical workflow, and its INDEPENDENT
/// oracle (computed from this model, never from discovery, the dashboard or any production aggregation).
/// <para>Application «Vega» (wrapped, with a minimal .NET project so Project Import creates a Source Analysis snapshot):</para>
/// <list type="bullet">
/// <item>Module Orders, specification 001-checkout with TWO documents — D1 <c>spec.md</c> and D2 <c>payments.md</c> — with different scenarios, and a
/// REST contract inside the specification folder (<c>contracts/checkout.openapi.yaml</c>: it belongs to the specification, not to either document).</item>
/// <item>Module Orders, specification 002-returns: one document and a GraphQL schema in its folder.</item>
/// <item>Module Billing, specification 001-invoices: one document; a module-level REST contract outside every specification folder.</item>
/// <item>The same scenario text (token LYR-DUP) in D1 and D2: one display title, two scenarios (identity includes the document).</item>
/// </list>
/// Technical work at document level comes from the person's «Teknisk» choice (Finn og forstå's supported API) on specification scenarios: a chosen
/// scenario is technical work and deviates from the proposal (manual), so it is in the «Valg avviker fra forslag» figure. No secrets, nothing executable.
/// </summary>
public static class TechnicalWorkflowFixture
{
    public const string Name = "Vega"; // unique among the isolated fixtures (VersionSwitchingJourneys imports an application named «Lyra»)
    public const string D1 = "Orders/specs/001-checkout/spec.md";
    public const string D2 = "Orders/specs/001-checkout/payments.md";
    public const string D3 = "Orders/specs/002-returns/spec.md";
    public const string D4 = "Billing/specs/001-invoices/spec.md";
    public const string CheckoutContract = "Orders/specs/001-checkout/contracts/checkout.openapi.yaml";
    public const string ReturnsContract = "Orders/specs/002-returns/contracts/returns.graphql";
    public const string BillingContract = "Billing/contracts/billing.openapi.yaml";
    public const string CheckoutPack = "001-checkout";

    private static F.Scenario S(string token, string given, string requirement = "FR-001") =>
        new(token, given, $"the tester runs check {token}", $"the result of {token} is recorded ({requirement})", [requirement]);

    // The same Given/When in D1 and D2: one title, two scenarios.
    private static F.Scenario Dup(string then) => new("LYR-DUP", "a basket ready for payment", "the tester runs check LYR-DUP", then, ["FR-001"]);

    public static F.Application App { get; } = new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new(D1, "Orders", CheckoutPack, "Checkout",
            [new("US1", "Check out a basket", "P1", [S("LYR-CHK-D1-S1", "a basket with two items"), S("LYR-CHK-D1-S2", "a basket with an expired item"), Dup("the checkout summary is shown (FR-001)")])],
            ["FR-001"]),
        new(D2, "Orders", CheckoutPack, "Checkout payments",
            [new("US1", "Pay for a basket", "P1", [S("LYR-CHK-D2-S1", "a card payment"), S("LYR-CHK-D2-S2", "a refused card"), Dup("the payment form is shown (FR-001)")])],
            ["FR-001"]),
        new(D3, "Orders", "002-returns", "Returns",
            [new("US1", "Return an item", "P2", [S("LYR-RET-S1", "a delivered order")])], ["FR-001"]),
        new(D4, "Billing", "001-invoices", "Invoices",
            [new("US1", "Invoice an order", "P1", [S("LYR-INV-S1", "a paid order")])], ["FR-001"]),
    ]);

    /// <summary>Version 2 of <see cref="App"/>: LYR-CHK-D1-S1's expected result changed (same Given/When: same source identity); all else equal.</summary>
    public static F.Application AppV2 { get; } = App with
    {
        Specs = [App.Specs[0] with { Stories = [App.Specs[0].Stories[0] with { Scenarios = [App.Specs[0].Stories[0].Scenarios[0] with { Then = "the order is confirmed and a receipt is sent (FR-001)" },
            .. App.Specs[0].Stories[0].Scenarios.Skip(1)] }] }, .. App.Specs.Skip(1)],
    };

    /// <summary>Scenario oracle key: (document path inside the application, token).</summary>
    public readonly record struct Key(string Document, string Token);

    /// <summary>The scenarios the journey marks «Teknisk» (each through the story-grouping API on its own document).</summary>
    public static IReadOnlyList<Key> Technical { get; } =
    [
        new(D1, "LYR-CHK-D1-S1"), new(D1, "LYR-DUP"),
        new(D2, "LYR-CHK-D2-S1"), new(D2, "LYR-DUP"),
        new(D3, "LYR-RET-S1"),
        new(D4, "LYR-INV-S1"),
    ];

    /// <summary>One declared contract operation: its file (inside the application folder) and the names it may be shown by.</summary>
    public sealed record Operation(string File, string Module, string Pack, params string[] Names);

    public static IReadOnlyList<Operation> Rest { get; } =
    [
        new(CheckoutContract, "Orders", CheckoutPack, "startCheckout", "POST /checkouts"),
        new(CheckoutContract, "Orders", CheckoutPack, "getCheckout", "GET /checkouts/{id}"),
        new(BillingContract, "Billing", "", "listInvoices", "GET /invoices"),
    ];

    public static IReadOnlyList<Operation> GraphQl { get; } =
    [
        new(ReturnsContract, "Orders", "002-returns", "returnRequest"),
        new(ReturnsContract, "Orders", "002-returns", "approveReturn"),
    ];

    /// <summary>A scope of the oracle: module, specification (pack) and document, null = all at that level.</summary>
    public sealed record Scope(string Label, string? Module = null, string? Pack = null, string? Document = null);

    public static bool In(Key k, Scope s)
    {
        var spec = App.Specs.Single(x => x.Path == k.Document);
        return (s.Module is null || spec.Module == s.Module) && (s.Pack is null || spec.Pack == s.Pack) && (s.Document is null || spec.Path == s.Document);
    }

    /// <summary>A contract belongs to a specification when it lies in that specification's folder; never to a single document.</summary>
    public static bool In(Operation op, Scope s) =>
        s.Document is null && (s.Module is null || op.Module == s.Module) && (s.Pack is null || op.Pack == s.Pack);

    /// <summary>The scenario the journey marks «Begge» in the BROWSER (Finn og forstå's method choice): hybrid work — technical work too.</summary>
    public static Key Both { get; } = new(D1, "LYR-CHK-D1-S2");

    /// <summary>Technical work from a person's choice in a scope: «Teknisk» and «Begge» (both deviate from the manual proposal).</summary>
    public static IReadOnlyList<Key> TechnicalIn(Scope s, bool withBoth = true) => [.. (withBoth ? Technical.Append(Both) : Technical).Where(k => In(k, s))];
    public static IReadOnlyList<Operation> RestIn(Scope s) => [.. Rest.Where(o => In(o, s))];
    public static IReadOnlyList<Operation> GraphQlIn(Scope s) => [.. GraphQl.Where(o => In(o, s))];

    private const string CheckoutApi = """
        openapi: 3.0.3
        info:
          title: Checkout API
          version: 1.0.0
        paths:
          /checkouts:
            post:
              operationId: startCheckout
              summary: Start a checkout
              requestBody:
                required: true
                content:
                  application/json:
                    schema:
                      type: object
              responses:
                '201':
                  description: Started
          /checkouts/{id}:
            get:
              operationId: getCheckout
              summary: Get one checkout
              parameters:
                - name: id
                  in: path
                  required: true
                  schema:
                    type: string
              responses:
                '200':
                  description: The checkout
        """;

    private const string BillingApi = """
        openapi: 3.0.3
        info:
          title: Billing API
          version: 1.0.0
        paths:
          /invoices:
            get:
              operationId: listInvoices
              summary: List invoices
              responses:
                '200':
                  description: The invoices
        """;

    private const string ReturnsSchema = """
        type ReturnCase {
          id: ID!
          state: String!
        }

        type Query {
          returnRequest(id: ID!): ReturnCase
        }

        type Mutation {
          approveReturn(id: ID!): ReturnCase!
        }
        """;

    /// <summary>The archive: documents (one plan.md per specification folder), the minimal project and the three contracts. Deterministic bytes.</summary>
    public static byte[] Archive(F.Application app)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var root = $"{app.Name}/";
            Write(zip, $"{root}src/{app.Name}.Api/{app.Name}.Api.csproj",
                "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net8.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
            Write(zip, $"{root}src/{app.Name}.Api/Program.cs", "var app = WebApplication.CreateBuilder(args).Build();\napp.MapGet(\"/invoices\", () => \"ok\");\napp.Run();\n");
            var plans = new HashSet<string>(StringComparer.Ordinal);
            foreach (var spec in app.Specs)
            {
                var path = app.ArchivePath(spec);
                Write(zip, path, F.Markdown(spec));
                var folder = path[..path.LastIndexOf('/')];
                if (plans.Add(folder)) Write(zip, $"{folder}/plan.md", $"# Implementation Plan: {spec.Title}\n\n**Language/Version**: C# / .NET 8\n");
            }
            Write(zip, root + CheckoutContract, CheckoutApi);
            Write(zip, root + ReturnsContract, ReturnsSchema);
            Write(zip, root + BillingContract, BillingApi);
        }
        return buffer.ToArray();
    }

    private static void Write(ZipArchive zip, string path, string text)
    {
        var entry = zip.CreateEntry(path);
        entry.LastWriteTime = new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(text.Replace("\r\n", "\n"));
    }
}
