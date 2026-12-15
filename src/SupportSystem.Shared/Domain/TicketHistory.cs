namespace SupportSystem.Shared.Domain;

public class TicketHistory
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TicketId { get; set; }
    public TicketStatus? PreviousStatus { get; set; }
    public TicketStatus NewStatus { get; set; }
    public string? PreviousAssignee { get; set; }
    public string? NewAssignee { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;

    public Ticket? Ticket { get; set; }
}
