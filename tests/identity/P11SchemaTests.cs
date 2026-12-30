using WebBlog.Api.Models;

namespace Module.Tests;

/// <summary>P11-01: schema EnsureCreated trên SQLite mới khớp thiết kế (bảng, cột, FK, index).</summary>
public sealed class P11SchemaTests
{
    [Fact]
    public async Task P11_01_EnsureCreated_builds_designed_tables_columns_and_foreign_keys()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using var db = P11Db.Open(path);

            foreach (var table in new[] { "Users", "Roles", "AuthSessions", "ExternalLogins", "EmailVerifications", "Posts" })
            {
                var names = await TableNames(db);
                Assert.True(names.Contains(table), $"Thiếu bảng {table}.");
            }

            var columns = await P11Db.ColumnsAsync(db, "Users");
            Assert.True(columns["PasswordHash"].Nullable, "PasswordHash phải nullable.");
            foreach (var required in new[] { "DisplayName", "RoleId", "IsActive", "EmailConfirmed", "UpdatedAt", "Version", "SearchText", "CreatedAt" })
            {
                Assert.True(columns.ContainsKey(required), $"Thiếu cột Users.{required}.");
                Assert.False(columns[required].Nullable, $"Users.{required} phải NOT NULL.");
            }
            foreach (var optional in new[] { "BirthYear", "Address", "PhoneNumber", "DeletedAt" })
            {
                Assert.True(columns.ContainsKey(optional), $"Thiếu cột Users.{optional}.");
                Assert.True(columns[optional].Nullable, $"Users.{optional} phải nullable.");
            }

            // Mỗi quan hệ đúng một FK, đúng bảng đích và hành vi xóa.
            Assert.Single(await P11Db.ForeignKeysAsync(db, "Users"), fk => fk.Table == "Roles" && fk.OnDelete == "RESTRICT");
            Assert.Single(await P11Db.ForeignKeysAsync(db, "AuthSessions"), fk => fk.Table == "Users" && fk.OnDelete == "CASCADE");
            Assert.Single(await P11Db.ForeignKeysAsync(db, "ExternalLogins"), fk => fk.Table == "Users" && fk.OnDelete == "CASCADE");
            Assert.Single(await P11Db.ForeignKeysAsync(db, "EmailVerifications"), fk => fk.Table == "Users" && fk.OnDelete == "CASCADE");
            Assert.Single(await P11Db.ForeignKeysAsync(db, "Posts"), fk => fk.Table == "Users" && fk.OnDelete == "SET NULL");

            // AuthSessions.UserId có đúng một index (không bị nhân đôi do FK + cấu hình).
            Assert.Equal(1, (await P11Db.IndexesAsync(db, "AuthSessions")).Count(i => i.Columns == "UserId"));

            // Metadata model: Version là concurrency token, PasswordHash không required.
            var user = db.Model.FindEntityType(typeof(AppUser))!;
            Assert.True(user.FindProperty(nameof(AppUser.Version))!.IsConcurrencyToken);
            Assert.True(user.FindProperty(nameof(AppUser.PasswordHash))!.IsNullable);
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    private static async Task<List<string>> TableNames(WebBlog.Api.Data.BlogDbContext db) =>
        (await P11Db.QueryAsync(db, "SELECT name FROM sqlite_master WHERE type='table'")).Select(row => row[0]).ToList();
}
