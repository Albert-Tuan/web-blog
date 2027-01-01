using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// Regression cho BUG-10/11/12/14: tạo Admin phải persist đúng một EmailVerification
/// trong cùng transaction với User, mail chỉ gửi sau commit, outcome có tên rõ ràng,
/// TimeProvider được inject, và password reset báo đúng trạng thái committed khi mail lỗi.
/// </summary>
public class AdminWritesRegressionTests
{
    private sealed class ControlledTime(DateTime start) : TimeProvider
    {
        public DateTime Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public P11Host Host { get; } = new();
        public ControlledTime Clock { get; }
        public HttpClient Admin { get; set; } = null!;

        public Fixture(ControlledTime? clock = null, bool failPasswordMail = false, bool failVerificationMail = false) { Clock = clock ?? new ControlledTime(DateTime.UtcNow.AddMinutes(-1));
            this.failPasswordMail = failPasswordMail;
            this.FailVerificationMail = failVerificationMail;
        }
        private readonly bool failPasswordMail;
        public bool FailVerificationMail;

        public async Task<Fixture> StartAsync()
        {
            Host.FailMail = this.FailVerificationMail;
            Host.ConfigureHost = builder => builder.ConfigureServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(TimeProvider)).ToList()) services.Remove(d);
                services.AddSingleton<TimeProvider>(Clock);
                foreach (var d in services.Where(d => d.ServiceType == typeof(IMailSender)).ToList()) services.Remove(d);
                services.AddSingleton<IMailSender>(new HybridMail(Host.Mail, this.failPasswordMail, () => this.FailVerificationMail));
            });
            Host.Settings["GoogleAuth__TestAuthority"] = "http://127.0.0.1:1";
            await Host.StartAsync();
            await using (var db = await Host.OpenDbAsync())
            {
                var now = Clock.GetUtcNow().UtcDateTime;
                var users = new[]
                {
                    ("chi@example.test", "Chi", 2, true, true, P11Host.Password),
                    ("dung@example.test", "Dũng", 2, true, true, P11Host.Password),
                    ("an@example.test", "An", 1, true, true, "not-the-hash"),
                };
                var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<WebBlog.Api.Models.AppUser>();
                foreach (var (email, name, role, active, confirmed, pass) in users)
                {
                    var user = new WebBlog.Api.Models.AppUser
                    {
                        Email = email, NormalizedEmail = email.ToUpperInvariant(), DisplayName = name,
                        SearchText = AccountNormalization.BuildSearchText(name, email),
                        RoleId = role, IsActive = active, EmailConfirmed = confirmed,
                        Version = 1, CreatedAt = now, UpdatedAt = now
                    };
                    if (pass == P11Host.Password) user.PasswordHash = hasher.HashPassword(user, pass);
                    db.Users.Add(user);
                }
                await db.SaveChangesAsync();
            }
            var login = await Host.SendAsync(HttpMethod.Post, "/api/auth/admin-login",
                new { email = "chi@example.test", password = P11Host.Password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            Admin = Host.Client;
            return this;
        }

        public async ValueTask DisposeAsync() => await Host.DisposeAsync();
    }

    private sealed class HybridMail(P11Host.FakeMailSender inner, bool failPasswordMail, Func<bool> failVerification) : IMailSender
    {
        public Task SendVerificationAsync(string email, string verificationUrl, CancellationToken ct)
        {
            if (failVerification()) throw new MailUnavailableException();
            return inner.SendVerificationAsync(email, verificationUrl, ct);
        }
        public Task SendPasswordChangedAsync(string email, CancellationToken ct)
        {
            if (failPasswordMail) throw new MailUnavailableException();
            return inner.SendPasswordChangedAsync(email, ct);
        }
    }

    private static string TokenFromUrl(string url) => url.Split("token=", 2)[1];

    [Fact]
    public async Task Create_admin_persists_verification_token_and_completes_full_lifecycle()
    {
        await using var fx = await new Fixture().StartAsync();
        var created = await fx.Host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Admin Mới", email = "newadmin@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var detail = await created.Content.ReadFromJsonAsync<WebBlog.Api.Contracts.AdminUserDetail>();
        Assert.Equal("Admin", detail!.Role);
        Assert.False(detail.EmailConfirmed);

        // Đọc bằng DbContext mới ngay sau transaction: BUG-10 trước sửa có 0 dòng ở đây.
        int userId;
        await using (var db = await fx.Host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.NormalizedEmail == "NEWADMIN@EXAMPLE.TEST");
            userId = user.Id;
            Assert.Equal(2, user.RoleId);
            Assert.False(user.EmailConfirmed);
            var tokens = await db.EmailVerifications.Where(v => v.UserId == userId).ToListAsync();
            Assert.Single(tokens);
            Assert.Null(tokens[0].UsedAt);
            Assert.Null(tokens[0].RevokedAt);
        }

        var mail = Assert.Single(fx.Host.Mail.Verifications, m => m.Email == "newadmin@example.test");
        var token = TokenFromUrl(mail.Url);
        await using (var db = await fx.Host.OpenDbAsync())
        {
            var row = await db.EmailVerifications.SingleAsync(v => v.UserId == userId);
            Assert.Equal(EmailVerificationService.Hash(token), row.TokenHash);
            Assert.NotEqual(token, row.TokenHash);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await fx.Host.SendAsync(HttpMethod.Post,
            "/api/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fx.Host.SendAsync(HttpMethod.Post,
            "/api/auth/verify-email", new { token })).StatusCode); // không replay

        var login = await fx.Host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "newadmin@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Create_admin_mail_failure_keeps_pending_verification_and_resend_recovers()
    {
        await using var fx = await new Fixture(failVerificationMail: true).StartAsync();
        var created = await fx.Host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Admin Chờ", email = "pending@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode); // commit thành công, mail lỗi không rollback
        Assert.Empty(fx.Host.Mail.Verifications);
        Assert.Equal("verification_mail_unavailable", created.Headers.TryGetValues("X-Notification-Warning", out var w) ? string.Join(",", w) : "");

        await using (var db = await fx.Host.OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(u => u.NormalizedEmail == "PENDING@EXAMPLE.TEST");
            Assert.False(user.EmailConfirmed);
            Assert.Single(await db.EmailVerifications.Where(v => v.UserId == user.Id && v.UsedAt == null && v.RevokedAt == null).ToListAsync());
        }

        // Sau 61 giây resend phát hành token mới và gửi thành công.
        fx.Clock.Now = fx.Clock.Now.AddSeconds(61);
        fx.FailVerificationMail = false;
        Assert.Equal(HttpStatusCode.Accepted, (await fx.Host.SendAsync(HttpMethod.Post,
            "/api/auth/resend-verification", new { email = "pending@example.test" })).StatusCode);
        var mail = Assert.Single(fx.Host.Mail.Verifications, m => m.Email == "pending@example.test");
        Assert.Equal(HttpStatusCode.NoContent, (await fx.Host.SendAsync(HttpMethod.Post,
            "/api/auth/verify-email", new { token = TokenFromUrl(mail.Url) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fx.Host.SendAsync(HttpMethod.Post, "/api/auth/login",
            new { email = "pending@example.test", password = P11Host.Password })).StatusCode);
    }

    [Fact]
    public async Task Create_admin_duplicate_email_does_not_elevate_existing_user()
    {
        await using var fx = await new Fixture().StartAsync();
        var duplicate = await fx.Host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Trùng", email = "an@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("duplicate_email", (await duplicate.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["code"]?.ToString());
        await using var db = await fx.Host.OpenDbAsync();
        Assert.Equal(1, await db.Users.CountAsync(u => u.NormalizedEmail == "AN@EXAMPLE.TEST"));
        Assert.Equal(1, (await db.Users.SingleAsync(u => u.NormalizedEmail == "AN@EXAMPLE.TEST")).RoleId);
    }

    [Fact]
    public async Task Reset_admin_password_with_mail_failure_reports_committed_change_and_recovers()
    {
        await using var fx = await new Fixture(failPasswordMail: true).StartAsync();
        var reset = await fx.Host.SendAsync(HttpMethod.Put, "/api/admin/admins/2/password",
            new { newPassword = "Changed admin passphrase 2026!", version = 1 });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var body = await reset.Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.True(body!["passwordChanged"]!.ToString() == "True" || body["passwordChanged"]!.ToString() == "true");
        Assert.Equal("False", body["notificationSent"]!.ToString());
        Assert.Equal("password_changed_mail_unavailable", body["warning"]?.ToString());
        Assert.Empty(fx.Host.Mail.PasswordChanges);

        await using (var db = await fx.Host.OpenDbAsync())
        {
            var target = await db.Users.SingleAsync(u => u.Id == 2);
            Assert.Equal(2, target.Version); // đúng một lần
            Assert.Empty(await db.AuthSessions.Where(s => s.UserId == 2).ToListAsync());
        }
        // Không tự retry: gọi lại với version cũ phải stale_version, không đổi version lần nữa.
        var retry = await fx.Host.SendAsync(HttpMethod.Put, "/api/admin/admins/2/password",
            new { newPassword = "Changed admin passphrase 2026!", version = 1 });
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal("stale_version", (await retry.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["code"]?.ToString());
    }

    [Fact]
    public async Task Controlled_clock_caller_session_expiry_and_updated_at()
    {
        var clock = new ControlledTime(DateTime.UtcNow.AddMinutes(-1));
        await using var fx = await new Fixture(clock).StartAsync();
        // Mốc trước hạn: phiên còn hiệu lực, duplicate_email trả đúng nghiệp vụ (không phải session_invalid).
        var before = await fx.Host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Probe", email = "an@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Conflict, before.StatusCode);
        Assert.Equal("duplicate_email", (await before.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["code"]?.ToString());

        // Caller session hết hạn đúng thời điểm → 401 session_invalid, không bị nhầm duplicate_email.
        clock.Now = clock.Now.AddHours(8);
        var denied = await fx.Host.SendAsync(HttpMethod.Post, "/api/admin/admins",
            new { displayName = "Admin Bị Từ Chối", email = "an@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("session_invalid", (await denied.Content.ReadFromJsonAsync<Dictionary<string, object>>())!["code"]?.ToString());

        // Thay đổi thời gian giữa hai transaction attempt: quay lại trước hạn và kiểm UpdatedAt đúng clock.
        clock.Now = clock.Now.AddHours(-8).AddMinutes(2);
        var updated = await fx.Host.SendAsync(HttpMethod.Put, "/api/admin/users/3", new
        {
            displayName = "An Mới", birthYear = (int?)null, address = (string?)null, phoneNumber = (string?)null, version = 1
        });
        Assert.True(updated.StatusCode == HttpStatusCode.OK, "UPDATED " + updated.StatusCode + " " + await updated.Content.ReadAsStringAsync());
        await using var db = await fx.Host.OpenDbAsync();
        Assert.Equal(clock.GetUtcNow().UtcDateTime, (await db.Users.SingleAsync(u => u.Id == 3)).UpdatedAt);
    }
}
