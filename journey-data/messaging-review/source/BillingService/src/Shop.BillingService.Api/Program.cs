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
