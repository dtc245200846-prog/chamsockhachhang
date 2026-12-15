using Microsoft.EntityFrameworkCore;
using SupportSystem.AssignmentWorker.Services;
using SupportSystem.Shared.Data;
using SupportSystem.Shared.Messaging;

var builder = Host.CreateApplicationBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Missing ConnectionStrings:DefaultConnection");

builder.Services.AddDbContext<SupportDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqConnectionProvider>();
builder.Services.AddSingleton<TicketAssignmentRuleEngine>();
builder.Services.AddHostedService<TicketAssignmentConsumer>();

var host = builder.Build();

var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AssignmentWorker.Startup");
await DatabaseInitializer.EnsureDatabaseReadyAsync(host.Services, logger);

await host.RunAsync();
