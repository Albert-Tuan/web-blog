using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P15 concurrency và rollback: T-A-1, T-A-4, T-A-5, T-A-6. Đồng bộ bằng TCS (P15Gate), luôn có timeout bảo vệ.
/// </summary>
public sealed class P15ConcurrencyTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task P15_11_T_A_1_two_admins_locking_each_other_keep_one_effective_admin(bool firstIsA)
    {
        await using var fx = await new P15Fixture().StartAsync(new P15Gate("UPDATE \"Users\""));
        var a = await fx.AddUserAsync("a@example.test", roleId: 2);
        var b = await fx.AddUserAsync("b@example.test", roleId: 2);
        var sessionA = await fx.AddSessionAsync(a);
        var sessionB = await fx.AddSessionAsync(b);
        var (first, firstSession, second, secondSession) = firstIsA ? (a, sessionA, b, sessionB) : (b, sessionB, a, sessionA);

        await using var scope1 = fx.OperationScope();
        await using var scope2 = fx.OperationScope();
        // Operation 1 giữ BEGIN IMMEDIATE và đã chạy UPDATE Users (dừng trước khi gửi).
        var one = Task.Run(() => fx.Service(scope1).SetActiveAsync(first, firstSession, second, isActive: false, 1, CancellationToken.None));
        await fx.Gate!.Blocked.Task.WaitAsync(Guard);

        // Operation 2 chạy trong lúc write lock đang bị giữ: BEGIN IMMEDIATE nhận BUSY, retry.
        var two = Task.Run(() => fx.Service(scope2).SetActiveAsync(second, secondSession, first, isActive: false, 1, CancellationToken.None));
        await fx.Gate.OpenedAsync(2).WaitAsync(Guard);

        fx.Gate.Release.TrySetResult();
        var results = await Task.WhenAll(one, two).WaitAsync(Guard);

        Assert.True(results[0].Succeeded, "operation giữ lock trước phải thành công");
        Assert.Equal(AdminOperationError.SessionInvalid, results[1].Error); // Bị khóa + phiên thu hồi.
        Assert.Single(results, r => r.Succeeded);
        Assert.Equal(1, await fx.EffectiveAdminCountAsync());
        var winner = await fx.ReadUserAsync(first);
        var loser = await fx.ReadUserAsync(second);
        Assert.True(winner.IsActive);
        Assert.Equal(1, winner.Version); // Người thắng không phải target nên không bị đổi.
        Assert.False(loser.IsActive);
        Assert.Equal(2, loser.Version); // Version target tăng đúng một lần.
        Assert.Equal(1, await fx.SessionCountAsync(first)); // Phiên người thắng không bị thu hồi.
        Assert.Equal(0, await fx.SessionCountAsync(second));
    }

    [Fact]
    public async Task P15_12_T_A_6_two_admins_updating_one_target_one_wins_and_version_is_two()
    {
        await using var fx = await new P15Fixture().StartAsync(new P15Gate("UPDATE \"Users\""));
        var a = await fx.AddUserAsync("a@example.test", roleId: 2);
        var b = await fx.AddUserAsync("b@example.test", roleId: 2);
        var sessionA = await fx.AddSessionAsync(a);
        var sessionB = await fx.AddSessionAsync(b);
        var target = await fx.AddUserAsync("c@example.test", version: 1);

        await using var scope1 = fx.OperationScope();
        await using var scope2 = fx.OperationScope();
        // A vào trước, giữ lock và đã đọc target Version 1.
        var one = Task.Run(() => fx.Service(scope1).SetActiveAsync(a, sessionA, target, isActive: false, 1, CancellationToken.None));
        await fx.Gate!.Blocked.Task.WaitAsync(Guard);
        // B chờ lock; sau khi A commit, B đọc lại và thấy Version 2 → StaleVersion.
        var two = Task.Run(() => fx.Service(scope2).SetRoleAsync(b, sessionB, target, "Admin", 1, CancellationToken.None));
        await fx.Gate.OpenedAsync(2).WaitAsync(Guard);
        fx.Gate.Release.TrySetResult();

        var results = await Task.WhenAll(one, two).WaitAsync(Guard);
        Assert.True(results[0].Succeeded);
        Assert.Equal(AdminOperationError.StaleVersion, results[1].Error);
        Assert.Single(results, r => r.Succeeded); // Đúng một operation thành công.
        var final = await fx.ReadUserAsync(target);
        Assert.Equal(2, final.Version); // Version tăng đúng một lần.
        Assert.False(final.IsActive);
        Assert.Equal(1, final.RoleId); // Không có side effect của operation thất bại (SetRole).
    }

    [Fact]
    public async Task P15_13_T_A_5_last_effective_admin_is_protected_and_takes_priority_over_self_action()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var last = await fx.AddUserAsync("last@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(last);
        // Admin không hiệu lực: khóa / chưa xác nhận / xóa mềm. Không được đếm.
        await fx.AddUserAsync("locked-admin@example.test", roleId: 2, active: false);
        await fx.AddUserAsync("unconfirmed-admin@example.test", roleId: 2, confirmed: false);
        await fx.AddUserAsync("deleted-admin@example.test", roleId: 2, deletedAt: fx.Time.UtcNow);
        await fx.AddUserAsync("normal-user@example.test");
        Assert.Equal(1, await fx.EffectiveAdminCountAsync());

        await using var scope = fx.OperationScope();
        var lockResult = await fx.Service(scope).SetActiveAsync(last, session, last, isActive: false, 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.LastAdmin, lockResult.Error); // LastAdmin trước SelfAction.
        var roleResult = await fx.Service(scope).SetRoleAsync(last, session, last, "User", 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.LastAdmin, roleResult.Error);
        var deleteResult = await fx.Service(scope).SoftDeleteAsync(last, session, last, 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.LastAdmin, deleteResult.Error);

        var user = await fx.ReadUserAsync(last);
        Assert.True(user.IsActive);
        Assert.Equal(2, user.RoleId);
        Assert.Null(user.DeletedAt);
        Assert.Equal(1, user.Version);
    }

    [Fact]
    public async Task P15_14_T_A_4_revoke_failure_rolls_back_the_already_sent_user_update()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test", version: 1);
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);
        var before = await fx.ReadUserAsync(target);
        // Trigger có kiểm soát: chặn DELETE phiên, tức SAU khi UPDATE Users đã chạy.
        await fx.ExecuteSqlAsync("CREATE TRIGGER __fail_session_delete BEFORE DELETE ON AuthSessions BEGIN SELECT RAISE(ABORT, 'boom-session'); END");

        try
        {
            await using var scope = fx.OperationScope();
            await Assert.ThrowsAnyAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
                fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: false, 1, CancellationToken.None));
        }
        finally
        {
            await fx.ExecuteSqlAsync("DROP TRIGGER __fail_session_delete");
        }

        var after = await fx.ReadUserAsync(target);
        Assert.True(after.IsActive);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(1, await fx.SessionCountAsync(target));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);
    }

    [Fact]
    public async Task P15_15_T_A_4_token_revoke_failure_rolls_back_the_session_revoke_too()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test", version: 1);
        await fx.AddSessionAsync(target);
        await fx.AddTokenAsync(target);
        // Chặn UPDATE token: phiên đã bị thu hồi trước đó trong cùng transaction.
        await fx.ExecuteSqlAsync("CREATE TRIGGER __fail_token_revoke BEFORE UPDATE OF RevokedAt ON EmailVerifications BEGIN SELECT RAISE(ABORT, 'boom-token'); END");

        try
        {
            await using var scope = fx.OperationScope();
            await Assert.ThrowsAnyAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
                fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: false, 1, CancellationToken.None));
        }
        finally
        {
            await fx.ExecuteSqlAsync("DROP TRIGGER __fail_token_revoke");
        }

        Assert.True((await fx.ReadUserAsync(target)).IsActive);
        Assert.Equal(1, (await fx.ReadUserAsync(target)).Version);
        Assert.Equal(1, await fx.SessionCountAsync(target)); // Thu hồi phiên đã rollback.
    }
}
