using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Nghiệp vụ quản trị tài khoản (khóa/mở, đổi role, xóa mềm) theo D21: mỗi thao tác chạy trong
/// write transaction không deferred, kiểm lại phiên và quyền người gọi từ DB bên trong transaction,
/// so Version, bảo vệ Admin hiệu lực cuối, chặn tự thao tác, rồi thu hồi phiên/token cùng transaction.
/// Trả kết quả miền; P4 mới map sang HTTP. Không phát email, không ghi file, không side effect ngoài DB.
/// </summary>
/// <remarks>
/// Admin hiệu lực = Role.Code "Admin" &amp;&amp; IsActive &amp;&amp; EmailConfirmed &amp;&amp; DeletedAt == null.
/// Việc bootstrap Admin (DB chưa có Admin nào) không thuộc thao tác này; bất biến chỉ chặn
/// việc giảm từ ít nhất một Admin hiệu lực xuống zero.
/// </remarks>
public sealed class AdminAccountService(WriteTransaction writes, TimeProvider time)
{
    /// <summary>Khóa hoặc mở khóa tài khoản. Khóa thu hồi mọi phiên và token chưa dùng; mở khóa không phục hồi gì.</summary>
    public Task<AdminOperationResult> SetActiveAsync(
        int callerId, string? sessionId, int targetId, bool isActive, int expectedVersion, CancellationToken ct) =>
        ExecuteAsync(ct, async (db, now, ct) =>
        {
            var caller = await ReadCallerAsync(db, callerId, sessionId, now, ct);
            if (caller is null) return AdminOperationResult.Fail(AdminOperationError.SessionInvalid);
            if (!IsEffectiveAdmin(caller)) return AdminOperationResult.Fail(AdminOperationError.Forbidden);

            var target = await ReadTargetAsync(db, targetId, ct);
            // Tài khoản đã xóa mềm không còn là đối tượng hợp lệ cho khóa/mở khóa.
            if (target is null || target.User.DeletedAt is not null) return AdminOperationResult.Fail(AdminOperationError.NotFound);

            if (target.User.Version != expectedVersion) return AdminOperationResult.Fail(AdminOperationError.StaleVersion);

            if (target.User.IsActive == isActive) return AdminOperationResult.Ok(changed: false, target.User.Version);

            var effectiveAfter = IsEffectiveAdmin(target.RoleCode, isActive, target.User.EmailConfirmed, target.User.DeletedAt);
            if (!effectiveAfter && await IsLastEffectiveAdminAsync(db, target.User.Id, ct))
                return AdminOperationResult.Fail(AdminOperationError.LastAdmin);

            // Thứ tự TL chốt: LastAdmin trước SelfAction.
            if (target.User.Id == callerId && !isActive) return AdminOperationResult.Fail(AdminOperationError.SelfAction);

            target.User.IsActive = isActive;
            return await SaveAndRevokeAsync(db, target.User, now, revokeTokens: !isActive, revokeSessions: !isActive, ct);
        });

    /// <summary>Đổi role. Thu hồi mọi phiên của target, giữ token xác minh.</summary>
    public Task<AdminOperationResult> SetRoleAsync(
        int callerId, string? sessionId, int targetId, string roleCode, int expectedVersion, CancellationToken ct) =>
        ExecuteAsync(ct, async (db, now, ct) =>
        {
            // Chỉ hai role hệ thống, phân biệt hoa thường theo Code trong DB; không nhận role tùy ý
            // (kể cả role lạ đã có trong DB) và không tạo role mới.
            if (roleCode is not ("User" or "Admin")) return AdminOperationResult.Fail(AdminOperationError.InvalidRole);

            var caller = await ReadCallerAsync(db, callerId, sessionId, now, ct);
            if (caller is null) return AdminOperationResult.Fail(AdminOperationError.SessionInvalid);
            if (!IsEffectiveAdmin(caller)) return AdminOperationResult.Fail(AdminOperationError.Forbidden);

            var target = await ReadTargetAsync(db, targetId, ct);
            if (target is null || target.User.DeletedAt is not null) return AdminOperationResult.Fail(AdminOperationError.NotFound);

            if (target.User.Version != expectedVersion) return AdminOperationResult.Fail(AdminOperationError.StaleVersion);

            if (target.RoleCode == roleCode) return AdminOperationResult.Ok(changed: false, target.User.Version);

            // I3/I4: chỉ nâng quyền User đang hoạt động và đã xác minh email.
            // Hạ quyền hoặc đổi role tài khoản khóa/chưa xác nhận vẫn cho phép (không mở quyền).
            if (roleCode == "Admin" && (!target.User.IsActive || !target.User.EmailConfirmed || target.User.DeletedAt is not null))
                return AdminOperationResult.Fail(AdminOperationError.Forbidden);

            var effectiveAfter = IsEffectiveAdmin(roleCode, target.User.IsActive, target.User.EmailConfirmed, target.User.DeletedAt);
            if (!effectiveAfter && await IsLastEffectiveAdminAsync(db, target.User.Id, ct))
                return AdminOperationResult.Fail(AdminOperationError.LastAdmin);

            if (target.User.Id == callerId) return AdminOperationResult.Fail(AdminOperationError.SelfAction);

            var roleId = await db.Roles.Where(role => role.Code == roleCode).Select(role => role.Id).SingleAsync(ct);
            target.User.RoleId = roleId;
            return await SaveAndRevokeAsync(db, target.User, now, revokeTokens: false, revokeSessions: true, ct);
        });

    /// <summary>Xóa mềm: DeletedAt = now, IsActive = false; giữ email và quan hệ lịch sử; thu hồi phiên và token.</summary>
    public Task<AdminOperationResult> SoftDeleteAsync(
        int callerId, string? sessionId, int targetId, int expectedVersion, CancellationToken ct) =>
        ExecuteAsync(ct, async (db, now, ct) =>
        {
            var caller = await ReadCallerAsync(db, callerId, sessionId, now, ct);
            if (caller is null) return AdminOperationResult.Fail(AdminOperationError.SessionInvalid);
            if (!IsEffectiveAdmin(caller)) return AdminOperationResult.Fail(AdminOperationError.Forbidden);

            var target = await ReadTargetAsync(db, targetId, ct);
            if (target is null || target.User.DeletedAt is not null) return AdminOperationResult.Fail(AdminOperationError.NotFound);

            if (target.User.Version != expectedVersion) return AdminOperationResult.Fail(AdminOperationError.StaleVersion);

            if (IsEffectiveAdmin(target.RoleCode, target.User.IsActive, target.User.EmailConfirmed, target.User.DeletedAt)
                && await IsLastEffectiveAdminAsync(db, target.User.Id, ct))
                return AdminOperationResult.Fail(AdminOperationError.LastAdmin);

            if (target.User.Id == callerId) return AdminOperationResult.Fail(AdminOperationError.SelfAction);

            target.User.DeletedAt = now;
            target.User.IsActive = false;
            return await SaveAndRevokeAsync(db, target.User, now, revokeTokens: true, revokeSessions: true, ct);
        });

    /// <summary>
    /// Ghi tài khoản (Version +1, UpdatedAt), rồi thu hồi phiên/token trong CÙNG transaction.
    /// SaveChanges trước khi thu hồi để UPDATE user thực sự đến DB trước điểm có thể lỗi.
    /// </summary>
    private async Task<AdminOperationResult> SaveAndRevokeAsync(
        BlogDbContext db, WebBlog.Api.Models.AppUser user, DateTime now,
        bool revokeTokens, bool revokeSessions, CancellationToken ct)
    {
        user.Version++;
        user.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        if (revokeSessions) await new SessionService(db, time).RevokeAllAsync(user.Id, ct);
        if (revokeTokens) await RevokeVerificationTokensAsync(db, user.Id, now, ct);
        return AdminOperationResult.Ok(changed: true, user.Version);
    }

    private async Task<AdminOperationResult> ExecuteAsync(
        CancellationToken ct,
        Func<BlogDbContext, DateTime, CancellationToken, Task<AdminOperationResult>> work)
    {
        try
        {
            return await writes.RunAsync((db, token) =>
            {
                // Thời gian đọc lại trong từng attempt, không dùng giá trị của attempt trước.
                var now = time.GetUtcNow().UtcDateTime;
                return work(db, now, token);
            },
            // Chỉ commit kết quả thành công; kết quả miền lỗi bị rollback (không giữ thay đổi nào).
            result => result.Succeeded,
            ct);
        }
        catch (DatabaseBusyException) { return AdminOperationResult.Fail(AdminOperationError.DatabaseBusy); }
        catch (DatabaseLockedException) { return AdminOperationResult.Fail(AdminOperationError.DatabaseLocked); }
    }

    private sealed record CallerState(
        int Id, string? RoleCode, bool IsActive, bool EmailConfirmed, DateTime? DeletedAt);

    private sealed record TargetState(WebBlog.Api.Models.AppUser User, string? RoleCode);

    /// <summary>Đọc lại phiên + người gọi từ DB trong transaction, cùng điều kiện với SessionValidator.</summary>
    private static async Task<CallerState?> ReadCallerAsync(
        BlogDbContext db, int callerId, string? sessionId, DateTime now, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(sessionId)) return null;
        var sessionExists = await db.AuthSessions.AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.UserId == callerId && s.ExpiresAt > now, ct);
        if (!sessionExists) return null;

        return await db.Users.AsNoTracking()
            .Where(u => u.Id == callerId && u.IsActive && u.DeletedAt == null)
            .Select(u => new CallerState(u.Id,
                db.Roles.Where(r => r.Id == u.RoleId).Select(r => r.Code).FirstOrDefault(),
                u.IsActive, u.EmailConfirmed, u.DeletedAt))
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>Đọc target dạng tracked (để cập nhật) cùng Role.Code hiện tại.</summary>
    private static async Task<TargetState?> ReadTargetAsync(BlogDbContext db, int targetId, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == targetId, ct);
        if (user is null) return null;
        var roleCode = await db.Roles.Where(r => r.Id == user.RoleId).Select(r => r.Code).SingleOrDefaultAsync(ct);
        return new TargetState(user, roleCode);
    }

    private static bool IsEffectiveAdmin(CallerState caller) =>
        IsEffectiveAdmin(caller.RoleCode, caller.IsActive, caller.EmailConfirmed, caller.DeletedAt);

    private static bool IsEffectiveAdmin(string? roleCode, bool isActive, bool emailConfirmed, DateTime? deletedAt) =>
        roleCode == "Admin" && isActive && emailConfirmed && deletedAt is null;

    /// <summary>Đếm Admin hiệu lực từ DB trong transaction, loại trừ target đang chuẩn bị mất hiệu lực.</summary>
    private static async Task<bool> IsLastEffectiveAdminAsync(BlogDbContext db, int targetId, CancellationToken ct)
    {
        var count = await db.Users.CountAsync(u =>
            u.Id != targetId && u.IsActive && u.EmailConfirmed && u.DeletedAt == null
            && db.Roles.Any(r => r.Id == u.RoleId && r.Code == "Admin"), ct);
        return count == 0;
    }

    /// <summary>Thu hồi token chưa dùng, chưa thu hồi; không sửa token đã UsedAt và không ghi đè RevokedAt.</summary>
    private static Task<int> RevokeVerificationTokensAsync(BlogDbContext db, int userId, DateTime now, CancellationToken ct) =>
        db.EmailVerifications
            .Where(v => v.UserId == userId && v.UsedAt == null && v.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(v => v.RevokedAt, now), ct);
}
