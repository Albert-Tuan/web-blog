using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>Admin xem số liệu và đối chiếu giao dịch. Chỉ đọc, không có chức năng tự duyệt đơn.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Policy = IdentityModule.AdminOnlyPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AdminPaymentsController(PaymentService payments, DashboardService dashboard) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<DashboardResponse>> Dashboard(CancellationToken ct) => await dashboard.GetAsync(ct);

    [HttpGet("payments")]
    public async Task<ActionResult<PageResult<AdminPaymentSummary>>> List([FromQuery] PaymentQuery query, CancellationToken ct) =>
        Ok(await payments.ListAllAsync(query, ct));

    [HttpGet("payments/{orderRef}")]
    public async Task<ActionResult<AdminPaymentDetail>> Get(string orderRef, CancellationToken ct)
    {
        var payment = await payments.FindAsync(orderRef, ct);
        if (payment is null) return this.CodeProblem(404, "not_found", "Không tìm thấy giao dịch.");
        return new AdminPaymentDetail(payment.Id, payment.OrderRef, payment.UserId, payment.Plan!.Code, payment.AmountVnd, "VND",
            payment.Status, payment.CreatedAt, payment.PaidAt, payment.DurationDays,
            payment.Subscription?.StartsAt, payment.Subscription?.EndsAt, payment.Provider, Mask(payment.ProviderTxnId));
    }

    /// <summary>Chỉ hiện 4 số cuối, đủ để đối chiếu với trang merchant.</summary>
    private static string? Mask(string? value) => value?.Length > 4 ? $"****{value[^4..]}" : value;
}
