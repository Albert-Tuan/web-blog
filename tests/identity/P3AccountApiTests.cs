using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WebBlog.Api.Data;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Modules.Identity.Models;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// P3: login / admin-login / me / hồ sơ (Version optimistic concurrency) / đổi mật khẩu thu hồi mọi phiên.
/// </summary>
public sealed class P3AccountApiTests
{
    private sealed class ThrowingMailSender : IMailSender
    {
        public int Calls { get; private set; }
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct)
        {
            Calls++;
            throw new MailUnavailableException();
        }
        public Task SendPasswordChangedAsync(string email, CancellationToken ct) => Task.CompletedTask;
    }

    private static string? Code(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().Result);
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<int> CreateConfirmedAsync(P11Host host, string email, int roleId = 1,
        string displayName = "Người Dùng", string? password = null)
    {
        await using var db = await host.OpenDbAsync();
        var user = P11Db.NewUser(email, roleId, displayName);
        user.EmailConfirmed = true;
        user.PasswordHash = new PasswordHasher<WebBlog.Api.Models.AppUser>()
            .HashPassword(user, password ?? P11Host.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task Login_requires_confirmation_and_expanded_current_user_contract()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p3-login-{Guid.NewGuid():N}@example.test";
        await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Tên Thật", password = P11Host.Password });

        var unconfirmed = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        Assert.Equal("email_unconfirmed", Code(unconfirmed));
        Assert.DoesNotContain("WebBlog.Auth=", unconfirmed.Headers.TryGetValues("Set-Cookie", out var c) ? string.Join(";", c) : "");

        var wrong = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = "sai-mật-khẩu-dài" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("invalid_credentials", Code(wrong));

        var token = host.Mail.Verifications.Single(m => m.Email == email).Url.Split("#token=", 2)[1];
        await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token });

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        host.AssertSessionCookie(login);
        using var body = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Equal(["createdAt", "displayName", "email", "emailConfirmed", "hasPassword", "id", "role"],
            root.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(email, root.GetProperty("email").GetString());
        Assert.Equal("Tên Thật", root.GetProperty("displayName").GetString());
        Assert.Equal("User", root.GetProperty("role").GetString());
        Assert.True(root.GetProperty("emailConfirmed").GetBoolean());
        Assert.True(root.GetProperty("hasPassword").GetBoolean());

        var me = await host.Client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("Tên Thật", me.GetProperty("displayName").GetString());
        Assert.Equal("User", me.GetProperty("role").GetString());
        Assert.True(me.GetProperty("emailConfirmed").GetBoolean());
        Assert.True(me.GetProperty("hasPassword").GetBoolean());
    }

    [Fact]
    public async Task Admin_login_requires_admin_role_after_confirmation()
    {
        await using var host = await new P11Host().StartAsync();
        var userEmail = $"p3-user-{Guid.NewGuid():N}@example.test";
        var adminEmail = $"p3-admin-{Guid.NewGuid():N}@example.test";
        await CreateConfirmedAsync(host, userEmail);
        await CreateConfirmedAsync(host, adminEmail, roleId: 2, displayName: "Quản Trị Viên");

        // User thường: 403 admin_required (đúng mật khẩu, đã xác minh, nhưng không phải Admin).
        var denied = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = userEmail, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("admin_required", Code(denied));

        // Sai mật khẩu: 401 invalid_credentials.
        var wrong = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = adminEmail, password = "sai-mật-khẩu-dài" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("invalid_credentials", Code(wrong));

        // Admin chưa xác minh: 403 email_unconfirmed.
        var unconfirmedEmail = $"p3-unconf-{Guid.NewGuid():N}@example.test";
        await using (var db = await host.OpenDbAsync())
        {
            var u = P11Db.NewUser(unconfirmedEmail, 2, "Admin Chưa Xác Nhận");
            u.PasswordHash = new PasswordHasher<WebBlog.Api.Models.AppUser>().HashPassword(u, P11Host.Password);
            db.Users.Add(u);
            await db.SaveChangesAsync();
        }
        var unconfirmed = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = unconfirmedEmail, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Forbidden, unconfirmed.StatusCode);
        Assert.Equal("email_unconfirmed", Code(unconfirmed));

        var ok = await host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
            new { email = adminEmail, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        using var body = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        Assert.Equal("Admin", body.RootElement.GetProperty("role").GetString());
        Assert.True(body.RootElement.GetProperty("emailConfirmed").GetBoolean());
    }

    [Fact]
    public async Task Profile_get_and_update_use_version_optimistic_concurrency()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p3-profile-{Guid.NewGuid():N}@example.test";
        await CreateConfirmedAsync(host, email, displayName: "Tên Cũ");
        Assert.Equal(HttpStatusCode.OK, (await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email, password = P11Host.Password })).StatusCode);

        var profile = await host.Client.GetFromJsonAsync<JsonElement>("/api/me/profile");
        Assert.Equal("Tên Cũ", profile.GetProperty("displayName").GetString());
        var version = profile.GetProperty("version").GetInt32();
        Assert.Equal(1, version);
        Assert.Equal(email, profile.GetProperty("email").GetString());

        var update = await host.SendAsync(HttpMethod.Put, "/api/me/profile", new
        {
            displayName = "Tên Mới", birthYear = 1998, address = "123 Đường Lê Lợi",
            phoneNumber = "+84901234567", version
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var body = JsonDocument.Parse(await update.Content.ReadAsStringAsync());
        Assert.Equal("Tên Mới", body.RootElement.GetProperty("displayName").GetString());
        Assert.Equal(1998, body.RootElement.GetProperty("birthYear").GetInt32());
        Assert.Equal("123 Đường Lê Lợi", body.RootElement.GetProperty("address").GetString());
        Assert.Equal("+84901234567", body.RootElement.GetProperty("phoneNumber").GetString());
        Assert.Equal(version + 1, body.RootElement.GetProperty("version").GetInt32());

        // Cũng version cũ → 409 stale_version, không ghi đè.
        var stale = await host.SendAsync(HttpMethod.Put, "/api/me/profile", new
        {
            displayName = "Ghi Đè Sai", birthYear = 2001, address = (string?)null,
            phoneNumber = (string?)null, version
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("stale_version", Code(stale));

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal("Tên Mới", user.DisplayName);
        Assert.Equal(1998, user.BirthYear);
        Assert.Equal(version + 1, user.Version);
        Assert.Equal(WebBlog.Api.Shared.SearchKey.From($"Tên Mới {email}"), user.SearchText);

        // Dữ liệu không hợp lệ bị 400.
        var invalid = await host.SendAsync(HttpMethod.Put, "/api/me/profile", new
        {
            displayName = "Tên Hợp Lệ", birthYear = 1800, address = (string?)null,
            phoneNumber = (string?)null, version = user.Version
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Change_password_requires_current_revokes_all_sessions_and_clears_cookie()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p3-pwd-{Guid.NewGuid():N}@example.test";
        await CreateConfirmedAsync(host, email);
        var loginA = await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, loginA.StatusCode);
        using var clientB = host.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email, password = P11Host.Password }, clientB)).StatusCode);

        var newPassword = "Mật khẩu mới cực kỳ an toàn 2026!";
        var wrongCurrent = await host.SendAsync(HttpMethod.Put, "/api/me/password",
            new { currentPassword = "sai-mật-khẩu-hiện-tại", newPassword });
        Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);
        Assert.Equal("invalid_current_password", Code(wrongCurrent));

        var shortNew = await host.SendAsync(HttpMethod.Put, "/api/me/password",
            new { currentPassword = P11Host.Password, newPassword = "ngắn" });
        Assert.Equal(HttpStatusCode.BadRequest, shortNew.StatusCode);

        var change = await host.SendAsync(HttpMethod.Put, "/api/me/password",
            new { currentPassword = P11Host.Password, newPassword });
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Contains("WebBlog.Auth=", string.Join(";", change.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [])
            .Split(',').Select(s => s.Trim()).First(s => s.StartsWith("WebBlog.Auth=", StringComparison.Ordinal)));
        Assert.Contains("expires=Thu, 01 Jan 1970", string.Join(";", change.Headers.TryGetValues("Set-Cookie", out var c2) ? c2 : []), StringComparison.OrdinalIgnoreCase);

        // Cả hai thiết bị mất phiên ngay.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await clientB.GetAsync("/api/auth/me")).StatusCode);
        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
        var hasher = new PasswordHasher<WebBlog.Api.Models.AppUser>();
        Assert.Equal(PasswordVerificationResult.Success,
            hasher.VerifyHashedPassword(user, user.PasswordHash!, newPassword));

        // Mật khẩu cũ bị từ chối, mật khẩu mới đăng nhập được.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = newPassword })).StatusCode);
    }

    private static async Task<(BlogDbContext Db, IServiceProvider Provider, P11Host.FakeMailSender Mail, string Database)> CreateBootstrapFixtureAsync(
        string email, string password, IMailSender? mail = null, string? displayName = null)
    {
        var database = Path.Combine(Path.GetTempPath(), $"p3-bootstrap-{Guid.NewGuid():N}.db");
        using (var connection = new SqliteConnection($"Data Source={database};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA foreign_keys=ON";
            cmd.ExecuteNonQuery();
        }
        var db = new BlogDbContext(new DbContextOptionsBuilder<BlogDbContext>()
            .UseSqlite($"Data Source={database};Pooling=False;Foreign Keys=True").Options);
        await db.Database.EnsureCreatedAsync();
        var fake = new P11Host.FakeMailSender();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["BootstrapAdmin:Email"] = email,
            ["BootstrapAdmin:Password"] = password,
            ["BootstrapAdmin:DisplayName"] = displayName ?? "Quản Trị Viên CLI",
            ["IdentityMail:PublicOrigin"] = "http://localhost:5173",
        }).Build());
        services.AddSingleton<IMailSender>(mail ?? fake);
        services.AddSingleton(db);
        services.AddSingleton(new WriteTransactionOptions());
        services.AddScoped<WriteTransaction>();
        services.AddScoped<IPasswordHasher<WebBlog.Api.Models.AppUser>, PasswordHasher<WebBlog.Api.Models.AppUser>>();
        services.AddScoped<EmailVerificationService>();
        return (db, services.BuildServiceProvider(), fake, database);
    }

    [Fact]
    public async Task Bootstrap_admin_service_is_idempotent_and_sends_verification_to_configured_email()
    {
        var adminEmail = $"cli-admin-{Guid.NewGuid():N}@example.test";
        var password = "Mật khẩu Admin cực mạnh 2026!";
        var (db, provider, mail, database) = await CreateBootstrapFixtureAsync(adminEmail, password);
        try
        {
            await BootstrapAdmin.RunAsync(provider, CancellationToken.None);

            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == adminEmail.ToUpperInvariant());
            Assert.Equal(2, user.RoleId);
            Assert.True(user.IsActive);
            Assert.False(user.EmailConfirmed);
            Assert.NotNull(user.PasswordHash);
            var sent = Assert.Single(mail.Verifications);
            Assert.Equal(adminEmail, sent.Email);
            var token = sent.Url.Split("#token=", 2)[1];
            var verifier = provider.GetRequiredService<EmailVerificationService>();
            Assert.True(await verifier.VerifyAsync(token, CancellationToken.None));

            // Chạy lại: không ghi đè mật khẩu, không tạo user/token mới, không gửi thêm thư.
            var oldHash = user.PasswordHash;
            var confirmed = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == adminEmail.ToUpperInvariant());
            var oldVersion = confirmed.Version;
            await BootstrapAdmin.RunAsync(provider, CancellationToken.None);
            Assert.Single(db.Users, u => u.NormalizedEmail == adminEmail.ToUpperInvariant());
            Assert.Single(mail.Verifications);
            var after = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == adminEmail.ToUpperInvariant());
            Assert.Equal(oldHash, after.PasswordHash);
            Assert.Equal(oldVersion, after.Version);
        }
        finally { await db.DisposeAsync(); File.Delete(database); }
    }

    [Fact]
    public async Task Bootstrap_admin_rejects_missing_or_invalid_configuration()
    {
        var email = $"cfg-{Guid.NewGuid():N}@example.test";
        var (db, provider, _, database) = await CreateBootstrapFixtureAsync("", "");
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.RunAsync(provider, CancellationToken.None));
            Assert.Empty(db.Users);

            var (db2, provider2, _, database2) = await CreateBootstrapFixtureAsync(email, "short");
            try
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.RunAsync(provider2, CancellationToken.None));
                Assert.Empty(db2.Users);
            }
            finally { await db2.DisposeAsync(); File.Delete(database2); }
        }
        finally { await db.DisposeAsync(); File.Delete(database); }
    }

    [Fact]
    public async Task Bootstrap_admin_never_elevates_existing_user_nor_unlocks_nor_overwrites_password()
    {
        var email = $"existing-{Guid.NewGuid():N}@example.test";
        var (db, provider, mail, database) = await CreateBootstrapFixtureAsync(email, "Mật khẩu Admin cực mạnh 2026!");
        try
        {
            var user = P11Db.NewUser(email, Role.UserId);
            user.EmailConfirmed = false;
            db.Users.Add(user);
            await db.SaveChangesAsync();
            var hash = user.PasswordHash;

            await BootstrapAdmin.RunAsync(provider, CancellationToken.None);
            var after = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(Role.UserId, after.RoleId);
            Assert.Equal(hash, after.PasswordHash);
            Assert.False(after.EmailConfirmed);
            Assert.Empty(mail.Verifications);

            // Admin đã xác nhận: vẫn không đổi trạng thái hay gửi mail.
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(set => set.SetProperty(u => u.EmailConfirmed, true));
            await BootstrapAdmin.RunAsync(provider, CancellationToken.None);
            Assert.Empty(mail.Verifications);
            Assert.True((await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).EmailConfirmed);

            // Admin bị khóa / xóa mềm: không tự mở khóa, không tự xóa DeletedAt.
            var lockedAt = DateTime.UtcNow;
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(set => set
                .SetProperty(u => u.IsActive, false)
                .SetProperty(u => u.DeletedAt, lockedAt));
            await BootstrapAdmin.RunAsync(provider, CancellationToken.None);
            var locked = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
            Assert.False(locked.IsActive);
            Assert.NotNull(locked.DeletedAt);
            Assert.Empty(mail.Verifications);
        }
        finally { await db.DisposeAsync(); File.Delete(database); }
    }

    [Fact]
    public async Task Bootstrap_admin_mail_failure_then_recovery_allows_resend_without_duplicate_admin()
    {
        var email = $"mail-fail-{Guid.NewGuid():N}@example.test";
        var password = "Mật khẩu Admin cực mạnh 2026!";
        var failing = new ThrowingMailSender();
        var (db, provider, _, database) = await CreateBootstrapFixtureAsync(email, password, failing);
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => BootstrapAdmin.RunAsync(provider, CancellationToken.None));
            Assert.Equal(1, failing.Calls);
            var admin = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(2, admin.RoleId);
            Assert.False(admin.EmailConfirmed);
            var token = await db.EmailVerifications.AsNoTracking().SingleAsync(v => v.UserId == admin.Id);
            Assert.Null(token.UsedAt);
            Assert.Null(token.RevokedAt);

            // Chạy lại lần hai: không tạo Admin thứ hai, không gửi thêm thư.
            await BootstrapAdmin.RunAsync(provider, CancellationToken.None);
            Assert.Equal(1, failing.Calls);
            Assert.Single(db.Users, u => u.NormalizedEmail == email.ToUpperInvariant());

            // Khôi phục mail qua resend sau cooldown.
            await db.EmailVerifications.ExecuteUpdateAsync(set => set.SetProperty(v => v.CreatedAt, DateTime.UtcNow.AddMinutes(-2)));
            var (_, _, mail2, database2) = await CreateBootstrapFixtureAsync(email, password);
            try
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddSingleton(TimeProvider.System);
                services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["IdentityMail:PublicOrigin"] = "http://localhost:5173",
                }).Build());
                services.AddSingleton<IMailSender>(mail2);
                services.AddSingleton(db);
                services.AddSingleton(new WriteTransactionOptions());
                services.AddScoped<WriteTransaction>();
                services.AddScoped<IPasswordHasher<WebBlog.Api.Models.AppUser>, PasswordHasher<WebBlog.Api.Models.AppUser>>();
                services.AddScoped<EmailVerificationService>();
                await using var recovered = services.BuildServiceProvider();
                var outcome = await recovered.GetRequiredService<EmailVerificationService>().ResendAsync(email, CancellationToken.None);
                Assert.Equal(EmailVerificationService.IssueResult.Issued, outcome);
                var sent = Assert.Single(mail2.Verifications);
                Assert.True(await recovered.GetRequiredService<EmailVerificationService>().VerifyAsync(sent.Url.Split("#token=", 2)[1], CancellationToken.None));
                Assert.True((await db.Users.AsNoTracking().SingleAsync(u => u.Id == admin.Id)).EmailConfirmed);
            }
            finally { File.Delete(database2); }
        }
        finally { await db.DisposeAsync(); File.Delete(database); }
    }
}
