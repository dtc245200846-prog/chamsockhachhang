using SupportSystem.AssignmentWorker.Services;
using SupportSystem.Shared.Domain;
using Xunit;

namespace SupportSystem.Tests;

public class TicketAssignmentRuleEngineTests
{
    private readonly TicketAssignmentRuleEngine _engine = new();

    [Theory]
    [InlineData(TicketPriority.Critical, "Thanh toán lỗi", "Không thanh toán được", "VIP-Escalation-Team")]
    [InlineData(TicketPriority.High, "Lỗi hóa đơn", "Cần hoàn tiền giao dịch", "Billing-Team")]
    [InlineData(TicketPriority.Medium, "Lỗi API", "Server trả 500 khi đăng nhập", "Technical-Support-Team")]
    [InlineData(TicketPriority.Low, "Nâng cấp gói", "Nhờ hướng dẫn tài khoản", "Customer-Care-Team")]
    [InlineData(TicketPriority.High, "Yêu cầu kiểm tra", "Xử lý gấp giúp tôi", "Senior-Support-Tier2")]
    [InlineData(TicketPriority.Low, "Câu hỏi chung", "Cho mình hỏi giờ làm việc", "General-Support-Tier1")]
    public void Decide_ReturnsExpectedAssignee_ForPriorityAndKeywords(
        TicketPriority priority,
        string title,
        string description,
        string expectedAssignee)
    {
        var decision = _engine.Decide(priority, title, description);

        Assert.Equal(expectedAssignee, decision.Assignee);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason));
    }
}
