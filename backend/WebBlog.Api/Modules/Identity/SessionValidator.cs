using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Kiểm một danh tính cookie có còn hợp lệ không, bằng đúng một truy vấn:
/// session_id khớp hàng phiên, phiên thuộc đúng user trong claim, chưa hết hạn,
/// và user còn hoạt động (IsActive) và chưa xóa mềm (DeletedAt IS NULL).
/// Chỉ đọc, không bao giờ xóa phiên vì một cặp ID không khớp.
/// </summary>
public sealed class SessionValidator(BlogDbContext db, TimeProvider time)
{
    public async Task<bool> IsValidAsync(string? sessionId, string? userIdClaim, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sessionId) || !int.TryParse(userIdClaim, out var userId)) return false;
        var now = time.GetUtcNow().UtcDateTime;

        return await db.AuthSessions.AsNoTracking().AnyAsync(session =>
            session.Id == sessionId && session.UserId == userId && session.ExpiresAt > now &&
            db.Users.Any(user => user.Id == session.UserId && user.IsActive && user.DeletedAt == null), ct);
    }
}
