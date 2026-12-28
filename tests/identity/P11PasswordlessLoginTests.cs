using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Models;

namespace Module.Tests;

/// <summary>P11-04: tài khoản PasswordHash null/rỗng luôn bị từ chối đăng nhập mật khẩu, không tạo phiên.</summary>
public sealed class P11PasswordlessLoginTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task P11_04_password_login_is_rejected_when_hash_is_missing(string? hash)
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"google-{Guid.NewGuid():N}@example.test";
        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(email);
            user.PasswordHash = hash;
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.DoesNotContain("WebBlog.Auth=", login.Headers.TryGetValues("Set-Cookie", out var cookies) ? string.Join(";", cookies) : "");
        Assert.Contains("Email hoặc mật khẩu không đúng.", await login.Content.ReadAsStringAsync());

        // Hash vẫn null/rỗng: không rehash, không tạo phiên.
        await using (var db = await host.OpenDbAsync())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
            Assert.Equal(hash, user.PasswordHash);
            Assert.Equal(0, await db.AuthSessions.CountAsync(s => s.UserId == user.Id));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task P11_04_wrong_password_and_unknown_email_share_the_same_401()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"an-{Guid.NewGuid():N}@example.test";
        var hasher = new PasswordHasher<AppUser>();
        await using (var db = await host.OpenDbAsync())
        {
            var user = P11Db.NewUser(email);
            user.PasswordHash = hasher.HashPassword(user, P11Host.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var wrong = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = "wrong passphrase 2026!" });
        var missing = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email = $"none-{Guid.NewGuid():N}@example.test", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        // Cùng title/status; chỉ traceId khác nhau giữa hai request.
        foreach (var response in new[] { wrong, missing })
        {
            using var problem = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(401, problem.RootElement.GetProperty("status").GetInt32());
            Assert.Equal("Email hoặc mật khẩu không đúng.", problem.RootElement.GetProperty("title").GetString());
        }

        await using (var db = await host.OpenDbAsync()) Assert.Equal(0, await db.AuthSessions.CountAsync());
    }
}
