using System.ComponentModel.DataAnnotations;

namespace WebBlog.Api.Modules.Services;

/// <summary>Chỉ nhận mã gói và mã lần bấm mua. Giá và người mua do server quyết định.</summary>
public class CreatePaymentRequest
{
    [Required(ErrorMessage = "Thiếu mã gói.")]
    public string PlanCode { get; set; } = "";

    [Required(ErrorMessage = "Thiếu mã yêu cầu.")]
    public Guid? ClientRequestId { get; set; }
}

public class PaymentQuery : ListQuery
{
    [AllowedValues(null, PaymentStatus.Pending, PaymentStatus.Paid, PaymentStatus.Failed, ErrorMessage = "Trạng thái không hợp lệ.")]
    public string? Status { get; set; }

    [AllowedValues("createdAt", "amountVnd", "status", ErrorMessage = "Cột sắp xếp không hợp lệ.")]
    public string SortBy { get; set; } = "createdAt";
}

public sealed record PremiumPlanResponse(string Code, string Name, long PriceVnd, int DurationDays, string Currency, bool IsActive);

public sealed record MyPremiumResponse(bool IsPremium, DateTime? ActiveUntil);

/// <summary>CheckoutUrl là null khi đơn đã kết thúc hoặc quá giờ thanh toán.</summary>
public sealed record PaymentCreated(int Id, string OrderRef, string Status, string? CheckoutUrl);

public sealed record PaymentSummary(int Id, string OrderRef, string PlanCode, long AmountVnd, string Currency,
    string Status, DateTime CreatedAt, DateTime? PaidAt);

public sealed record PaymentDetail(int Id, string OrderRef, string PlanCode, long AmountVnd, string Currency,
    string Status, DateTime CreatedAt, DateTime? PaidAt, int DurationDays, DateTime? StartsAt, DateTime? EndsAt);

public sealed record AdminPaymentSummary(int Id, string OrderRef, int UserId, string PlanCode, long AmountVnd, string Currency,
    string Status, DateTime CreatedAt, DateTime? PaidAt);

public sealed record AdminPaymentDetail(int Id, string OrderRef, int UserId, string PlanCode, long AmountVnd, string Currency,
    string Status, DateTime CreatedAt, DateTime? PaidAt, int DurationDays, DateTime? StartsAt, DateTime? EndsAt,
    string Provider, string? ProviderTxnId);

public sealed record DashboardResponse(int ActiveUsers, int PublishedPosts, int PaidOrders, long RevenueVnd, int NewContacts);
