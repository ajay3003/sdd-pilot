// Synthetic journey source: PaymentService calls BankService with the standard handler (two values set, the rest are its defaults)
// and HttpClient.Timeout shorter than its retries can take.
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient("BankApi", client =>
    {
        client.BaseAddress = new Uri(builder.Configuration["BankApi:BaseUrl"]!);
        client.Timeout = TimeSpan.FromSeconds(20);
    })
    .AddStandardResilienceHandler(options =>
    {
        options.Retry.MaxRetryAttempts = 4;
        options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(15);
    });

var app = builder.Build();
app.Run();
