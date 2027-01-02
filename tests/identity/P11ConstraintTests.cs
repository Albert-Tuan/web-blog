using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity.Models;

namespace Module.Tests;

/// <summary>P11-05: unique NormalizedEmail và Role.Code, FK RoleId, Restrict khi xóa role.</summary>
public sealed class P11ConstraintTests
{
    [Fact]
    public async Task P11_05_unique_email_and_role_code_are_enforced_by_the_database()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using var db = P11Db.Open(path);
            db.Users.Add(P11Db.NewUser("a@example.test"));
            await db.SaveChangesAsync();

            db.Users.Add(P11Db.NewUser("A@example.test")); // Cùng NormalizedEmail
            var duplicateEmail = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.IsType<SqliteException>(duplicateEmail.InnerException);
            Assert.Equal(2067, ((SqliteException)duplicateEmail.InnerException!).SqliteExtendedErrorCode); // UNIQUE

            db.ChangeTracker.Clear();
            db.Roles.Add(new Role { Id = 10, Code = "User", Description = "Trùng mã", IsSystem = false });
            var duplicateCode = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(2067, ((SqliteException)duplicateCode.InnerException!).SqliteExtendedErrorCode);
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P11_05_missing_role_is_a_foreign_key_error_and_referenced_role_cannot_be_deleted()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using var db = P11Db.Open(path);

            // RoleId không tồn tại → lỗi FK (mã mở rộng 787), khác lỗi unique.
            db.Users.Add(P11Db.NewUser("b@example.test", roleId: 999));
            var missingRole = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal(787, ((SqliteException)missingRole.InnerException!).SqliteExtendedErrorCode);

            db.ChangeTracker.Clear();
            db.Users.Add(P11Db.NewUser("c@example.test"));
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            // Xóa thẳng bằng SQL để chạm ràng buộc FK của DB (Restrict), không bị EF chặn trước.
            var restrict = await Assert.ThrowsAsync<SqliteException>(
                () => db.Database.ExecuteSqlRawAsync($"DELETE FROM Roles WHERE Id = {Role.UserId}"));
            // SQLite báo RESTRICT như một trigger: mã chính 19 (CONSTRAINT), thông điệp FOREIGN KEY.
            Assert.Equal(19, restrict.SqliteErrorCode);
            Assert.Contains("FOREIGN KEY", restrict.Message);
            Assert.Equal(2, await db.Roles.CountAsync());
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
