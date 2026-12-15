namespace SupportSystem.Shared.Messaging;

public class RabbitMqOptions
{
    public const string SectionName = "RabbitMQ";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";

    public string CommandExchange { get; set; } = "support.commands";
    public string EventExchange { get; set; } = "support.events";
    public string DeadLetterExchange { get; set; } = "support.dlx";

    public string AssignmentQueue { get; set; } = "ticket.assignment.queue";
    public string AssignmentRoutingKey { get; set; } = "ticket.created";
    public string AssignmentDeadLetterQueue { get; set; } = "ticket.assignment.dlq";

    public string NotificationQueue { get; set; } = "ticket.notifications.queue";
    public string NotificationRoutingKeyPattern { get; set; } = "ticket.*";
    public string NotificationDeadLetterQueue { get; set; } = "ticket.notifications.dlq";
}
