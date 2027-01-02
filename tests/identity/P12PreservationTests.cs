using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Models;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;

namespace Module.Tests;

/// <summary>P12-06: backfill chỉ đổi SearchText; ảnh chụp trước/sau chứng minh mọi cột và bảng khác giữ nguyên.</summary>
public sealed class P12PreservationTests
{
    private const string UserColumns = "Id,Email,NormalizedEmail,ifnull(PasswordHash,'<null>'),DisplayName,BirthYear,Address,PhoneNumber,RoleId,IsActive,EmailConfirmed,DeletedAt,UpdatedAt,Version,CreatedAt";

    [Fact]
    public async Task P12_06_only_search_text_changes_for_every_account_state()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var hasher = new PasswordHasher<AppUser>();
            await using (var db = P11Db.Open(path))
            {
                var normal = P11Db.NewUser("user@example.test", displayName: "Thành viên");
                normal.PasswordHash = hasher.HashPassword(normal, "My long test passphrase 2026!");
                normal.SearchText = ""; // Sai: sẽ được sửa.

                var admin = P11Db.NewUser("admin@example.test", roleId: 2, displayName: "Quản trị");
                admin.EmailConfirmed = true;
                admin.SearchText = "sai-không-rỗng"; // Sai nhưng không rỗng.

                var locked = P11Db.NewUser("locked@example.test", displayName: "Bị khóa");
                locked.IsActive = false;

                var deleted = P11Db.NewUser("deleted@example.test", displayName: "Đã xóa");
                deleted.DeletedAt = DateTime.UtcNow;

                var google = P11Db.NewUser("google@example.test", displayName: "Google Only");
                google.PasswordHash = null;

                // Tên tổ hợp (NFD) là dữ liệu NGUỒN: backfill không được chuẩn hóa lại nó.
                var combined = P11Db.NewUser("combined@example.test", displayName: "Nguye\u0302\u0303n");

                db.Users.AddRange(normal, admin, locked, deleted, google, combined);
                db.SaveChanges();

                db.AuthSessions.Add(new AuthSession { Id = new string('s', 32), UserId = admin.Id, ExpiresAt = DateTime.UtcNow.AddHours(1) });
                db.ExternalLogins.Add(new ExternalLogin { UserId = google.Id, Provider = "Google", Subject = "sub-1", CreatedAt = DateTime.UtcNow });
                db.EmailVerifications.Add(new EmailVerification
                {
                    UserId = normal.Id, TokenHash = new string('b', 64), CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddMinutes(30)
                });
                db.Posts.Add(new Post
                {
                    AuthorId = normal.Id, Author = "Thành viên", Title = "Bài", Excerpt = "e", Content = "c",
                    PublishedAt = DateTime.UtcNow, Status = "Published"
                });
                db.SaveChanges();
            }

            string[] before;
            await using (var db = P11Db.Open(path))
            {
                before = await SnapshotAsync(db);
                var result = await IdentityBackfill.RunAsync(db, CancellationToken.None);
                Assert.Equal(6, result.Read);
                Assert.Equal(2, result.Updated); // Chỉ normal và admin sai.
                Assert.Equal(4, result.Unchanged);
            }

            await using (var db = P11Db.Open(path))
            {
                Assert.Equal(before, await SnapshotAsync(db)); // Mọi cột trừ SearchText giống hệt.

                var users = await db.Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync();
                Assert.Equal(WebBlog.Api.Shared.SearchKey.From("Thành viên user@example.test"), users.Single(u => u.Email == "user@example.test").SearchText);
                Assert.Equal(WebBlog.Api.Shared.SearchKey.From("Quản trị admin@example.test"), users.Single(u => u.Email == "admin@example.test").SearchText);
                Assert.False(users.Single(u => u.Email == "locked@example.test").IsActive);
                Assert.NotNull(users.Single(u => u.Email == "deleted@example.test").DeletedAt);
                Assert.Null(users.Single(u => u.Email == "google@example.test").PasswordHash);
                // Tên nguồn dạng tổ hợp vẫn được giữ, chỉ SearchText là dạng NFC dựng sẵn.
                var combined = users.Single(u => u.Email == "combined@example.test");
                Assert.Equal("Nguye\u0302\u0303n", combined.DisplayName);
                Assert.Equal(WebBlog.Api.Shared.SearchKey.From("Nguyễn combined@example.test"), combined.SearchText);

                // Bảng khác giữ nguyên.
                Assert.Equal(1, await db.AuthSessions.CountAsync());
                Assert.Equal(1, await db.ExternalLogins.CountAsync());
                Assert.Equal(1, await db.EmailVerifications.CountAsync());
                var post = await db.Posts.AsNoTracking().SingleAsync(p => p.AuthorId != null);
                Assert.Equal(users.Single(u => u.Email == "user@example.test").Id, post.AuthorId);
                Assert.Equal("Thành viên", post.Author);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    private static async Task<string[]> SnapshotAsync(WebBlog.Api.Data.BlogDbContext db)
    {
        var users = await P11Db.QueryAsync(db, $"SELECT {UserColumns} FROM Users ORDER BY Id");
        var sessions = await P11Db.QueryAsync(db, "SELECT Id,UserId,ExpiresAt FROM AuthSessions ORDER BY Id");
        var logins = await P11Db.QueryAsync(db, "SELECT Id,UserId,Provider,Subject,CreatedAt FROM ExternalLogins ORDER BY Id");
        var tokens = await P11Db.QueryAsync(db, "SELECT Id,UserId,TokenHash,ExpiresAt,UsedAt,RevokedAt,CreatedAt FROM EmailVerifications ORDER BY Id");
        var posts = await P11Db.QueryAsync(db, "SELECT Id,AuthorId,Author,Title,Excerpt,Content,PublishedAt,CategoryId,Status,UpdatedAt,Version FROM Posts ORDER BY Id");
        var roles = await P11Db.QueryAsync(db, "SELECT Id,Code,Description,IsSystem FROM Roles ORDER BY Id");
        return string.Join("\n", new[] { users, sessions, logins, tokens, posts, roles }
            .SelectMany(table => table).Select(row => string.Join("|", row))).Split('\n');
    }
}
