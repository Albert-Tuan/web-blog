using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Identity;

/// <summary>Dữ liệu tối thiểu đã xác minh của một phiên để dựng principal.</summary>
public sealed record SessionIdentity(int UserId, string PublicName, string? RoleCode, string SessionId);

/// <summary>
/// Kiểm cookie ứng dụng bằng một truy vấn: session_id khớp hàng phiên, phiên thuộc đúng user
/// trong claim, chưa hết hạn, user còn hoạt động và chưa xóa mềm. Trả dữ liệu dựng principal
/// từ DB hiện hành; chỉ đọc, không gia hạn ticket/hạn phiên và không xóa phiên của ai.
/// </summary>
public sealed class SessionValidator(BlogDbContext db, TimeProvider time)
{
    /// <summary>
    /// Role claim từ DB, whitelist đúng User/Admin (phân biệt hoa thường). Admin chỉ khi đã xác
    /// nhận email (P1); Admin chưa xác nhận không nhận claim và không bị tự đổi thành User.
    /// Role khác, null hoặc rỗng không được cấp claim. P2 mới chặn đăng nhập chung cho tài khoản
    /// chưa xác nhận.
    /// </summary>
    public static string? ResolvedRole(string? roleCode, bool emailConfirmed) =>
        roleCode switch
        {
            "Admin" => emailConfirmed ? "Admin" : null,
            "User" => "User",
            _ => null
        };

    /// <summary>Tên hiển thị công khai, không bao giờ lộ email; dùng chung với CurrentActor.</summary>
    public static string PublicName(int userId, string? displayName) =>
        string.IsNullOrWhiteSpace(displayName) || displayName.Contains('@')
            ? $"Thành viên {userId}"
            : displayName;

    /// <summary>Quy tắc dựng principal duy nhất, dùng cả khi cấp phiên lẫn khi xác minh request sau.</summary>
    /// <summary>Khoảng thời gian hiệu lực của xác thực mật khẩu gần đây (Spec v1.2, quyết định TL).</summary>
    public static readonly TimeSpan ReauthWindow = TimeSpan.FromMinutes(5);

    public static ClaimsPrincipal BuildPrincipal(SessionIdentity identity, string? reauthAt = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, identity.UserId.ToString()),
            new(ClaimTypes.Name, identity.PublicName ?? ""),
            new("session_id", identity.SessionId)
        };
        if (identity.RoleCode is not null) claims.Add(new Claim(ClaimTypes.Role, identity.RoleCode));
        if (reauthAt is not null)
        {
            claims.Add(new Claim("reauth", "password"));
            claims.Add(new Claim("reauth_time", reauthAt));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    public async Task<SessionIdentity?> ValidateAsync(string? sessionId, string? userIdClaim, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sessionId) || !int.TryParse(userIdClaim, out var userId)) return null;
        var now = time.GetUtcNow().UtcDateTime;

        // Một truy vấn validation: phiên + user + role + cờ xác nhận email.
        var state = await db.AuthSessions.AsNoTracking()
            .Where(session => session.Id == sessionId && session.UserId == userId && session.ExpiresAt > now)
            .Join(db.Users.AsNoTracking().Where(user => user.IsActive && user.DeletedAt == null),
                session => session.UserId, user => user.Id,
                (session, user) => new
                {
                    SessionId = session.Id, UserId = user.Id, user.DisplayName, user.EmailConfirmed,
                    RoleCode = db.Roles.Where(role => role.Id == user.RoleId).Select(role => role.Code).FirstOrDefault()
                })
            .SingleOrDefaultAsync(ct);
        if (state is null) return null;

        return new SessionIdentity(state.UserId, PublicName(state.UserId, state.DisplayName),
            ResolvedRole(state.RoleCode, state.EmailConfirmed), state.SessionId);
    }
}
