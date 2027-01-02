using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P15 nghiệp vụ + transaction: khóa/mở khóa, đổi role, xóa mềm, no-op/Version, quyền người gọi,
/// thu hồi phiên/token và cancellation. Mỗi test một SQLite file riêng.
/// </summary>
public sealed class P15TransactionTests
{
    [Fact]
    public async Task P15_01_lock_revokes_target_sessions_and_unused_tokens_and_bumps_version_once()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test", version: 4);
        await fx.AddSessionAsync(target);
        await fx.AddSessionAsync(target);
        var unused = await fx.AddTokenAsync(target);
        var used = await fx.AddTokenAsync(target, used: true);
        var alreadyRevoked = await fx.AddTokenAsync(target, revoked: true);
        var oldUpdatedAt = (await fx.ReadUserAsync(target)).UpdatedAt;
        fx.Time.UtcNow = fx.Time.UtcNow.AddMinutes(5);
        var operationNow = fx.Time.UtcNow;

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: false, expectedVersion: 4, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error?.ToString());
        Assert.True(result.Changed);
        Assert.Equal(5, result.UserVersion);
        var user = await fx.ReadUserAsync(target);
        Assert.False(user.IsActive);
        Assert.Equal(5, user.Version);
        Assert.True(user.UpdatedAt > oldUpdatedAt);
        Assert.Equal(operationNow, user.UpdatedAt);
        Assert.Equal(0, await fx.SessionCountAsync(target));
        Assert.NotNull((await fx.ReadTokenAsync(unused)).RevokedAt);
        Assert.Null((await fx.ReadTokenAsync(used)).RevokedAt);
        Assert.NotNull((await fx.ReadTokenAsync(alreadyRevoked)).RevokedAt);
        Assert.Equal(1, await fx.SessionCountAsync(admin)); // phiên người gọi không bị đụng.
    }

    [Fact]
    public async Task P15_02_unlock_restores_nothing_and_other_accounts_stay_untouched()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test", active: false);
        var other = await fx.AddUserAsync("other@example.test", active: false);
        var otherSession = await fx.AddSessionAsync(other);
        var otherToken = await fx.AddTokenAsync(other);

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: true, expectedVersion: 1, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True((await fx.ReadUserAsync(target)).IsActive);
        Assert.Equal(0, await fx.SessionCountAsync(target));   // Không phục hồi phiên cũ.
        Assert.Equal(1, await fx.SessionCountAsync(other));    // Không đụng tài khoản khác.
        Assert.Null((await fx.ReadTokenAsync(otherToken)).RevokedAt);
        Assert.Equal(1, await fx.SessionCountAsync(other));
        _ = otherSession;
    }

    [Fact]
    public async Task P15_03_role_change_revokes_all_target_sessions_and_keeps_tokens_for_both_directions()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        await fx.AddSessionAsync(target);
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);

        await using var scope = fx.OperationScope();
        var promote = await fx.Service(scope).SetRoleAsync(admin, callerSession, target, "Admin", 1, CancellationToken.None);
        Assert.True(promote.Succeeded);
        Assert.Equal(2, promote.UserVersion);
        Assert.Equal(0, await fx.SessionCountAsync(target));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);
        Assert.Equal(2, (await fx.ReadUserAsync(target)).RoleId);

        // Hạ quyền: thu hồi phiên, vẫn giữ token.
        var demoteSession = await fx.AddSessionAsync(target);
        var demote = await fx.Service(scope).SetRoleAsync(admin, callerSession, target, "User", 2, CancellationToken.None);
        Assert.True(demote.Succeeded);
        Assert.Equal(3, demote.UserVersion);
        Assert.Equal(0, await fx.SessionCountAsync(target));
        Assert.Equal(1, (await fx.ReadUserAsync(target)).RoleId);
        _ = demoteSession;
    }

    [Fact]
    public async Task P15_04_soft_delete_keeps_email_and_post_history_and_revokes_session_and_token()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("keep@example.test");
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);
        await using (var db = P11Db.Open(fx.Path))
        {
            db.Posts.Add(new WebBlog.Api.Models.Post
            {
                AuthorId = target, Author = "Thành viên", Title = "Bài cũ", Excerpt = "e", Content = "c",
                PublishedAt = fx.Time.UtcNow, Status = "Published"
            });
            await db.SaveChangesAsync();
        }

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SoftDeleteAsync(admin, callerSession, target, 1, CancellationToken.None);
        Assert.True(result.Succeeded);

        var user = await fx.ReadUserAsync(target);
        Assert.Equal("keep@example.test", user.Email);
        Assert.NotNull(user.DeletedAt);
        Assert.False(user.IsActive);
        Assert.Equal(0, await fx.SessionCountAsync(target));
        Assert.NotNull((await fx.ReadTokenAsync(token)).RevokedAt);

        await using var check = P11Db.Open(fx.Path);
        var post = await check.Posts.AsNoTracking().SingleAsync(p => p.AuthorId == target);
        Assert.Equal(target, post.AuthorId); // Không SetNull, không xóa bài.

        // Không thể mở khóa tài khoản đã xóa mềm.
        var unlock = await fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: true, expectedVersion: 2, CancellationToken.None);
        Assert.Equal(AdminOperationError.NotFound, unlock.Error);
    }

    [Fact]
    public async Task P15_05_noop_does_not_bump_version_or_revoke_but_stale_version_is_checked_first()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test", version: 5);
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);
        var before = await fx.ReadUserAsync(target);

        await using var scope = fx.OperationScope();
        // Cùng trạng thái: no-op, không phiên/token nào bị thu hồi.
        var noop = await fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: true, expectedVersion: 5, CancellationToken.None);
        Assert.True(noop.Succeeded);
        Assert.False(noop.Changed);
        Assert.Equal(5, noop.UserVersion);
        var after = await fx.ReadUserAsync(target);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(1, await fx.SessionCountAsync(target));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);

        // Version cũ được kiểm TRƯỚC khi quyết định no-op.
        var stale = await fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: true, expectedVersion: 4, CancellationToken.None);
        Assert.Equal(AdminOperationError.StaleVersion, stale.Error);
    }

    [Theory]
    [InlineData("lock")]
    [InlineData("role")]
    [InlineData("delete")]
    public async Task P15_06_self_actions_are_rejected_without_side_effects(string action)
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        await fx.AddUserAsync("second-admin@example.test", roleId: 2); // Không phải last_admin.
        var token = await fx.AddTokenAsync(admin);

        await using var scope = fx.OperationScope();
        var result = action switch
        {
            "lock" => await fx.Service(scope).SetActiveAsync(admin, callerSession, admin, isActive: false, expectedVersion: 1, CancellationToken.None),
            "role" => await fx.Service(scope).SetRoleAsync(admin, callerSession, admin, "User", 1, CancellationToken.None),
            _ => await fx.Service(scope).SoftDeleteAsync(admin, callerSession, admin, 1, CancellationToken.None)
        };

        Assert.Equal(AdminOperationError.SelfAction, result.Error);
        var user = await fx.ReadUserAsync(admin);
        Assert.True(user.IsActive);
        Assert.Equal(2, user.RoleId);
        Assert.Null(user.DeletedAt);
        Assert.Equal(1, user.Version);
        Assert.Equal(1, await fx.SessionCountAsync(admin));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);
    }

    [Fact]
    public async Task P15_07_stale_version_returns_error_and_changes_nothing()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test", version: 3);
        await fx.AddSessionAsync(target);

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SoftDeleteAsync(admin, callerSession, target, 2, CancellationToken.None);
        Assert.Equal(AdminOperationError.StaleVersion, result.Error);
        var user = await fx.ReadUserAsync(target);
        Assert.Equal(3, user.Version);
        Assert.Null(user.DeletedAt);
        Assert.Equal(1, await fx.SessionCountAsync(target));
    }

    [Fact]
    public async Task P15_08_caller_with_live_session_but_no_admin_role_is_forbidden_and_keeps_session()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var user = await fx.AddUserAsync("user@example.test");
        var session = await fx.AddSessionAsync(user);
        var target = await fx.AddUserAsync("target@example.test");

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SetActiveAsync(user, session, target, isActive: false, 1, CancellationToken.None);

        Assert.Equal(AdminOperationError.Forbidden, result.Error);
        Assert.Equal(1, await fx.SessionCountAsync(user)); // 403 không đăng xuất.
        Assert.True((await fx.ReadUserAsync(target)).IsActive);
    }

    [Fact]
    public async Task P15_09_caller_session_revoked_before_the_transaction_is_session_invalid()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");

        await using (var db = P11Db.Open(fx.Path))
            await db.AuthSessions.Where(s => s.Id == session).ExecuteDeleteAsync();

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SetActiveAsync(admin, session, target, isActive: false, 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.SessionInvalid, result.Error);
        Assert.True((await fx.ReadUserAsync(target)).IsActive);
    }

    [Fact]
    public async Task P15_10_cancellation_before_commit_rolls_back_and_propagates()
    {
        await using var fx = await new P15Fixture().StartAsync(new P15Gate("UPDATE \"Users\""));
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        await fx.AddSessionAsync(target);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));

        await using var scope = fx.OperationScope();
        var operation = fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: false, 1, cts.Token);
        await fx.Gate!.Blocked.Task.WaitAsync(guard.Token);
        cts.Cancel();
        fx.Gate.Release.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);
        var user = await fx.ReadUserAsync(target);
        Assert.True(user.IsActive);
        Assert.Equal(1, user.Version);
        Assert.Equal(1, await fx.SessionCountAsync(target));
    }
}
