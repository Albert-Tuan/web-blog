using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using WebBlog.Api.Data;
using WebBlog.Api.Shared;

namespace Module.Tests;

/// <summary>P11-03 (P2): đăng ký 202 không cấp phiên; xác minh rồi login mới có phiên và CurrentUser mở rộng.</summary>
public sealed class P11RegisterApiTests
{
    [Fact]
    public async Task P11_03_register_returns_202_then_verify_and_login_issues_session()
    {
        await using var host = await new P11Host().StartAsync();
        var email = $"an-{Guid.NewGuid():N}@example.test";

        var register = await host.SendAsync(HttpMethod.Post, "/api/auth/register",
            new { email, displayName = "Thành viên", password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Accepted, register.StatusCode);
        Assert.DoesNotContain("WebBlog.Auth=", register.Headers.TryGetValues("Set-Cookie", out var r) ? string.Join(";", r) : "");
        using (var body = System.Text.Json.JsonDocument.Parse(await register.Content.ReadAsStringAsync()))
        {
            Assert.True(body.RootElement.GetProperty("verificationRequired").GetBoolean());
            Assert.Equal(60, body.RootElement.GetProperty("resendAfterSeconds").GetInt32());
        }
        // Chưa xác minh: me vẫn 401, login bị chặn 403 email_unconfirmed.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        var blocked = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("email_unconfirmed", blocked.Content.ReadAsStringAsync().Result.Contains("email_unconfirmed") ? "email_unconfirmed" : "");

        var mail = Assert.Single(host.Mail.Verifications, m => m.Email == email);
        var token = mail.Url.Split("token=", 2)[1];
        Assert.Equal(HttpStatusCode.NoContent, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);
        // Token dùng một lần.
        Assert.Equal(HttpStatusCode.BadRequest, (await host.SendAsync(HttpMethod.Post, "/api/auth/verify-email", new { token })).StatusCode);

        var login = await host.SendAsync(HttpMethod.Post, "/api/auth/login", new { email, password = P11Host.Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        host.AssertSessionCookie(login);
        using (var body = System.Text.Json.JsonDocument.Parse(await login.Content.ReadAsStringAsync()))
            Assert.Equal(["createdAt", "displayName", "email", "emailConfirmed", "hasPassword", "id", "role"],
                body.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/api/auth/me")).StatusCode);
        var logout = await host.SendAsync(HttpMethod.Post, "/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/auth/me")).StatusCode);

        // Đọc lại bản ghi từ context khác: giá trị khởi tạo P1 đúng như thiết kế.
        await using var db = await host.OpenDbAsync();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == email.ToUpperInvariant());
        Assert.Equal(1, user.RoleId);
        Assert.True(user.IsActive);
        Assert.True(user.EmailConfirmed);
        Assert.Equal(2, user.Version);
        Assert.Null(user.DeletedAt);
        Assert.True(user.UpdatedAt >= user.CreatedAt);
        Assert.Equal(DateTimeKind.Utc, user.CreatedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, user.UpdatedAt.Kind);
        Assert.Equal("Thành viên", user.DisplayName);
        Assert.Equal(SearchKey.From($"Thành viên {email}"), user.SearchText);
        Assert.False(string.IsNullOrEmpty(user.PasswordHash));
    }
}
