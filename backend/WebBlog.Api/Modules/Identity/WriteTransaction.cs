using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Identity;

/// <summary>
/// Ngân sách chờ khóa cho write transaction quản trị (D21): tối đa 3 lượt thử, backoff 50ms rồi 150ms,
/// mỗi lượt chờ khóa tối đa 2 giây cho connection của lượt thử đó (mục tiêu ~7 giây, đo bằng Stopwatch).
/// </summary>
public sealed class WriteTransactionOptions
{
    public int MaxAttempts { get; init; } = 3;
    public IReadOnlyList<TimeSpan> Backoff { get; init; } = [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(150)];
    public int LockTimeoutSeconds { get; init; } = 2;
}

/// <summary>SQLITE_BUSY còn mãi sau khi hết ngân sách application retry.</summary>
public sealed class DatabaseBusyException(Exception inner)
    : Exception("The database is busy; the write lock could not be acquired within the retry budget.", inner);

/// <summary>SQLITE_LOCKED: lock nội bộ connection (reader chưa đóng, transaction lồng). Không retry.</summary>
public sealed class DatabaseLockedException(Exception inner)
    : Exception("The database is locked by this connection; close the open reader or nested transaction.", inner);

/// <summary>Commit đã được gửi nhưng kết quả không xác định; không bao giờ retry tự động.</summary>
public sealed class WriteCommitException(Exception inner)
    : Exception("The transaction commit failed with an unknown outcome; it is not retried.", inner);

/// <summary>Rollback thất bại: trạng thái DB không xác định, không bao giờ retry.</summary>
public sealed class WriteRollbackException(Exception inner)
    : Exception("The transaction rollback failed; the database state is unknown and it is not retried.", inner);

/// <summary>Cleanup (detach/dispose/close) thất bại: tài nguyên chưa giải phóng an toàn, không bao giờ retry.</summary>
public sealed class WriteCleanupException(Exception inner)
    : Exception("The write transaction cleanup failed; the attempt is not retried.", inner);

/// <summary>
/// Sở hữu một SQLite write transaction không deferred (<c>BEGIN IMMEDIATE</c>) cho mỗi lượt thử,
/// trên scope và DbContext nghiệp vụ độc lập. Chỉ retry <c>SQLITE_BUSY</c> (mã chính 5; các mã mở
/// rộng 261 BUSY_RECOVERY, 517 BUSY_SNAPSHOT cùng mã chính) và chỉ khi lượt thử trước đã rollback /
/// cleanup an toàn. Không retry <c>SQLITE_LOCKED</c> (6), cancellation, lỗi nghiệp vụ, rollback thất bại
/// hay commit không xác định.
/// </summary>
public sealed class WriteTransaction(
    IServiceScopeFactory scopes, WriteTransactionOptions options, ILogger<WriteTransaction> logger)
{
    private const int Busy = 5;
    private const int Locked = 6;

    /// <summary>
    /// Chạy <paramref name="work"/> trong transaction của helper. <paramref name="commitWhen"/> (tùy chọn)
    /// quyết định kết quả miền nào đủ điều kiện commit; kết quả không đủ điều kiện được rollback (không có
    /// thay đổi nào được giữ) nhưng vẫn trả về cho bên gọi.
    /// </summary>
    public async Task<T> RunAsync<T>(
        Func<BlogDbContext, CancellationToken, Task<T>> work,
        Func<T, bool>? commitWhen = null,
        CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await AttemptAsync(work, commitWhen, ct);
            }
            catch (SqliteException error) when (error.SqliteErrorCode == Busy)
            {
                // Cancellation không bị biến thành database_busy.
                ct.ThrowIfCancellationRequested();
                if (attempt >= options.MaxAttempts) throw new DatabaseBusyException(error);
                var delay = options.Backoff.Count == 0
                    ? TimeSpan.Zero
                    : options.Backoff[Math.Min(attempt - 1, options.Backoff.Count - 1)];
                // Dấu hiệu tất định cho test: lượt thử trước đã kết thúc và rollback/cleanup an toàn.
                logger.LogWarning("SQLITE_BUSY on attempt {Attempt}/{MaxAttempts}; retrying after {Delay}.",
                    attempt, options.MaxAttempts, delay);
                if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            }
            catch (SqliteException error) when (error.SqliteErrorCode == Locked)
            {
                throw new DatabaseLockedException(error);
            }
        }
    }

    /// <summary>Một lượt thử hoàn chỉnh: scope mới → connection của DbContext → BEGIN IMMEDIATE → work → commit.</summary>
    private async Task<T> AttemptAsync<T>(
        Func<BlogDbContext, CancellationToken, Task<T>> work, Func<T, bool>? commitWhen, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("WriteTransaction không được lồng trong transaction sẵn có.");

        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        var previousTimeout = connection.DefaultTimeout;
        // Chỉ đổi timeout của connection thuộc lượt thử này; khôi phục ở finally, không đổi toàn ứng dụng.
        connection.DefaultTimeout = options.LockTimeoutSeconds;
        SqliteTransaction? transaction = null;
        var cleanupSafe = true;
        var commitStarted = false;
        T? result = default;
        Exception? failure = null;
        try
        {
            try
            {
                // Mở qua EF để lifecycle đi đúng pipeline của DbContext (và interceptor của test thấy được).
                if (openedHere) await db.Database.OpenConnectionAsync(ct);
                // deferred: false → BEGIN IMMEDIATE, giữ write lock trước khi kiểm bất biến.
                // BEGIN do provider phát qua native API (không phải DbCommand); thời gian chờ khóa do
                // SqliteConnection.DefaultTimeout quyết định.
                transaction = connection.BeginTransaction(deferred: false);
                await db.Database.UseTransactionAsync(transaction, ct);

                result = await work(db, ct);

                if (commitWhen is not null && !commitWhen(result))
                {
                    // Kết quả miền thất bại: không giữ bất kỳ thay đổi nào.
                    if (!await TryRollbackAsync(transaction))
                        throw new WriteRollbackException(
                            new InvalidOperationException("Rollback after a failed domain result did not complete."));
                    return result;
                }

                commitStarted = true;
                await transaction.CommitAsync(ct);
                return result;
            }
            catch (Exception error)
            {
                failure = error;
            }
        }
        finally
        {
            // Rollback không dùng token đã hủy. Lỗi rollback: không retry, không che lỗi gốc.
            if (failure is not null && transaction is not null)
            {
                var rolledBack = await TryRollbackAsync(transaction);
                if (!rolledBack)
                {
                    logger.LogError("Rollback failed; the attempt is not retried.");
                    cleanupSafe = false;
                }
            }
            if (transaction is not null)
            {
                try
                {
                    await db.Database.UseTransactionAsync(null, CancellationToken.None);
                }
                catch (Exception detachError)
                {
                    cleanupSafe = false;
                    logger.LogError(detachError, "Failed to detach the write transaction from the DbContext.");
                }
                try
                {
                    await transaction.DisposeAsync();
                }
                catch (Exception disposeError)
                {
                    cleanupSafe = false;
                    logger.LogError(disposeError, "Failed to dispose the write transaction.");
                }
            }
            connection.DefaultTimeout = previousTimeout;
            if (openedHere)
            {
                try
                {
                    await db.Database.CloseConnectionAsync();
                }
                catch (Exception closeError)
                {
                    cleanupSafe = false;
                    logger.LogError(closeError, "Failed to close the write transaction connection.");
                }
            }
        }

        // Quyết định sau cleanup: trạng thái không an toàn thì không bao giờ retry (kể cả BUSY/LOCKED).
        if (!cleanupSafe)
            throw new WriteCleanupException(failure!);
        // Commit đã bắt đầu nhưng lỗi: kết quả không xác định, không retry. Cancellation vẫn propagate nguyên.
        if (commitStarted && failure is not OperationCanceledException)
            throw new WriteCommitException(failure!);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure!).Throw();
        return result!;
    }

    /// <summary>Rollback không dùng token đã hủy; lỗi được log (không log dữ liệu nhạy cảm) và trả false.</summary>
    private async Task<bool> TryRollbackAsync(SqliteTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return true;
        }
        catch (Exception rollbackError)
        {
            logger.LogError(rollbackError, "Failed to roll back the write transaction.");
            return false;
        }
    }
}
