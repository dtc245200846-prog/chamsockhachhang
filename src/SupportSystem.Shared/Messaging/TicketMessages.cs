namespace SupportSystem.Shared.Messaging;

public sealed record TicketCreatedCommand(
    Guid TicketId,
    string UserId,
    string SenderName,
    string Title,
    string Description,
    string Priority,
    string CorrelationId,
    DateTimeOffset CreatedAt);

public sealed record TicketChangedEvent(
    Guid EventId,
    Guid TicketId,
    string UserId,
    string SenderName,
    string Title,
    string EventType,
    string? PreviousStatus,
    string NewStatus,
    string? PreviousAssignee,
    string? NewAssignee,
    string ChangedBy,
    string Note,
    string CorrelationId,
    DateTimeOffset OccurredAt);
