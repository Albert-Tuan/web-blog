using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using Xunit;

namespace Module.Tests;

/// <summary>
/// Xác minh EnsureCreated trên database SQLite hoàn toàn mới có chạy HasData hay không.
/// Chỉ dùng file tạm riêng, không trộn với Migrate.
/// </summary>
public sealed class SeedInvestigationTests
{
    private static BlogDbContext Open(string path) => new(new DbContextOptionsBuilder<BlogDbContext>()
        .UseSqlite($"Data Source={path}").Options);

    [Fact]
    public async Task EnsureCreated_on_a_brand_new_database_inserts_SeedPosts()
    {
        var path = Path.Combine(Path.GetTempPath(), $"seed-probe-{Guid.NewGuid():N}.db");
        Assert.False(File.Exists(path)); // DB thực sự mới.
        try
        {
            await using var db = Open(path);
            Assert.True(await db.Database.EnsureCreatedAsync());
            Assert.True(File.Exists(path));
            var posts = await db.Posts.AsNoTracking().OrderBy(p => p.Id).ToListAsync();
            Assert.Equal(SeedPosts.All.Length, posts.Count);
            Assert.Equal(SeedPosts.All.Select(p => p.Title), posts.Select(p => p.Title));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Fact]
    public async Task EnsureCreated_is_idempotent_and_does_not_duplicate_seed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"seed-probe-{Guid.NewGuid():N}.db");
        try
        {
            await using (var db = Open(path))
            {
                Assert.True(await db.Database.EnsureCreatedAsync());
                Assert.False(await db.Database.EnsureCreatedAsync()); // Lần hai: DB đã tồn tại.
                Assert.Equal(SeedPosts.All.Length, await db.Posts.CountAsync());
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }
}
