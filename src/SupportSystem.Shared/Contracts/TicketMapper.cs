using SupportSystem.Shared.Domain;

namespace SupportSystem.Shared.Contracts;

public static class TicketMapper
{
    public static TicketSummaryResponse ToSummary(Ticket ticket) => new(
        ticket.Id,
        ticket.UserId,
        ticket.SenderName,
        ticket.Title,
        ticket.Description,
        ticket.Priority.ToString(),
        ticket.AssignedTo,
        ticket.Status.ToString(),
        ticket.CorrelationId,
        ticket.CreatedAt,
        ticket.UpdatedAt);

    public static TicketDetailResponse ToDetail(Ticket ticket) => new(
        ticket.Id,
        ticket.UserId,
        ticket.SenderName,
        ticket.Title,
        ticket.Description,
        ticket.Priority.ToString(),
        ticket.AssignedTo,
        ticket.Status.ToString(),
        ticket.CorrelationId,
        ticket.CreatedAt,
        ticket.UpdatedAt,
        ticket.Histories
            .OrderBy(h => h.ChangedAt)
            .Select(h => new TicketHistoryResponse(
                h.Id,
                h.PreviousStatus?.ToString(),
                h.NewStatus.ToString(),
                h.PreviousAssignee,
                h.NewAssignee,
                h.ChangedBy,
                h.Note,
                h.CorrelationId,
                h.ChangedAt))
            .ToList());
}
