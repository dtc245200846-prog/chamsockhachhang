var builder = WebApplication.CreateBuilder(args);

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    service = "web-client",
    timestamp = DateTimeOffset.UtcNow
}));

app.MapGet("/config", (IConfiguration config) =>
{
    var publicApiUrl = config["SupportApi:PublicUrl"] ?? "http://localhost:5001";
    return Results.Ok(new
    {
        supportApiUrl = publicApiUrl.TrimEnd('/')
    });
});

app.Run();
