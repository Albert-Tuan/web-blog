using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P1.5-R1: bằng chứng bổ sung cho cancellation (R1-02), authorization revalidation sau retry (R1-03),
/// mapping lỗi provider (R1-04) và input/state validation (R1-05). Đồng bộ tất định, không sleep ngẫu nhiên.
/// </summary>
public sealed class P15ReviewTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task P15_21_cancellation_before_start_writes_nothing_and_is_not_retried()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await using var scope = fx.OperationScope();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fx.Service(scope).SetActiveAsync(admin, session, target, isActive: false, 1, cts.Token)
                .WaitAsync(Guard));

        Assert.True((await fx.ReadUserAsync(target)).IsActive);
        Assert.Equal(1, (await fx.ReadUserAsync(target)).Version);
        Assert.Equal(1, await fx.SessionCountAsync(target));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);
    }

    [Fact]
    public async Task P15_22_cancellation_during_backoff_stops_before_the_next_attempt()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();
        var attempts = 0;
        using var cts = new CancellationTokenSource();

        var operation = Task.Run(() => writes.RunAsync<int>((_, _) =>
        {
            attempts++;
            throw new SqliteException("fixture busy", 5);
        }, ct: cts.Token));

        // Attempt 1 đã kết thúc với BUSY và đang trong backoff (dấu hiệu log tất định).
        await fx.Logs.WaitForAsync("SQLITE_BUSY").WaitAsync(Guard);
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.WaitAsync(Guard));
        Assert.Equal(1, attempts); // Không có attempt tiếp theo sau cancellation.
    }

    [Fact]
    public async Task P15_23_cancellation_after_the_real_UPDATE_before_commit_rolls_back_everything()
    {
        // Chặn lệnh kế tiếp sau UPDATE Users = thời điểm UPDATE đã thực thi xong, trước commit.
        await using var fx = await new P15Fixture().StartAsync(new P15Gate("DELETE FROM \"AuthSessions\""));
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);
        var before = await fx.ReadUserAsync(target);
        using var cts = new CancellationTokenSource();
        using var guard = new CancellationTokenSource(Guard);

        await using var scope = fx.OperationScope();
        var operation = fx.Service(scope).SetActiveAsync(admin, session, target, isActive: false, 1, cts.Token);
        await fx.Gate!.Blocked.Task.WaitAsync(guard.Token);
        // Runtime: UPDATE Users đã gửi và hoàn tất trước khi lệnh revoke bị chặn.
        Assert.Contains(fx.Gate.Executed, sql => sql.Contains("UPDATE \"Users\"", StringComparison.OrdinalIgnoreCase));
        cts.Cancel();
        fx.Gate.Release.TrySetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation);

        var after = await fx.ReadUserAsync(target);
        Assert.True(after.IsActive);
        Assert.Equal(before.RoleId, after.RoleId);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Equal(1, await fx.SessionCountAsync(target));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);
    }

    [Fact]
    public async Task P15_24_after_a_busy_retry_the_caller_is_revalidated_and_gets_session_invalid()
    {
        await using var fx = await new P15Fixture().StartAsync(new P15Gate());
        var admin = await fx.AddUserAsync("caller-admin@example.test", roleId: 2);
        var adminSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");

        // Writer độc lập giữ write lock và sẽ thu hồi phiên của caller.
        await using var writer = new SqliteConnection($"Data Source={fx.Path};Pooling=False");
        await writer.OpenAsync();
        await using var writeTx = writer.BeginTransaction(deferred: false);

        await using var scope = fx.OperationScope();
        var operation = Task.Run(() => fx.Service(scope).SetActiveAsync(admin, adminSession, target, isActive: false, 1, CancellationToken.None));

        // Attempt 1 vừa kết thúc với BUSY (đang chờ retry): giờ writer thay đổi trạng thái và commit.
        await fx.Logs.WaitForAsync("SQLITE_BUSY").WaitAsync(Guard);
        await ExecAsync(writer, $"DELETE FROM AuthSessions WHERE UserId = {admin}");
        await writeTx.CommitAsync();
        await writeTx.DisposeAsync();

        var result = await operation.WaitAsync(Guard);
        Assert.Equal(AdminOperationError.SessionInvalid, result.Error);
        Assert.Equal(2, fx.Gate!.Opened); // Attempt 1 (BUSY) + attempt 2 (đọc lại, từ chối).
        Assert.True((await fx.ReadUserAsync(target)).IsActive); // Target không bị cập nhật.
        Assert.Equal(1, (await fx.ReadUserAsync(target)).Version);
    }

    [Fact]
    public async Task P15_25_unknown_db_error_is_not_mapped_to_busy_or_stale_version()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();

        var error = await Assert.ThrowsAsync<SqliteException>(() =>
            writes.RunAsync<int>((_, _) => throw new SqliteException("fixture generic", 1), ct: CancellationToken.None));
        Assert.Equal(1, error.SqliteErrorCode);
        Assert.IsNotType<DatabaseBusyException>(error);
    }

    [Fact]
    public async Task P15_26_locked_through_the_service_maps_to_database_locked()
    {
        await using var fx = await new P15Fixture().StartAsync();
        await using var scope = fx.OperationScope();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");

        // Work tự ném LOCKED: mapping của service phải ra DatabaseLocked, không phải Busy.
        var gate = new P15ThrowOnFirstCommand(6);
        await using var failing = await new P15Fixture { ExtraInterceptor = gate }.StartAsync();
        await using var failingScope = failing.OperationScope();
        var caller = await failing.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await failing.AddSessionAsync(caller);
        var failingTarget = await failing.AddUserAsync("target@example.test");

        var locked = await failing.Service(failingScope)
            .SetActiveAsync(caller, callerSession, failingTarget, isActive: false, 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.DatabaseLocked, locked.Error);
        Assert.True((await failing.ReadUserAsync(failingTarget)).IsActive);

        // Cùng thao tác trên fixture sạch vẫn chạy bình thường (không rò trạng thái).
        var ok = await fx.Service(scope).SetActiveAsync(admin, session, target, isActive: false, 1, CancellationToken.None);
        Assert.True(ok.Succeeded);
    }

    [Theory]
    [InlineData("Premium")]
    [InlineData("admin")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task P15_27_invalid_role_input_is_rejected_without_changes(string? roleCode)
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        await fx.AddSessionAsync(target);
        var token = await fx.AddTokenAsync(target);

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SetRoleAsync(admin, session, target, roleCode!, 1, CancellationToken.None);

        Assert.Equal(AdminOperationError.InvalidRole, result.Error);
        var user = await fx.ReadUserAsync(target);
        Assert.Equal(1, user.RoleId);
        Assert.Equal(1, user.Version);
        Assert.Equal(1, await fx.SessionCountAsync(target));
        Assert.Null((await fx.ReadTokenAsync(token)).RevokedAt);
        Assert.Equal(2, await fx.RolesCountAsync()); // Không tạo role mới.
    }

    [Fact]
    public async Task P15_28_a_foreign_role_already_in_the_database_is_still_rejected()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var session = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        await fx.ExecuteSqlAsync("INSERT INTO Roles (Id, Code, Description, IsSystem) VALUES (3, 'Moderator', 'Lạ', 0)");

        await using var scope = fx.OperationScope();
        var result = await fx.Service(scope).SetRoleAsync(admin, session, target, "Moderator", 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.InvalidRole, result.Error);
        Assert.Equal(1, (await fx.ReadUserAsync(target)).RoleId);
    }

    [Fact]
    public async Task P15_29_session_must_belong_to_the_caller_and_not_be_expired()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var other = await fx.AddUserAsync("other@example.test", roleId: 2);
        var otherSession = await fx.AddSessionAsync(other);
        var target = await fx.AddUserAsync("target@example.test");

        await using var scope = fx.OperationScope();
        // UserId người gọi không khớp chủ phiên.
        var mismatch = await fx.Service(scope).SetActiveAsync(admin, otherSession, target, isActive: false, 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.SessionInvalid, mismatch.Error);

        // Phiên hết hạn.
        var expired = await fx.AddSessionAsync(admin);
        fx.Time.UtcNow = fx.Time.UtcNow.AddHours(2);
        var expiredResult = await fx.Service(scope).SetActiveAsync(admin, expired, target, isActive: false, 1, CancellationToken.None);
        Assert.Equal(AdminOperationError.SessionInvalid, expiredResult.Error);
        Assert.True((await fx.ReadUserAsync(target)).IsActive);
    }

    [Fact]
    public async Task P15_31_T_A_7_repeated_runs_report_native_version_attempts_and_elapsed()
    {
        await using var fx = await new P15Fixture().StartAsync(new P15Gate());
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");
        var native = await fx.SqliteVersionAsync();

        var samples = new List<(TimeSpan Elapsed, int Attempts, AdminOperationError? Error)>();
        for (var run = 0; run < 3; run++)
        {
            await using var writer = new SqliteConnection($"Data Source={fx.Path};Pooling=False");
            await writer.OpenAsync();
            await using var writeTx = writer.BeginTransaction(deferred: false);
            var openedBefore = fx.Gate!.Opened;

            var measured = await fx.MeasureBusyAsync(service =>
                service.SetActiveAsync(admin, callerSession, target, isActive: false, 1, CancellationToken.None));

            samples.Add((measured.Elapsed, fx.Gate.Opened - openedBefore, measured.Result.Error));
            Assert.Equal(AdminOperationError.DatabaseBusy, measured.Result.Error);
            Assert.True((await fx.ReadUserAsync(target)).IsActive);

            await writeTx.RollbackAsync();
            await writeTx.DisposeAsync();
        }

        // Số liệu thực đo (không tuyên bố luôn đáp ứng ngân sách 7 giây; đây là tolerance môi trường test).
        Console.WriteLine($"sqlite_version={native}");
        foreach (var sample in samples)
            Console.WriteLine($"attempts={sample.Attempts} elapsed={sample.Elapsed.TotalSeconds:F2}s error={sample.Error}");

        Assert.All(samples, s => Assert.Equal(3, s.Attempts));
        Assert.All(samples, s => Assert.InRange(s.Elapsed, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(12)));
    }

    [Fact]
    public async Task P15_30_lock_timeout_is_applied_only_during_the_attempt_and_restored_after()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();
        var seen = -1;

        var result = await writes.RunAsync((db, _) =>
        {
            seen = ((SqliteConnection)db.Database.GetDbConnection()).DefaultTimeout;
            return Task.FromResult(1);
        }, ct: CancellationToken.None);

        Assert.Equal(1, result);
        Assert.Equal(2, seen); // Timeout mục tiêu trong lượt thử.

        // Connection của lượt sau (thao tác khác) giữ timeout mặc định gốc, không hardcode 30.
        await using var scope = fx.OperationScope();
        var db = scope.ServiceProvider.GetRequiredService<WebBlog.Api.Data.BlogDbContext>();
        await db.Database.OpenConnectionAsync();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var defaultTimeout = new SqliteConnection($"Data Source={fx.Path};Pooling=False").DefaultTimeout;
        Assert.NotEqual(2, connection.DefaultTimeout);
        Assert.Equal(defaultTimeout, connection.DefaultTimeout);
        await db.Database.CloseConnectionAsync();
    }

    private static async Task ExecAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>Ném mã SQLite cho trước ở đúng một lệnh thật đầu tiên của work (sau BEGIN), rồi cho qua.</summary>
internal sealed class P15ThrowOnFirstCommand(int errorCode) : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
{
    private int thrown;

    private void ThrowOnce()
    {
        if (Interlocked.Increment(ref thrown) != 1) return;
        throw new SqliteException($"fixture error {errorCode}", errorCode);
    }

    public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
        System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
        Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        ThrowOnce();
        return ValueTask.FromResult(result);
    }
}
