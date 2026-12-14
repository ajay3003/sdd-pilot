// Synthetic journey source: the gateway in front of the services. Its routes (appsettings.json: orders with a 30 s route timeout and a
// 20 s activity timeout, stock with neither, so YARP's 100 s default applies) reach Resilience through Gateway Review (2026-12-14).
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
var app = builder.Build();
app.MapReverseProxy();
app.Run();
