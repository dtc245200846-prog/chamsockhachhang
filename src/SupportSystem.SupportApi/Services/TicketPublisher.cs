using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using SupportSystem.Shared.Messaging;

namespace SupportSystem.SupportApi.Services;

public sealed record PendingPublishItem(
    string Exchange,
    string RoutingKey,
    string PayloadJson,
    string CorrelationId,
    string MessageId);

public sealed class TicketPublisher(
    RabbitMqConnectionProvider connectionProvider,
    IOptions<RabbitMqOptions> options,
    ILogger<TicketPublisher> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;
    private readonly Channel<PendingPublishItem> _retryQueue = Channel.CreateUnbounded<PendingPublishItem>();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<bool> PublishTicketCreatedAsync(TicketCreatedCommand message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message, JsonOptions);
        var item = new PendingPublishItem(
            _options.CommandExchange,
            _options.AssignmentRoutingKey,
            json,
            message.CorrelationId,
            message.TicketId.ToString());

        return await TryPublishOrQueueAsync(item, cancellationToken);
    }

    public async Task<bool> PublishTicketChangedAsync(TicketChangedEvent message, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(message, JsonOptions);
        var item = new PendingPublishItem(
            _options.EventExchange,
            "ticket.status.changed",
            json,
            message.CorrelationId,
            message.EventId.ToString());

        return await TryPublishOrQueueAsync(item, cancellationToken);
    }

    private async Task<bool> TryPublishOrQueueAsync(PendingPublishItem item, CancellationToken cancellationToken)
    {
        try
        {
            await PublishInternalAsync(item, cancellationToken);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "RabbitMQ unavailable when publishing {RoutingKey} (CorrelationId {CorrelationId}). Queuing for background retry.",
                item.RoutingKey,
                item.CorrelationId);
            await _retryQueue.Writer.WriteAsync(item, cancellationToken);
            return false;
        }
    }

    private async Task PublishInternalAsync(PendingPublishItem item, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

        await using var channel = await connectionProvider.CreateTopologyChannelAsync(timeoutCts.Token);
        var body = Encoding.UTF8.GetBytes(item.PayloadJson);
        var props = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            CorrelationId = item.CorrelationId,
            MessageId = item.MessageId
        };

        await channel.BasicPublishAsync(
            exchange: item.Exchange,
            routingKey: item.RoutingKey,
            mandatory: false,
            basicProperties: props,
            body: body,
            cancellationToken: timeoutCts.Token);

        logger.LogInformation(
            "Published message {MessageId} to {Exchange}/{RoutingKey} (CorrelationId {CorrelationId})",
            item.MessageId,
            item.Exchange,
            item.RoutingKey,
            item.CorrelationId);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in _retryQueue.Reader.ReadAllAsync(stoppingToken))
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await PublishInternalAsync(item, stoppingToken);
                    logger.LogInformation(
                        "Recovered and published buffered message {MessageId} to {Exchange}/{RoutingKey} (CorrelationId {CorrelationId})",
                        item.MessageId,
                        item.Exchange,
                        item.RoutingKey,
                        item.CorrelationId);
                    break;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(
                        ex,
                        "Retry publish failed for {MessageId}. Waiting 5s before next attempt...",
                        item.MessageId);
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }
    }
}
