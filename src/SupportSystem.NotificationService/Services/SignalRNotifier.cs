using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SupportSystem.Shared.Contracts;

namespace SupportSystem.NotificationService.Services;

public sealed class SupportApiOptions
{
    public const string SectionName = "SupportApi";
    public string HubUrl { get; set; } = "http://localhost:5001/hubs/tickets";
}

public sealed class SignalRNotifier(
    IOptions<SupportApiOptions> options,
    ILogger<SignalRNotifier> logger) : IAsyncDisposable
{
    private readonly string _hubUrl = options.Value.HubUrl;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private HubConnection? _connection;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public async Task SendNotificationAsync(
        TicketRealtimeNotification notification,
        CancellationToken cancellationToken)
    {
        var connection = await EnsureConnectedAsync(cancellationToken);

        await connection.InvokeAsync("PublishTicketNotification", notification, cancellationToken);

        logger.LogInformation(
            "Pushed SignalR notification {EventType} for Ticket {TicketId} to {HubUrl} (CorrelationId {CorrelationId})",
            notification.EventType,
            notification.TicketId,
            _hubUrl,
            notification.CorrelationId);
    }

    private async Task<HubConnection> EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_connection is { State: HubConnectionState.Connected })
        {
            return _connection;
        }

        await _connectLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { State: HubConnectionState.Connected })
            {
                return _connection;
            }

            if (_connection is null)
            {
                _connection = new HubConnectionBuilder()
                    .WithUrl(_hubUrl)
                    .WithAutomaticReconnect([
                        TimeSpan.FromSeconds(1),
                        TimeSpan.FromSeconds(3),
                        TimeSpan.FromSeconds(5),
                        TimeSpan.FromSeconds(10)
                    ])
                    .AddJsonProtocol(protocol =>
                    {
                        protocol.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                    })
                    .Build();

                _connection.Reconnecting += ex =>
                {
                    logger.LogWarning(ex, "SignalR connection to {HubUrl} lost. Reconnecting...", _hubUrl);
                    return Task.CompletedTask;
                };

                _connection.Reconnected += connectionId =>
                {
                    logger.LogInformation("SignalR reconnected to {HubUrl} (ConnectionId {ConnectionId})", _hubUrl, connectionId);
                    return Task.CompletedTask;
                };
            }

            if (_connection.State == HubConnectionState.Disconnected)
            {
                logger.LogInformation("Connecting SignalR client to Support API Hub at {HubUrl}...", _hubUrl);
                await _connection.StartAsync(cancellationToken);
                logger.LogInformation("SignalR client connected to {HubUrl}.", _hubUrl);
            }

            return _connection;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        _connectLock.Dispose();
    }
}
