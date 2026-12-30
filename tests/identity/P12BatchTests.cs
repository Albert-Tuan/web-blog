using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;

namespace Module.Tests;

/// <summary>
/// P12-04: nhiều lô, ID không liên tục, lô đầu đúng toàn bộ, dòng cuối sai.
/// Đếm UPDATE thật bằng trigger SQLite chỉ trong fixture (không có trong production).
/// </summary>
public sealed class P12BatchTests
{
    [Fact]
    public async Task P12_04_first_batch_has_no_lower_id_condition()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var db = P11Db.Open(path))
            {
                // Id 0 và Id âm vẫn là dòng hợp lệ; lô đầu không được có điều kiện Id > lastId.
                // EF coi Id=0 là "chưa đặt" nên chèn thẳng bằng SQL để có đúng Id 0.
                var negative = P11Db.NewUser("negative@example.test", displayName: "Số âm");
                negative.Id = -5;
                db.Users.Add(negative);
                await db.SaveChangesAsync();
                var zero = P11Db.NewUser("zero@example.test", displayName: "Số 0");
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO Users (Id,Email,NormalizedEmail,DisplayName,SearchText,RoleId,IsActive,EmailConfirmed,UpdatedAt,Version,CreatedAt) " +
                    "VALUES (0,{0},{1},{2},'SAI',1,1,0,{3},1,{3})",
                    zero.Email, zero.NormalizedEmail, zero.DisplayName, zero.CreatedAt);
            }

            await using (var db = P11Db.Open(path))
            {
                var result = await IdentityBackfill.RunAsync(db, CancellationToken.None);
                Assert.Equal(2, result.Read);
                Assert.Equal(1, result.Updated);
            }

            await using (var db = P11Db.Open(path))
            {
                var zero = await db.Users.AsNoTracking().SingleAsync(u => u.Id == 0);
                Assert.Equal(WebBlog.Api.Shared.SearchKey.From("Số 0 zero@example.test"), zero.SearchText);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P12_04_processes_every_batch_without_skipping_or_repeating_updates()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            int[] expectedWrong;
            await using (var db = P11Db.Open(path))
            {
                // Hơn hai lô (3 × 200 + dư) với ID không liên tục (bước 3).
                var users = Enumerable.Range(0, 450).Select(i =>
                {
                    var user = P11Db.NewUser($"u{i}@example.test", displayName: $"Người {i}");
                    user.Id = 1 + i * 3;
                    return user;
                }).ToList();
                // Lô đầu (200 dòng đầu) đúng toàn bộ; dòng cuối cùng sai.
                for (var i = 0; i < users.Count - 1; i++) users[i].SearchText = WebBlog.Api.Shared.SearchKey.From($"{users[i].DisplayName} {users[i].Email}");
                users[^1].SearchText = "SAI";
                expectedWrong = [users[^1].Id];
                db.Users.AddRange(users);
                await db.SaveChangesAsync();

                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TABLE __search_text_updates (Id INTEGER PRIMARY KEY, UserId INTEGER NOT NULL)");
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TRIGGER __count_search_text AFTER UPDATE OF SearchText ON Users BEGIN INSERT INTO __search_text_updates (UserId) VALUES (new.Id); END");
            }

            await using (var db = P11Db.Open(path))
            {
                var result = await IdentityBackfill.RunAsync(db, CancellationToken.None);
                Assert.Equal(450, result.Read);
                Assert.Equal(1, result.Updated);
                Assert.Equal(449, result.Unchanged);
            }

            await using (var db = P11Db.Open(path))
            {
                // Trigger đếm UPDATE thật: đúng một dòng, đúng ID sai, không ghi lại dòng đúng.
                var updatedIds = (await P11Db.QueryAsync(db, "SELECT UserId FROM __search_text_updates")).Select(row => int.Parse(row[0])).ToArray();
                Assert.Equal(expectedWrong, updatedIds);
                var last = await db.Users.AsNoTracking().SingleAsync(u => u.Id == expectedWrong[0]);
                Assert.Equal(WebBlog.Api.Shared.SearchKey.From($"{last.DisplayName} {last.Email}"), last.SearchText);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
