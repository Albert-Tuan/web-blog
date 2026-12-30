using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Đếm tài khoản dùng được cho dashboard: đang hoạt động, đã xác nhận email, chưa xóa mềm.
/// Gồm cả User và Admin; không phụ thuộc số phiên hay có mật khẩu. Khác memberCount ở P4
/// (đếm mọi tài khoản chưa xóa mềm). Lỗi DB và cancellation được ném lại, không trả 0 giả.
/// </summary>
public sealed class IdentityStats(WebBlog.Api.Data.BlogDbContext db) : IIdentityStats
{
    public Task<int> ActiveUsersAsync(CancellationToken ct) =>
        db.Users.CountAsync(user => user.IsActive && user.EmailConfirmed && user.DeletedAt == null, ct);
}
