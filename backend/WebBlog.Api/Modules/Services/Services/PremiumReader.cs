using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Services;

/// <summary>
/// Cho biết user còn Premium đến khi nào. Dùng chung cho GET /api/me/premium và quyền đọc bài của module Blog.
/// Chỉ đọc kỳ của đơn đã trả tiền; lỗi database được ném ra chứ không coi là hết hạn.
/// </summary>
public class PremiumReader(BlogDbContext db, ILogger<PremiumReader> logger) : IPremiumReader
{
    public async Task<DateTime?> ActiveUntilAsync(int userId, DateTime nowUtc, CancellationToken ct)
    {
        var periods = await db.Set<Subscription>().AsNoTracking()
            .Where(s => s.Payment!.UserId == userId && s.Payment.Status == PaymentStatus.Paid && s.EndsAt > nowUtc)
            .OrderBy(s => s.StartsAt).ThenBy(s => s.PaymentId)
            .Select(s => new { s.PaymentId, s.StartsAt, s.EndsAt })
            .ToListAsync(ct);

        // Bắt đầu từ kỳ đang hiệu lực rồi nối các kỳ liền nhau; gặp khoảng trống thì dừng.
        var activeUntil = nowUtc;
        foreach (var period in periods)
        {
            if (period.StartsAt > activeUntil) break;
            if (activeUntil != nowUtc && period.StartsAt < activeUntil)
                logger.LogError("Kỳ Premium của đơn {PaymentId} chồng lên kỳ trước; cần kiểm tra dữ liệu.", period.PaymentId);
            if (period.EndsAt > activeUntil) activeUntil = period.EndsAt;
        }
        return activeUntil > nowUtc ? activeUntil : null;
    }
}
