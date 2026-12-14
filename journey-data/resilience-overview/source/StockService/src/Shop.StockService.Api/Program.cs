// Synthetic journey source: StockService calls BankService with Polly v7 policies.
using Polly;
using Polly.Extensions.Http;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient("BankApi", client => client.BaseAddress = new Uri(builder.Configuration["BankApi:BaseUrl"]!))
    .AddPolicyHandler(HttpPolicyExtensions.HandleTransientHttpError()
        .WaitAndRetryAsync(2, attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt))))
    .AddPolicyHandler(Policy.TimeoutAsync<HttpResponseMessage>(3));

var app = builder.Build();
app.Run();
