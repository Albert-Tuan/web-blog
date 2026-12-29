using System.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace WebBlog.Api.Modules.Blog.Services;

public enum BlogErrorKind
{
    Validation,
    Forbidden,
    NotFound,
    StaleVersion,
    Conflict,
    CategoryInUse,
    CategoryProtected,
    ServiceUnavailable,
    DatabaseBusy,
}

public sealed record BlogFailure(
    BlogErrorKind Kind,
    string Code,
    string Title,
    Dictionary<string, string[]>? FieldErrors = null);

public sealed record BlogResult<T>(T? Value, BlogFailure? Failure)
{
    public bool Succeeded => Failure is null;
    public static BlogResult<T> Ok(T value) => new(value, null);
    public static BlogResult<T> Fail(BlogFailure failure) => new(default, failure);
}

/// <summary>
/// Thực thi ghi nguyên tử (BEGIN IMMEDIATE trên SQLite để ngăn tranh chấp tag/version)
/// với retry hữu hạn cho SQLITE_BUSY.
/// </summary>
public sealed class BlogWriteTransaction(IServiceScopeFactory scopes)
{
    private const int Busy = 5;
    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(150)];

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
            catch (SqliteException ex) when (ex.SqliteErrorCode == Busy && attempt <= Backoff.Length)
            {
                await Task.Delay(Backoff[attempt - 1], ct);
            }
        }
    }

    private async Task<T> AttemptAsync<T>(
        Func<BlogDbContext, CancellationToken, Task<T>> work,
        Func<T, bool>? commitWhen,
        CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BlogDbContext>();
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        var openedHere = connection.State != ConnectionState.Open;
        var previousTimeout = connection.DefaultTimeout;
        connection.DefaultTimeout = 2;
        SqliteTransaction? tx = null;
        try
        {
            if (openedHere) await db.Database.OpenConnectionAsync(ct);
            tx = connection.BeginTransaction(deferred: false);
            await db.Database.UseTransactionAsync(tx, ct);

            var result = await work(db, ct);
            if (commitWhen is null || commitWhen(result))
                await tx.CommitAsync(ct);
            else
                await tx.RollbackAsync(ct);
            return result;
        }
        catch
        {
            if (tx is not null)
            {
                try { await tx.RollbackAsync(CancellationToken.None); } catch { /* ignore */ }
            }
            throw;
        }
        finally
        {
            await db.Database.UseTransactionAsync(null, CancellationToken.None);
            if (tx is not null) await tx.DisposeAsync();
            connection.DefaultTimeout = previousTimeout;
            if (openedHere && connection.State != ConnectionState.Closed) await db.Database.CloseConnectionAsync();
        }
    }
}
