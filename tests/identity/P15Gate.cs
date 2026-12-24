using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Module.Tests;

/// <summary>TimeProvider điều khiển được cho test transaction.</summary>
internal sealed class P15Time(DateTime utcNow) : TimeProvider
{
    public DateTime UtcNow { get; set; } = utcNow;
    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(UtcNow, DateTimeKind.Utc));
}

/// <summary>
/// Điểm đồng bộ tất định cho P15 (không sleep ngẫu nhiên):
/// <list type="bullet">
/// <item>Đếm connection được mở (= số attempt vì mỗi attempt một scope/connection, Pooling=False).</item>
/// <item>Chặn đúng lần xuất hiện thứ <c>blockAt</c> của marker SQL trước khi lệnh chạy; mở bằng <see cref="Release"/>.</item>
/// <item>Ghi lại mọi lệnh đã gửi tới DB làm bằng chứng.</item>
/// </list>
/// </summary>
internal sealed class P15Gate(string? blockMarker = null, int blockAt = 1) : DbCommandInterceptor, IDbConnectionInterceptor
{
    private readonly object sync = new();
    private readonly Dictionary<int, TaskCompletionSource> openedSignals = new();
    private int opened;
    private int markerHits;

    public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ConcurrentQueue<string> Executed { get; } = new();

    public int Opened { get { lock (sync) return opened; } }
    public int MarkerHits { get { lock (sync) return markerHits; } }

    /// <summary>Hoàn tất khi đã có ít nhất <paramref name="n"/> connection được mở.</summary>
    public Task OpenedAsync(int n)
    {
        lock (sync)
        {
            if (opened >= n) return Task.CompletedTask;
            if (!openedSignals.TryGetValue(n, out var signal))
                openedSignals[n] = signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return signal.Task;
        }
    }

    private async ValueTask GateAsync(DbCommand command)
    {
        Executed.Enqueue(command.CommandText);
        if (blockMarker is null || !command.CommandText.Contains(blockMarker, StringComparison.OrdinalIgnoreCase)) return;
        int n;
        lock (sync) n = ++markerHits;
        if (n != blockAt) return;
        Blocked.TrySetResult();
        await Release.Task;
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await GateAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await GateAsync(command);
        return result;
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        GateAsync(command).AsTask().GetAwaiter().GetResult();
        return result;
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        GateAsync(command).AsTask().GetAwaiter().GetResult();
        return result;
    }

    private void OpenedOne()
    {
        lock (sync)
        {
            opened++;
            if (openedSignals.TryGetValue(opened, out var signal)) signal.TrySetResult();
        }
    }

    public InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        OpenedOne();
        return result;
    }

    public ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        OpenedOne();
        return ValueTask.FromResult(result);
    }
}
