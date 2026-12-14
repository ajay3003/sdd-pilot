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
