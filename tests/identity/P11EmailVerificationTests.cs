using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity.Models;

namespace Module.Tests;

/// <summary>P11-07: EmailVerification có index, unique TokenHash, giữ null và đọc lại đúng UTC.</summary>
public sealed class P11EmailVerificationTests
{
    [Fact]
    public async Task P11_07_email_verification_indexes_unique_hash_nulls_and_utc_round_trip()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var createdAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            var expiresAt = createdAt.AddMinutes(30);
            int userId;
            await using (var db = P11Db.Open(path))
            {
                var user = P11Db.NewUser("a@example.test");
                db.Users.Add(user);
                await db.SaveChangesAsync();
                userId = user.Id;
                db.EmailVerifications.Add(new EmailVerification
                {
                    UserId = userId, TokenHash = new string('a', 64), CreatedAt = createdAt, ExpiresAt = expiresAt
                });
                await db.SaveChangesAsync();
            }

            await using (var db = P11Db.Open(path))
            {
                // Index theo thiết kế: TokenHash unique, UserId và ExpiresAt có index.
                var indexes = await P11Db.IndexesAsync(db, "EmailVerifications");
                Assert.Contains(indexes, i => i.Columns == "TokenHash" && i.Unique);
                Assert.Contains(indexes, i => i.Columns == "UserId");
                Assert.Contains(indexes, i => i.Columns == "ExpiresAt");

                var row = await db.EmailVerifications.AsNoTracking().SingleAsync();
                Assert.Null(row.UsedAt);
                Assert.Null(row.RevokedAt);
                Assert.Equal(DateTimeKind.Utc, row.CreatedAt.Kind);
                Assert.Equal(DateTimeKind.Utc, row.ExpiresAt.Kind);
                Assert.Equal(createdAt, row.CreatedAt);
                Assert.Equal(expiresAt, row.ExpiresAt);

                // Đánh dấu dùng: cột nullable nhận giá trị UTC rồi đọc lại đúng.
                var used = await db.EmailVerifications.SingleAsync();
                used.UsedAt = createdAt.AddMinutes(5);
                await db.SaveChangesAsync();
            }
            await using (var db = P11Db.Open(path))
            {
                var row = await db.EmailVerifications.AsNoTracking().SingleAsync();
                Assert.Equal(createdAt.AddMinutes(5), row.UsedAt);
                Assert.Equal(DateTimeKind.Utc, row.UsedAt!.Value.Kind);
                Assert.Null(row.RevokedAt);

                db.EmailVerifications.Add(new EmailVerification
                {
                    UserId = userId, TokenHash = new string('a', 64), CreatedAt = createdAt, ExpiresAt = expiresAt
                });
                var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
                Assert.Equal(2067, ((SqliteException)duplicate.InnerException!).SqliteExtendedErrorCode);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }
}
