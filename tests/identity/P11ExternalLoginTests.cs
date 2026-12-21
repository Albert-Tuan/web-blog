using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity.Models;

namespace Module.Tests;

/// <summary>P11-06: unique (Provider, Subject) và (UserId, Provider) của ExternalLogin.</summary>
public sealed class P11ExternalLoginTests
{
    [Fact]
    public async Task P11_06_external_login_rejects_duplicate_pairs_and_allows_a_valid_one()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using var db = P11Db.Open(path);
            var first = P11Db.NewUser("a@example.test");
            var second = P11Db.NewUser("b@example.test");
            db.Users.AddRange(first, second);
            await db.SaveChangesAsync();

            db.ExternalLogins.Add(new ExternalLogin { UserId = first.Id, Provider = "Google", Subject = "sub-1", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();

            // Cùng Provider/Subject cho tài khoản khác.
            db.ExternalLogins.Add(new ExternalLogin { UserId = second.Id, Provider = "Google", Subject = "sub-1", CreatedAt = DateTime.UtcNow });
            var duplicateSubject = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(2067, ((SqliteException)duplicateSubject.InnerException!).SqliteExtendedErrorCode);

            // Cùng UserId/Provider với Subject khác.
            db.ChangeTracker.Clear();
            db.ExternalLogins.Add(new ExternalLogin { UserId = first.Id, Provider = "Google", Subject = "sub-2", CreatedAt = DateTime.UtcNow });
            var duplicateProvider = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(2067, ((SqliteException)duplicateProvider.InnerException!).SqliteExtendedErrorCode);

            // Cặp hợp lệ (user khác, provider khác) được phép.
            db.ChangeTracker.Clear();
            db.ExternalLogins.Add(new ExternalLogin { UserId = second.Id, Provider = "Google", Subject = "sub-3", CreatedAt = DateTime.UtcNow });
            db.ExternalLogins.Add(new ExternalLogin { UserId = first.Id, Provider = "GitHub", Subject = "sub-1", CreatedAt = DateTime.UtcNow });
            Assert.Equal(2, await db.SaveChangesAsync());
            Assert.Equal(3, await db.ExternalLogins.CountAsync());
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
