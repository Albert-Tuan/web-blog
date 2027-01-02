namespace WebBlog.Api.Modules.Services;

/// <summary>Gói Premium. Hiện chỉ có một gói DD30: 29.000đ, 30 ngày, không tự gia hạn.</summary>
public class PremiumPlan
{
    public const string DefaultCode = "DD30";

    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public long PriceVnd { get; set; }
    public int DurationDays { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Một đơn mua Premium. Giá và số ngày chốt lúc tạo, đổi gói sau này không ảnh hưởng đơn cũ.</summary>
public class Payment
{
    public int Id { get; set; }

    /// <summary>Mã đơn gửi sang cổng thanh toán và hiện cho người mua.</summary>
    public string OrderRef { get; set; } = "";
    public int UserId { get; set; }
    public int PlanId { get; set; }
    public PremiumPlan? Plan { get; set; }

    /// <summary>Mã do trình duyệt sinh cho một lần bấm mua; gửi lại cùng mã không tạo đơn mới.</summary>
    public string ClientRequestId { get; set; } = "";
    public long AmountVnd { get; set; }
    public int DurationDays { get; set; }
    public string Provider { get; set; } = "";
    public string? ProviderTxnId { get; set; }
    public string Status { get; set; } = PaymentStatus.Pending;
    public DateTime CreatedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int Version { get; set; } = 1;
    public Subscription? Subscription { get; set; }
}

/// <summary>Pending chờ cổng xác nhận; Paid và Failed là trạng thái cuối.</summary>
public static class PaymentStatus
{
    public const string Pending = "Pending";
    public const string Paid = "Paid";
    public const string Failed = "Failed";
}

/// <summary>Kỳ Premium [StartsAt, EndsAt) của một đơn đã trả tiền. Chủ kỳ là Payment.UserId.</summary>
public class Subscription
{
    public int Id { get; set; }
    public int PaymentId { get; set; }
    public Payment? Payment { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
}
