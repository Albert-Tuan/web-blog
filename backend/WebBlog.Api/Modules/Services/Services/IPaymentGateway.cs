namespace WebBlog.Api.Modules.Services;

/// <summary>Cổng thanh toán. Đổi cổng khác chỉ cần viết class mới; test thay bằng bản giả.</summary>
public interface IPaymentGateway
{
    string Provider { get; }
    bool IsConfigured { get; }

    /// <summary>Tạo địa chỉ trang thanh toán từ đơn đã lưu.</summary>
    string CreateCheckoutUrl(Payment payment, string clientIp);

    /// <summary>Đơn còn trong thời gian cho phép thanh toán hay không.</summary>
    bool CanCheckout(Payment payment, DateTime nowUtc);

    /// <summary>Đọc thông báo của cổng. Trả null khi chữ ký hoặc merchant không khớp.</summary>
    GatewayNotification? ReadNotification(IQueryCollection query);
}

/// <summary>Unclear: cổng chưa chốt kết quả (đang xử lý, nghi ngờ gian lận...), không được đổi trạng thái đơn.</summary>
public enum GatewayResult { Success, Failed, Unclear }

public sealed record GatewayNotification(string OrderRef, long AmountVnd, string? TransactionId, GatewayResult Result);
