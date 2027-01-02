using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Các thao tác quản trị cần transaction/kiểm phiên lại trong giao dịch: tạo Admin mới,
/// cập nhật hồ sơ, đặt lại mật khẩu Admin khác. Tái sử dụng WriteTransaction (không tạo helper thứ hai).
/// </summary>
public sealed class AdminWrites(WriteTransaction writes, EmailVerificationService verifications,
    IPasswordHasher<AppUser> hasher, IMailSender mail, TimeProvider time)
{
    public sealed record Failure(AdminOperationError Error, string? Message = null);

    /// <summary>Kết quả tạo Admin: chỉ thành công khi có User + token đã commit và mail đã gửi.</summary>
    public sealed record CreateAdminOutcome(
        AdminOperationError? Error = null,
        string? VerificationToken = null,
        bool MailSent = true)
    {
        public bool Succeeded => Error is null;
        public static CreateAdminOutcome Fail(AdminOperationError error) => new(error);
        public static CreateAdminOutcome Ok(string token, bool mailSent) => new(null, token, mailSent);
    }

    /// <summary>Kết quả đặt lại mật khẩu: phân biệt commit thành công với thông báo mail sau commit.</summary>
    public sealed record ResetPasswordOutcome(
        AdminOperationError? Error = null,
        bool PasswordChanged = false,
        bool NotificationSent = true)
    {
        public bool Succeeded => Error is null;
        public static ResetPasswordOutcome Fail(AdminOperationError error) => new(error);
        public static ResetPasswordOutcome Ok(bool notificationSent) => new(null, true, notificationSent);
    }

    /// <summary>Tạo Admin chờ xác minh email. Trùng email → 409; không nâng quyền tài khoản có sẵn.</summary>
    public async Task<CreateAdminOutcome> CreateAdminAsync(int callerId, string? sessionId,
        string email, string displayName, string password, CancellationToken ct)
    {
        var normalized = email.Trim().ToUpperInvariant();
        var display = AccountNormalization.NormalizeDisplayName(displayName);
        try
        {
            // User và EmailVerification cùng một WriteTransaction; mọi attempt dùng scope/rawToken riêng.
            var (error, rawToken) = await writes.RunAsync(async (db, token) =>
            {
                var callerError = await VerifyCallerAsync(db, callerId, sessionId, token);
                if (callerError is not null) return (callerError, (string?)null);

                if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, token))
                    return ((AdminOperationError?)AdminOperationError.DuplicateEmail, (string?)null);

                var now = time.GetUtcNow().UtcDateTime;
                var adminRoleId = await db.Roles.Where(r => r.Code == "Admin").Select(r => r.Id).SingleAsync(token);
                var user = new AppUser
                {
                    Email = email.Trim(), NormalizedEmail = normalized, DisplayName = display,
                    SearchText = AccountNormalization.BuildSearchText(display, email.Trim()),
                    RoleId = adminRoleId, IsActive = true, EmailConfirmed = false,
                    Version = 1, CreatedAt = now, UpdatedAt = now
                };
                user.PasswordHash = hasher.HashPassword(user, password);
                db.Users.Add(user);
                await db.SaveChangesAsync(token);
                // Token được thêm vào cùng DbContext/transaction, SaveChangesAsync trước khi commit.
                // Nếu insert token lỗi, WriteTransaction rollback cả User lẫn token.
                var issuedToken = EmailVerificationService.CreateToken(db, user.Id, now);
                await db.SaveChangesAsync(token);
                return ((AdminOperationError?)null, issuedToken);
            }, result => result.Item1 is null && result.Item2 is not null, ct);

            if (error is not null) return CreateAdminOutcome.Fail(error.Value);
            // Mail chỉ gửi SAU KHI transaction đã commit (không giữ SQLite write lock).
            // Lỗi mail không rollback: user vẫn chờ xác minh và có thể phục hồi bằng resend.
            try
            {
                await verifications.SendAsync(email.Trim(), rawToken!, ct);
                return CreateAdminOutcome.Ok(rawToken!, mailSent: true);
            }
            catch (Exception mailError) when (EmailVerificationService.IsMailFailure(mailError, ct))
            {
                return CreateAdminOutcome.Ok(rawToken!, mailSent: false);
            }
        }
        catch (DatabaseBusyException) { return CreateAdminOutcome.Fail(AdminOperationError.DatabaseBusy); }
        catch (DatabaseLockedException) { return CreateAdminOutcome.Fail(AdminOperationError.DatabaseLocked); }
    }

    /// <summary>Cập nhật hồ sơ người dùng khác (không đổi role/email). Version optimistic.</summary>
    public async Task<Failure?> UpdateUserAsync(int callerId, string? sessionId, int targetId,
        string displayName, int? birthYear, string? address, string? phoneNumber,
        int expectedVersion, CancellationToken ct)
    {
        var display = AccountNormalization.NormalizeDisplayName(displayName);
        var normalizedPhone = phoneNumber?.Trim();
        var addressTrimmed = address?.Trim();
        try
        {
            return await writes.RunAsync(async (db, token) =>
            {
                var callerError = await VerifyCallerAsync(db, callerId, sessionId, token);
                if (callerError is not null) return new Failure(callerError.Value);

                var user = await db.Users.SingleOrDefaultAsync(u => u.Id == targetId && u.DeletedAt == null, token);
                if (user is null) return new Failure(AdminOperationError.NotFound);
                if (user.Version != expectedVersion) return new Failure(AdminOperationError.StaleVersion);

                var now = time.GetUtcNow().UtcDateTime;
                user.DisplayName = display;
                user.BirthYear = birthYear;
                user.Address = addressTrimmed;
                user.PhoneNumber = normalizedPhone;
                user.SearchText = AccountNormalization.BuildSearchText(display, user.Email);
                user.Version++;
                user.UpdatedAt = now;
                await db.SaveChangesAsync(token);
                return (Failure?)null;
            }, result => result is null, ct);
        }
        catch (DatabaseBusyException) { return new Failure(AdminOperationError.DatabaseBusy); }
        catch (DatabaseLockedException) { return new Failure(AdminOperationError.DatabaseLocked); }
    }

    /// <summary>Đặt lại mật khẩu cho Admin khác; thu hồi phiên đích trong cùng transaction, gửi thông báo sau commit.</summary>
    public async Task<ResetPasswordOutcome> ResetAdminPasswordAsync(int callerId, string? sessionId, int targetId,
        string newPassword, int expectedVersion, CancellationToken ct)
    {
        string? email = null;
        try
        {
            var failure = await writes.RunAsync(async (db, token) =>
            {
                var callerError = await VerifyCallerAsync(db, callerId, sessionId, token);
                if (callerError is not null) return new Failure(callerError.Value);

                var user = await db.Users.SingleOrDefaultAsync(u => u.Id == targetId && u.DeletedAt == null, token);
                if (user is null) return new Failure(AdminOperationError.NotFound);
                var role = await db.Roles.Where(r => r.Id == user.RoleId).Select(r => r.Code).SingleOrDefaultAsync(token);
                if (role != "Admin") return new Failure(AdminOperationError.Forbidden);
                if (targetId == callerId) return new Failure(AdminOperationError.SelfAction);
                if (user.Version != expectedVersion) return new Failure(AdminOperationError.StaleVersion);

                var now = time.GetUtcNow().UtcDateTime;
                user.PasswordHash = hasher.HashPassword(user, newPassword);
                user.Version++;
                user.UpdatedAt = now;
                await db.SaveChangesAsync(token);
                await new SessionService(db, time).RevokeAllAsync(user.Id, token);
                email = user.Email;
                return (Failure?)null;
            }, result => result is null, ct);

            if (failure is not null || email is null) return ResetPasswordOutcome.Fail(failure?.Error ?? AdminOperationError.NotFound);

            try
            {
                await mail.SendPasswordChangedAsync(email, ct);
                return ResetPasswordOutcome.Ok(notificationSent: true);
            }
            catch (Exception mailError) when (EmailVerificationService.IsMailFailure(mailError, ct))
            {
                // Mật khẩu đã đổi và phiên đã thu hồi: báo committed kèm cảnh báo, không rollback, không retry.
                return ResetPasswordOutcome.Ok(notificationSent: false);
            }
        }
        catch (DatabaseBusyException) { return ResetPasswordOutcome.Fail(AdminOperationError.DatabaseBusy); }
        catch (DatabaseLockedException) { return ResetPasswordOutcome.Fail(AdminOperationError.DatabaseLocked); }
    }

    private async Task<AdminOperationError?> VerifyCallerAsync(
        BlogDbContext db, int callerId, string? sessionId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sessionId)) return AdminOperationError.SessionInvalid;
        var now = time.GetUtcNow().UtcDateTime;
        var session = await db.AuthSessions.AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.UserId == callerId && s.ExpiresAt > now, ct);
        if (!session) return AdminOperationError.SessionInvalid;
        var admin = await db.Users.AsNoTracking().AnyAsync(u => u.Id == callerId
            && u.IsActive && u.DeletedAt == null && u.EmailConfirmed
            && db.Roles.Any(r => r.Id == u.RoleId && r.Code == "Admin"), ct);
        return admin ? null : AdminOperationError.Forbidden;
    }
}
