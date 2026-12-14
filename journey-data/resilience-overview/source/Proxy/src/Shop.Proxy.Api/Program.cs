// Synthetic journey source: the gateway in front of the services. Its routes belong to Gateway Review; Resilience shows the
// gateway layer as «not reviewed» until that review is wired in.
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
var app = builder.Build();
app.MapReverseProxy();
app.Run();
