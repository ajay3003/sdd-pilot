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
