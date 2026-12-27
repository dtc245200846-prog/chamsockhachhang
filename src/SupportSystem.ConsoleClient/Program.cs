using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using SupportSystem.Shared.Contracts;
using SupportSystem.Shared.Domain;

var baseUrl = (args.FirstOrDefault() ?? Environment.GetEnvironmentVariable("SUPPORT_API_URL") ?? "http://localhost:5001").TrimEnd('/');
var userId = args.Skip(1).FirstOrDefault() ?? "console-user-01";

var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
jsonOptions.Converters.Add(new JsonStringEnumConverter());

Console.WriteLine("=== SupportTicketSystem Console Client (.NET 10) ===");
Console.WriteLine($"Support API: {baseUrl}");
Console.WriteLine($"UserId     : {userId}");
Console.WriteLine();

await using var hubConnection = new HubConnectionBuilder()
    .WithUrl($"{baseUrl}/hubs/tickets")
    .WithAutomaticReconnect()
    .AddJsonProtocol(p => p.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
    .Build();

var assignedSignal = new TaskCompletionSource<TicketRealtimeNotification>(TaskCreationOptions.RunContinuationsAsynchronously);

hubConnection.On<TicketRealtimeNotification>("ReceiveTicketNotification", notification =>
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine($"[SignalR] {notification.OccurredAt:HH:mm:ss} | {notification.EventType} | Ticket={notification.TicketId} | {notification.PreviousStatus} -> {notification.NewStatus} | Assignee={notification.NewAssignee} | Corr={notification.CorrelationId}");
    Console.ResetColor();

    if (notification.EventType == "TicketAssigned")
    {
        assignedSignal.TrySetResult(notification);
    }
});

await hubConnection.StartAsync();
await hubConnection.InvokeAsync("JoinUserGroup", userId);
Console.WriteLine($"Connected to SignalR Hub and joined group user:{userId}.");

using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };

// 1. POST /tickets
var createRequest = new CreateTicketRequest(
    UserId: userId,
    SenderName: "Console Demo User",
    Title: "Lỗi thanh toán từ Console Client",
    Description: "Khách hàng gặp lỗi thanh toán hóa đơn khi giao dịch qua ví điện tử.",
    Priority: TicketPriority.High);

var createResponse = await http.PostAsJsonAsync("/tickets", createRequest, jsonOptions);
createResponse.EnsureSuccessStatusCode();
var createdTicket = await createResponse.Content.ReadFromJsonAsync<TicketDetailResponse>(jsonOptions)
    ?? throw new InvalidOperationException("Failed to deserialize created ticket.");

Console.WriteLine($"[POST /tickets] Created Ticket {createdTicket.Id} | Status={createdTicket.Status} | CorrelationId={createdTicket.CorrelationId}");

// Wait up to 10s for AssignmentWorker + NotificationService SignalR push
var completed = await Task.WhenAny(assignedSignal.Task, Task.Delay(TimeSpan.FromSeconds(10)));
if (completed != assignedSignal.Task)
{
    Console.WriteLine("[Warn] Timed out waiting for SignalR TicketAssigned notification (proceeding anyway).");
}

// 2. PATCH /tickets/{id}/status
var updateRequest = new UpdateTicketStatusRequest(
    Status: TicketStatus.InProgress,
    AssignedTo: null,
    ChangedBy: "ConsoleAgent",
    Note: "Đang xử lý yêu cầu từ Console Client demo.");

var patchResponse = await http.PatchAsJsonAsync($"/tickets/{createdTicket.Id}/status", updateRequest, jsonOptions);
patchResponse.EnsureSuccessStatusCode();
var updatedTicket = await patchResponse.Content.ReadFromJsonAsync<TicketDetailResponse>(jsonOptions);
Console.WriteLine($"[PATCH /tickets/{createdTicket.Id}/status] Status={updatedTicket?.Status}");

await Task.Delay(TimeSpan.FromSeconds(1));

// 3. GET /tickets/{id}
var detail = await http.GetFromJsonAsync<TicketDetailResponse>($"/tickets/{createdTicket.Id}", jsonOptions);
if (detail is not null)
{
    Console.WriteLine();
    Console.WriteLine($"[GET /tickets/{detail.Id}] Status={detail.Status}, AssignedTo={detail.AssignedTo}, Histories={detail.Histories.Count}");
    foreach (var h in detail.Histories)
    {
        Console.WriteLine($"  - {h.ChangedAt:HH:mm:ss} | {h.PreviousStatus?.ToString() ?? "null"} -> {h.NewStatus} | By={h.ChangedBy} | {h.Note}");
    }
}

// 4. GET /users/{userId}/tickets
var userTickets = await http.GetFromJsonAsync<List<TicketSummaryResponse>>($"/users/{Uri.EscapeDataString(userId)}/tickets", jsonOptions);
Console.WriteLine();
Console.WriteLine($"[GET /users/{userId}/tickets] Total tickets for {userId}: {userTickets?.Count ?? 0}");
