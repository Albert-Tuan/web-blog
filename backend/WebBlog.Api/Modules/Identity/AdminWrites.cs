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

    /// <summary>Tạo Admin chờ xác minh email. Trùng email → 409; không nâng quyền tài khoản có sẵn.</summary>
    public async Task<Failure?> CreateAdminAsync(int callerId, string? sessionId,
        string email, string displayName, string password, CancellationToken ct)
    {
        var normalized = email.Trim().ToUpperInvariant();
        var display = AccountNormalization.NormalizeDisplayName(displayName);
        string? rawToken = null;
        try
        {
            var result = await writes.RunAsync(async (db, token) =>
            {
                var callerError = await VerifyCallerAsync(db, callerId, sessionId, token);
                if (callerError is not null) return (callerError, (string?)null);

                if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, token))
                    return (AdminOperationError.NotFound, (string?)null); // Đánh dấu trùng riêng bên dưới.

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
                return (AdminOperationError.SessionInvalid, EmailVerificationService.CreateToken(db, user.Id, now));
            }, result => result.Item1 == AdminOperationError.SessionInvalid && result.Item2 is not null, ct);

            if (result.Item1 == AdminOperationError.SessionInvalid && result.Item2 is null)
                return new Failure(AdminOperationError.SessionInvalid);
            if (result.Item2 is not null)
            {
                rawToken = result.Item2;
                try { await verifications.SendAsync(email.Trim(), rawToken, ct); }
                catch (Exception error) when (EmailVerificationService.IsMailFailure(error, ct))
                {
                    return new Failure(AdminOperationError.MailUnavailable);
                }
                return null;
            }
            return new Failure(AdminOperationError.DuplicateEmail);
        }
        catch (DatabaseBusyException) { return new Failure(AdminOperationError.DatabaseBusy); }
        catch (DatabaseLockedException) { return new Failure(AdminOperationError.DatabaseLocked); }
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
    public async Task<Failure?> ResetAdminPasswordAsync(int callerId, string? sessionId, int targetId,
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

            if (failure is not null || email is null) return failure;

            try { await mail.SendPasswordChangedAsync(email, ct); }
            catch (Exception error) when (EmailVerificationService.IsMailFailure(error, ct))
            {
                // Mật khẩu đã đổi và phiên đã thu hồi: báo 503 kèm hành động thử lại, không rollback.
                return new Failure(AdminOperationError.MailUnavailable);
            }
            return null;
        }
        catch (DatabaseBusyException) { return new Failure(AdminOperationError.DatabaseBusy); }
        catch (DatabaseLockedException) { return new Failure(AdminOperationError.DatabaseLocked); }
    }

    private static async Task<AdminOperationError?> VerifyCallerAsync(
        BlogDbContext db, int callerId, string? sessionId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sessionId)) return AdminOperationError.SessionInvalid;
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var session = await db.AuthSessions.AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.UserId == callerId && s.ExpiresAt > now, ct);
        if (!session) return AdminOperationError.SessionInvalid;
        var admin = await db.Users.AsNoTracking().AnyAsync(u => u.Id == callerId
            && u.IsActive && u.DeletedAt == null && u.EmailConfirmed
            && db.Roles.Any(r => r.Id == u.RoleId && r.Code == "Admin"), ct);
        return admin ? null : AdminOperationError.Forbidden;
    }
}
