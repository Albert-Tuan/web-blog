using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity.Models;

namespace Module.Tests;

/// <summary>P11-02: seed hai role hệ thống, idempotent, không tạo Admin, giữ bài mẫu.</summary>
public sealed class P11SeedTests
{
    [Fact]
    public async Task P11_02_EnsureCreated_seeds_exactly_two_system_roles_once()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var db = P11Db.Open(path))
            {
                var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
                Assert.Equal([(1, "User"), (2, "Admin")], roles.Select(r => (r.Id, r.Code)));
                Assert.All(roles, role => Assert.True(role.IsSystem));

                // Không seed tài khoản Admin nào.
                Assert.Equal(0, await db.Users.CountAsync());

                // EnsureCreated lần hai không nhân bản seed.
                Assert.False(await db.Database.EnsureCreatedAsync());
            }
            await using (var db = P11Db.Open(path))
            {
                Assert.Equal(2, await db.Roles.CountAsync());
                // Bài mẫu vẫn nguyên vẹn.
                Assert.Equal(SeedPosts.All.Length, await db.Posts.CountAsync());
                Assert.Equal(SeedPosts.All.Length, await db.Posts.Where(p => p.AuthorId == null).CountAsync());
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
