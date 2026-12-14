using BirkNext.Api.Services.Integrations.ApplicationMessaging;
using BirkNext.SourceDomains;

namespace BirkNext.Api.Tests.Services.MessagingReview;

/// <summary>
/// A synthetic two-service shop (2026-12-14) that uses Wolverine over Azure Service Bus the ways a real solution does: fluent routes and policies,
/// attributes, a handler's own Configure method, a configured queue name, a computed one, an outbox via AutoApplyTransactions, a send outside a
/// handler without an outbox, dead-lettering turned off, and a retry without limit. Never M2LB-derived; no real names.
/// </summary>
internal static class MessagingReviewFixture
{
    private const string OrderDir = "OrderService/src/Shop.OrderService.Api/";
    private const string BillingDir = "BillingService/src/Shop.BillingService.Api/";

    public static string Csproj(params string[] packages) =>
        "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><ItemGroup>" + string.Concat(packages.Select(p => $"<PackageReference Include=\"{p}\" Version=\"3.0.0\" />")) + "</ItemGroup></Project>";

    public const string OrderProgram = """
        using Wolverine;
        using Wolverine.AzureServiceBus;
        using Wolverine.ErrorHandling;

        var builder = WebApplication.CreateBuilder(args);
        builder.Host.UseWolverine(opts =>
        {
            opts.UseAzureServiceBus(builder.Configuration.GetConnectionString("bus"));
            opts.PersistMessagesWithSqlServer(builder.Configuration.GetConnectionString("db"));
            opts.Policies.AutoApplyTransactions();
            opts.PublishMessage<OrderPlaced>().ToAzureServiceBusTopic("order-events");
            opts.PublishMessage<ShipOrder>().ToAzureServiceBusQueue(builder.Configuration["Messaging:ShippingQueue"] ?? "shipping");
            opts.ListenToAzureServiceBusQueue("payments").DefaultIncomingMessage<PaymentReceived>().Sequential();
            opts.ListenToAzureServiceBusSubscription("order-audit").FromTopic("order-events").DefaultIncomingMessage<OrderPlaced>();
            opts.ListenToAzureServiceBusQueue(QueueNames.ForStock()).DefaultIncomingMessage<StockReserved>();
            opts.Policies.OnException<TimeoutException>().RetryWithCooldown(100.Milliseconds(), 1.Seconds()).Then.MoveToErrorQueue();
        });
        builder.Build().Run();
        """;

    public const string OrderHandlers = """
        using Wolverine;
        using Wolverine.ErrorHandling;

        namespace Shop.OrderService;

        public record PaymentReceived(Guid OrderId);
        public record OrderPlaced(Guid OrderId);
        public record ShipOrder(Guid OrderId);
        public record StockReserved(Guid OrderId);

        public class PaymentReceivedHandler
        {
            public async Task Handle(PaymentReceived message, IMessageBus bus, OrderDb db)
            {
                var order = await db.FindAsync(message.OrderId);
                db.Update(order);
                await bus.PublishAsync(new ShipOrder(message.OrderId));
            }
        }

        public class OrderPlacedAuditHandler
        {
            [ScheduleRetry(typeof(IOException), 5, 30)]
            [MoveToErrorQueueOn(typeof(InvalidOperationException))]
            public void Handle(OrderPlaced message, AuditDb db)
            {
                db.Add(new AuditRow(message.OrderId));
            }
        }

        public class StockReservedHandler
        {
            public static void Configure(HandlerChain chain)
            {
                chain.OnException<TimeoutException>().RetryTimes(3);
            }

            public void Handle(StockReserved message) { }
        }

        public static class QueueNames
        {
            public static string ForStock() => Environment.GetEnvironmentVariable("STOCK_QUEUE") ?? "stock";
        }
        """;

    public const string BillingProgram = """
        using Wolverine;
        using Wolverine.AzureServiceBus;

        var builder = WebApplication.CreateBuilder(args);
        builder.Host.UseWolverine(opts =>
        {
            opts.UseAzureServiceBus(builder.Configuration.GetConnectionString("bus"));
            opts.PublishMessage<InvoiceCreated>().ToAzureServiceBusQueue("invoices");
            opts.ListenToAzureServiceBusQueue("billing-commands").DefaultIncomingMessage<ChargeCustomer>().DisableDeadLetterQueueing();
        });
        builder.Build().Run();
        """;

    public const string BillingCode = """
        using Wolverine;
        using Wolverine.ErrorHandling;

        namespace Shop.BillingService;

        public record ChargeCustomer(Guid CustomerId);
        public record InvoiceCreated(Guid InvoiceId);

        public class ChargeCustomerHandler
        {
            [RequeueOn(typeof(HttpRequestException))]
            public void Handle(ChargeCustomer message) { }
        }

        public class InvoiceCreatedHandler
        {
            public void Handle(InvoiceCreated message) { }
        }

        public class InvoiceController(IMessageBus bus, BillingDb db)
        {
            public async Task Post(Invoice invoice)
            {
                db.Add(invoice);
                await db.SaveChangesAsync();
                await bus.SendAsync(new InvoiceCreated(invoice.Id));
            }
        }
        """;

    public static List<SourceFile> Shop() =>
    [
        new(OrderDir + "Shop.OrderService.Api.csproj", Csproj("WolverineFx.AzureServiceBus", "WolverineFx.SqlServer")),
        new(OrderDir + "Program.cs", OrderProgram),
        new(OrderDir + "Handlers.cs", OrderHandlers),
        new(OrderDir + "appsettings.json", """{ "Messaging": { "ShippingQueue": "shipping-orders" } }"""),
        new(BillingDir + "Shop.BillingService.Api.csproj", Csproj("WolverineFx.AzureServiceBus")),
        new(BillingDir + "Program.cs", BillingProgram),
        new(BillingDir + "Billing.cs", BillingCode),
    ];

    public static string ShopFile(string name) => name switch
    {
        "order-handlers" => OrderDir + "Handlers.cs",
        "order-program" => OrderDir + "Program.cs",
        "billing" => BillingDir + "Billing.cs",
        _ => name,
    };

    // ── Terraform (as the infrastructure analyzer records it) ───────────────────────────────────────────────────────────

    private static SourceEnvironmentLabel Qa => new(SourceEnvironmentKind.QA, "qa");
    private static SourceEnvironmentLabel Tt02 => new(SourceEnvironmentKind.Test, "tt02");
    private static SourceEnvironmentLabel Prod => new(SourceEnvironmentKind.Production, "prod");
    private static SourceEnvironmentLabel Sandbox => new(SourceEnvironmentKind.Custom, "sandbox");

    private static InfrastructureResource Bus(string type, string logical, string name, int line, bool production = true, bool tt02 = true, params InfrastructureSetting[] settings) => new()
    {
        Id = $"root/azurerm_servicebus_{type}.{logical}", ResourceType = $"azurerm_servicebus_{type}", LogicalName = logical, Provider = "azurerm", File = "infra/servicebus.tf", Line = line,
        // Without a TT02 name the default name is not resolved (built per environment), so the environment files decide.
        DeclaredName = tt02 ? name : null, DeclaredNameResolved = tt02, Settings = [.. settings],
        EnvironmentNames = [new(Qa, name, "qa.tfvars"), .. tt02 ? [new InfrastructureEnvironmentName(Tt02, name, "tt02.tfvars")] : Array.Empty<InfrastructureEnvironmentName>(),
            .. production ? [new InfrastructureEnvironmentName(Prod, name, "prod.tfvars")] : Array.Empty<InfrastructureEnvironmentName>()],
    };

    /// <summary>QA and TT02 (+ production and an unknown «sandbox» environment that must never show).</summary>
    public static SourceEvidenceDomainsSnapshot Terraform() => new()
    {
        Infrastructure = new InfrastructureEvidence
        {
            Domain = SourceEvidenceDomain.Infrastructure,
            Resources =
            [
                Bus("topic", "order_events", "order-events", 1),
                Bus("subscription", "order_audit", "order-audit", 10, settings: new InfrastructureSetting("topic_id", "azurerm_servicebus_topic.order_events.id", "messaging", true)),
                Bus("queue", "payments", "payments", 20),
                // Only in QA: missing in TT02.
                Bus("queue", "invoices", "invoices", 30, tt02: false),
                Bus("queue", "billing_commands", "billing-commands", 40),
                // Declared, used by nobody.
                Bus("queue", "legacy_export", "legacy-export", 50),
                // Production only: hidden, counted.
                new InfrastructureResource
                {
                    Id = "root/azurerm_servicebus_queue.prod_only", ResourceType = "azurerm_servicebus_queue", LogicalName = "prod_only", File = "infra/servicebus.tf", Line = 60,
                    DeclaredName = "reconcile", DeclaredNameResolved = true, EnvironmentNames = [new(Prod, "reconcile", "prod.tfvars")],
                },
            ],
            Environments = [new(Qa, ["qa.tfvars"], "tfvars"), new(Tt02, ["tt02.tfvars"], "tfvars"), new(Prod, ["prod.tfvars"], "tfvars"), new(Sandbox, ["sandbox.tfvars"], "tfvars")],
        },
    };
}
