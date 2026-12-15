using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SupportSystem.Shared.Data;
using SupportSystem.Shared.Domain;
using SupportSystem.Shared.Messaging;

namespace SupportSystem.AssignmentWorker.Services;

public sealed class TicketAssignmentConsumer(
    IServiceScopeFactory scopeFactory,
    RabbitMqConnectionProvider connectionProvider,
    TicketAssignmentRuleEngine ruleEngine,
    IOptions<RabbitMqOptions> options,
    ILogger<TicketAssignmentConsumer> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var channel = await connectionProvider.CreateTopologyChannelAsync(stoppingToken);
                await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, eventArgs) =>
                {
                    await HandleMessageAsync(channel, eventArgs, stoppingToken);
                };

                var consumerTag = await channel.BasicConsumeAsync(
                    queue: _options.AssignmentQueue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "AssignmentWorker listening on queue {Queue} (ConsumerTag {ConsumerTag})",
                    _options.AssignmentQueue,
                    consumerTag);

                // Wait until channel closes or application stops.
                var channelClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                channel.ChannelShutdownAsync += (_, _) =>
                {
                    channelClosedTcs.TrySetResult();
                    return Task.CompletedTask;
                };

                using var reg = stoppingToken.Register(() => channelClosedTcs.TrySetCanceled(stoppingToken));
                await channelClosedTcs.Task;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "AssignmentWorker consumer loop interrupted. Reconnecting in 5s...");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleMessageAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken cancellationToken)
    {
        TicketCreatedCommand? command;
        try
        {
            var payload = Encoding.UTF8.GetString(eventArgs.Body.Span);
            command = JsonSerializer.Deserialize<TicketCreatedCommand>(payload, JsonOptions);
            if (command is null)
            {
                throw new InvalidOperationException("Deserialized TicketCreatedCommand was null.");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Invalid message payload on {Queue}. Routing to DLQ.", _options.AssignmentQueue);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: cancellationToken);
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SupportDbContext>();

            var ticket = await db.Tickets
                .FirstOrDefaultAsync(t => t.Id == command.TicketId, cancellationToken);

            if (ticket is null)
            {
                logger.LogWarning(
                    "Ticket {TicketId} not found in database yet (CorrelationId {CorrelationId}). Requeuing...",
                    command.TicketId,
                    command.CorrelationId);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: cancellationToken);
                return;
            }

            // Idempotent consumer check: skip if already assigned or moved past New.
            if (ticket.Status != TicketStatus.New || !string.IsNullOrWhiteSpace(ticket.AssignedTo))
            {
                logger.LogInformation(
                    "Ticket {TicketId} already has Status={Status}, AssignedTo={AssignedTo}. Skipping duplicate assignment.",
                    ticket.Id,
                    ticket.Status,
                    ticket.AssignedTo);
                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: cancellationToken);
                return;
            }

            var decision = ruleEngine.Decide(ticket.Priority, ticket.Title, ticket.Description);
            var previousStatus = ticket.Status;
            var previousAssignee = ticket.AssignedTo;
            var now = DateTimeOffset.UtcNow;

            ticket.AssignedTo = decision.Assignee;
            ticket.Status = TicketStatus.Assigned;
            ticket.UpdatedAt = now;

            db.TicketHistories.Add(new TicketHistory
            {
                Id = Guid.NewGuid(),
                TicketId = ticket.Id,
                PreviousStatus = previousStatus,
                NewStatus = TicketStatus.Assigned,
                PreviousAssignee = previousAssignee,
                NewAssignee = decision.Assignee,
                ChangedBy = "AssignmentWorker",
                Note = decision.Reason,
                CorrelationId = command.CorrelationId,
                ChangedAt = now
            });

            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation(
                "Assigned Ticket {TicketId} -> {Assignee}, Status {OldStatus} -> {NewStatus} (CorrelationId {CorrelationId})",
                ticket.Id,
                decision.Assignee,
                previousStatus,
                ticket.Status,
                command.CorrelationId);

            var ticketEvent = new TicketChangedEvent(
                Guid.NewGuid(),
                ticket.Id,
                ticket.UserId,
                ticket.SenderName,
                ticket.Title,
                "TicketAssigned",
                previousStatus.ToString(),
                ticket.Status.ToString(),
                previousAssignee,
                ticket.AssignedTo,
                "AssignmentWorker",
                decision.Reason,
                command.CorrelationId,
                now);

            var eventBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(ticketEvent, JsonOptions));
            var eventProps = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                CorrelationId = command.CorrelationId,
                MessageId = ticketEvent.EventId.ToString()
            };

            await channel.BasicPublishAsync(
                exchange: _options.EventExchange,
                routingKey: "ticket.assigned",
                mandatory: false,
                basicProperties: eventProps,
                body: eventBytes,
                cancellationToken: cancellationToken);

            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Error assigning Ticket {TicketId} (CorrelationId {CorrelationId}). Requeuing message...",
                command.TicketId,
                command.CorrelationId);
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: cancellationToken);
        }
    }
}
