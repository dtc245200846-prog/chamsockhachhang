using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SupportSystem.Shared.Contracts;
using SupportSystem.Shared.Data;
using SupportSystem.Shared.Domain;
using SupportSystem.Shared.Messaging;
using SupportSystem.SupportApi.Hubs;
using SupportSystem.SupportApi.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.SetIsOriginAllowed(_ => true)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials());
});

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Missing ConnectionStrings:DefaultConnection");

builder.Services.AddDbContext<SupportDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.Configure<RabbitMqOptions>(
    builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqConnectionProvider>();
builder.Services.AddSingleton<TicketPublisher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<TicketPublisher>());

var app = builder.Build();

app.UseCors();

await DatabaseInitializer.EnsureDatabaseReadyAsync(app.Services, app.Logger);

app.MapGet("/health", async (SupportDbContext db, CancellationToken ct) =>
{
    var dbHealthy = await db.Database.CanConnectAsync(ct);
    var status = dbHealthy ? "Healthy" : "Degraded";
    return Results.Ok(new
    {
        status,
        service = "support-api",
        database = dbHealthy ? "Connected" : "Disconnected",
        timestamp = DateTimeOffset.UtcNow
    });
});

app.MapPost("/tickets", async (
    CreateTicketRequest request,
    HttpContext httpContext,
    SupportDbContext db,
    TicketPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.UserId))
    {
        return Results.BadRequest(new { error = "UserId không được để trống." });
    }

    if (string.IsNullOrWhiteSpace(request.SenderName))
    {
        return Results.BadRequest(new { error = "SenderName (người gửi) không được để trống." });
    }

    if (string.IsNullOrWhiteSpace(request.Description))
    {
        return Results.BadRequest(new { error = "Description (nội dung yêu cầu) không được để trống." });
    }

    var correlationId = httpContext.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(correlationId))
    {
        correlationId = Guid.NewGuid().ToString("N")[..12];
    }

    var now = DateTimeOffset.UtcNow;
    var title = string.IsNullOrWhiteSpace(request.Title)
        ? request.Description.Trim().Length > 60
            ? request.Description.Trim()[..60] + "..."
            : request.Description.Trim()
        : request.Title.Trim();

    var ticket = new Ticket
    {
        Id = Guid.NewGuid(),
        UserId = request.UserId.Trim(),
        SenderName = request.SenderName.Trim(),
        Title = title,
        Description = request.Description.Trim(),
        Priority = request.Priority,
        AssignedTo = null,
        Status = TicketStatus.New,
        CorrelationId = correlationId,
        CreatedAt = now,
        UpdatedAt = now
    };

    ticket.Histories.Add(new TicketHistory
    {
        Id = Guid.NewGuid(),
        TicketId = ticket.Id,
        PreviousStatus = null,
        NewStatus = TicketStatus.New,
        PreviousAssignee = null,
        NewAssignee = null,
        ChangedBy = ticket.SenderName,
        Note = "Tiếp nhận yêu cầu hỗ trợ mới.",
        CorrelationId = correlationId,
        ChangedAt = now
    });

    db.Tickets.Add(ticket);
    await db.SaveChangesAsync(ct);

    logger.LogInformation(
        "Created Ticket {TicketId} for User {UserId} with Priority {Priority} (CorrelationId {CorrelationId})",
        ticket.Id,
        ticket.UserId,
        ticket.Priority,
        correlationId);

    var command = new TicketCreatedCommand(
        ticket.Id,
        ticket.UserId,
        ticket.SenderName,
        ticket.Title,
        ticket.Description,
        ticket.Priority.ToString(),
        correlationId,
        now);

    var published = await publisher.PublishTicketCreatedAsync(command, ct);

    httpContext.Response.Headers["X-Correlation-Id"] = correlationId;
    httpContext.Response.Headers["X-Queue-Status"] = published ? "Published" : "BufferedForRetry";

    return Results.Created($"/tickets/{ticket.Id}", TicketMapper.ToDetail(ticket));
});

app.MapGet("/tickets", async (
    TicketStatus? status,
    TicketPriority? priority,
    string? assignedTo,
    SupportDbContext db,
    CancellationToken ct) =>
{
    var query = db.Tickets.AsNoTracking().AsQueryable();

    if (status.HasValue)
    {
        query = query.Where(t => t.Status == status.Value);
    }

    if (priority.HasValue)
    {
        query = query.Where(t => t.Priority == priority.Value);
    }

    if (!string.IsNullOrWhiteSpace(assignedTo))
    {
        var assigneeFilter = assignedTo.Trim();
        query = query.Where(t => t.AssignedTo == assigneeFilter);
    }

    var tickets = await query
        .OrderByDescending(t => t.CreatedAt)
        .Select(t => TicketMapper.ToSummary(t))
        .ToListAsync(ct);

    return Results.Ok(tickets);
});

app.MapGet("/tickets/{id:guid}", async (
    Guid id,
    SupportDbContext db,
    CancellationToken ct) =>
{
    var ticket = await db.Tickets
        .AsNoTracking()
        .Include(t => t.Histories)
        .FirstOrDefaultAsync(t => t.Id == id, ct);

    return ticket is null
        ? Results.NotFound(new { error = $"Không tìm thấy ticket {id}." })
        : Results.Ok(TicketMapper.ToDetail(ticket));
});

app.MapPatch("/tickets/{id:guid}/status", async (
    Guid id,
    UpdateTicketStatusRequest request,
    HttpContext httpContext,
    SupportDbContext db,
    TicketPublisher publisher,
    ILogger<Program> logger,
    CancellationToken ct) =>
{
    var ticket = await db.Tickets
        .Include(t => t.Histories)
        .FirstOrDefaultAsync(t => t.Id == id, ct);

    if (ticket is null)
    {
        return Results.NotFound(new { error = $"Không tìm thấy ticket {id}." });
    }

    if (ticket.Status == TicketStatus.Resolved && request.Status != TicketStatus.Resolved)
    {
        return Results.BadRequest(new
        {
            error = "Ticket đã ở trạng thái Resolved, không thể chuyển ngược trạng thái."
        });
    }

    var correlationId = httpContext.Request.Headers["X-Correlation-Id"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(correlationId))
    {
        correlationId = Guid.NewGuid().ToString("N")[..12];
    }

    var previousStatus = ticket.Status;
    var previousAssignee = ticket.AssignedTo;
    var newAssignee = string.IsNullOrWhiteSpace(request.AssignedTo)
        ? ticket.AssignedTo
        : request.AssignedTo.Trim();
    var changedBy = string.IsNullOrWhiteSpace(request.ChangedBy)
        ? "SupportAgent"
        : request.ChangedBy.Trim();
    var note = string.IsNullOrWhiteSpace(request.Note)
        ? $"Cập nhật trạng thái từ {previousStatus} sang {request.Status}."
        : request.Note.Trim();

    if (previousStatus == request.Status && string.Equals(previousAssignee, newAssignee, StringComparison.Ordinal))
    {
        return Results.Ok(TicketMapper.ToDetail(ticket));
    }

    var now = DateTimeOffset.UtcNow;
    ticket.Status = request.Status;
    ticket.AssignedTo = newAssignee;
    ticket.UpdatedAt = now;

    var history = new TicketHistory
    {
        Id = Guid.NewGuid(),
        TicketId = ticket.Id,
        PreviousStatus = previousStatus,
        NewStatus = request.Status,
        PreviousAssignee = previousAssignee,
        NewAssignee = newAssignee,
        ChangedBy = changedBy,
        Note = note,
        CorrelationId = correlationId,
        ChangedAt = now
    };

    db.TicketHistories.Add(history);
    await db.SaveChangesAsync(ct);

    logger.LogInformation(
        "Updated Ticket {TicketId}: {PreviousStatus} -> {NewStatus}, Assignee {PreviousAssignee} -> {NewAssignee} (CorrelationId {CorrelationId})",
        ticket.Id,
        previousStatus,
        request.Status,
        previousAssignee ?? "(none)",
        newAssignee ?? "(none)",
        correlationId);

    var evt = new TicketChangedEvent(
        Guid.NewGuid(),
        ticket.Id,
        ticket.UserId,
        ticket.SenderName,
        ticket.Title,
        previousStatus != request.Status ? "TicketStatusChanged" : "TicketAssigneeChanged",
        previousStatus.ToString(),
        request.Status.ToString(),
        previousAssignee,
        newAssignee,
        changedBy,
        note,
        correlationId,
        now);

    await publisher.PublishTicketChangedAsync(evt, ct);

    httpContext.Response.Headers["X-Correlation-Id"] = correlationId;
    return Results.Ok(TicketMapper.ToDetail(ticket));
});

app.MapGet("/users/{userId}/tickets", async (
    string userId,
    SupportDbContext db,
    CancellationToken ct) =>
{
    var normalizedUserId = userId.Trim();
    var tickets = await db.Tickets
        .AsNoTracking()
        .Where(t => t.UserId == normalizedUserId)
        .OrderByDescending(t => t.CreatedAt)
        .Select(t => TicketMapper.ToSummary(t))
        .ToListAsync(ct);

    return Results.Ok(tickets);
});

app.MapHub<TicketHub>(TicketHub.HubRoute);

app.Run();
