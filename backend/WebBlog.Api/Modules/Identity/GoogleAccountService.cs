using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity.Models;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Dữ liệu danh tính đã xác minh từ handler Google ASP.NET Core (hoặc provider giả lập trong test host).
/// Không chứa access token hay client secret; chỉ các claim cần thiết để áp dụng quy tắc Spec I4.3–I4.5.
/// </summary>
public sealed record GoogleIdentity(string Subject, string Email, bool EmailVerified, string? Name);

/// <summary>
/// Nghiệp vụ đăng nhập/liên kết Google (P5). Mọi ghi dữ liệu đi qua WriteTransaction
/// (BEGIN IMMEDIATE, unique (Provider,Subject) và (UserId,Provider)), phiên cấp qua SessionService.
/// Không tự nâng quyền Admin và không tự ghép tài khoản chỉ vì email trùng.
/// </summary>
public sealed class GoogleAccountService(
    WriteTransaction writes, IPasswordHasher<AppUser> hasher, TimeProvider time)
{
    public const string Provider = "Google";

    public sealed record Outcome(
        GoogleOutcomeCode Code,
        int? UserId = null,
        string? SessionId = null,
        string? Role = null,
        bool? HasPassword = null)
    {
        public bool Succeeded => Code == GoogleOutcomeCode.Ok;
    }

    /// <summary>
    /// Đăng nhập bằng danh tính Google đã được handler xác minh.
    /// Google identity đã liên kết → đăng nhập tài khoản đó (kiểm khóa/xóa mềm/xác minh email/audience).
    /// Google identity mới + email đã xác minh + chưa trùng → tạo User thường (RoleId=1),
    /// EmailConfirmed=true, PasswordHash=null, ghi ExternalLogin và cấp phiên cùng transaction.
    /// </summary>
    public Task<Outcome> SignInAsync(GoogleIdentity identity, string audience, CancellationToken ct) =>
        // Mọi thao tác đọc/ghi (kể cả cấp phiên) nằm trong MỘT BEGIN IMMEDIATE để tránh
        // đọc snapshot cũ giữa hai transaction độc lập trên SQLite WAL và tránh transaction lồng.
        writes.RunAsync(async (db, token) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var linked = await db.ExternalLogins.AsNoTracking()
                .SingleOrDefaultAsync(l => l.Provider == Provider && l.Subject == identity.Subject, token);
            if (linked is not null)
            {
                var linkedOutcome = await SignInLinkedAsync(db, linked.UserId, audience, now, token);
                if (!linkedOutcome.Succeeded) return linkedOutcome;
                return await IssueSessionOutcomeAsync(db, linkedOutcome.UserId!.Value, now,
                    linkedOutcome.Role!, linkedOutcome.HasPassword ?? false, token);
            }

            // Không tự ghép theo email: nếu email trùng bất kỳ tài khoản nào (kể cả đã xóa mềm),
            // yêu cầu đăng nhập local rồi liên kết tại Trang tài khoản.
            var normalized = identity.Email.Trim().ToUpperInvariant();
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, token))
                return new Outcome(GoogleOutcomeCode.EmailConflict);

            if (!identity.EmailVerified)
                return new Outcome(GoogleOutcomeCode.EmailUnverified);

            var display = AccountNormalization.NormalizeDisplayName(
                string.IsNullOrWhiteSpace(identity.Name) ? $"Thành viên {Guid.NewGuid():N}"[..20] : identity.Name);
            if (display.Length is < 2 or > 80) display = "Thành viên Google";

            var user = new AppUser
            {
                Email = identity.Email.Trim(), NormalizedEmail = normalized, DisplayName = display,
                SearchText = AccountNormalization.BuildSearchText(display, identity.Email.Trim()),
                RoleId = Role.UserId, IsActive = true, EmailConfirmed = true, DeletedAt = null,
                PasswordHash = null, Version = 1, CreatedAt = now, UpdatedAt = now
            };
            db.Users.Add(user);
            await db.SaveChangesAsync(token);
            db.ExternalLogins.Add(new ExternalLogin
            {
                UserId = user.Id, Provider = Provider, Subject = identity.Subject, CreatedAt = now
            });
            await db.SaveChangesAsync(token);

            if (audience == "admin") return new Outcome(GoogleOutcomeCode.AdminRequired);
            return await IssueSessionOutcomeAsync(db, user.Id, now, "User", false, token);
        }, result => result.Code == GoogleOutcomeCode.Ok, ct);

    private async Task<Outcome> SignInLinkedAsync(BlogDbContext db, int userId, string audience,
        DateTime now, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || user.DeletedAt is not null || !user.IsActive)
            return new Outcome(GoogleOutcomeCode.AccountUnavailable);
        if (!user.EmailConfirmed)
            return new Outcome(GoogleOutcomeCode.EmailUnconfirmed);
        var role = await db.Roles.AsNoTracking().Where(r => r.Id == user.RoleId).Select(r => r.Code)
            .SingleOrDefaultAsync(ct);
        if (role is not ("User" or "Admin")) return new Outcome(GoogleOutcomeCode.AccountUnavailable);
        if (audience == "admin" && role != "Admin") return new Outcome(GoogleOutcomeCode.AdminRequired);
        return new Outcome(GoogleOutcomeCode.Ok, userId, null, role, !string.IsNullOrEmpty(user.PasswordHash));
    }

    private async Task<Outcome> IssueSessionOutcomeAsync(BlogDbContext db, int userId, DateTime now,
        string role, bool hasPassword, CancellationToken ct)
    {
        var session = await new SessionService(db, time).StartAsync(userId, null, ct);
        return session is null
            ? new Outcome(GoogleOutcomeCode.AccountUnavailable)
            : new Outcome(GoogleOutcomeCode.Ok, userId, session.Id, role, hasPassword);
    }

    /// <summary>
    /// Liên kết Google identity vào tài khoản đã đăng nhập (Spec I4.4).
    /// Yêu cầu proof một lần từ POST /me/google/link gắn đúng phiên/user; từ chối subject thuộc tài khoản khác,
    /// trùng liên kết, email chưa được Google xác minh, tài khoản khóa/xóa/chưa xác nhận.
    /// Không đổi role hay trạng thái tài khoản.
    /// </summary>
    public Task<Outcome> LinkAsync(int userId, string sessionId, GoogleIdentity identity,
        string expectedNonce, CancellationToken ct) =>
        writes.RunAsync(async (db, token) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, token);
            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return new Outcome(GoogleOutcomeCode.AccountUnavailable);

            if (!identity.EmailVerified) return new Outcome(GoogleOutcomeCode.EmailUnverified);
            if (!string.Equals(identity.Email.Trim(), user.Email, StringComparison.OrdinalIgnoreCase))
                return new Outcome(GoogleOutcomeCode.EmailMismatch);

            if (await db.ExternalLogins.AnyAsync(l => l.UserId == userId && l.Provider == Provider, token))
                return new Outcome(GoogleOutcomeCode.AlreadyLinked);

            if (await db.ExternalLogins.AnyAsync(l => l.Provider == Provider && l.Subject == identity.Subject, token))
                return new Outcome(GoogleOutcomeCode.SubjectTaken);

            db.ExternalLogins.Add(new ExternalLogin
            {
                UserId = userId, Provider = Provider, Subject = identity.Subject, CreatedAt = now
            });
            await db.SaveChangesAsync(token);
            return new Outcome(GoogleOutcomeCode.Ok, userId);
        }, result => result.Code == GoogleOutcomeCode.Ok, ct);

    /// <summary>
    /// Gỡ liên kết Google nếu tài khoản vẫn còn phương thức đăng nhập khác (PasswordHash hoặc external login khác).
    /// Không cho gỡ phương thức đăng nhập cuối cùng.
    /// </summary>
    public Task<Outcome> UnlinkAsync(int userId, CancellationToken ct) =>
        writes.RunAsync(async (db, token) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, token);
            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return new Outcome(GoogleOutcomeCode.AccountUnavailable);

            var google = await db.ExternalLogins.SingleOrDefaultAsync(
                l => l.UserId == userId && l.Provider == Provider, token);
            if (google is null) return new Outcome(GoogleOutcomeCode.NotLinked);

            var hasPassword = !string.IsNullOrEmpty(user.PasswordHash);
            var hasOtherExternal = await db.ExternalLogins.AnyAsync(
                l => l.UserId == userId && l.Provider != Provider, token);
            if (!hasPassword && !hasOtherExternal)
                return new Outcome(GoogleOutcomeCode.LastLoginMethod);

            db.ExternalLogins.Remove(google);
            await db.SaveChangesAsync(token);
            return new Outcome(GoogleOutcomeCode.Ok, userId, HasPassword: hasPassword);
        }, result => result.Code == GoogleOutcomeCode.Ok, ct);

    /// <summary>
    /// Đặt mật khẩu lần đầu cho tài khoản Google-only sau khi đã xác minh lại đúng Google subject
    /// với proof một lần gắn session (Spec I4.5). Trả phiên cần thu hồi sau commit.
    /// </summary>
    public Task<Outcome> SetupPasswordAsync(int userId, string sessionId, GoogleIdentity identity,
        string newPassword, CancellationToken ct) =>
        writes.RunAsync(async (db, token) =>
        {
            var now = time.GetUtcNow().UtcDateTime;
            // Xác minh lại user và session DB hiện tại trong cùng transaction.
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, token);
            if (user is null || !user.IsActive || !user.EmailConfirmed)
                return new Outcome(GoogleOutcomeCode.AccountUnavailable);
            // Kiểm tra thời hạn session hiện tại.
            var session = await db.AuthSessions.AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, token);
            if (session is null || session.ExpiresAt <= now)
                return new Outcome(GoogleOutcomeCode.AccountUnavailable);
            if (!string.IsNullOrEmpty(user.PasswordHash)) return new Outcome(GoogleOutcomeCode.PasswordExists);
            if (!identity.EmailVerified) return new Outcome(GoogleOutcomeCode.EmailUnverified);

            var linked = await db.ExternalLogins.AsNoTracking().SingleOrDefaultAsync(
                l => l.UserId == userId && l.Provider == Provider && l.Subject == identity.Subject, token);
            if (linked is null) return new Outcome(GoogleOutcomeCode.SubjectMismatch);

            user.PasswordHash = hasher.HashPassword(user, newPassword);
            user.Version++;
            user.UpdatedAt = now;
            await db.SaveChangesAsync(token);

            // Thu hồi mọi phiên trong cùng DbContext/transaction.
            await new SessionService(db, time).RevokeAllAsync(userId, token);

            return new Outcome(GoogleOutcomeCode.Ok, userId, sessionId);
        }, result => result.Code == GoogleOutcomeCode.Ok, ct);
}

public enum GoogleOutcomeCode
{
    Ok,
    EmailUnverified,
    EmailConflict,
    EmailMismatch,
    AccountUnavailable,
    EmailUnconfirmed,
    AdminRequired,
    AlreadyLinked,
    SubjectTaken,
    NotLinked,
    LastLoginMethod,
    PasswordExists,
    SubjectMismatch,
}
