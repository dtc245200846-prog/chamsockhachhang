using SupportSystem.Shared.Domain;

namespace SupportSystem.AssignmentWorker.Services;

public sealed record AssignmentDecision(string Assignee, string Reason);

public sealed class TicketAssignmentRuleEngine
{
    private static readonly string[] BillingKeywords =
    [
        "payment", "billing", "invoice", "refund", "charge",
        "thanh toán", "hóa đơn", "hoàn tiền", "chuyển khoản", "giao dịch"
    ];

    private static readonly string[] TechnicalKeywords =
    [
        "bug", "error", "crash", "login", "api", "server", "500", "timeout",
        "lỗi", "đăng nhập", "mật khẩu", "treo", "không truy cập", "sập"
    ];

    private static readonly string[] CustomerCareKeywords =
    [
        "account", "upgrade", "guide", "profile",
        "tài khoản", "tư vấn", "hướng dẫn", "nâng cấp", "gia hạn"
    ];

    public AssignmentDecision Decide(TicketPriority priority, string title, string description)
    {
        var text = $"{title} {description}".ToLowerInvariant();

        if (priority == TicketPriority.Critical)
        {
            return new AssignmentDecision(
                "VIP-Escalation-Team",
                "Mức ưu tiên Critical -> phân công tự động cho nhóm phản ứng nhanh VIP-Escalation-Team.");
        }

        if (ContainsAny(text, BillingKeywords))
        {
            return new AssignmentDecision(
                "Billing-Team",
                "Phát hiện từ khóa thanh toán/hóa đơn -> phân công tự động cho Billing-Team.");
        }

        if (ContainsAny(text, TechnicalKeywords))
        {
            return new AssignmentDecision(
                "Technical-Support-Team",
                "Phát hiện từ khóa sự cố kỹ thuật -> phân công tự động cho Technical-Support-Team.");
        }

        if (ContainsAny(text, CustomerCareKeywords))
        {
            return new AssignmentDecision(
                "Customer-Care-Team",
                "Phát hiện từ khóa tài khoản/tư vấn -> phân công tự động cho Customer-Care-Team.");
        }

        if (priority == TicketPriority.High)
        {
            return new AssignmentDecision(
                "Senior-Support-Tier2",
                "Mức ưu tiên High -> phân công tự động cho Senior-Support-Tier2.");
        }

        return new AssignmentDecision(
            "General-Support-Tier1",
            "Áp dụng quy tắc mặc định -> phân công tự động cho General-Support-Tier1.");
    }

    private static bool ContainsAny(string text, string[] keywords) =>
        keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));
}
