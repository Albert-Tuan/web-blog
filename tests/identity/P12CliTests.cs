using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Module.Tests;

/// <summary>P12-03/P12-07: CLI thật cho các ca DB thiếu schema/cột, không tự migrate, không mở web.</summary>
public sealed class P12CliTests
{
    private static async Task<(int ExitCode, string Output)> RunAsync(string database, params string[] arguments)
    {
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add(typeof(Program).Assembly.Location);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        var busyPort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        busyPort.Start();
        var port = ((System.Net.IPEndPoint)busyPort.LocalEndpoint).Port;
        info.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        info.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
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
        return (process.ExitCode, (await stdout) + (await stderr));
    }

    [Theory]
    [InlineData("empty")]        // File rỗng: chưa có schema P1.
    [InlineData("no-search-text")] // Có Users nhưng thiếu cột SearchText.
    public async Task P12_07_backfill_fails_cleanly_when_the_schema_is_missing(string scenario)
    {
        var database = Path.Combine(Path.GetTempPath(), $"cli-broken-{Guid.NewGuid():N}.db");
        try
        {
            using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
            {
                connection.Open();
                if (scenario == "no-search-text")
                {
                    using var create = connection.CreateCommand();
                    create.CommandText = "CREATE TABLE Users (Id INTEGER PRIMARY KEY, Email TEXT NOT NULL)";
                    create.ExecuteNonQuery();
                }
            }

            var result = await RunAsync(database, "--task", "backfill");
            Assert.Equal(1, result.ExitCode); // Qua cơ chế lỗi sẵn có của CLI.
            Assert.DoesNotContain("Now listening on", result.Output);
            Assert.Contains("Task 'backfill' failed", result.Output);

            // Không tự migrate: DB vẫn thiếu bảng Users/Roles hoặc cột SearchText.
            using var check = new SqliteConnection($"Data Source={database};Pooling=False");
            check.Open();
            using var command = check.CreateCommand();
            command.CommandText = scenario == "empty"
                ? "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('Users','Roles','EmailVerifications')"
                : "SELECT count(*) FROM pragma_table_info('Users') WHERE name='SearchText'";
            Assert.Equal(0L, (long)command.ExecuteScalar()!);
        }
        finally
        {
            File.Delete(database);
        }
    }

    [Fact]
    public async Task P12_03_empty_p1_schema_database_backfills_to_zero_and_exits_0()
    {
        var database = Path.Combine(Path.GetTempPath(), $"cli-empty-{Guid.NewGuid():N}.db");
        try
        {
            await using (var db = P11Db.Open(database)) await db.Database.EnsureCreatedAsync();
            var result = await RunAsync(database, "--task", "backfill");
            Assert.Equal(0, result.ExitCode);
            Assert.DoesNotContain("Now listening on", result.Output);
        }
        finally
        {
            File.Delete(database);
        }
    }
}
