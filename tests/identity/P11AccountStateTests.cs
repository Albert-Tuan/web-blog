using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Models;

namespace Module.Tests;

/// <summary>P11-09: IsActive=false lưu chính xác, xóa mềm giữ AuthorId, FK SetNull/Cascade trên dữ liệu thử.</summary>
public sealed class P11AccountStateTests
{
    [Fact]
    public async Task P11_09_inactive_is_stored_on_insert_even_with_a_true_default()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            int id;
            await using (var db = P11Db.Open(path))
            {
                var user = P11Db.NewUser("locked@example.test");
                user.IsActive = false; // Chủ đích, ngược default true của cột.
                db.Users.Add(user);
                await db.SaveChangesAsync();
                id = user.Id;
            }
            await using (var db = P11Db.Open(path))
                Assert.False((await db.Users.AsNoTracking().SingleAsync(u => u.Id == id)).IsActive);
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P11_09_soft_delete_keeps_author_id_while_hard_delete_cascades_and_sets_null()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            int userId;
            int postId;
            await using (var db = P11Db.Open(path))
            {
                var user = P11Db.NewUser("author@example.test");
                db.Users.Add(user);
                await db.SaveChangesAsync();
                userId = user.Id;
                var post = new Post
                {
                    AuthorId = userId, Author = "Author", Title = "Bài thử", Excerpt = "e", Content = "c",
                    PublishedAt = DateTime.UtcNow, Status = "Published"
                };
                db.Posts.Add(post);
                await db.SaveChangesAsync();
                postId = post.Id;

                // Xóa mềm: không đụng bài viết.
                user.IsActive = false;
                user.DeletedAt = DateTime.UtcNow;
                user.UpdatedAt = DateTime.UtcNow;
                user.Version++;
                await db.SaveChangesAsync();
            }
            await using (var db = P11Db.Open(path))
            {
                var post = await db.Posts.AsNoTracking().SingleAsync(p => p.Id == postId);
                Assert.Equal(userId, post.AuthorId);
                Assert.Equal(DateTimeKind.Utc, (await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId)).DeletedAt!.Value.Kind);
            }

            // Thêm entity con của user rồi xóa vật lý bằng SQL trực tiếp: không entity con nào được track,
            // nên chỉ ràng buộc FK của SQLite quyết định kết quả.
            int sessionUserId;
            await using (var db = P11Db.Open(path))
            {
                var other = P11Db.NewUser("session@example.test");
                db.Users.Add(other);
                await db.SaveChangesAsync();
                sessionUserId = other.Id;
                db.AuthSessions.Add(new AuthSession { Id = new string('s', 32), UserId = sessionUserId, ExpiresAt = DateTime.UtcNow.AddHours(1) });
                db.ExternalLogins.Add(new ExternalLogin { UserId = sessionUserId, Provider = "Google", Subject = "sub-1", CreatedAt = DateTime.UtcNow });
                db.EmailVerifications.Add(new EmailVerification
                {
                    UserId = sessionUserId, TokenHash = new string('a', 64), CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(30)
                });
                await db.SaveChangesAsync();

                Assert.Equal(1, await db.Database.ExecuteSqlRawAsync($"DELETE FROM Users WHERE Id = {userId}"));
            }
            await using (var db = P11Db.Open(path))
            {
                // Posts.AuthorId nullable + SetNull: bài còn, tác giả null.
                Assert.Null((await db.Posts.AsNoTracking().SingleAsync(p => p.Id == postId)).AuthorId);

                // Cascade thật: xóa user thì phiên, liên kết ngoài và mã xác minh của họ bị xóa theo.
                Assert.Equal(1, await db.AuthSessions.CountAsync(s => s.UserId == sessionUserId));
                Assert.Equal(1, await db.ExternalLogins.CountAsync(l => l.UserId == sessionUserId));
                Assert.Equal(1, await db.EmailVerifications.CountAsync(v => v.UserId == sessionUserId));
                Assert.Equal(1, await db.Database.ExecuteSqlRawAsync($"DELETE FROM Users WHERE Id = {sessionUserId}"));
            }
            await using (var db = P11Db.Open(path))
            {
                Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == sessionUserId));
                Assert.Equal(0, await db.ExternalLogins.CountAsync(l => l.UserId == sessionUserId));
                Assert.Equal(0, await db.EmailVerifications.CountAsync(v => v.UserId == sessionUserId));
                Assert.Equal(1, await db.Posts.CountAsync(p => p.Id == postId));
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
