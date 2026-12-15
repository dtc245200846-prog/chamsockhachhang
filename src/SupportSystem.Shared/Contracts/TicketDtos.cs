using SupportSystem.Shared.Domain;

namespace SupportSystem.Shared.Contracts;

public sealed record CreateTicketRequest(
    string UserId,
    string SenderName,
    string? Title,
    string Description,
    TicketPriority Priority = TicketPriority.Medium);

public sealed record UpdateTicketStatusRequest(
    TicketStatus Status,
    string? AssignedTo,
    string? ChangedBy,
    string? Note);

public sealed record TicketHistoryResponse(
    Guid Id,
    string? PreviousStatus,
    string NewStatus,
    string? PreviousAssignee,
    string? NewAssignee,
    string ChangedBy,
    string Note,
    string CorrelationId,
    DateTimeOffset ChangedAt);

public sealed record TicketSummaryResponse(
    Guid Id,
    string UserId,
    string SenderName,
    string Title,
    string Description,
    string Priority,
    string? AssignedTo,
    string Status,
    string CorrelationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record TicketDetailResponse(
    Guid Id,
    string UserId,
    string SenderName,
    string Title,
    string Description,
    string Priority,
    string? AssignedTo,
    string Status,
    string CorrelationId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<TicketHistoryResponse> Histories);

public sealed record TicketRealtimeNotification(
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
