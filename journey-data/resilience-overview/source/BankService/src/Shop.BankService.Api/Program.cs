// Synthetic journey source: BankService is the end of every path; it calls nobody.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.MapGet("/health", () => "ok");
app.Run();
