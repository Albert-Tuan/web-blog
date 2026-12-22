using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P15 provider-level: T-A-7 (SQLITE_BUSY), T-A-8 (SQLITE_LOCKED), application retry policy và no-op.
/// Dùng SQLite thật, không EF InMemory.
/// </summary>
public sealed class P15ProviderTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task P15_16_T_A_7_busy_budget_is_finite_measured_then_a_new_operation_succeeds()
    {
        await using var fx = await new P15Fixture().StartAsync(new P15Gate());
        var admin = await fx.AddUserAsync("caller@example.test", roleId: 2);
        var callerSession = await fx.AddSessionAsync(admin);
        var target = await fx.AddUserAsync("target@example.test");

        // Writer độc lập trên cùng file DB giữ write lock.
        await using var writer = new SqliteConnection($"Data Source={fx.Path};Pooling=False");
        await writer.OpenAsync();
        await using var writeTx = writer.BeginTransaction(deferred: false);

        await using var scope = fx.OperationScope();
        var stopwatch = Stopwatch.StartNew();
        var busy = await fx.Service(scope).SetActiveAsync(admin, callerSession, target, isActive: false, 1, CancellationToken.None)
            .WaitAsync(Guard);
        stopwatch.Stop();

        Assert.Equal(AdminOperationError.DatabaseBusy, busy.Error);
        Assert.Equal(3, fx.Gate!.Opened); // Đúng MaxAttempts, mỗi attempt một connection.
        // Đo thật, không suy ra chỉ từ công thức: 3 attempt × 2s timeout + backoff 0.2s.
        Assert.InRange(stopwatch.Elapsed, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(12));
        Assert.True((await fx.ReadUserAsync(target)).IsActive); // Không ghi dở.

        await writeTx.RollbackAsync();
        await writeTx.DisposeAsync();

        await using var scope2 = fx.OperationScope();
        var success = await fx.Service(scope2).SetActiveAsync(admin, callerSession, target, isActive: false, 1, CancellationToken.None);
        Assert.True(success.Succeeded);
        Assert.False((await fx.ReadUserAsync(target)).IsActive);
    }

    [Fact]
    public async Task P15_17_T_A_8_native_locked_is_observed_then_released_and_never_retried()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:;Pooling=False");
        await connection.OpenAsync();

        var version = Convert.ToString(await ScalarAsync(connection, "SELECT sqlite_version()"));
        Assert.Matches(@"^3\.\d+\.\d+$", version); // Runtime thật, không suy từ strings binary.

        await ExecAsync(connection, "CREATE TABLE fixture (Id INTEGER PRIMARY KEY, Value TEXT)");
        await ExecAsync(connection, "INSERT INTO fixture (Value) VALUES ('a'), ('b')");

        // Reader còn mở và đang đọc dở.
        await using var selectCommand = await CommandAsync(connection, "SELECT Value FROM fixture ORDER BY Id");
        await using var reader = await selectCommand.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        var locked = await Assert.ThrowsAsync<SqliteException>(() => ExecAsync(connection, "DROP TABLE fixture"));
        Assert.Equal(6, locked.SqliteErrorCode); // SQLITE_LOCKED

        await reader.DisposeAsync();
        await ExecAsync(connection, "DROP TABLE fixture"); // Đóng reader thì thành công.
        var remaining = Convert.ToInt32(await ScalarAsync(connection, "SELECT count(*) FROM sqlite_master WHERE name = 'fixture'"));
        Assert.Equal(0, remaining);

        // Application retry không lặp với LOCKED: chỉ một lượt thử rồi ném DatabaseLockedException.
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();
        var attempts = 0;
        var error = await Assert.ThrowsAsync<DatabaseLockedException>(() =>
            writes.RunAsync<int>((_, _) =>
            {
                attempts++;
                throw new SqliteException("fixture locked", 6);
            }, ct: CancellationToken.None));

        Assert.Equal(1, attempts);
        Assert.IsType<SqliteException>(error.InnerException);
    }

    [Fact]
    public async Task P15_18_busy_is_retried_then_succeeds_when_the_lock_clears()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();
        var attempts = 0;

        var result = await writes.RunAsync((_, _) =>
        {
            attempts++;
            if (attempts < 3) throw new SqliteException("fixture busy", 5);
            return Task.FromResult(attempts);
        }, ct: CancellationToken.None);

        Assert.Equal(3, result); // 2 lần BUSY + 1 lần thành công.
    }

    [Fact]
    public async Task P15_19_busy_is_not_retried_beyond_the_budget()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();
        var attempts = 0;

        var error = await Assert.ThrowsAsync<DatabaseBusyException>(() =>
            writes.RunAsync<int>((_, _) =>
            {
                attempts++;
                throw new SqliteException("fixture busy", 5);
            }, ct: CancellationToken.None));

        Assert.Equal(3, attempts);
        Assert.IsType<SqliteException>(error.InnerException);
    }

    [Fact]
    public async Task P15_20_work_runs_inside_the_helpers_transaction_and_nothing_lingers_after_rollback()
    {
        await using var fx = await new P15Fixture().StartAsync();
        var writes = fx.Services.GetRequiredService<WriteTransaction>();
        var sawTransaction = false;
        var sawImmediate = false;

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writes.RunAsync<int>(async (db, _) =>
            {
                sawTransaction = db.Database.CurrentTransaction is not null;
                // BEGIN IMMEDIATE đã giữ write lock: writer khác trên cùng DB không chen được.
                await using var other = new SqliteConnection($"Data Source={fx.Path};Pooling=False;Default Timeout=1");
                await other.OpenAsync();
                var busy = Assert.Throws<SqliteException>(() => other.BeginTransaction(deferred: false));
                sawImmediate = busy.SqliteErrorCode == 5;
                throw new InvalidOperationException("boom-after-checks");
            }, ct: CancellationToken.None));

        Assert.True(sawTransaction);
        Assert.True(sawImmediate);

        // Rollback + dispose: write lock đã nhả, writer mới mở được transaction ngay.
        await using var after = new SqliteConnection($"Data Source={fx.Path};Pooling=False");
        await after.OpenAsync();
        await using var tx = after.BeginTransaction(deferred: false);
        await tx.RollbackAsync();
    }

    private static async Task ExecAsync(SqliteConnection connection, string sql)
    {
        await using var command = await CommandAsync(connection, sql);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = await CommandAsync(connection, sql);
        return await command.ExecuteScalarAsync();
    }

    private static Task<SqliteCommand> CommandAsync(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return Task.FromResult(command);
    }
}
