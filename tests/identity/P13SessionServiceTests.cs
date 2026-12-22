using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P13-04, 05, 08 ở mức service/validator thật với SQLite tạm và TimeProvider điều khiển được.
/// Không tạo cookie giả, không endpoint thử.
/// </summary>
public sealed class P13SessionServiceTests
{
    private sealed class FixedTime(DateTime utcNow) : TimeProvider
    {
        public DateTime UtcNow { get; set; } = utcNow;
        public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(UtcNow, DateTimeKind.Utc));
    }

    private static async Task<(int UserId, string SessionId)> AddUserWithSessionAsync(
        string path, string email, DateTime expiresAt, bool active = true, DateTime? deletedAt = null)
    {
        await using var db = P11Db.Open(path);
        var user = P11Db.NewUser(email);
        user.IsActive = active;
        user.DeletedAt = deletedAt;
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var session = new AuthSession { Id = Guid.NewGuid().ToString("N"), UserId = user.Id, ExpiresAt = expiresAt };
        db.AuthSessions.Add(session);
        await db.SaveChangesAsync();
        return (user.Id, session.Id);
    }

    [Fact]
    public async Task P13_04_only_a_not_yet_expired_session_is_valid_at_the_boundary()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
            var (_, sessionId) = await AddUserWithSessionAsync(path, "boundary@example.test", now.AddSeconds(1));
            var time = new FixedTime(now);

            await using var db = P11Db.Open(path);
            var validator = new SessionValidator(db, time);
            var claim = (await db.Users.AsNoTracking().SingleAsync()).Id.ToString();

            // Ngay trước hạn: hợp lệ. Đúng bằng now: hết hạn. Sau now: hết hạn.
            Assert.NotNull(await validator.ValidateAsync(sessionId, claim, CancellationToken.None));
            time.UtcNow = now.AddSeconds(1);
            Assert.Null(await validator.ValidateAsync(sessionId, claim, CancellationToken.None));
            time.UtcNow = now.AddSeconds(2);
            Assert.Null(await validator.ValidateAsync(sessionId, claim, CancellationToken.None));
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P13_05_missing_malformed_or_foreign_claims_are_rejected_without_touching_the_owner()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var now = DateTime.UtcNow;
            var (ownerId, sessionId) = await AddUserWithSessionAsync(path, "owner@example.test", now.AddHours(1));
            var (otherId, _) = await AddUserWithSessionAsync(path, "other@example.test", now.AddHours(1));

            await using var db = P11Db.Open(path);
            var validator = new SessionValidator(db, TimeProvider.System);

            Assert.Null(await validator.ValidateAsync(null, ownerId.ToString(), CancellationToken.None));      // thiếu session
            Assert.Null(await validator.ValidateAsync("", ownerId.ToString(), CancellationToken.None));        // rỗng
            Assert.Null(await validator.ValidateAsync(sessionId, null, CancellationToken.None));               // thiếu claim id
            Assert.Null(await validator.ValidateAsync(sessionId, "không-phải-số", CancellationToken.None));    // sai kiểu
            Assert.Null(await validator.ValidateAsync(sessionId, otherId.ToString(), CancellationToken.None)); // sai chủ
            Assert.Null(await validator.ValidateAsync(Guid.NewGuid().ToString("N"), ownerId.ToString(), CancellationToken.None)); // không có dòng

            // Cặp ID không khớp không được phép xóa phiên của chủ thật.
            Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.Id == sessionId && s.UserId == ownerId));
            Assert.NotNull(await validator.ValidateAsync(sessionId, ownerId.ToString(), CancellationToken.None));
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P13_08_state_change_revokes_every_session_of_the_user_in_the_callers_transaction_and_rolls_back_together()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var now = DateTime.UtcNow;
            var (aId, _) = await AddUserWithSessionAsync(path, "a@example.test", now.AddHours(1));
            var (bId, bSession) = await AddUserWithSessionAsync(path, "b@example.test", now.AddHours(1));

            await using (var db = P11Db.Open(path))
            {
                // Phiên thứ hai của A (thiết bị khác).
                db.AuthSessions.Add(new AuthSession { Id = Guid.NewGuid().ToString("N"), UserId = aId, ExpiresAt = now.AddHours(2) });
                await db.SaveChangesAsync();
            }

            await using (var db = P11Db.Open(path))
            {
                // Giao dịch của bên gọi: khóa A + thu hồi mọi phiên A, rồi rollback có chủ đích.
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Users.Where(u => u.Id == aId).ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false));
                var revoked = await new SessionService(db, TimeProvider.System).RevokeAllAsync(aId, CancellationToken.None);
                Assert.Equal(2, revoked);
                Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == aId)); // Thấy trong giao dịch.
                await transaction.RollbackAsync();
            }

            await using (var db = P11Db.Open(path))
            {
                // Rollback: trạng thái và phiên cùng phục hồi.
                Assert.True((await db.Users.AsNoTracking().SingleAsync(u => u.Id == aId)).IsActive);
                Assert.Equal(2, await db.AuthSessions.CountAsync(s => s.UserId == aId));
            }

            await using (var db = P11Db.Open(path))
            {
                // Giao dịch thật: khóa A rồi thu hồi tất cả phiên A.
                await using var transaction = await db.Database.BeginTransactionAsync();
                // Timestamp phải thỏa CHECK UpdatedAt >= CreatedAt (CreatedAt do fixture tạo sau biến `now`).
                await db.Users.Where(u => u.Id == aId).ExecuteUpdateAsync(set => set
                    .SetProperty(u => u.IsActive, false).SetProperty(u => u.UpdatedAt, DateTime.UtcNow));
                await new SessionService(db, TimeProvider.System).RevokeAllAsync(aId, CancellationToken.None);
                await transaction.CommitAsync();
            }

            await using (var db = P11Db.Open(path))
            {
                // Mở khóa không làm sống lại phiên cũ.
                await db.Users.Where(u => u.Id == aId).ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, true));
                Assert.Empty(await db.AuthSessions.AsNoTracking().Where(s => s.UserId == aId).ToListAsync());
                // Phiên B giữ nguyên.
                Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == bId && s.Id == bSession));
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P13_08_start_rejects_a_locked_user_and_keeps_the_existing_session_untouched()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var (userId, sessionId) = await AddUserWithSessionAsync(path, "locked@example.test", DateTime.UtcNow.AddHours(1), active: false);

            await using var db = P11Db.Open(path);
            var service = new SessionService(db, TimeProvider.System);
            Assert.Null(await service.StartAsync(userId, previousSessionId: null, CancellationToken.None));

            // Không ghi dở, không xóa phiên cũ của người khác/thiết bị khác.
            await using var check = P11Db.Open(path);
            Assert.Equal(1, await check.AuthSessions.CountAsync(s => s.Id == sessionId));
            Assert.Equal(1, await check.AuthSessions.CountAsync());
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
