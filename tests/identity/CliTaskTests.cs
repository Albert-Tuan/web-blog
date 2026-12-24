using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;

namespace Module.Tests;

/// <summary>
/// Chạy CLI thật của API trong tiến trình riêng trên DB tạm:
/// migrate tạo schema, backfill P1 chạy được hai lần, bootstrap chưa sẵn sàng, task sai mã 2,
/// và không web server nào khởi động khi chạy task.
/// </summary>
public sealed class CliTaskTests
{
    private static async Task<(int ExitCode, string Output)> RunAsync(string database, params string[] arguments)
    {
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
        // Luôn truyền tường minh, không để tiến trình con rơi về DB mặc định.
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
        return (process.ExitCode, output);
    }

    [Fact]
    public async Task Migrate_creates_the_schema_then_exits()
    {
        // DB hoàn toàn riêng cho ca này; không dùng chung với backfill.
        var database = Path.Combine(Path.GetTempPath(), $"cli-migrate-{Guid.NewGuid():N}.db");
        try
        {
            var result = await RunAsync(database, "--task", "migrate");
            Assert.Equal(0, result.ExitCode);
            Assert.DoesNotContain("Now listening on", result.Output);
            using var connection = new SqliteConnection($"Data Source={database};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='Users'";
            Assert.Equal(1L, (long)command.ExecuteScalar()!);
        }
        finally
        {
            // Không còn pool nào mở cho file này nhờ Pooling=False.
            File.Delete(database);
        }
    }

    [Fact]
    public async Task Backfill_converges_on_a_p1_schema_database()
    {
        var database = Path.Combine(Path.GetTempPath(), $"cli-backfill-{Guid.NewGuid():N}.db");
        try
        {
            // Chuẩn bị fixture schema P1 trước khi chạy CLI (EnsureCreated chỉ ở fixture test, không ở API).
            await using (var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
                .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options))
            {
                await db.Database.EnsureCreatedAsync();
                var stale = P11Db.NewUser("stale@example.test");
                stale.SearchText = "cũ-sai";
                var empty = P11Db.NewUser("empty@example.test");
                empty.SearchText = "";
                db.Users.Add(stale);
                db.Users.Add(empty);
                db.Users.Add(P11Db.NewUser("ok@example.test"));
                await db.SaveChangesAsync();
                // Trigger đếm UPDATE thật, chỉ trong fixture của ca test.
                await db.Database.ExecuteSqlRawAsync("CREATE TABLE __search_text_updates (UserId INTEGER NOT NULL)");
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TRIGGER __count_search_text AFTER UPDATE OF SearchText ON Users BEGIN INSERT INTO __search_text_updates (UserId) VALUES (new.Id); END");
            }

            // Hai tiến trình kế tiếp dùng chung file của ca test này.
            var first = await RunAsync(database, "--task", "backfill");
            Assert.Equal(0, first.ExitCode);
            Assert.DoesNotContain("Now listening on", first.Output);

            var second = await RunAsync(database, "--task", "backfill");
            Assert.Equal(0, second.ExitCode);
            Assert.DoesNotContain("Now listening on", second.Output);

            await using var check = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
                .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options);
            Assert.Equal(3, await check.Users.CountAsync());
            Assert.All(await check.Users.AsNoTracking().ToListAsync(),
                user => Assert.Equal(WebBlog.Api.Shared.SearchKey.From($"{user.DisplayName} {user.Email}"), user.SearchText));
            // Lần đầu sửa đúng hai dòng sai; lần hai không phát sinh UPDATE nào.
            Assert.Equal(2, (await P11Db.QueryAsync(check, "SELECT count(*) FROM __search_text_updates"))[0][0] is var count ? int.Parse(count) : -1);
        }
        finally
        {
            File.Delete(database);
        }
    }

    [Fact]
    public async Task Unknown_task_exits_non_zero_without_starting_web()
    {
        var database = Path.Combine(Path.GetTempPath(), $"cli-unknown-{Guid.NewGuid():N}.db");
        var result = await RunAsync(database, "--task", "does-not-exist");
        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Unknown task", result.Output);
        Assert.DoesNotContain("Now listening on", result.Output);
        Assert.False(File.Exists(database)); // Không đụng DB.
    }

    [Fact]
    public async Task Bootstrap_admin_reports_not_ready_at_f0()
    {
        var database = Path.Combine(Path.GetTempPath(), $"cli-bootstrap-{Guid.NewGuid():N}.db");
        var result = await RunAsync(database, "--task", "bootstrap-admin");
        // P2: bootstrap-admin cần cấu hình email/password; khi thiếu thì báo lỗi, không giả thành công.
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("Thiếu BootstrapAdmin", result.Output);
        Assert.DoesNotContain("Now listening on", result.Output);
    }
}
