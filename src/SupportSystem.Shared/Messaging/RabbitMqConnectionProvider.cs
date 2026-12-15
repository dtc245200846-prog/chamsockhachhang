using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace SupportSystem.Shared.Messaging;

public sealed class RabbitMqConnectionProvider(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqConnectionProvider> logger) : IAsyncDisposable
{
    private readonly RabbitMqOptions _options = options.Value;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            var factory = new ConnectionFactory
            {
                HostName = _options.HostName,
                Port = _options.Port,
                UserName = _options.UserName,
                Password = _options.Password,
                VirtualHost = _options.VirtualHost,
                AutomaticRecoveryEnabled = true,
                TopologyRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5)
            };

            const int maxAttempts = 10;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                try
                {
                    logger.LogInformation(
                        "Connecting to RabbitMQ at {Host}:{Port} (attempt {Attempt}/{MaxAttempts})...",
                        _options.HostName,
                        _options.Port,
                        attempt,
                        maxAttempts);

                    _connection = await factory.CreateConnectionAsync(cancellationToken);
                    logger.LogInformation("Connected to RabbitMQ successfully.");
                    return _connection;
                }
                catch (Exception ex) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
                {
                    var delay = TimeSpan.FromSeconds(Math.Min(15, attempt * 2));
                    logger.LogWarning(
                        ex,
                        "Failed to connect to RabbitMQ (attempt {Attempt}/{MaxAttempts}). Retrying in {DelaySeconds}s...",
                        attempt,
                        maxAttempts,
                        delay.TotalSeconds);
                    await Task.Delay(delay, cancellationToken);
                }
            }

            // Final attempt lets the exception bubble up with full context.
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async Task<IChannel> CreateTopologyChannelAsync(CancellationToken cancellationToken = default)
    {
        var connection = await GetConnectionAsync(cancellationToken);
        var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await RabbitMqTopology.DeclareAllAsync(channel, _options, cancellationToken);
        return channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        _connectionLock.Dispose();
    }
}

public static class RabbitMqTopology
{
    public static async Task DeclareAllAsync(
        IChannel channel,
        RabbitMqOptions options,
        CancellationToken cancellationToken = default)
    {
        await channel.ExchangeDeclareAsync(
            options.CommandExchange,
            ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            options.EventExchange,
            ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            options.DeadLetterExchange,
            ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        // Assignment queue + DLQ
        await channel.QueueDeclareAsync(
            options.AssignmentDeadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            options.AssignmentDeadLetterQueue,
            options.DeadLetterExchange,
            options.AssignmentDeadLetterQueue,
            cancellationToken: cancellationToken);

        var assignmentArgs = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = options.DeadLetterExchange,
            ["x-dead-letter-routing-key"] = options.AssignmentDeadLetterQueue
        };

        await channel.QueueDeclareAsync(
            options.AssignmentQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: assignmentArgs,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            options.AssignmentQueue,
            options.CommandExchange,
            options.AssignmentRoutingKey,
            cancellationToken: cancellationToken);

        // Notification queue + DLQ
        await channel.QueueDeclareAsync(
            options.NotificationDeadLetterQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            options.NotificationDeadLetterQueue,
            options.DeadLetterExchange,
            options.NotificationDeadLetterQueue,
            cancellationToken: cancellationToken);

        var notificationArgs = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = options.DeadLetterExchange,
            ["x-dead-letter-routing-key"] = options.NotificationDeadLetterQueue
        };

        await channel.QueueDeclareAsync(
            options.NotificationQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: notificationArgs,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            options.NotificationQueue,
            options.EventExchange,
            options.NotificationRoutingKeyPattern,
            cancellationToken: cancellationToken);
    }
}
