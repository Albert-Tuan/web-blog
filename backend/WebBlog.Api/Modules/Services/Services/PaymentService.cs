using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

public enum CreatePaymentResult { Created, Existing, PlanNotFound, PlanInactive, RequestConflict }

public enum ConfirmResult { Confirmed, AlreadyConfirmed, OrderNotFound, InvalidAmount, NeedsReview }

/// <summary>Tạo đơn, ghi nhận kết quả từ cổng thanh toán và đọc danh sách đơn.</summary>
public class PaymentService(
    BlogDbContext db, WriteTransaction writes, IPaymentGateway gateway, TimeProvider clock, ILogger<PaymentService> logger)
{
    /// <summary>
    /// Lưu đơn Pending. WriteTransaction khóa ghi trước khi kiểm tra,
    /// nên bấm mua hai lần cùng lúc với cùng ClientRequestId vẫn chỉ có một đơn.
    /// </summary>
    public Task<(CreatePaymentResult Result, Payment? Payment)> CreateAsync(int userId, CreatePaymentRequest request, CancellationToken ct)
    {
        var requestId = request.ClientRequestId!.Value.ToString("D");
        return writes.RunAsync<(CreatePaymentResult, Payment?)>(async (writeDb, token) =>
        {
            var existing = await writeDb.Set<Payment>().Include(p => p.Plan)
                .SingleOrDefaultAsync(p => p.UserId == userId && p.ClientRequestId == requestId, token);
            if (existing is not null)
                return existing.Plan!.Code == request.PlanCode
                    ? (CreatePaymentResult.Existing, existing)
                    : (CreatePaymentResult.RequestConflict, null);

            var plan = await writeDb.Set<PremiumPlan>().SingleOrDefaultAsync(p => p.Code == request.PlanCode, token);
            if (plan is null) return (CreatePaymentResult.PlanNotFound, null);
            if (!plan.IsActive) return (CreatePaymentResult.PlanInactive, null);

            var now = clock.GetUtcNow().UtcDateTime;
            var payment = new Payment
            {
                OrderRef = "DD" + Convert.ToHexString(RandomNumberGenerator.GetBytes(10)),
                UserId = userId,
                PlanId = plan.Id,
                ClientRequestId = requestId,
                AmountVnd = plan.PriceVnd,
                DurationDays = plan.DurationDays,
                Provider = gateway.Provider,
                CreatedAt = now,
                UpdatedAt = now,
            };
            writeDb.Add(payment);
            await writeDb.SaveChangesAsync(token);
            return (CreatePaymentResult.Created, payment);
        }, ct: ct);
    }

    /// <summary>
    /// Ghi kết quả đã kiểm chữ ký. Đổi sang Paid và thêm kỳ Premium nằm trong cùng một transaction:
    /// lỗi giữa chừng thì hủy cả hai. Đơn đã kết thúc thì không đổi nữa.
    /// </summary>
    public Task<ConfirmResult> ConfirmAsync(GatewayNotification notification, CancellationToken ct) =>
        writes.RunAsync(async (writeDb, token) =>
        {
            var payment = await writeDb.Set<Payment>()
                .SingleOrDefaultAsync(p => p.OrderRef == notification.OrderRef && p.Provider == gateway.Provider, token);
            if (payment is null) return ConfirmResult.OrderNotFound;
            if (payment.AmountVnd != notification.AmountVnd) return ConfirmResult.InvalidAmount;

            if (payment.Status != PaymentStatus.Pending)
            {
                var sameResult = payment.Status == PaymentStatus.Paid
                    ? notification.Result == GatewayResult.Success && payment.ProviderTxnId == notification.TransactionId
                    : notification.Result == GatewayResult.Failed;
                if (!sameResult) LogReview(payment, notification);
                return ConfirmResult.AlreadyConfirmed;
            }

            if (notification.Result == GatewayResult.Unclear)
            {
                LogReview(payment, notification);
                return ConfirmResult.NeedsReview;
            }

            var now = clock.GetUtcNow().UtcDateTime;
            if (now < payment.CreatedAt) now = payment.CreatedAt;
            payment.ProviderTxnId = notification.TransactionId;
            payment.UpdatedAt = now;
            payment.Version++;

            if (notification.Result == GatewayResult.Failed)
            {
                payment.Status = PaymentStatus.Failed;
                await writeDb.SaveChangesAsync(token);
                return ConfirmResult.Confirmed;
            }

            var usedByAnotherOrder = await writeDb.Set<Payment>().AnyAsync(p => p.Id != payment.Id
                && p.Provider == payment.Provider && p.ProviderTxnId == notification.TransactionId
                && p.Status == PaymentStatus.Paid, token);
            if (string.IsNullOrEmpty(notification.TransactionId) || usedByAnotherOrder)
            {
                LogReview(payment, notification);
                return ConfirmResult.NeedsReview;
            }

            // Mua tiếp khi còn hạn thì kỳ mới nối vào cuối kỳ cũ.
            var lastEnd = await writeDb.Set<Subscription>()
                .Where(s => s.Payment!.UserId == payment.UserId && s.Payment.Status == PaymentStatus.Paid)
                .OrderByDescending(s => s.EndsAt).Select(s => (DateTime?)s.EndsAt).FirstOrDefaultAsync(token);
            var start = lastEnd > now ? lastEnd.Value : now;

            payment.Status = PaymentStatus.Paid;
            payment.PaidAt = now;
            writeDb.Add(new Subscription { PaymentId = payment.Id, StartsAt = start, EndsAt = start.AddDays(payment.DurationDays) });
            await writeDb.SaveChangesAsync(token);
            return ConfirmResult.Confirmed;
        }, commitWhen: result => result == ConfirmResult.Confirmed, ct);

    public Task<PageResult<PaymentSummary>> ListMineAsync(int userId, PaymentQuery query, CancellationToken ct) =>
        Filter(db.Set<Payment>().Where(p => p.UserId == userId), query, searchUserId: false)
            .Select(p => new PaymentSummary(p.Id, p.OrderRef, p.Plan!.Code, p.AmountVnd, "VND", p.Status, p.CreatedAt, p.PaidAt))
            .ToPageAsync(query, ct);

    public Task<PageResult<AdminPaymentSummary>> ListAllAsync(PaymentQuery query, CancellationToken ct) =>
        Filter(db.Set<Payment>(), query, searchUserId: true)
            .Select(p => new AdminPaymentSummary(p.Id, p.OrderRef, p.UserId, p.Plan!.Code, p.AmountVnd, "VND", p.Status, p.CreatedAt, p.PaidAt))
            .ToPageAsync(query, ct);

    public Task<Payment?> FindAsync(string orderRef, CancellationToken ct) =>
        db.Set<Payment>().AsNoTracking().Include(p => p.Plan).Include(p => p.Subscription)
            .SingleOrDefaultAsync(p => p.OrderRef == orderRef, ct);

    private static IQueryable<Payment> Filter(IQueryable<Payment> payments, PaymentQuery query, bool searchUserId)
    {
        payments = payments.AsNoTracking().Where(p => p.CreatedAt >= query.FromUtc && p.CreatedAt < query.EndUtc);
        if (query.Status is not null) payments = payments.Where(p => p.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = SearchKey.From(query.Search);
            var isNumber = int.TryParse(search, NumberStyles.None, CultureInfo.InvariantCulture, out var userId);
            payments = searchUserId && isNumber
                ? payments.Where(p => p.OrderRef.Contains(search) || p.UserId == userId)
                : payments.Where(p => p.OrderRef.Contains(search));
        }

        return (query.SortBy, query.SortOrder) switch
        {
            ("amountVnd", "asc") => payments.OrderBy(p => p.AmountVnd).ThenBy(p => p.Id),
            ("amountVnd", _) => payments.OrderByDescending(p => p.AmountVnd).ThenByDescending(p => p.Id),
            ("status", "asc") => payments.OrderBy(p => p.Status).ThenBy(p => p.Id),
            ("status", _) => payments.OrderByDescending(p => p.Status).ThenByDescending(p => p.Id),
            (_, "asc") => payments.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id),
            _ => payments.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id),
        };
    }

    /// <summary>Chỉ ghi mã đơn và trạng thái để đối chiếu với trang merchant, không ghi dữ liệu callback.</summary>
    private void LogReview(Payment payment, GatewayNotification notification) =>
        logger.LogWarning("Cần đối chiếu đơn {OrderRef}: đang {Status}, cổng báo {Result}.",
            payment.OrderRef, payment.Status, notification.Result);
}
