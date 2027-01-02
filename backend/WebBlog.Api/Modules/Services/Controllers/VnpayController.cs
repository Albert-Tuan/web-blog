using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace WebBlog.Api.Modules.Services;

/// <summary>
/// Hai địa chỉ VNPAY gọi về. Ipn do máy chủ VNPAY gọi và là nơi duy nhất ghi nhận thanh toán.
/// VnpayReturn đi qua trình duyệt của khách nên chỉ dùng để chuyển sang trang kết quả.
/// </summary>
[ApiController]
[Route("api/payments/vnpay")]
[AllowAnonymous]
public class VnpayController(
    PaymentService payments, IPaymentGateway gateway, IConfiguration configuration, ILogger<VnpayController> logger) : ControllerBase
{
    [HttpGet("ipn")]
    public async Task<IActionResult> Ipn(CancellationToken ct)
    {
        try
        {
            var notification = gateway.ReadNotification(Request.Query);
            if (notification is null)
            {
                logger.LogWarning("Từ chối IPN: chữ ký hoặc merchant không khớp.");
                return Answer("97", "Invalid signature");
            }

            // Mã trả lời theo tài liệu VNPAY: 00 và 02 kết thúc, mã khác thì VNPAY gửi lại.
            return await payments.ConfirmAsync(notification, ct) switch
            {
                ConfirmResult.Confirmed => Answer("00", "Confirm Success"),
                ConfirmResult.AlreadyConfirmed => Answer("02", "Order already confirmed"),
                ConfirmResult.OrderNotFound => Answer("01", "Order not found"),
                ConfirmResult.InvalidAmount => Answer("04", "Invalid amount"),
                _ => Answer("99", "Unknown error"),
            };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError(error, "Xử lý IPN lỗi; VNPAY sẽ gửi lại.");
            return Answer("99", "Unknown error");
        }
    }

    [HttpGet("return")]
    public IActionResult VnpayReturn([FromQuery(Name = "vnp_TxnRef")] string? orderRef)
    {
        var origin = configuration["PublicOrigin"]?.TrimEnd('/') ?? "";
        Response.Headers.Location = $"{origin}/payment/result?orderRef={Uri.EscapeDataString(orderRef ?? "")}";
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    private JsonResult Answer(string code, string message) =>
        new(new Dictionary<string, string> { ["RspCode"] = code, ["Message"] = message });
}
