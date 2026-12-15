using SupportSystem.NotificationService.Services;
using SupportSystem.Shared.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.Configure<SupportApiOptions>(
    builder.Configuration.GetSection(SupportApiOptions.SectionName));

builder.Services.AddSingleton<RabbitMqConnectionProvider>();
builder.Services.AddSingleton<SignalRNotifier>();
builder.Services.AddHostedService<TicketEventConsumer>();

var app = builder.Build();

app.MapGet("/health", (SignalRNotifier notifier) => Results.Ok(new
{
    status = "Healthy",
    service = "notification-service",
    signalRConnected = notifier.IsConnected,
    timestamp = DateTimeOffset.UtcNow
}));

app.Run();
