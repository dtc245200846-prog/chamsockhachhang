using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SupportSystem.Shared.Contracts;
using SupportSystem.Shared.Messaging;

namespace SupportSystem.NotificationService.Services;

public sealed class TicketEventConsumer(
    RabbitMqConnectionProvider connectionProvider,
    SignalRNotifier notifier,
    IOptions<RabbitMqOptions> options,
    ILogger<TicketEventConsumer> logger) : BackgroundService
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
                    await HandleEventAsync(channel, eventArgs, stoppingToken);
                };

                var consumerTag = await channel.BasicConsumeAsync(
                    queue: _options.NotificationQueue,
                    autoAck: false,
                    consumer: consumer,
                    cancellationToken: stoppingToken);

                logger.LogInformation(
                    "NotificationService listening on queue {Queue} (ConsumerTag {ConsumerTag})",
                    _options.NotificationQueue,
                    consumerTag);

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
                logger.LogWarning(ex, "NotificationService consumer loop interrupted. Reconnecting in 5s...");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleEventAsync(
        IChannel channel,
        BasicDeliverEventArgs eventArgs,
        CancellationToken cancellationToken)
    {
        TicketChangedEvent? evt;
        try
        {
            var payload = Encoding.UTF8.GetString(eventArgs.Body.Span);
            evt = JsonSerializer.Deserialize<TicketChangedEvent>(payload, JsonOptions);
            if (evt is null)
            {
                throw new InvalidOperationException("Deserialized TicketChangedEvent was null.");
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Invalid event payload on {Queue}. Routing to DLQ.", _options.NotificationQueue);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: cancellationToken);
            return;
        }

        try
        {
            logger.LogInformation(
                "Received event {EventType} for Ticket {TicketId} (Status {OldStatus} -> {NewStatus}, CorrelationId {CorrelationId})",
                evt.EventType,
                evt.TicketId,
                evt.PreviousStatus ?? "(none)",
                evt.NewStatus,
                evt.CorrelationId);

            var notification = new TicketRealtimeNotification(
                evt.EventId,
                evt.TicketId,
                evt.UserId,
                evt.SenderName,
                evt.Title,
                evt.EventType,
                evt.PreviousStatus,
                evt.NewStatus,
                evt.PreviousAssignee,
                evt.NewAssignee,
                evt.ChangedBy,
                evt.Note,
                evt.CorrelationId,
                evt.OccurredAt);

            await notifier.SendNotificationAsync(notification, cancellationToken);
            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to deliver SignalR notification for Ticket {TicketId} (CorrelationId {CorrelationId}). Requeuing event...",
                evt.TicketId,
                evt.CorrelationId);
            await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken: cancellationToken);
        }
    }
}
