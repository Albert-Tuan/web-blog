using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Models;

namespace Module.Tests;

/// <summary>
/// P1.6: CHECK constraint, schema inventory, UTC round-trip và role whitelist trên SQLite thật
/// (file tạm, EnsureCreated từ EF model). Không dùng EF InMemory.
/// </summary>
public sealed class P16SchemaTests
{
    private static readonly string T = "2026-12-21 00:00:00.0000000";

    // ---------- P16-01 inventory ----------

    [Fact]
    public async Task P16_01_EnsureCreated_builds_five_identity_tables_with_expected_columns()
    {
        await using var db = await OpenAsync();
        var tables = new[] { "Roles", "Users", "AuthSessions", "ExternalLogins", "EmailVerifications" };
        var totalColumns = 0;
        foreach (var table in tables)
        {
            var columns = await P11Db.ColumnsAsync(db, table);
            Assert.NotEmpty(columns);
            totalColumns += columns.Count;
        }
        Assert.Equal(35, totalColumns); // Spec: 5 bảng, 35 cột.

        // 21 CHECK trong SQLite thực tế (đếm từ DDL).
        var checks = 0;
        foreach (var table in tables)
        {
            checks += CountCheckConstraints(await TableSqlAsync(db, table));
        }
        Assert.Equal(21, checks);
    }

    // ---------- P16-02 Roles ----------

    [Theory]
    [InlineData("INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (10,'', 'x',1)", "CK_Roles_Code_Length")]
    [InlineData("INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (11,'ABCDEFGHIJKLMNOPQRSTU', 'x',1)", "CK_Roles_Code_Length")]
    [InlineData("INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (12,'X', printf('%.201c','d'),1)", "CK_Roles_Description_Length")]
    [InlineData("INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (14,'X', 'x',2)", "CK_Roles_IsSystem_Bool")]
    [InlineData("INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (15,'X', 'x',NULL)", "NOT NULL")]
    public async Task P16_02_roles_check_rejects_invalid_rows_with_the_expected_constraint(string sql, string expected)
    {
        await using var db = await OpenAsync();
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task P16_02_roles_description_boundary_is_accepted_at_200_and_rejected_at_201()
    {
        await using var db = await OpenAsync();
        // Description nullable? Không: NOT NULL. Biên trên 200 hợp lệ.
        await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (30,'R30',printf('%.200c','d'),0)");
        // 201 ký tự bị CHECK từ chối đúng tên constraint.
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (31,'R31',printf('%.201c','d'),0)"));
        Assert.Contains("CK_Roles_Description_Length", error.Message);
    }

    [Fact]
    public async Task P16_02_roles_seed_unique_code_and_valid_description_pass()
    {
        await using var db = await OpenAsync();
        var roles = await db.Roles.OrderBy(r => r.Id).ToListAsync();
        Assert.Equal([(1, "User"), (2, "Admin")], roles.Select(r => (r.Id, r.Code)));
        Assert.All(roles, r => Assert.True(r.IsSystem));

        var duplicate = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Roles(Id,Code,Description,IsSystem) VALUES (20,'User','x',1)"));
        Assert.Contains("UNIQUE", duplicate.Message);
    }

    // ---------- P16-03 Users text columns ----------

    [Theory]
    [InlineData("UPDATE Users SET Email='' WHERE Id=1", "CK_Users_Email_Length")]
    [InlineData("UPDATE Users SET Email=printf('%.255c','a') WHERE Id=1", "CK_Users_Email_Length")]
    [InlineData("UPDATE Users SET NormalizedEmail='' WHERE Id=1", "CK_Users_NormalizedEmail_Length")]
    [InlineData("UPDATE Users SET DisplayName='A' WHERE Id=1", "CK_Users_DisplayName_Length")]
    [InlineData("UPDATE Users SET DisplayName=printf('%.81c','a') WHERE Id=1", "CK_Users_DisplayName_Length")]
    [InlineData("UPDATE Users SET BirthYear=1899 WHERE Id=1", "CK_Users_BirthYear_Range")]
    [InlineData("UPDATE Users SET Address=printf('%.256c','a') WHERE Id=1", "CK_Users_Address_Length")]
    [InlineData("UPDATE Users SET PhoneNumber=printf('%.21c','1') WHERE Id=1", "CK_Users_PhoneNumber_Length")]
    public async Task P16_03_users_text_checks_reject_invalid_values(string sql, string expected)
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task P16_03_users_optional_columns_accept_null_and_boundaries()
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        // NULL ở cột optional hợp lệ; biên đúng (254/80/1900/255/20) hợp lệ.
        await db.Database.ExecuteSqlRawAsync(
            "UPDATE Users SET BirthYear=1900, Address=NULL, PhoneNumber=NULL WHERE Id=1");
        await db.Database.ExecuteSqlAsync(
            $"UPDATE Users SET Email={new string('a', 249) + "@x.io"}, NormalizedEmail=printf('%.254c','A'), DisplayName=printf('%.80c','D'), Address=printf('%.255c','a'), PhoneNumber=printf('%.20c','1') WHERE Id=1");
    }

    // ---------- P16-04 booleans, version, timestamps ----------

    [Theory]
    [InlineData("UPDATE Users SET IsActive=2 WHERE Id=1", "CK_Users_IsActive_Bool")]
    [InlineData("UPDATE Users SET EmailConfirmed=2 WHERE Id=1", "CK_Users_EmailConfirmed_Bool")]
    [InlineData("UPDATE Users SET Version=0 WHERE Id=1", "CK_Users_Version_Positive")]
    [InlineData("UPDATE Users SET Version=1.5 WHERE Id=1", "CK_Users_Version_Positive")]
    [InlineData("UPDATE Users SET UpdatedAt='2020-01-01 00:00:00' WHERE Id=1", "CK_Users_UpdatedAt_After_CreatedAt")]
    public async Task P16_04_users_state_checks_reject_invalid_values(string sql, string expected)
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task P16_04_users_updated_at_equal_to_created_at_is_allowed()
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        await db.Database.ExecuteSqlRawAsync("UPDATE Users SET UpdatedAt = CreatedAt WHERE Id=1");
    }

    // ---------- P16-05 AuthSessions ----------

    [Theory]
    [InlineData("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES ('',1,'2027-01-01 00:00:00')", "CK_AuthSessions_Id_Length")]
    [InlineData("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES ('012345678901234567890123456789012',1,'2027-01-01 00:00:00')", "CK_AuthSessions_Id_Length")]
    public async Task P16_05_auth_sessions_id_check_rejects_invalid_values(string sql, string expected)
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task P16_05_auth_sessions_pk_fk_indexes_and_cascade()
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES ('s1',1,'2027-01-01 00:00:00')");

        var pk = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES ('s1',1,'2027-01-01 00:00:00')"));
        Assert.Contains("UNIQUE", pk.Message);

        var fk = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("INSERT INTO AuthSessions(Id,UserId,ExpiresAt) VALUES ('s2',999,'2027-01-01 00:00:00')"));
        Assert.Contains("FOREIGN KEY", fk.Message);

        var indexes = (await P11Db.QueryAsync(db, "PRAGMA index_list('AuthSessions')")).Select(r => r[1]).ToList();
        Assert.Contains(indexes, i => i.Contains("UserId"));
        Assert.Contains(indexes, i => i.Contains("ExpiresAt"));
        Assert.Equal(("Users", "CASCADE"), (await P11Db.ForeignKeysAsync(db, "AuthSessions")).Single());

        await db.Database.ExecuteSqlRawAsync("DELETE FROM Users WHERE Id=1");
        Assert.Empty(await P11Db.QueryAsync(db, "SELECT Id FROM AuthSessions"));
    }

    // ---------- P16-06 ExternalLogins ----------

    [Theory]
    [InlineData("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES (1,'','s','2026-12-21 00:00:00')", "CK_ExternalLogins_Provider_Length")]
    [InlineData("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES (1,'Google','','2026-12-21 00:00:00')", "CK_ExternalLogins_Subject_Length")]
    public async Task P16_06_external_logins_checks_reject_invalid_values(string sql, string expected)
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task P16_06_external_logins_uniques_fk_and_delete_behavior()
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES (1,'Google','sub-1','2026-12-21 00:00:00')");

        var sameSubject = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES (1,'Google','sub-1','2026-12-21 00:00:00')"));
        Assert.Contains("UNIQUE", sameSubject.Message);

        var sameProvider = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES (1,'Google','sub-2','2026-12-21 00:00:00')"));
        Assert.Contains("UNIQUE", sameProvider.Message);

        var fk = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("INSERT INTO ExternalLogins(UserId,Provider,Subject,CreatedAt) VALUES (999,'GitHub','sub-3','2026-12-21 00:00:00')"));
        Assert.Contains("FOREIGN KEY", fk.Message);

        Assert.Equal(("Users", "CASCADE"), (await P11Db.ForeignKeysAsync(db, "ExternalLogins")).Single());
        await db.Database.ExecuteSqlRawAsync("DELETE FROM Users WHERE Id=1");
        Assert.Empty(await P11Db.QueryAsync(db, "SELECT Id FROM ExternalLogins"));
    }

    // ---------- P16-07 / P16-08 EmailVerifications ----------

    [Theory]
    [InlineData("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt) VALUES (1,'','2026-12-21 00:00:00','2026-12-21 00:30:00')", "CK_EmailVerifications_TokenHash_Length")]
    [InlineData("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt) VALUES (1,'h','2026-12-21 00:00:00','2026-12-21 00:00:00')", "CK_EmailVerifications_ExpiresAt_After_CreatedAt")]
    [InlineData("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,UsedAt) VALUES (1,'h','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-20 00:00:00')", "CK_EmailVerifications_UsedAt_Range")]
    [InlineData("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,UsedAt) VALUES (1,'h','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-21 00:30:00')", "CK_EmailVerifications_UsedAt_Range")]
    [InlineData("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,RevokedAt) VALUES (1,'h','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-20 00:00:00')", "CK_EmailVerifications_RevokedAt_Range")]
    [InlineData("INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,UsedAt,RevokedAt) VALUES (1,'h','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-21 00:10:00','2026-12-21 00:10:00')", "CK_EmailVerifications_UsedAt_RevokedAt_MutuallyExclusive")]
    public async Task P16_07_email_verifications_checks_reject_invalid_values(string sql, string expected)
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Contains(expected, error.Message);
    }

    [Fact]
    public async Task P16_07_email_verifications_boundaries_and_nullable_states_are_valid()
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        // UsedAt đúng CreatedAt và đúng ExpiresAt - 1 tick; RevokedAt đúng CreatedAt; cả hai NULL.
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,UsedAt) VALUES (1,'u','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-21 00:00:00')");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,UsedAt) VALUES (1,'u2','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-21 00:29:59.9999999')");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt,RevokedAt) VALUES (1,'r','2026-12-21 00:00:00','2026-12-21 00:30:00','2026-12-21 00:00:00')");
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO EmailVerifications(UserId,TokenHash,CreatedAt,ExpiresAt) VALUES (1,'n','2026-12-21 00:00:00','2026-12-21 00:30:00')");
        // UsedAt và RevokedAt cùng NULL: hợp lệ với CK-V05 (MutuallyExclusive).
        var bothNull = (await P11Db.QueryAsync(db,
            "SELECT count(*) FROM EmailVerifications WHERE UsedAt IS NULL AND RevokedAt IS NULL"))[0][0];
        Assert.Equal("1", bothNull);
    }

    // ---------- P16-09 role whitelist ----------

    [Theory]
    [InlineData("User", true, "User")]
    [InlineData("Admin", true, "Admin")]
    [InlineData("Admin", false, null)]
    [InlineData("User", false, "User")]
    [InlineData("Moderator", true, null)]
    [InlineData("Premium", true, null)]
    [InlineData("admin", true, null)]
    [InlineData("ADMIN", true, null)]
    [InlineData("", true, null)]
    [InlineData(null, true, null)]
    public void P16_09_resolved_role_whitelists_only_user_and_admin(string? roleCode, bool confirmed, string? expected)
    {
        Assert.Equal(expected, SessionValidator.ResolvedRole(roleCode, confirmed));
    }

    [Fact]
    public async Task P16_09_moderator_in_fixture_gets_no_role_claim_or_admin_access()
    {
        await using var fx = await new P15Fixture().StartAsync();
        await fx.ExecuteSqlAsync("INSERT INTO Roles (Id, Code, Description, IsSystem) VALUES (3, 'Moderator', 'Lạ', 0)");
        var user = await fx.AddUserAsync("mod@example.test", roleId: 3, confirmed: true);
        var session = await fx.AddSessionAsync(user);

        await using var scope = fx.OperationScope();
        var validator = new SessionValidator(scope.ServiceProvider.GetRequiredService<BlogDbContext>(), fx.Time);
        var identity = await validator.ValidateAsync(session, user.ToString(), CancellationToken.None);
        Assert.NotNull(identity);
        Assert.Null(identity!.RoleCode);
        Assert.DoesNotContain(SessionValidator.BuildPrincipal(identity).FindAll(ClaimTypes.Role), c => c.Value == "Admin");
    }

    // ---------- P16-10 UTC round-trip ----------

    [Fact]
    public async Task P16_10_identity_timestamps_round_trip_as_utc()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            var now = new DateTime(2026, 12, 21, 23, 59, 58, 123, DateTimeKind.Utc).AddTicks(4567);
            await using (var db = P11Db.Open(path))
            {
                var user = P11Db.NewUser("utc@example.test", displayName: "UTC User");
                user.CreatedAt = now;
                user.UpdatedAt = now;
                db.Users.Add(user);
                await db.SaveChangesAsync();
                db.EmailVerifications.Add(new EmailVerification
                {
                    UserId = user.Id, TokenHash = new string('h', 64), CreatedAt = now,
                    ExpiresAt = now.AddHours(1), UsedAt = now.AddMinutes(1), RevokedAt = null
                });
                await db.SaveChangesAsync();
            }
            await using (var db = P11Db.Open(path))
            {
                var user = await db.Users.SingleAsync();
                Assert.Equal(DateTimeKind.Utc, user.CreatedAt.Kind);
                Assert.Equal(now, user.CreatedAt);
                Assert.Equal(DateTimeKind.Utc, user.UpdatedAt.Kind);
                Assert.Null(user.DeletedAt);

                var token = await db.EmailVerifications.SingleAsync();
                Assert.Equal(DateTimeKind.Utc, token.CreatedAt.Kind);
                Assert.Equal(DateTimeKind.Utc, token.ExpiresAt.Kind);
                Assert.Equal(DateTimeKind.Utc, token.UsedAt!.Value.Kind);
                Assert.Equal(now.AddHours(1), token.ExpiresAt);
                Assert.Equal(now.AddMinutes(1), token.UsedAt);
                Assert.Null(token.RevokedAt);
            }
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    [Fact]
    public async Task P16_10_sqlite_stores_timestamps_in_the_same_sortable_format()
    {
        await using var db = await OpenAsync();
        await SeedUserAsync(db);
        var stored = (await P11Db.QueryAsync(db, "SELECT CreatedAt, UpdatedAt, typeof(CreatedAt), typeof(UpdatedAt) FROM Users"))[0];
        Assert.Equal("text", stored[2]);
        Assert.Equal("text", stored[3]);
        Assert.Equal(stored[0], stored[1]);
        // Format ISO sortable: so sánh chuỗi trùng so sánh thời gian.
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{7}$", stored[0]);
    }

    // ---------- P16-11 uniques, indexes, FKs, defaults ----------

    [Fact]
    public async Task P16_11_uniques_indexes_foreign_keys_and_defaults_match_contract()
    {
        await using var db = await OpenAsync();
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO Users(Id,Email,NormalizedEmail,DisplayName,SearchText,CreatedAt,UpdatedAt,EmailConfirmed) VALUES (50,'a@x.io','A@X.IO','An','AN', {T}, {T}, 0)");

        var defaults = (await P11Db.QueryAsync(db, "SELECT RoleId,IsActive,EmailConfirmed,Version,PasswordHash IS NULL FROM Users WHERE Id=50"))[0];
        Assert.Equal(["1", "1", "0", "1", "1"], defaults);

        var duplicate = await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO Users(Id,Email,NormalizedEmail,DisplayName,SearchText,CreatedAt,UpdatedAt,EmailConfirmed) VALUES (51,'b@x.io','A@X.IO','An','AN', {T}, {T}, 0)"));
        Assert.Contains("UNIQUE", duplicate.Message);

        var roleFk = await Assert.ThrowsAsync<SqliteException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE Users SET RoleId=42 WHERE Id=50"));
        Assert.Contains("FOREIGN KEY", roleFk.Message);
        Assert.Equal(("Roles", "RESTRICT"), (await P11Db.ForeignKeysAsync(db, "Users")).Single());

        var roleIndexes = (await P11Db.QueryAsync(db, "PRAGMA index_list('Users')")).Select(r => r[1]).ToList();
        Assert.Contains(roleIndexes, i => i.Contains("NormalizedEmail"));
        Assert.Contains(roleIndexes, i => i.Contains("RoleId"));
    }

    // ---------- P16-12 backfill regression ----------

    [Fact]
    public async Task P16_12_backfill_is_idempotent_and_never_touches_version_or_updated_at()
    {
        var path = P11Db.NewPath();
        try
        {
            await P11Db.CreateSchemaAsync(path);
            await using (var db = P11Db.Open(path))
            {
                var user = P11Db.NewUser("old@example.test", displayName: "Cũ");
                user.SearchText = "SAI";
                user.Version = 7;
                user.CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                user.UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                db.Users.Add(user);
                await db.SaveChangesAsync();
            }
            int first, second;
            await using (var db = P11Db.Open(path)) first = (await IdentityBackfill.RunAsync(db, CancellationToken.None)).Updated;
            await using (var db = P11Db.Open(path))
            {
                second = (await IdentityBackfill.RunAsync(db, CancellationToken.None)).Updated;
                var user = await db.Users.SingleAsync();
                Assert.Equal(WebBlog.Api.Shared.SearchKey.From("Cũ old@example.test"), user.SearchText);
                Assert.Equal(7, user.Version);
                Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), user.UpdatedAt);
            }
            Assert.Equal(1, first);
            Assert.Equal(0, second);
        }
        finally
        {
            P11Db.Delete(path);
        }
    }

    // ---------- P16-14 EnsureCreated vs migration ----------

    [Fact]
    public async Task P16_14_EnsureCreated_has_user_checks_while_historical_F0_migration_requires_password_without_checks()
    {
        await using var db = await OpenAsync(); // EnsureCreated từ model: có CHECK.
        var ensureCreatedChecks = CountCheckConstraints(await TableSqlAsync(db, "Users"));
        Assert.Equal(10, ensureCreatedChecks);

        // Chỉ đọc mã migration F0 lịch sử. Không chạy EF migrate hay kiểm snapshot hiện hành.
        var migration = await File.ReadAllTextAsync(Path.Combine(RepoRoot(), "backend/WebBlog.Api/Migrations/20261103063046_AddUsersSessionsAndPostOwnership.cs"));
        Assert.DoesNotContain("CHECK", migration);
        Assert.Contains("PasswordHash = table.Column<string>(type: \"TEXT\", nullable: false)", migration);
    }

    // ---------- helpers ----------

    private static async Task<BlogDbContext> OpenAsync()
    {
        var path = P11Db.NewPath();
        await P11Db.CreateSchemaAsync(path);
        var db = P11Db.Open(path);
        db.Database.GetDbConnection().StateChange += (connection, args) =>
        {
            if (args.CurrentState == System.Data.ConnectionState.Closed) P11Db.Delete(path);
        };
        await db.Database.OpenConnectionAsync();
        return db;
    }

    private static async Task SeedUserAsync(BlogDbContext db) =>
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO Users(Id,Email,NormalizedEmail,DisplayName,SearchText,CreatedAt,UpdatedAt,EmailConfirmed) VALUES (1,'seed@example.test','SEED@EXAMPLE.TEST','Seed','SEED', {T}, {T}, 0)");

    private static async Task<string> TableSqlAsync(BlogDbContext db, string table) =>
        (await P11Db.QueryAsync(db, $"SELECT sql FROM sqlite_master WHERE type='table' AND name='{table}'"))[0][0];

    /// <summary>Đếm CHECK trong DDL; EF phát <c>CHECK (…)</c> nên dùng ranh giới từ, không đòi dấu ngoặc liền.</summary>
    private static int CountCheckConstraints(string ddl) =>
        System.Text.RegularExpressions.Regex.Matches(ddl, @"\bCHECK\s*\(").Count;

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "backend"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
