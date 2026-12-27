using Microsoft.EntityFrameworkCore;
using SupportSystem.Shared.Contracts;
using SupportSystem.Shared.Data;
using SupportSystem.Shared.Domain;
using SupportSystem.Shared.Messaging;
using Xunit;

namespace SupportSystem.Tests;

public class TicketDomainAndMapperTests
{
    [Fact]
    public async Task SupportDbContext_PersistsTicketAndOrdersHistoryChronologically()
    {
        var options = new DbContextOptionsBuilder<SupportDbContext>()
            .UseInMemoryDatabase(databaseName: $"support_test_{Guid.NewGuid()}")
            .Options;

        var ticketId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.Zero);
        var t1 = t0.AddMinutes(1);
        var t2 = t0.AddMinutes(5);
        var correlationId = CorrelationIdConstants.Generate();

        await using (var db = new SupportDbContext(options))
        {
            var ticket = new Ticket
            {
                Id = ticketId,
                UserId = "user-99",
                SenderName = "Trần Thị Bình",
                Title = "Lỗi đăng nhập",
                Description = "Không đăng nhập được vào cổng khách hàng",
                Priority = TicketPriority.High,
                AssignedTo = "Technical-Support-Team",
                Status = TicketStatus.InProgress,
                CorrelationId = correlationId,
                CreatedAt = t0,
                UpdatedAt = t2
            };

            // Intentionally add histories out of chronological order to verify ToDetail sorting.
            ticket.Histories.Add(new TicketHistory
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                PreviousStatus = TicketStatus.Assigned,
                NewStatus = TicketStatus.InProgress,
                PreviousAssignee = "Technical-Support-Team",
                NewAssignee = "Technical-Support-Team",
                ChangedBy = "agent.nam",
                Note = "Đang kiểm tra log",
                CorrelationId = correlationId,
                ChangedAt = t2
            });
            ticket.Histories.Add(new TicketHistory
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                PreviousStatus = null,
                NewStatus = TicketStatus.New,
                ChangedBy = "Trần Thị Bình",
                Note = "Tiếp nhận yêu cầu",
                CorrelationId = correlationId,
                ChangedAt = t0
            });
            ticket.Histories.Add(new TicketHistory
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                PreviousStatus = TicketStatus.New,
                NewStatus = TicketStatus.Assigned,
                NewAssignee = "Technical-Support-Team",
                ChangedBy = "AssignmentWorker",
                Note = "Phân công tự động",
                CorrelationId = correlationId,
                ChangedAt = t1
            });

            db.Tickets.Add(ticket);
            await db.SaveChangesAsync();
        }

        await using (var verifyDb = new SupportDbContext(options))
        {
            var saved = await verifyDb.Tickets
                .AsNoTracking()
                .Include(t => t.Histories)
                .SingleAsync(t => t.Id == ticketId);

            var detail = TicketMapper.ToDetail(saved);
            var summary = TicketMapper.ToSummary(saved);

            Assert.Equal("user-99", summary.UserId);
            Assert.Equal("InProgress", detail.Status);
            Assert.Equal(3, detail.Histories.Count);
            Assert.Equal("New", detail.Histories[0].NewStatus);
            Assert.Equal("Assigned", detail.Histories[1].NewStatus);
            Assert.Equal("InProgress", detail.Histories[2].NewStatus);
        }
    }

    [Fact]
    public void CorrelationId_Generate_ReturnsNonEmpty12CharToken()
    {
        var id = CorrelationIdConstants.Generate();

        Assert.Equal(12, id.Length);
        Assert.DoesNotContain("-", id);
    }
}
