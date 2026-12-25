using Prometheus;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
var app = builder.Build();

var version = Environment.GetEnvironmentVariable("APP_VERSION") ?? "dev";

// Routing first, so the HTTP metrics know which endpoint handled each request.
app.UseRouting();
// Request count, duration histogram and in-flight requests, per endpoint and status code.
app.UseHttpMetrics();

app.MapGet("/", () => Results.Ok(new
{
    service = "hello-api",
    version,
    host = Environment.MachineName
}));

app.MapGet("/greet/{name}", (string name) => Results.Ok(new { message = Greeter.Greet(name) }));

app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready");

// Prometheus scrape endpoint, ONLY on the internal metrics port (9090).
// The Ingress routes to port 8080, so /metrics is never exposed publicly.
app.MapMetrics().RequireHost("*:9090");

app.Run();

public static class Greeter
{
    public static string Greet(string name) =>
        string.IsNullOrWhiteSpace(name) ? "Hello, stranger" : $"Hello, {name.Trim()}";
}
