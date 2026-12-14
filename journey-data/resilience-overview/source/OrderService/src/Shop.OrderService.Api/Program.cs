// Synthetic journey source (Resilience overview): OrderService calls PaymentService (custom pipeline, options per environment, POST)
// and StockService (no resilience at all).
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<ResilienceOptions>(builder.Configuration.GetSection("Resilience"));

builder.Services.AddHttpClient<PaymentClient>(client =>
    {
        client.BaseAddress = new Uri(builder.Configuration["PaymentApi:BaseUrl"] ?? "http://localhost:5101");
    })
    .AddResilienceHandler("payment", (pipeline, context) =>
    {
        var options = context.ServiceProvider.GetRequiredService<IOptions<ResilienceOptions>>().Value;
        pipeline.AddRetry(new HttpRetryStrategyOptions
        {
            MaxRetryAttempts = options.RetryCount,
            BackoffType = DelayBackoffType.Exponential,
            Delay = TimeSpan.FromMilliseconds(options.RetryDelayMilliseconds),
            UseJitter = false,
        });
        pipeline.AddTimeout(TimeSpan.FromSeconds(options.TimeoutSeconds));
    });

builder.Services.AddHttpClient("StockApi", client => client.BaseAddress = new Uri(builder.Configuration["StockApi:BaseUrl"]!));

var app = builder.Build();
app.MapPost("/orders", async (PaymentClient payments) => await payments.PayAsync());
app.Run();

public sealed class PaymentClient(HttpClient http)
{
    public Task<HttpResponseMessage> PayAsync() => http.PostAsJsonAsync("/payments", new { Amount = 10 });
}
