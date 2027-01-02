using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace WebBlog.Api.Modules.Services;

/// <summary>Cấu hình VNPAY, đọc từ biến môi trường Payment__Vnpay__*. Không ghi HashSecret vào repo.</summary>
public sealed class VnpayOptions
{
    public const string SectionName = "Payment:Vnpay";

    public string TmnCode { get; set; } = "";
    public string HashSecret { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
}

/// <summary>
/// VNPAY PAY 2.1.0. Tài liệu: https://sandbox.vnpayment.vn/apis/docs/thanh-toan-pay/pay.html
/// Chữ ký = HMAC SHA512 của các tham số vnp_ đã sắp xếp theo tên và mã hóa URL.
/// </summary>
public sealed class VnpayGateway(IOptions<VnpayOptions> options) : IPaymentGateway
{
    private static readonly TimeSpan CheckoutTime = TimeSpan.FromMinutes(15);
    private readonly VnpayOptions vnpay = options.Value;

    public string Provider => "VNPAY";

    public bool IsConfigured =>
        vnpay.TmnCode != "" && vnpay.HashSecret != ""
        && Uri.TryCreate(vnpay.BaseUrl, UriKind.Absolute, out _)
        && Uri.TryCreate(vnpay.ReturnUrl, UriKind.Absolute, out _);

    public bool CanCheckout(Payment payment, DateTime nowUtc) => nowUtc < payment.CreatedAt + CheckoutTime;

    public string CreateCheckoutUrl(Payment payment, string clientIp)
    {
        var data = new Dictionary<string, string>
        {
            ["vnp_Version"] = "2.1.0",
            ["vnp_Command"] = "pay",
            ["vnp_TmnCode"] = vnpay.TmnCode,
            // VNPAY tính theo đơn vị nhỏ hơn 100 lần; chỉ nhân ở đây và chỉ chia ở ReadNotification.
            ["vnp_Amount"] = (payment.AmountVnd * 100).ToString(CultureInfo.InvariantCulture),
            ["vnp_CurrCode"] = "VND",
            ["vnp_TxnRef"] = payment.OrderRef,
            ["vnp_OrderInfo"] = $"Thanh toan Premium DevDiary {payment.OrderRef}",
            ["vnp_OrderType"] = "other",
            ["vnp_Locale"] = "vn",
            ["vnp_IpAddr"] = clientIp,
            ["vnp_ReturnUrl"] = vnpay.ReturnUrl,
            ["vnp_CreateDate"] = VietnamTime(payment.CreatedAt),
            ["vnp_ExpireDate"] = VietnamTime(payment.CreatedAt + CheckoutTime),
        };
        var query = BuildQuery(data);
        return $"{vnpay.BaseUrl}?{query}&vnp_SecureHash={Sign(query)}";
    }

    public GatewayNotification? ReadNotification(IQueryCollection query)
    {
        var data = query.Where(item => item.Key.StartsWith("vnp_", StringComparison.Ordinal))
            .ToDictionary(item => item.Key, item => item.Value.ToString());
        data.Remove("vnp_SecureHash", out var signature);
        data.Remove("vnp_SecureHashType");

        // Kiểm chữ ký trước khi tin bất kỳ dữ liệu nào.
        if (!IsConfigured || !SameSignature(Sign(BuildQuery(data)), signature)) return null;
        if (data.GetValueOrDefault("vnp_TmnCode") != vnpay.TmnCode) return null;
        if (data.GetValueOrDefault("vnp_CurrCode", "VND") != "VND") return null;

        // Số tiền sai định dạng hoặc lẻ dưới 1 đồng thành -1 để không khớp với đơn nào.
        var amount = long.TryParse(data.GetValueOrDefault("vnp_Amount"), NumberStyles.None, CultureInfo.InvariantCulture, out var wire)
            && wire % 100 == 0 ? wire / 100 : -1;
        return new GatewayNotification(data.GetValueOrDefault("vnp_TxnRef", ""), amount,
            data.GetValueOrDefault("vnp_TransactionNo"),
            ReadResult(data.GetValueOrDefault("vnp_ResponseCode"), data.GetValueOrDefault("vnp_TransactionStatus")));
    }

    /// <summary>Thành công khi cả hai mã đều là 00. Thất bại khi cổng báo giao dịch lỗi (02).</summary>
    private static GatewayResult ReadResult(string? responseCode, string? transactionStatus) =>
        (responseCode, transactionStatus) switch
        {
            ("00", "00") => GatewayResult.Success,
            ("00" or "07" or null, _) => GatewayResult.Unclear,
            (_, "02") => GatewayResult.Failed,
            _ => GatewayResult.Unclear,
        };

    private static string BuildQuery(Dictionary<string, string> data) =>
        string.Join('&', data.Where(item => item.Value != "")
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => $"{WebUtility.UrlEncode(item.Key)}={WebUtility.UrlEncode(item.Value)}"));

    private string Sign(string text) => Convert.ToHexStringLower(
        HMACSHA512.HashData(Encoding.UTF8.GetBytes(vnpay.HashSecret), Encoding.UTF8.GetBytes(text)));

    private static bool SameSignature(string expected, string? actual) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes((actual ?? "").ToLowerInvariant()));

    /// <summary>VNPAY dùng giờ Việt Nam (GMT+7), định dạng yyyyMMddHHmmss.</summary>
    private static string VietnamTime(DateTime utc) =>
        utc.AddHours(7).ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
}
