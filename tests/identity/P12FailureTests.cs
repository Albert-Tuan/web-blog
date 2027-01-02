using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>P12-05: lỗi có kiểm soát ở lô sau; lô trước đã commit, lô lỗi rollback toàn bộ; chạy lại thành công.</summary>
public sealed class P12FailureTests
{
    [Fact]
    public async Task P12_05_failed_batch_rolls_back_while_committed_batches_stay_and_rerun_converges()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            int failingId;
            await using (var db = P11Db.Open(path))
            {
                // 250 dòng: lô 1 = 200 dòng sai (sẽ commit), lô 2 chứa dòng gây lỗi.
                var users = Enumerable.Range(0, 250).Select(i =>
                {
                    var user = P11Db.NewUser($"u{i}@example.test", displayName: $"Người {i}");
                    user.SearchText = "SAI";
                    return user;
                }).ToList();
                db.Users.AddRange(users);
                await db.SaveChangesAsync();
                failingId = users[220].Id; // Nằm trong lô thứ hai.

                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TABLE __search_text_updates (UserId INTEGER NOT NULL)");
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TRIGGER __count_search_text AFTER UPDATE OF SearchText ON Users BEGIN INSERT INTO __search_text_updates (UserId) VALUES (new.Id); END");
                // Trigger chỉ trong fixture: lỗi khi gặp đúng dòng thứ 221 của lô 2.
                await db.Database.ExecuteSqlRawAsync(
                    $"CREATE TRIGGER __fail_search_text BEFORE UPDATE OF SearchText ON Users WHEN old.Id = {failingId} BEGIN SELECT RAISE(ABORT, 'boom-fixture'); END");
            }

            await using (var db = P11Db.Open(path))
                await Assert.ThrowsAsync<SqliteException>(() => IdentityBackfill.RunAsync(db, CancellationToken.None));

            await using (var db = P11Db.Open(path))
            {
                // Snapshot đọc lại (không chỉ trigger): lô 1 đã commit đúng 200 dòng.
                Assert.Equal(200, await db.Users.CountAsync(u => u.SearchText != "SAI"));
                // Lô 2 rollback toàn bộ: 50 dòng còn lại vẫn sai, không ghi dở.
                Assert.Equal(50, await db.Users.CountAsync(u => u.SearchText == "SAI"));
                // Trigger đếm cũng bị rollback cùng lô nên chỉ phản ánh lô đã commit.
                Assert.Equal(200, int.Parse((await P11Db.QueryAsync(db, "SELECT count(*) FROM __search_text_updates"))[0][0]));
            }

            await using (var db = P11Db.Open(path))
            {
                await db.Database.ExecuteSqlRawAsync("DROP TRIGGER __fail_search_text");
                var result = await IdentityBackfill.RunAsync(db, CancellationToken.None);
                Assert.Equal(250, result.Read);
                Assert.Equal(50, result.Updated);
                Assert.Equal(200, result.Unchanged);
            }

            await using (var db = P11Db.Open(path))
            {
                Assert.Equal(250, await db.Users.CountAsync());
                Assert.All(await db.Users.AsNoTracking().ToListAsync(),
                    user => Assert.Equal(WebBlog.Api.Shared.SearchKey.From($"{user.DisplayName} {user.Email}"), user.SearchText));
                // Chạy lần ba: không còn gì để ghi.
                var third = await IdentityBackfill.RunAsync(db, CancellationToken.None);
                Assert.Equal(0, third.Updated);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P12_05_cancellation_at_the_service_stops_before_writing()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var setup = P11Db.Open(path))
            {
                var user = P11Db.NewUser("a@example.test");
                user.SearchText = "SAI";
                setup.Users.Add(user);
                await setup.SaveChangesAsync();
            }

            await using (var db = P11Db.Open(path))
            {
                using var cancelled = new CancellationTokenSource();
                cancelled.Cancel();
                // Phân biệt: đây là cancellation ở service, không phải kill tiến trình CLI.
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IdentityBackfill.RunAsync(db, cancelled.Token));
            }

            await using (var db = P11Db.Open(path))
                Assert.Equal("SAI", (await db.Users.AsNoTracking().SingleAsync()).SearchText); // Không ghi dở.
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
