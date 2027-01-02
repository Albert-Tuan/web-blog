using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Models;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Nơi duy nhất cấp và thu hồi phiên. Thời gian nghiệp vụ lấy từ TimeProvider,
/// hạn tuyệt đối 8 giờ (không sliding), cùng một mốc now cho mỗi thao tác.
/// </summary>
public sealed class SessionService(BlogDbContext db, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    /// <summary>
    /// Tạo phiên trong giao dịch ngắn: kiểm trạng thái tài khoản trước và sau khi ghi,
    /// chạy thêm <paramref name="beforeCommit"/> (ví dụ ghi rehash mật khẩu) trong CÙNG giao dịch,
    /// chỉ commit khi tất cả thành công. Trả null (không cấp phiên) nếu tài khoản đã bị khóa
    /// hoặc xóa mềm giữa lúc đọc và lúc ghi; ném lại lỗi DB của bước ghi để bên gọi báo 500
    /// mà không phát cookie. Nếu bên gọi đã có giao dịch thì dùng lại và không tự commit giao dịch đó.
    /// </summary>
    public async Task<AuthSession?> StartAsync(int userId, string? previousSessionId, CancellationToken ct,
        Func<Task>? beforeCommit = null)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var ownsTransaction = db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction ? await db.Database.BeginTransactionAsync(ct) : null;

        try
        {
            if (!await IsUsableAsync(userId, ct))
            {
                if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
                return null;
            }

            // Chỉ dọn phiên hết hạn và phiên cũ của chính người này; không đụng phiên thiết bị khác.
            await db.AuthSessions
                .Where(session => session.ExpiresAt <= now || (session.Id == previousSessionId && session.UserId == userId))
                .ExecuteDeleteAsync(ct);

            var session = new AuthSession { Id = Guid.NewGuid().ToString("N"), UserId = userId, ExpiresAt = now.Add(Lifetime) };
            db.AuthSessions.Add(session);
            await db.SaveChangesAsync(ct);

            // Kiểm lại trong cùng giao dịch trước khi commit: trạng thái có thể đã đổi sau lần đọc đầu.
            if (!await IsUsableAsync(userId, ct))
            {
                if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
                db.ChangeTracker.Clear();
                return null;
            }

            if (beforeCommit is not null) await beforeCommit();

            if (transaction is not null) await transaction.CommitAsync(ct);
            return session;
        }
        catch
        {
            if (transaction is not null) await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Thu hồi mọi phiên của một user. Không tự mở/commit giao dịch để luồng khóa, xóa,
    /// đổi quyền hay mật khẩu sau này tái sử dụng trong cùng giao dịch nghiệp vụ.
    /// </summary>
    public Task<int> RevokeAllAsync(int userId, CancellationToken ct) =>
        db.AuthSessions.Where(session => session.UserId == userId).ExecuteDeleteAsync(ct);

    private Task<bool> IsUsableAsync(int userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.IsActive && user.DeletedAt == null, ct);
}
