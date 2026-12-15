namespace SupportSystem.Shared.Domain;

public enum TicketStatus
{
    New = 0,
    Assigned = 1,
    InProgress = 2,
    Resolved = 3
}

public enum TicketPriority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}
