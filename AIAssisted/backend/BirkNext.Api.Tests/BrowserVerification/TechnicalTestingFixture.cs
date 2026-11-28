using System.IO.Compression;
using System.Text;
using F = BirkNext.Api.Tests.BrowserVerification.TestOverviewFixture;

namespace BirkNext.Api.Tests.BrowserVerification;

/// <summary>
/// Technical Testing V3 (2026-11-28) — deterministic TECHNICAL fixture and its independent oracle. Application «Eridanus» (wrapped, with a minimal
/// .NET project so Project Import creates a Source Analysis snapshot) has two modules, each with a specification and a contract: Ordering holds an
/// OpenAPI contract (REST), Shipping a GraphQL schema. The oracle is the contract text written here — the operations declared — never what the
/// discovery or the dashboard computes. No security schemes are declared (so no authorization variants), no secrets, nothing executable.
/// </summary>
public static class TechnicalTestingFixture
{
    public const string Name = "Eridanus";
    public const string OrderingContract = "Ordering/contracts/ordering.openapi.yaml";
    public const string ShippingContract = "Shipping/contracts/shipping.graphql";

    /// <summary>One declared operation: its contract file (inside the application folder) and the names it may be shown by.</summary>
    public sealed record Operation(string File, string Module, params string[] Names);

    public static IReadOnlyList<Operation> Rest { get; } =
    [
        new(OrderingContract, "Ordering", "listOrders", "GET /orders"),
        new(OrderingContract, "Ordering", "createOrder", "POST /orders"),
        new(OrderingContract, "Ordering", "getOrder", "GET /orders/{id}"),
    ];

    public static IReadOnlyList<Operation> GraphQl { get; } =
    [
        new(ShippingContract, "Shipping", "shipment"),
        new(ShippingContract, "Shipping", "shipments"),
        new(ShippingContract, "Shipping", "dispatchShipment"),
    ];

    private static F.Scenario S(string token, string given) =>
        new(token, given, $"the tester runs check {token}", $"the result of {token} is recorded (FR-001)", ["FR-001"]);

    public static F.Application App { get; } = new(Name, Wrapped: true, WithSource: true, Specs:
    [
        new("Ordering/specs/001-orders/spec.md", "Ordering", "001-orders", "Orders",
            [new("US1", "Place an order", "P1", [S("ERI-ORD1-US1-S1", "a customer with a basket"), S("ERI-ORD1-US1-S2", "an empty basket")])], ["FR-001"]),
        new("Shipping/specs/001-dispatch/spec.md", "Shipping", "001-dispatch", "Dispatch",
            [new("US1", "Dispatch a shipment", "P1", [S("ERI-SHP1-US1-S1", "a packed shipment")])], ["FR-001"]),
    ]);

    /// <summary>Version 2 of <see cref="App"/>: the expected result of ERI-ORD1-US1-S1 changed (same Given/When, so the same source identity);
    /// everything else identical. A choice made on v1 must continue (IMP-04 in the browser).</summary>
    public static F.Application AppV2 { get; } = App with
    {
        Specs = [App.Specs[0] with { Stories = [App.Specs[0].Stories[0] with { Scenarios = [App.Specs[0].Stories[0].Scenarios[0] with { Then = "the order is confirmed by e-mail (FR-001)" },
            App.Specs[0].Stories[0].Scenarios[1]] }] }, App.Specs[1]],
    };

    /// <summary>A second application with documents only (no contracts): switching to it must replace every technical figure.</summary>
    public static F.Application Other { get; } = new("Fornax", Wrapped: true, Specs:
    [
        new("Desk/specs/001-desk/spec.md", "Desk", "001-desk", "Desk", [new("US1", "Book a desk", "P1", [S("FOR-DSK1-US1-S1", "a free desk")])], ["FR-001"]),
    ]);

    private const string OpenApi = """
        openapi: 3.0.3
        info:
          title: Ordering API
          version: 1.0.0
        paths:
          /orders:
            get:
              operationId: listOrders
              summary: List orders
              responses:
                '200':
                  description: The orders
            post:
              operationId: createOrder
              summary: Create an order
              requestBody:
                required: true
                content:
                  application/json:
                    schema:
                      type: object
              responses:
                '201':
                  description: Created
                '400':
                  description: Invalid order
          /orders/{id}:
            get:
              operationId: getOrder
              summary: Get one order
              parameters:
                - name: id
                  in: path
                  required: true
                  schema:
                    type: string
              responses:
                '200':
                  description: The order
                '404':
                  description: Not found
        """;

    private const string Schema = """
        type Shipment {
          id: ID!
          status: String!
        }

        type Query {
          shipment(id: ID!): Shipment
          shipments: [Shipment!]!
        }

        type Mutation {
          dispatchShipment(id: ID!): Shipment!
        }
        """;

    /// <summary>The archive: the documents and minimal project of <see cref="App"/> plus the two contracts.</summary>
    public static byte[] Archive(F.Application app)
    {
        var bytes = F.Archive(app);
        if (app.Name != Name) return bytes;
        using var buffer = new MemoryStream();
        buffer.Write(bytes);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            Write(zip, $"{Name}/{OrderingContract}", OpenApi);
            Write(zip, $"{Name}/{ShippingContract}", Schema);
        }
        return buffer.ToArray();
    }

    private static void Write(ZipArchive zip, string path, string text)
    {
        var entry = zip.CreateEntry(path);
        entry.LastWriteTime = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(text.Replace("\r\n", "\n"));
    }
}
