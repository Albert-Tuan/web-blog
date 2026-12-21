using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Module.Tests;

/// <summary>
/// Chạy CLI thật của API trong tiến trình riêng trên DB tạm:
/// migrate tạo schema, backfill no-op, bootstrap chưa sẵn sàng, task sai mã 2,
/// và không web server nào khởi động khi chạy task.
/// </summary>
public sealed class CliTaskTests
{
    private static async Task<(int ExitCode, string Output, string Database)> RunAsync(params string[] arguments)
    {
        var database = Path.Combine(Path.GetTempPath(), $"cli-{Guid.NewGuid():N}.db");
        var info = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        // Cổng cố định đang bị chiếm: nếu web cố khởi động sẽ báo lỗi bind.
        var busyPort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        busyPort.Start();
        var port = ((System.Net.IPEndPoint)busyPort.LocalEndpoint).Port;

        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        info.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        // Pooling=False: connection đóng ngay khi dispose, không cần ClearAllPools() toàn tiến trình.
        info.Environment["ConnectionStrings__BlogDatabase"] = $"Data Source={database};Pooling=False";

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            busyPort.Stop();
        }
        var output = (await stdout) + (await stderr);
        return (process.ExitCode, output, database);
    }

    [Fact]
    public async Task Migrate_creates_the_schema_then_exits()
    {
        var result = await RunAsync("--task", "migrate");
        try
        {
            Assert.Equal(0, result.ExitCode);
            Assert.DoesNotContain("Now listening on", result.Output);
            using var connection = new SqliteConnection($"Data Source={result.Database};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='Users'";
            Assert.Equal(1L, (long)command.ExecuteScalar()!);
        }
        finally
        {
            // Không còn pool nào mở cho file này nhờ Pooling=False.
            File.Delete(result.Database);
        }
    }

    [Fact]
    public async Task Unknown_task_exits_non_zero_without_starting_web()
    {
        var result = await RunAsync("--task", "does-not-exist");
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Unknown task", result.Output);
        Assert.DoesNotContain("Now listening on", result.Output);
        Assert.False(File.Exists(result.Database)); // Không đụng DB.
    }

    [Fact]
    public async Task Bootstrap_admin_reports_not_ready_at_f0()
    {
        var result = await RunAsync("--task", "bootstrap-admin");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("chưa sẵn sàng", result.Output);
        Assert.DoesNotContain("Now listening on", result.Output);
    }

    [Fact]
    public async Task Backfill_is_a_no_op_at_f0()
    {
        var result = await RunAsync("--task", "backfill");
        Assert.Equal(0, result.ExitCode);
        Assert.DoesNotContain("Now listening on", result.Output);
    }
}
