using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>Người dùng mua Premium và xem lịch sử đơn của chính mình.</summary>
[ApiController]
[Route("api")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class PaymentsController(
    PaymentService payments, IPaymentGateway gateway, ICurrentActor actor, TimeProvider clock) : ControllerBase
{
    [HttpPost("payments")]
    [EnableRateLimiting(ServicesModule.PaymentsRateLimit)]
    public async Task<ActionResult<PaymentCreated>> Create(CreatePaymentRequest request, CancellationToken ct)
    {
        if (actor.Value.IsAdmin) return this.CodeProblem(403, "member_only", "Admin đã đọc được mọi bài, không cần mua Premium.");
        if (!gateway.IsConfigured) return this.CodeProblem(503, "payment_unconfigured", "Cổng thanh toán chưa sẵn sàng.");

        var (result, payment) = await payments.CreateAsync(actor.Value.Id!.Value, request, ct);
        return result switch
        {
            CreatePaymentResult.Created => StatusCode(StatusCodes.Status201Created, ToResponse(payment!)),
            CreatePaymentResult.Existing => Ok(ToResponse(payment!)),
            CreatePaymentResult.PlanNotFound => this.CodeProblem(404, "plan_not_found", "Không tìm thấy gói Premium."),
            CreatePaymentResult.PlanInactive => this.CodeProblem(409, "plan_inactive", "Gói Premium đang tạm ngừng bán."),
            _ => this.CodeProblem(409, "request_conflict", "Mã yêu cầu này đã dùng cho gói khác."),
        };
    }

    [HttpGet("me/payments")]
    public async Task<ActionResult<PageResult<PaymentSummary>>> List([FromQuery] PaymentQuery query, CancellationToken ct) =>
        Ok(await payments.ListMineAsync(actor.Value.Id!.Value, query, ct));

    [HttpGet("me/payments/{orderRef}")]
    public async Task<ActionResult<PaymentDetail>> Get(string orderRef, CancellationToken ct)
    {
        var payment = await payments.FindAsync(orderRef, ct);
        // Đơn của người khác cũng trả 404 để không lộ là có đơn đó.
        if (payment is null || payment.UserId != actor.Value.Id)
            return this.CodeProblem(404, "not_found", "Không tìm thấy giao dịch.");
        return new PaymentDetail(payment.Id, payment.OrderRef, payment.Plan!.Code, payment.AmountVnd, "VND", payment.Status,
            payment.CreatedAt, payment.PaidAt, payment.DurationDays, payment.Subscription?.StartsAt, payment.Subscription?.EndsAt);
    }

    private PaymentCreated ToResponse(Payment payment)
    {
        var canCheckout = payment.Status == PaymentStatus.Pending && gateway.CanCheckout(payment, clock.GetUtcNow().UtcDateTime);
        var ip = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "127.0.0.1";
        return new PaymentCreated(payment.Id, payment.OrderRef, payment.Status,
            canCheckout ? gateway.CreateCheckoutUrl(payment, ip) : null);
    }
}
