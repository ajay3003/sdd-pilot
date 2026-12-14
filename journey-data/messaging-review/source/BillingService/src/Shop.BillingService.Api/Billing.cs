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
