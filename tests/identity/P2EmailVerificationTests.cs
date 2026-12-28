using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Modules.Identity;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>
/// P2: vòng đời xác minh email — 202 không phiên, token chỉ lưu hash SHA-256, TTL 30 phút,
/// dùng một lần, resend cooldown 60s thu hồi token cũ, chống lộ tài khoản, concurrent, khóa/xóa.
/// </summary>
public sealed class P2EmailVerificationTests
{
    private static string? Code(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(response.Content.ReadAsStringAsync().Result);
        return body.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static string ExtractToken(P11Host host, string email)
    {
        var mail = Assert.Single(host.Mail.Verifications, m => m.Email == email);
        Assert.Contains("/verify-email#token=", mail.Url);
        Assert.DoesNotContain("?token=", mail.Url);
        var token = mail.Url.Split("#token=", 2)[1];
        Assert.Equal(64, token.Length);
        Assert.All(token, c => Assert.Contains(c, "0123456789abcdef"));
        return token;
    }

    [Fact]
    public async Task Register_returns_202_without_session_and_stores_only_sha256_hash()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p2-{Guid.NewGuid():N}@example.test";
        var password = P11Host.Password;

        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Người Mới", password });
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        Assert.DoesNotContain("WebBlog.Auth=", register.Headers.TryGetValues("Set-Cookie", out var cookies) ? string.Join(";", cookies) : "");
        using (var body = JsonDocument.Parse(await register.Content.ReadAsStringAsync()))
        {
            Assert.True(body.RootElement.GetProperty("verificationRequired").GetBoolean());
            Assert.Equal(60, body.RootElement.GetProperty("resendAfterSeconds").GetInt32());
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        var token = ExtractToken(host, email);
        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.False(user.EmailConfirmed);
        Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));

        var row = await db.EmailVerifications.AsNoTracking().SingleAsync(v => v.UserId == user.Id);
        var expectedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
        Assert.Equal(expectedHash, row.TokenHash);
        Assert.Equal(64, row.TokenHash.Length);
        Assert.Null(row.UsedAt);
        Assert.Null(row.RevokedAt);
        Assert.InRange(row.ExpiresAt - row.CreatedAt, TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(30) + TimeSpan.FromSeconds(1));
        Assert.DoesNotContain(token, row.TokenHash);
        Assert.Equal(32, Convert.FromHexString(token).Length); // 256-bit cryptographic randomness.
    }

    [Fact]
    public async Task Verify_is_single_use_and_confirms_email_in_the_same_transaction()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p2-once-{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.Accepted, (await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Một Lần", password = P11Host.Password })).StatusCode);
        var token = ExtractToken(host, email);

        var verify = await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
        Assert.DoesNotContain("WebBlog.Auth=", verify.Headers.TryGetValues("Set-Cookie", out var cookies) ? string.Join(";", cookies) : "");

        var again = await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("verification_invalid", Code(again));

        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.True(user.EmailConfirmed);
        Assert.Equal(2, user.Version);
        var row = await db.EmailVerifications.AsNoTracking().SingleAsync();
        Assert.NotNull(row.UsedAt);
        Assert.True(row.UsedAt >= row.CreatedAt && row.UsedAt <= row.ExpiresAt);
        Assert.Equal(HttpStatusCode.OK,
            (await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password })).StatusCode);
    }

    [Fact]
    public async Task Expired_revoked_and_garbage_tokens_are_rejected()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p2-exp-{Guid.NewGuid():N}@example.test";
        await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Hết Hạn", password = P11Host.Password });
        var token = ExtractToken(host, email);

        // Rút ngắn hạn trong DB để kiểm TTL 30 phút mà không chờ 30 phút.
        await using (var db = await host.OpenDbAsync())
            await db.EmailVerifications.ExecuteUpdateAsync(set => set
                .SetProperty(v => v.CreatedAt, DateTime.UtcNow.AddMinutes(-31))
                .SetProperty(v => v.ExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
        var expired = await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.Equal("verification_invalid", Code(expired));

        Assert.Equal(HttpStatusCode.BadRequest, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token = "not-a-real-token" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token = "" })).StatusCode);

        // Resend thu hồi token cũ, cấp token mới.
        var resend = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email });
        Assert.Equal(HttpStatusCode.Accepted, resend.StatusCode);
        var newToken = host.Mail.Verifications.Last(m => m.Email == email).Url.Split("#token=", 2)[1];
        Assert.NotEqual(token, newToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token = newToken })).StatusCode);

        await using var db2 = await host.OpenDbAsync();
        var rows = await db2.EmailVerifications.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.Single(rows, r => r.RevokedAt is not null);
        Assert.Single(rows, r => r.UsedAt is not null);
    }

    [Fact]
    public async Task Resend_has_60s_cooldown_and_never_leaks_account_existence()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p2-resend-{Guid.NewGuid():N}@example.test";
        await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Gửi Lại", password = P11Host.Password });
        int mailsAfterRegister = host.Mail.Verifications.Count;

        var tooSoon = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email });
        Assert.Equal(HttpStatusCode.TooManyRequests, tooSoon.StatusCode);
        Assert.Equal("resend_cooldown", Code(tooSoon));
        Assert.Equal(mailsAfterRegister, host.Mail.Verifications.Count);

        // Không tồn tại / đã xác nhận: cùng 202, không gửi mail.
        var unknown = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email = $"nobody-{Guid.NewGuid():N}@example.test" });
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(mailsAfterRegister, host.Mail.Verifications.Count);

        var token = host.Mail.Verifications.Single(m => m.Email == email).Url.Split("#token=", 2)[1];
        await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token });
        var confirmed = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email });
        Assert.Equal(HttpStatusCode.Accepted, confirmed.StatusCode);
        Assert.Equal(mailsAfterRegister, host.Mail.Verifications.Count);

        // Sau 60s: resend được, thu hồi token còn chưa dùng (nếu có).
        await using (var db = await host.OpenDbAsync())
            await db.EmailVerifications.ExecuteUpdateAsync(set => set.SetProperty(v => v.CreatedAt, DateTime.UtcNow.AddMinutes(-2)));
        var ok = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email });
        Assert.Equal(HttpStatusCode.Accepted, ok.StatusCode);
        Assert.Equal(mailsAfterRegister, host.Mail.Verifications.Count); // Đã xác nhận nên vẫn không gửi.
    }

    [Fact]
    public async Task Concurrent_verification_consumes_exactly_one_token()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p2-race-{Guid.NewGuid():N}@example.test";
        await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Đồng Thời", password = P11Host.Password });
        var token = ExtractToken(host, email);

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(7, results.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        await using var db = await host.OpenDbAsync();
        var row = await db.EmailVerifications.AsNoTracking().SingleAsync();
        Assert.NotNull(row.UsedAt);
        var user = await db.Users.AsNoTracking().SingleAsync();
        Assert.True(user.EmailConfirmed);
        Assert.Equal(2, user.Version);
    }

    [Fact]
    public async Task Locked_or_deleted_users_cannot_verify_or_resend()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"p2-locked-{Guid.NewGuid():N}@example.test";
        await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Bị Khóa", password = P11Host.Password });
        var token = ExtractToken(host, email);

        await using (var db = await host.OpenDbAsync())
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false));
        Assert.Equal(HttpStatusCode.BadRequest, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email })).StatusCode);
        Assert.Equal(1, host.Mail.Verifications.Count);

        // Xóa mềm: resend vẫn 202 không gửi mail, verify vẫn bị từ chối.
        await using (var db = await host.OpenDbAsync())
            await db.Users.ExecuteUpdateAsync(set => set.SetProperty(u => u.DeletedAt, DateTime.UtcNow));
        Assert.Equal(HttpStatusCode.BadRequest, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email })).StatusCode);
        Assert.Equal(1, host.Mail.Verifications.Count);
    }

    [Fact]
    public async Task Mail_failure_returns_503_with_recoverable_token_and_no_session()
    {
        await using var host = await new P11Host().StartAsync(failMail: true);
        var email = $"mail-503-{Guid.NewGuid():N}@example.test";
        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Lỗi Thư", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, register.StatusCode);
        using var problem = JsonDocument.Parse(await register.Content.ReadAsStringAsync());
        Assert.Equal("mail_unavailable", problem.RootElement.GetProperty("code").GetString());
        Assert.Empty(register.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : []);

        await using (var db = await host.OpenDbAsync())
        {
            Assert.Single(db.Users, u => u.NormalizedEmail == email.ToUpperInvariant() && !u.EmailConfirmed);
            var token = Assert.Single(db.EmailVerifications.AsNoTracking());
            Assert.Null(token.UsedAt);
            Assert.Null(token.RevokedAt);
        }

        // Resend trong cooldown vẫn 429; hết cooldown thử lại khi mail đã khôi phục → 202 + xác minh được.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email })).StatusCode);
        await using (var db = await host.OpenDbAsync())
            await db.EmailVerifications.ExecuteUpdateAsync(set => set.SetProperty(v => v.CreatedAt, DateTime.UtcNow.AddMinutes(-2)));
        host.Mail.Fail = false;
        Assert.Equal(HttpStatusCode.Accepted, (await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification", new { email })).StatusCode);
        var verify = await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token = ExtractToken(host, email) });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
    }

    [Fact]
    public async Task Auth_rate_limit_returns_429_when_exceeded()
    {
        await using var host = await new P11Host().StartAsync();
        // auth policy mặc định 30 request/phút/IP.
        HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 0; i < 35; i++)
        {
            var response = await host.SendAsync(HttpMethod.Post, "/api/auth/resend-verification",
                new { email = $"rl-{i}@example.test" });
            last = response.StatusCode;
            if (last == HttpStatusCode.TooManyRequests) break;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }
}
