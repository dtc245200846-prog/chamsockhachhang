using Microsoft.AspNetCore.SignalR;
using SupportSystem.Shared.Contracts;

namespace SupportSystem.SupportApi.Hubs;

public sealed class TicketHub(ILogger<TicketHub> logger) : Hub
{
    public const string HubRoute = "/hubs/tickets";

    public override async Task OnConnectedAsync()
    {
        logger.LogInformation("SignalR client connected: {ConnectionId}", Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation(
            exception,
            "SignalR client disconnected: {ConnectionId}",
            Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    public async Task JoinUserGroup(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        var groupName = GetUserGroup(userId.Trim());
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        logger.LogInformation("Connection {ConnectionId} joined group {Group}", Context.ConnectionId, groupName);
    }

    public async Task LeaveUserGroup(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        var groupName = GetUserGroup(userId.Trim());
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
        logger.LogInformation("Connection {ConnectionId} left group {Group}", Context.ConnectionId, groupName);
    }

    public async Task JoinTicketGroup(Guid ticketId)
    {
        var groupName = GetTicketGroup(ticketId);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        logger.LogInformation("Connection {ConnectionId} joined group {Group}", Context.ConnectionId, groupName);
    }

    public async Task JoinMonitors()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, "monitors");
        logger.LogInformation("Connection {ConnectionId} joined group monitors", Context.ConnectionId);
    }

    /// <summary>
    /// Invoked by Notification Service over SignalR to broadcast ticket events to relevant clients.
    /// </summary>
    public async Task PublishTicketNotification(TicketRealtimeNotification notification)
    {
        logger.LogInformation(
            "Relaying SignalR notification {EventType} for Ticket {TicketId} (User {UserId}, Status {Status}, CorrelationId {CorrelationId})",
            notification.EventType,
            notification.TicketId,
            notification.UserId,
            notification.NewStatus,
            notification.CorrelationId);

        var targetGroups = new[]
        {
            GetUserGroup(notification.UserId),
            GetTicketGroup(notification.TicketId),
            "monitors"
        };

        await Clients.Groups(targetGroups).SendAsync("ReceiveTicketNotification", notification);
    }

    public static string GetUserGroup(string userId) => $"user:{userId}";
    public static string GetTicketGroup(Guid ticketId) => $"ticket:{ticketId}";
}
