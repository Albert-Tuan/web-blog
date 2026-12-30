using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// P14-08, 09 (IdentityStats thật trên SQLite tạm) và P14-11 (regression rollback rehash:
/// không cookie, không phiên, hash cũ giữ nguyên, đọc lại bằng context mới).
/// </summary>
public sealed class P14StatsAndRehashTests
{
    [Fact]
    public async Task P14_08_stats_counts_only_active_confirmed_not_deleted_accounts_once()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var db = P11Db.Open(path))
                Assert.Equal(0, await new IdentityStats(db).ActiveUsersAsync(CancellationToken.None));

            int userId;
            await using (var db = P11Db.Open(path))
            {
                var active = P11Db.NewUser("active@example.test");
                active.EmailConfirmed = true;
                var admin = P11Db.NewUser("admin@example.test", roleId: 2);
                admin.EmailConfirmed = true;
                var locked = P11Db.NewUser("locked@example.test");
                locked.EmailConfirmed = true;
                locked.IsActive = false;
                var deleted = P11Db.NewUser("deleted@example.test");
                deleted.EmailConfirmed = true;
                deleted.DeletedAt = DateTime.UtcNow;
                var unconfirmed = P11Db.NewUser("unconfirmed@example.test");
                db.Users.AddRange(active, admin, locked, deleted, unconfirmed);
                await db.SaveChangesAsync();
                userId = active.Id;
                db.AuthSessions.AddRange(
                    new AuthSession { Id = Guid.NewGuid().ToString("N"), UserId = userId, ExpiresAt = DateTime.UtcNow.AddHours(1) },
                    new AuthSession { Id = Guid.NewGuid().ToString("N"), UserId = userId, ExpiresAt = DateTime.UtcNow.AddHours(2) });
                await db.SaveChangesAsync();
            }

            await using (var db = P11Db.Open(path))
                Assert.Equal(2, await new IdentityStats(db).ActiveUsersAsync(CancellationToken.None));

            // Đổi trạng thái: khóa tài khoản đang hoạt động thì giảm còn 1.
            await using (var db = P11Db.Open(path))
            {
                await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false));
                Assert.Equal(1, await new IdentityStats(db).ActiveUsersAsync(CancellationToken.None));
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P14_09_stats_counts_a_passwordless_account_and_propagates_cancellation_and_db_errors()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var db = P11Db.Open(path))
            {
                var googleOnly = P11Db.NewUser("google@example.test");
                googleOnly.PasswordHash = null;
                googleOnly.EmailConfirmed = true;
                db.Users.Add(googleOnly);
                await db.SaveChangesAsync();
                Assert.Equal(1, await new IdentityStats(db).ActiveUsersAsync(CancellationToken.None));
            }

            // Cancellation thật (không phải trả 0).
            await using (var db = P11Db.Open(path))
            {
                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    new IdentityStats(db).ActiveUsersAsync(cancelled.Token));
            }

            // DB lỗi có kiểm soát: bảng Users bị đổi tên trong giao dịch rồi rollback.
            await using (var db = P11Db.Open(path))
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlRawAsync("ALTER TABLE Users RENAME TO Users_tmp");
                await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
                    new IdentityStats(db).ActiveUsersAsync(CancellationToken.None));
                await transaction.RollbackAsync();
                Assert.Equal(1, await new IdentityStats(db).ActiveUsersAsync(CancellationToken.None));
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P14_11_rehash_failure_rolls_back_the_session_and_keeps_the_old_hash()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p1411-{Guid.NewGuid():N}@example.test";
        var weak = new PasswordHasher<AppUser>(Options.Create(new PasswordHasherOptions { IterationCount = 1000 }));
        string oldHash;

        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(email);
            user.EmailConfirmed = true;
            user.PasswordHash = weak.HashPassword(user, P11Host.Password);
            oldHash = user.PasswordHash;
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        // Trigger có kiểm soát: chặn ghi hash mới sau khi phiên đã được insert trong cùng giao dịch.
        await using (var db = await host.OpenDbAsync())
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER __fail_rehash BEFORE UPDATE OF PasswordHash ON Users BEGIN SELECT RAISE(ABORT, 'boom-rehash'); END");

        try
        {
            var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
            Assert.Equal(HttpStatusCode.InternalServerError, login.StatusCode);
            var cookies = login.Headers.TryGetValues("Set-Cookie", out var values) ? string.Join(";", values) : "";
            Assert.DoesNotContain("WebBlog.Auth=", cookies);
        }
        finally
        {
            await using var cleanup = await host.OpenDbAsync();
            await cleanup.Database.ExecuteSqlRawAsync("DROP TRIGGER __fail_rehash");
        }

        // Đọc lại bằng context mới: không phiên, hash cũ.
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
            Assert.Equal(oldHash, user.PasswordHash);
        }
    }
}
