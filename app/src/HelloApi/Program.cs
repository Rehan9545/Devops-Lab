var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
var app = builder.Build();

var version = Environment.GetEnvironmentVariable("APP_VERSION") ?? "dev";

app.MapGet("/", () => Results.Ok(new
{
    service = "hello-api",
    version,
    host = Environment.MachineName
}));

app.MapGet("/greet/{name}", (string name) => Results.Ok(new { message = Greeter.Greet(name) }));

app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready");

app.Run();

public static class Greeter
{
    public static string Greet(string name) =>
        string.IsNullOrWhiteSpace(name) ? "Hello, stranger" : $"Hello, {name.Trim()}";
}
